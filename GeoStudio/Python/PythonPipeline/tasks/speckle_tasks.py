# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Standalone Adaptive Speckle & Noise Filter Task
Streams 1- or multi-band rasters tile-by-tile (1024x1024 + halo) via GDAL
so peak RAM stays under ~100 MB even on multi-gigabyte Sentinel-1 GeoTIFFs.
"""

import os
import math
import numpy as np

try:
    from osgeo import gdal
    from common import report_progress, report_result, parse_json_param
    from core.raster.speckle_filters import apply_speckle_filter
except ImportError:
    gdal = None
    def report_progress(pct, msg=""): pass
    def report_result(ok, data, err=""): pass
    def parse_json_param(raw, default=None): return {} if default is None else dict(default)

TILE_SIZE = 1024
OUT_NODATA = -9999.0


def _sample_is_db(src_band, w: int, h: int, src_nodata) -> bool:
    """Detect whether a SAR band is in decibels using a small 512x512 overview sample."""
    sw = min(w, 512)
    sh = min(h, 512)
    sample = src_band.ReadAsArray(0, 0, w, h, buf_xsize=sw, buf_ysize=sh)
    if sample is None:
        return False
    sample = sample.astype(np.float32, copy=False)
    valid = np.isfinite(sample)
    if src_nodata is not None and np.isfinite(src_nodata):
        valid &= sample != float(src_nodata)
    vals = sample[valid]
    if vals.size == 0:
        return False
    return float(np.percentile(vals, 5)) < 0.0 and float(np.median(vals)) < 0.0


def task_speckle_filter(args):
    """Execute tiled adaptive speckle/noise filtering on a 1- or multi-band GeoTIFF."""
    gdal.UseExceptions()
    input_file = args.input
    if not input_file or not os.path.exists(input_file):
        raise FileNotFoundError(f"Input raster not found: {input_file}")

    options = parse_json_param(args.param2)
    method = (options.get("method") or args.mode or "enhanced_lee").strip().lower()
    window_size = max(3, int(options.get("window_size", 5)))
    if window_size % 2 == 0:
        window_size += 1
    halo = window_size // 2
    convert_db = bool(options.get("convert_db_to_linear", False))

    filter_kwargs = {
        "homogeneous_cutoff": float(options.get("homogeneous_cutoff", 0.523)),
        "heterogeneous_cutoff": float(options.get("heterogeneous_cutoff", 1.73)),
        "damping_factor": float(options.get("damping_factor", 1.0)),
        "noise_std": float(options.get("noise_std", 0.25)),
        "noise_mean": float(options.get("noise_mean", 1.0)),
        "looks": float(options.get("looks", 1.0)),
        "noise_std_devs": float(options.get("noise_std_devs", 1.0)),
    }

    report_progress(5, "Opening input raster...")
    src_ds = gdal.Open(input_file, gdal.GA_ReadOnly)
    if src_ds is None:
        raise RuntimeError(f"Unable to open raster: {input_file}")

    geo_xform = src_ds.GetGeoTransform()
    proj_ref = src_ds.GetProjection()
    band_count = src_ds.RasterCount
    w, h = src_ds.RasterXSize, src_ds.RasterYSize

    out_path = args.output
    if not out_path:
        base, _ = os.path.splitext(input_file)
        out_path = f"{base}_{method}.tif"

    out_dir = os.path.dirname(os.path.abspath(out_path))
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)

    drv = gdal.GetDriverByName("GTiff")
    dst_ds = drv.Create(
        out_path,
        w,
        h,
        band_count,
        gdal.GDT_Float32,
        options=["COMPRESS=LZW", "TILED=YES", "BLOCKXSIZE=256", "BLOCKYSIZE=256", "BIGTIFF=IF_SAFER"],
    )
    if dst_ds is None:
        src_ds = None
        raise RuntimeError(f"Failed to create output GeoTIFF: {out_path}")

    dst_ds.SetGeoTransform(geo_xform)
    if proj_ref:
        dst_ds.SetProjection(proj_ref)

    tiles_y = math.ceil(h / TILE_SIZE)
    tiles_x = math.ceil(w / TILE_SIZE)
    total_tiles = max(1, band_count * tiles_y * tiles_x)
    done_tiles = 0
    report_every = max(1, total_tiles // 25)

    try:
        for b in range(1, band_count + 1):
            src_band = src_ds.GetRasterBand(b)
            dst_band = dst_ds.GetRasterBand(b)
            dst_band.SetNoDataValue(OUT_NODATA)

            src_nodata = src_band.GetNoDataValue()
            was_db = convert_db and _sample_is_db(src_band, w, h, src_nodata)

            for y0 in range(0, h, TILE_SIZE):
                th = min(TILE_SIZE, h - y0)
                ry0 = max(0, y0 - halo)
                ry1 = min(h, y0 + th + halo)

                for x0 in range(0, w, TILE_SIZE):
                    tw = min(TILE_SIZE, w - x0)
                    rx0 = max(0, x0 - halo)
                    rx1 = min(w, x0 + tw + halo)

                    raw = src_band.ReadAsArray(rx0, ry0, rx1 - rx0, ry1 - ry0)
                    if raw is None:
                        raise RuntimeError(f"Failed reading tile ({x0}, {y0}) from band {b}")

                    tile = raw.astype(np.float32, copy=True)
                    if src_nodata is not None and np.isfinite(src_nodata):
                        tile[tile == float(src_nodata)] = np.nan

                    if was_db:
                        valid = np.isfinite(tile)
                        tile[valid] = np.power(10.0, np.clip(tile[valid], -50.0, 20.0) / 10.0)

                    filtered = apply_speckle_filter(
                        tile,
                        method=method,
                        window_size=window_size,
                        tile_size=TILE_SIZE + 2 * halo + 16,
                        **filter_kwargs,
                    )

                    crop = filtered[y0 - ry0 : y0 - ry0 + th, x0 - rx0 : x0 - rx0 + tw]

                    if was_db:
                        valid_f = np.isfinite(crop) & (crop > 0)
                        db_out = np.full_like(crop, np.nan, dtype=np.float32)
                        db_out[valid_f] = 10.0 * np.log10(np.clip(crop[valid_f], 1e-10, None))
                        crop = db_out

                    out_tile = np.where(np.isfinite(crop), crop, OUT_NODATA).astype(np.float32)
                    dst_band.WriteArray(out_tile, xoff=x0, yoff=y0)

                    done_tiles += 1
                    if done_tiles % report_every == 0 or done_tiles == total_tiles:
                        pct = 8 + int(88 * done_tiles / total_tiles)
                        report_progress(pct, f"Band {b}/{band_count} ({method}): {done_tiles}/{total_tiles} tiles...")

        dst_ds.FlushCache()
    finally:
        dst_ds = None
        src_ds = None

    report_progress(100, "Speckle filtering complete.")
    report_result(True, {
        "output_file": out_path,
        "method": method,
        "window_size": window_size,
        "bands": band_count,
    })
