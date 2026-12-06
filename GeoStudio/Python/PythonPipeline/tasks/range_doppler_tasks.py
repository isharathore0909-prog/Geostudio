# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Range-Doppler Ellipsoid Geocoding & DEM Terrain Correction
Streams 1024x1024 output tiles using Sentinel-1 annotation/s1-*.xml orbit state vectors,
SRGR polynomials, optional DEM elevation, and CUDA/CPU Newton-Raphson zero-Doppler solving.
"""

from __future__ import annotations

import os
import math
import numpy as np

try:
    from osgeo import gdal, osr
    from common import report_progress, report_result, parse_json_param
    from core.raster.s1_annotation import (
        discover_sentinel1_annotation_xml,
        parse_sentinel1_annotation_xml,
    )
    from core.raster.range_doppler import (
        OrbitInterpolator,
        solve_range_doppler_tile,
        resample_sar_subwindow,
        compute_lia_and_shadow_layover,
    )
except ImportError:
    gdal = None
    osr = None
    def report_progress(pct, msg=""): pass
    def report_result(ok, data, err=""): pass
    def parse_json_param(raw, default=None): return {} if default is None else dict(default)

TILE_SIZE = 1024
OUT_NODATA = -9999.0


def _build_srs(target_srs: str, lon_center: float, lat_center: float) -> osr.SpatialReference:
    srs = osr.SpatialReference()
    srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    key = (target_srs or "EPSG:4326").strip().upper()
    if key in ("AUTO:UTM", "AUTO:42001", "UTM"):
        zone = int(math.floor((lon_center + 180.0) / 6.0)) + 1
        zone = max(1, min(60, zone))
        epsg = (32600 + zone) if lat_center >= 0.0 else (32700 + zone)
        srs.ImportFromEPSG(epsg)
    else:
        err = srs.SetFromUserInput(target_srs)
        if err != 0:
            srs.ImportFromEPSG(4326)
    return srs


def _compute_output_grid(meta, dst_srs: osr.SpatialReference, spacing_m: float):
    wgs84 = osr.SpatialReference()
    wgs84.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    wgs84.ImportFromEPSG(4326)

    min_lon, min_lat, max_lon, max_lat = meta.bounds_lonlat
    lat_c = 0.5 * (min_lat + max_lat)

    if dst_srs.IsSame(wgs84):
        dy = spacing_m / 111320.0
        dx = spacing_m / max(1e-3, 111320.0 * math.cos(math.radians(lat_c)))
        min_x, min_y, max_x, max_y = min_lon, min_lat, max_lon, max_lat
    else:
        ct = osr.CoordinateTransformation(wgs84, dst_srs)
        pts = ct.TransformPoints(
            [[lon, lat] for lon in np.linspace(min_lon, max_lon, 5) for lat in np.linspace(min_lat, max_lat, 5)]
        )
        xs = [p[0] for p in pts]
        ys = [p[1] for p in pts]
        min_x, max_x = min(xs), max(xs)
        min_y, max_y = min(ys), max(ys)
        dx = dy = spacing_m

    out_w = max(1, int(math.ceil((max_x - min_x) / dx)))
    out_h = max(1, int(math.ceil((max_y - min_y) / dy)))
    geo_xform = (min_x, dx, 0.0, max_y, 0.0, -dy)
    return out_w, out_h, geo_xform, dx, dy


def _sample_dem_tile(dem_ds, tile_bounds, tw: int, th: int, dst_wkt: str, resample_alg: int, fallback_h: float) -> np.ndarray:
    min_x, min_y, max_x, max_y = tile_bounds
    warp_opts = gdal.WarpOptions(
        format="MEM",
        dstSRS=dst_wkt,
        outputBounds=[min_x, min_y, max_x, max_y],
        width=tw,
        height=th,
        resampleAlg=resample_alg,
        dstNodata=-9999.0,
    )
    mem_ds = gdal.Warp("", dem_ds, options=warp_opts)
    if mem_ds is None:
        return np.full((th, tw), fallback_h, dtype=np.float64)
    arr = mem_ds.GetRasterBand(1).ReadAsArray().astype(np.float64)
    mem_ds = None
    invalid = (~np.isfinite(arr)) | (arr <= -9990.0)
    if invalid.any():
        arr[invalid] = fallback_h
    return arr


def task_range_doppler_tc(args):
    """Execute unified Range-Doppler Ellipsoid Geocoding or DEM Terrain Correction."""
    gdal.UseExceptions()
    input_file = args.input
    if not input_file or not os.path.exists(input_file):
        raise FileNotFoundError(f"Input SAR raster not found: {input_file}")

    options = parse_json_param(args.param2)
    mode = (options.get("mode") or args.mode or "dem").strip().lower()
    dem_path = (options.get("dem_path") or "").strip()
    ann_xml = (options.get("ann_xml_path") or "").strip() or discover_sentinel1_annotation_xml(input_file)
    target_srs = (options.get("target_srs") or "EPSG:4326").strip()
    pixel_spacing_m = float(options.get("pixel_spacing_m", 0.0))
    const_height_m = float(options.get("const_height_m", 0.0))
    img_resampling = (options.get("img_resampling") or "bilinear").strip().lower()
    dem_resampling = (options.get("dem_resampling") or "bilinear").strip().lower()
    export_lia = bool(options.get("export_lia", False)) and mode == "dem"
    export_sl = bool(options.get("export_shadow_layover", False)) and mode == "dem"
    use_cuda = bool(options.get("use_cuda", True))

    if not ann_xml or not os.path.exists(ann_xml):
        raise FileNotFoundError(
            "Sentinel-1 annotation XML (annotation/s1-*.xml) was not found. "
            "Please select it manually or use a raster inside a Sentinel-1 .SAFE directory."
        )

    if mode == "dem" and (not dem_path or not os.path.exists(dem_path)):
        raise FileNotFoundError("A valid DEM GeoTIFF is required for DEM Range-Doppler Terrain Correction.")

    report_progress(5, "Parsing Sentinel-1 orbit state vectors & SRGR metadata...")
    meta = parse_sentinel1_annotation_xml(ann_xml)
    orbit = OrbitInterpolator(meta.orbit_times_s, meta.orbit_pos, meta.orbit_vel)

    if pixel_spacing_m <= 0.0:
        pixel_spacing_m = max(meta.range_pixel_spacing, meta.azimuth_pixel_spacing, 10.0)

    min_lon, min_lat, max_lon, max_lat = meta.bounds_lonlat
    lon_c = 0.5 * (min_lon + max_lon)
    lat_c = 0.5 * (min_lat + max_lat)

    dst_srs = _build_srs(target_srs, lon_c, lat_c)
    dst_wkt = dst_srs.ExportToWkt()
    out_w, out_h, geo_xform, dx, dy = _compute_output_grid(meta, dst_srs, pixel_spacing_m)

    wgs84 = osr.SpatialReference()
    wgs84.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    wgs84.ImportFromEPSG(4326)
    is_geographic = bool(dst_srs.IsGeographic())
    to_wgs84 = None if is_geographic else osr.CoordinateTransformation(dst_srs, wgs84)

    src_ds = gdal.Open(input_file, gdal.GA_ReadOnly)
    if src_ds is None:
        raise RuntimeError(f"Unable to open SAR raster: {input_file}")
    w_src, h_src = src_ds.RasterXSize, src_ds.RasterYSize
    band_count = src_ds.RasterCount

    dem_ds = gdal.Open(dem_path, gdal.GA_ReadOnly) if mode == "dem" else None
    dem_alg_map = {
        "nearest": gdal.GRA_NearestNeighbour,
        "bilinear": gdal.GRA_Bilinear,
        "cubic": gdal.GRA_Cubic,
    }
    dem_alg = dem_alg_map.get(dem_resampling, gdal.GRA_Bilinear)

    out_path = args.output
    if not out_path:
        base, _ = os.path.splitext(input_file)
        suffix = "_TC" if mode == "dem" else "_EC"
        out_path = f"{base}{suffix}.tif"

    out_dir = os.path.dirname(os.path.abspath(out_path))
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)

    drv = gdal.GetDriverByName("GTiff")
    tif_opts = ["COMPRESS=LZW", "TILED=YES", "BLOCKXSIZE=256", "BLOCKYSIZE=256", "BIGTIFF=IF_SAFER"]
    dst_ds = drv.Create(out_path, out_w, out_h, band_count, gdal.GDT_Float32, options=tif_opts)
    dst_ds.SetGeoTransform(geo_xform)
    dst_ds.SetProjection(dst_wkt)
    for b in range(1, band_count + 1):
        dst_ds.GetRasterBand(b).SetNoDataValue(OUT_NODATA)

    lia_path = None
    lia_ds = None
    if export_lia:
        lia_path = f"{os.path.splitext(out_path)[0]}_LIA.tif"
        lia_ds = drv.Create(lia_path, out_w, out_h, 1, gdal.GDT_Float32, options=tif_opts)
        lia_ds.SetGeoTransform(geo_xform)
        lia_ds.SetProjection(dst_wkt)
        lia_ds.GetRasterBand(1).SetNoDataValue(OUT_NODATA)

    sl_path = None
    sl_ds = None
    if export_sl:
        sl_path = f"{os.path.splitext(out_path)[0]}_ShadowLayover.tif"
        sl_ds = drv.Create(sl_path, out_w, out_h, 1, gdal.GDT_Byte, options=tif_opts)
        sl_ds.SetGeoTransform(geo_xform)
        sl_ds.SetProjection(dst_wkt)
        sl_band = sl_ds.GetRasterBand(1)
        sl_band.SetNoDataValue(255)
        ct = gdal.ColorTable()
        ct.SetColorEntry(0, (0, 0, 0, 0))
        ct.SetColorEntry(1, (30, 64, 175, 210))   # Shadow: deep blue
        ct.SetColorEntry(2, (220, 38, 38, 210))   # Layover: red
        sl_band.SetColorTable(ct)

    tiles_y = math.ceil(out_h / TILE_SIZE)
    tiles_x = math.ceil(out_w / TILE_SIZE)
    total_tiles = max(1, tiles_y * tiles_x)
    done_tiles = 0
    report_every = max(1, total_tiles // 25)

    try:
        for y0 in range(0, out_h, TILE_SIZE):
            y1 = min(out_h, y0 + TILE_SIZE)
            th = y1 - y0
            ys = geo_xform[3] - (np.arange(y0, y1, dtype=np.float64) + 0.5) * dy

            for x0 in range(0, out_w, TILE_SIZE):
                x1 = min(out_w, x0 + TILE_SIZE)
                tw = x1 - x0
                xs = geo_xform[0] + (np.arange(x0, x1, dtype=np.float64) + 0.5) * dx

                gx, gy = np.meshgrid(xs, ys)
                if is_geographic:
                    lon_deg, lat_deg = gx, gy
                else:
                    pts_in = np.column_stack([gx.ravel(), gy.ravel()])
                    pts_out = np.asarray(to_wgs84.TransformPoints(pts_in), dtype=np.float64)
                    lon_deg = pts_out[:, 0].reshape(th, tw)
                    lat_deg = pts_out[:, 1].reshape(th, tw)

                if dem_ds is not None:
                    t_min_x = geo_xform[0] + x0 * dx
                    t_max_x = geo_xform[0] + x1 * dx
                    t_max_y = geo_xform[3] - y0 * dy
                    t_min_y = geo_xform[3] - y1 * dy
                    h_m = _sample_dem_tile(dem_ds, (t_min_x, t_min_y, t_max_x, t_max_y), tw, th, dst_wkt, dem_alg, const_height_m)
                else:
                    h_m = np.full((th, tw), const_height_m, dtype=np.float64)

                lat_rad = np.radians(lat_deg)
                lon_rad = np.radians(lon_deg)
                line_idx, sample_idx, _, pt_ecef, ps_ecef = solve_range_doppler_tile(
                    lat_rad, lon_rad, h_m, meta, orbit, use_cuda=use_cuda
                )

                valid = (
                    np.isfinite(line_idx)
                    & np.isfinite(sample_idx)
                    & (line_idx >= 0.0)
                    & (line_idx <= h_src - 1.0)
                    & (sample_idx >= 0.0)
                    & (sample_idx <= w_src - 1.0)
                )

                if not valid.any():
                    empty_f32 = np.full((th, tw), OUT_NODATA, dtype=np.float32)
                    for b in range(1, band_count + 1):
                        dst_ds.GetRasterBand(b).WriteArray(empty_f32, xoff=x0, yoff=y0)
                    if lia_ds is not None:
                        lia_ds.GetRasterBand(1).WriteArray(empty_f32, xoff=x0, yoff=y0)
                    if sl_ds is not None:
                        sl_ds.GetRasterBand(1).WriteArray(np.full((th, tw), 255, dtype=np.uint8), xoff=x0, yoff=y0)
                else:
                    pad = 4
                    sy0 = max(0, int(np.floor(np.min(line_idx[valid]))) - pad)
                    sy1 = min(h_src, int(np.ceil(np.max(line_idx[valid]))) + pad + 1)
                    sx0 = max(0, int(np.floor(np.min(sample_idx[valid]))) - pad)
                    sx1 = min(w_src, int(np.ceil(np.max(sample_idx[valid]))) + pad + 1)

                    line_local = line_idx - sy0
                    sample_local = sample_idx - sx0

                    for b in range(1, band_count + 1):
                        src_band = src_ds.GetRasterBand(b)
                        src_nd = src_band.GetNoDataValue()
                        src_patch = src_band.ReadAsArray(sx0, sy0, sx1 - sx0, sy1 - sy0)
                        resampled = resample_sar_subwindow(
                            src_patch,
                            line_local,
                            sample_local,
                            valid,
                            method=img_resampling,
                            nodata_val=float(src_nd) if src_nd is not None else np.nan,
                        )
                        out_tile = np.where(np.isfinite(resampled), resampled, OUT_NODATA).astype(np.float32)
                        dst_ds.GetRasterBand(b).WriteArray(out_tile, xoff=x0, yoff=y0)

                    if lia_ds is not None or sl_ds is not None:
                        lia_deg, sl_mask = compute_lia_and_shadow_layover(
                            lat_rad, lon_rad, h_m, pt_ecef, ps_ecef, pixel_spacing_m, pixel_spacing_m
                        )
                        if lia_ds is not None:
                            lia_out = np.where(valid, lia_deg, OUT_NODATA).astype(np.float32)
                            lia_ds.GetRasterBand(1).WriteArray(lia_out, xoff=x0, yoff=y0)
                        if sl_ds is not None:
                            sl_out = np.where(valid, sl_mask, 255).astype(np.uint8)
                            sl_ds.GetRasterBand(1).WriteArray(sl_out, xoff=x0, yoff=y0)

                done_tiles += 1
                if done_tiles % report_every == 0 or done_tiles == total_tiles:
                    pct = 10 + int(88 * done_tiles / total_tiles)
                    report_progress(pct, f"Range-Doppler geocoding tile {done_tiles}/{total_tiles}...")

        dst_ds.FlushCache()
        if lia_ds is not None:
            lia_ds.FlushCache()
        if sl_ds is not None:
            sl_ds.FlushCache()
    finally:
        dst_ds = None
        lia_ds = None
        sl_ds = None
        src_ds = None
        dem_ds = None

    report_progress(100, "Range-Doppler geocoding complete.")
    report_result(True, {
        "output_file": out_path,
        "lia_file": lia_path,
        "shadow_layover_file": sl_path,
        "mode": mode,
        "target_srs": target_srs,
        "width": out_w,
        "height": out_h,
    })
