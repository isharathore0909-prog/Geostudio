# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - SAR Radiometric Backscatter Calibration & Thermal Noise Removal
Streams 1024x1024 tiles via GDAL (low RAM < 100 MB), supports:
  - Sentinel-1 GRD (Sigma0 / Gamma0 / Beta0 + optional Thermal Noise Removal)
  - Generic Linear <-> dB / DN Calibration
  - Optional GCP-to-Map Warp (EPSG:4326 / UTM)
"""

import os
import math
import numpy as np

try:
    from osgeo import gdal
    from common import report_progress, report_result, parse_json_param
    from core.raster.radar_calibration import (
        discover_sentinel1_support_xmls,
        parse_sentinel1_calibration_xml,
        parse_sentinel1_noise_xml,
        calibrate_s1_tile,
        remove_s1_thermal_noise_tile,
        calibrate_generic_tile,
    )
except ImportError:
    gdal = None
    def report_progress(pct, msg=""): pass
    def report_result(ok, data, err=""): pass
    def parse_json_param(raw, default=None): return {} if default is None else dict(default)

TILE_SIZE = 1024
OUT_NODATA = -9999.0


def task_radar_backscatter(args):
    """Execute tiled SAR radiometric calibration (and optional noise removal + GCP warp)."""
    gdal.UseExceptions()
    input_file = args.input
    if not input_file or not os.path.exists(input_file):
        raise FileNotFoundError(f"Input SAR raster not found: {input_file}")

    options = parse_json_param(args.param2)
    sensor = (options.get("sensor") or args.mode or "sentinel1").strip().lower()
    cal_type = (options.get("cal_type") or "sigma0").strip().lower()
    remove_noise = bool(options.get("remove_thermal_noise", True))
    output_db = bool(options.get("output_db", False))
    generic_mode = (options.get("generic_mode") or "linear_to_db").strip().lower()
    power_exp = float(options.get("power_exp", 2.0))
    offset_db = float(options.get("offset_db", 0.0))
    warp_gcps = bool(options.get("warp_gcps", False))
    target_srs = (options.get("target_srs") or "EPSG:4326").strip()

    cal_xml = options.get("cal_xml_path") or None
    noise_xml = options.get("noise_xml_path") or None

    cal_grid = None
    noise_range_grid = None
    noise_az_grid = None

    if sensor == "sentinel1":
        auto_cal, auto_noise = discover_sentinel1_support_xmls(input_file)
        cal_xml = cal_xml or auto_cal
        noise_xml = noise_xml or auto_noise

        if not cal_xml or not os.path.exists(cal_xml):
            raise FileNotFoundError(
                "Sentinel-1 calibration XML (annotation/calibration/calibration-*.xml) was not found. "
                "Please select it manually or pick a Sentinel-1 measurement/*.tiff inside a .SAFE folder."
            )

        report_progress(5, f"Parsing Sentinel-1 {cal_type} calibration LUT...")
        cal_grid = parse_sentinel1_calibration_xml(cal_xml, cal_type=cal_type)

        if remove_noise:
            if noise_xml and os.path.exists(noise_xml):
                report_progress(8, "Parsing Sentinel-1 thermal noise LUT...")
                noise_range_grid, noise_az_grid = parse_sentinel1_noise_xml(noise_xml)
            else:
                remove_noise = False

    report_progress(10, "Opening SAR input raster...")
    src_ds = gdal.Open(input_file, gdal.GA_ReadOnly)
    if src_ds is None:
        raise RuntimeError(f"Unable to open raster: {input_file}")

    geo_xform = src_ds.GetGeoTransform()
    proj_ref = src_ds.GetProjection()
    gcps = src_ds.GetGCPs()
    gcp_proj = src_ds.GetGCPProjection()
    band_count = src_ds.RasterCount
    w, h = src_ds.RasterXSize, src_ds.RasterYSize

    out_path = args.output
    if not out_path:
        base, _ = os.path.splitext(input_file)
        suffix = f"_{cal_type}" if sensor == "sentinel1" else f"_{sensor}"
        if output_db and sensor != "generic":
            suffix += "_dB"
        out_path = f"{base}{suffix}.tif"

    out_dir = os.path.dirname(os.path.abspath(out_path))
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)

    need_warp = warp_gcps and bool(gcps)
    write_path = out_path
    if need_warp:
        base, ext = os.path.splitext(out_path)
        write_path = f"{base}_unwarped_tmp{ext}"

    drv = gdal.GetDriverByName("GTiff")
    dst_ds = drv.Create(
        write_path,
        w,
        h,
        band_count,
        gdal.GDT_Float32,
        options=["COMPRESS=LZW", "TILED=YES", "BLOCKXSIZE=256", "BLOCKYSIZE=256", "BIGTIFF=IF_SAFER"],
    )
    if dst_ds is None:
        src_ds = None
        raise RuntimeError(f"Failed to create output GeoTIFF: {write_path}")

    if gcps and gcp_proj:
        dst_ds.SetGCPs(gcps, gcp_proj)
    else:
        dst_ds.SetGeoTransform(geo_xform)
        if proj_ref:
            dst_ds.SetProjection(proj_ref)

    tiles_y = math.ceil(h / TILE_SIZE)
    tiles_x = math.ceil(w / TILE_SIZE)
    total_tiles = max(1, band_count * tiles_y * tiles_x)
    done_tiles = 0
    report_every = max(1, total_tiles // 25)
    max_progress = 80 if need_warp else 96

    try:
        for b in range(1, band_count + 1):
            src_band = src_ds.GetRasterBand(b)
            dst_band = dst_ds.GetRasterBand(b)
            dst_band.SetNoDataValue(OUT_NODATA)
            src_nodata = src_band.GetNoDataValue()

            for y0 in range(0, h, TILE_SIZE):
                y1 = min(h, y0 + TILE_SIZE)
                th = y1 - y0
                for x0 in range(0, w, TILE_SIZE):
                    x1 = min(w, x0 + TILE_SIZE)
                    tw = x1 - x0

                    raw = src_band.ReadAsArray(x0, y0, tw, th)
                    if raw is None:
                        raise RuntimeError(f"Failed reading tile ({x0}, {y0}) from band {b}")

                    tile = raw.astype(np.float32, copy=True)
                    if src_nodata is not None and np.isfinite(src_nodata):
                        tile[tile == float(src_nodata)] = np.nan

                    if sensor == "sentinel1":
                        cal_lut = cal_grid.evaluate_tile(y0, y1, x0, x1)
                        noise_lut = None
                        if remove_noise and noise_range_grid is not None:
                            noise_lut = noise_range_grid.evaluate_tile(y0, y1, x0, x1)
                            if noise_az_grid is not None:
                                noise_lut = noise_lut * noise_az_grid.evaluate_tile(y0, y1, x0, x1)
                        out_arr = calibrate_s1_tile(tile, cal_lut, noise_lut=noise_lut, output_db=output_db)
                    else:
                        out_arr = calibrate_generic_tile(
                            tile, mode=generic_mode, power_exp=power_exp, offset_db=offset_db
                        )

                    out_tile = np.where(np.isfinite(out_arr), out_arr, OUT_NODATA).astype(np.float32)
                    dst_band.WriteArray(out_tile, xoff=x0, yoff=y0)

                    done_tiles += 1
                    if done_tiles % report_every == 0 or done_tiles == total_tiles:
                        pct = 10 + int((max_progress - 10) * done_tiles / total_tiles)
                        report_progress(pct, f"Calibrating band {b}/{band_count}: {done_tiles}/{total_tiles} tiles...")

        dst_ds.FlushCache()
    finally:
        dst_ds = None
        src_ds = None

    if need_warp:
        report_progress(82, f"Warping GCP-referenced raster to {target_srs}...")
        warp_opts = gdal.WarpOptions(
            dstSRS=target_srs,
            resampleAlg=gdal.GRA_Bilinear,
            srcNodata=OUT_NODATA,
            dstNodata=OUT_NODATA,
            creationOptions=["COMPRESS=LZW", "TILED=YES", "BLOCKXSIZE=256", "BLOCKYSIZE=256", "BIGTIFF=IF_SAFER"],
            multithread=True,
        )
        warped_ds = gdal.Warp(out_path, write_path, options=warp_opts)
        if warped_ds is None:
            raise RuntimeError(f"GDAL GCP warp failed for {write_path}")
        warped_ds = None
        try:
            os.remove(write_path)
        except OSError:
            pass

    report_progress(100, "SAR radiometric calibration complete.")
    report_result(True, {
        "output_file": out_path,
        "sensor": sensor,
        "cal_type": cal_type,
        "thermal_noise_removed": remove_noise,
        "output_db": output_db,
        "warped_gcps": need_warp,
    })


def task_thermal_noise_removal(args):
    """Execute standalone Sentinel-1 thermal noise removal (Range + Azimuth LUTs) tile-by-tile."""
    gdal.UseExceptions()
    input_file = args.input
    if not input_file or not os.path.exists(input_file):
        raise FileNotFoundError(f"Input Sentinel-1 raster not found: {input_file}")

    options = parse_json_param(args.param2)
    noise_xml = options.get("noise_xml_path") or None
    output_unit = (options.get("output_unit") or "amplitude").strip().lower()
    warp_gcps = bool(options.get("warp_gcps", False))
    target_srs = (options.get("target_srs") or "EPSG:4326").strip()

    if not noise_xml:
        _, noise_xml = discover_sentinel1_support_xmls(input_file)

    if not noise_xml or not os.path.exists(noise_xml):
        raise FileNotFoundError(
            "Sentinel-1 thermal noise XML (annotation/calibration/noise-*.xml) was not found."
        )

    report_progress(5, "Parsing Sentinel-1 thermal noise LUT...")
    noise_range_grid, noise_az_grid = parse_sentinel1_noise_xml(noise_xml)

    src_ds = gdal.Open(input_file, gdal.GA_ReadOnly)
    if src_ds is None:
        raise RuntimeError(f"Unable to open raster: {input_file}")

    geo_xform = src_ds.GetGeoTransform()
    proj_ref = src_ds.GetProjection()
    gcps = src_ds.GetGCPs()
    gcp_proj = src_ds.GetGCPProjection()
    band_count = src_ds.RasterCount
    w, h = src_ds.RasterXSize, src_ds.RasterYSize

    out_path = args.output
    if not out_path:
        base, _ = os.path.splitext(input_file)
        out_path = f"{base}_denoised.tif"

    out_dir = os.path.dirname(os.path.abspath(out_path))
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)

    need_warp = warp_gcps and bool(gcps)
    write_path = out_path
    if need_warp:
        base, ext = os.path.splitext(out_path)
        write_path = f"{base}_unwarped_tmp{ext}"

    drv = gdal.GetDriverByName("GTiff")
    dst_ds = drv.Create(
        write_path,
        w,
        h,
        band_count,
        gdal.GDT_Float32,
        options=["COMPRESS=LZW", "TILED=YES", "BLOCKXSIZE=256", "BLOCKYSIZE=256", "BIGTIFF=IF_SAFER"],
    )
    if dst_ds is None:
        src_ds = None
        raise RuntimeError(f"Failed to create output GeoTIFF: {write_path}")

    if gcps and gcp_proj:
        dst_ds.SetGCPs(gcps, gcp_proj)
    else:
        dst_ds.SetGeoTransform(geo_xform)
        if proj_ref:
            dst_ds.SetProjection(proj_ref)

    tiles_y = math.ceil(h / TILE_SIZE)
    tiles_x = math.ceil(w / TILE_SIZE)
    total_tiles = max(1, band_count * tiles_y * tiles_x)
    done_tiles = 0
    report_every = max(1, total_tiles // 25)
    max_progress = 80 if need_warp else 96

    try:
        for b in range(1, band_count + 1):
            src_band = src_ds.GetRasterBand(b)
            dst_band = dst_ds.GetRasterBand(b)
            dst_band.SetNoDataValue(OUT_NODATA)
            src_nodata = src_band.GetNoDataValue()

            for y0 in range(0, h, TILE_SIZE):
                y1 = min(h, y0 + TILE_SIZE)
                th = y1 - y0
                for x0 in range(0, w, TILE_SIZE):
                    x1 = min(w, x0 + TILE_SIZE)
                    tw = x1 - x0

                    raw = src_band.ReadAsArray(x0, y0, tw, th)
                    if raw is None:
                        raise RuntimeError(f"Failed reading tile ({x0}, {y0}) from band {b}")

                    tile = raw.astype(np.float32, copy=True)
                    if src_nodata is not None and np.isfinite(src_nodata):
                        tile[tile == float(src_nodata)] = np.nan

                    noise_lut = noise_range_grid.evaluate_tile(y0, y1, x0, x1)
                    if noise_az_grid is not None:
                        noise_lut = noise_lut * noise_az_grid.evaluate_tile(y0, y1, x0, x1)

                    out_arr = remove_s1_thermal_noise_tile(tile, noise_lut, output_unit=output_unit)
                    out_tile = np.where(np.isfinite(out_arr), out_arr, OUT_NODATA).astype(np.float32)
                    dst_band.WriteArray(out_tile, xoff=x0, yoff=y0)

                    done_tiles += 1
                    if done_tiles % report_every == 0 or done_tiles == total_tiles:
                        pct = 10 + int((max_progress - 10) * done_tiles / total_tiles)
                        report_progress(pct, f"Removing thermal noise band {b}/{band_count}: {done_tiles}/{total_tiles} tiles...")

        dst_ds.FlushCache()
    finally:
        dst_ds = None
        src_ds = None

    if need_warp:
        report_progress(82, f"Warping GCP-referenced raster to {target_srs}...")
        warp_opts = gdal.WarpOptions(
            dstSRS=target_srs,
            resampleAlg=gdal.GRA_Bilinear,
            srcNodata=OUT_NODATA,
            dstNodata=OUT_NODATA,
            creationOptions=["COMPRESS=LZW", "TILED=YES", "BLOCKXSIZE=256", "BLOCKYSIZE=256", "BIGTIFF=IF_SAFER"],
            multithread=True,
        )
        warped_ds = gdal.Warp(out_path, write_path, options=warp_opts)
        if warped_ds is None:
            raise RuntimeError(f"GDAL GCP warp failed for {write_path}")
        warped_ds = None
        try:
            os.remove(write_path)
        except OSError:
            pass

    report_progress(100, "Thermal noise removal complete.")
    report_result(True, {
        "output_file": out_path,
        "output_unit": output_unit,
        "warped_gcps": need_warp,
    })
