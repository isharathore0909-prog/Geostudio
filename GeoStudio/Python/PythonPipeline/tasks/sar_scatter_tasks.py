# -*- coding: utf-8 -*-
"""
GeoStudio - SAR Scatter Plot & Cross-Polarization / Multi-Temporal Analysis
Samples aligned pixel pairs from two SAR raster bands (same or different CRS/extent),
optionally converts linear backscatter to decibels (dB), computes regression & correlation
statistics, and returns compact (X, Y) arrays for interactive 2D density plotting.
"""

import math
import os
import numpy as np

from common import parse_json_param, report_progress, report_result


def _get_raster_bounds(ds):
    """Returns (min_x, min_y, max_x, max_y) in the dataset's native CRS."""
    gt = ds.GetGeoTransform()
    w, h = ds.RasterXSize, ds.RasterYSize
    if not gt:
        return (0.0, 0.0, float(w), float(h))
    corners_x = [gt[0], gt[0] + w * gt[1], gt[0] + h * gt[2], gt[0] + w * gt[1] + h * gt[2]]
    corners_y = [gt[3], gt[3] + w * gt[4], gt[3] + h * gt[5], gt[3] + w * gt[4] + h * gt[5]]
    return (min(corners_x), min(corners_y), max(corners_x), max(corners_y))


def _transform_bounds(bounds, src_wkt, dst_wkt):
    """Transforms (min_x, min_y, max_x, max_y) from src_wkt to dst_wkt."""
    from osgeo import osr

    src_srs = osr.SpatialReference()
    dst_srs = osr.SpatialReference()
    src_srs.ImportFromWkt(src_wkt)
    dst_srs.ImportFromWkt(dst_wkt)
    src_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    dst_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)

    if src_srs.IsSame(dst_srs):
        return bounds

    ct = osr.CoordinateTransformation(src_srs, dst_srs)
    min_x, min_y, max_x, max_y = bounds
    pts = [
        (min_x, min_y),
        (max_x, min_y),
        (max_x, max_y),
        (min_x, max_y),
        (0.5 * (min_x + max_x), min_y),
        (0.5 * (min_x + max_x), max_y),
        (min_x, 0.5 * (min_y + max_y)),
        (max_x, 0.5 * (min_y + max_y)),
    ]
    tx, ty = [], []
    for x, y in pts:
        res = ct.TransformPoint(x, y)
        if math.isfinite(res[0]) and math.isfinite(res[1]):
            tx.append(res[0])
            ty.append(res[1])
    if not tx:
        return bounds
    return (min(tx), min(ty), max(tx), max(ty))


def _grids_match(ds_x, ds_y):
    """Returns True when both datasets share exact dimensions, geotransform, and projection."""
    if ds_x.RasterXSize != ds_y.RasterXSize or ds_x.RasterYSize != ds_y.RasterYSize:
        return False
    gt_x = ds_x.GetGeoTransform()
    gt_y = ds_y.GetGeoTransform()
    if gt_x and gt_y:
        if any(abs(a - b) > 1e-7 for a, b in zip(gt_x, gt_y)):
            return False
    srs_x = ds_x.GetProjection() or ""
    srs_y = ds_y.GetProjection() or ""
    if srs_x and srs_y and srs_x != srs_y:
        from osgeo import osr

        sx = osr.SpatialReference()
        sy = osr.SpatialReference()
        sx.ImportFromWkt(srs_x)
        sy.ImportFromWkt(srs_y)
        return bool(sx.IsSame(sy))
    return True


def _sample_aligned_arrays(ds_x, band_x_idx, ds_y, band_y_idx, max_points):
    """Samples aligned 2D float64 arrays for X and Y over their overlapping extent."""
    from osgeo import gdal

    # Over-sample slightly (~1.35x) to account for NoData/masked borders before final subsampling
    target_pixels = max(1000, int(max_points * 1.35))

    if _grids_match(ds_x, ds_y):
        w, h = ds_x.RasterXSize, ds_x.RasterYSize
        total = w * h
        if total <= target_pixels:
            sw, sh = w, h
        else:
            scale = math.sqrt(target_pixels / float(total))
            sw = max(16, min(w, int(round(w * scale))))
            sh = max(16, min(h, int(round(h * scale))))

        bx = ds_x.GetRasterBand(band_x_idx)
        by = ds_y.GetRasterBand(band_y_idx)
        arr_x = bx.ReadAsArray(0, 0, w, h, buf_xsize=sw, buf_ysize=sh).astype(np.float64)
        arr_y = by.ReadAsArray(0, 0, w, h, buf_xsize=sw, buf_ysize=sh).astype(np.float64)
        return arr_x, arr_y, bx.GetNoDataValue(), by.GetNoDataValue()

    # Different grids/CRS: intersect bounds in ds_x CRS and warp both onto a common sample grid
    srs_x = ds_x.GetProjection() or ""
    srs_y = ds_y.GetProjection() or ""
    bx_bounds = _get_raster_bounds(ds_x)
    by_bounds = _get_raster_bounds(ds_y)

    if srs_x and srs_y:
        by_bounds = _transform_bounds(by_bounds, srs_y, srs_x)

    ix_min = max(bx_bounds[0], by_bounds[0])
    iy_min = max(bx_bounds[1], by_bounds[1])
    ix_max = min(bx_bounds[2], by_bounds[2])
    iy_max = min(bx_bounds[3], by_bounds[3])

    if ix_max <= ix_min or iy_max <= iy_min:
        raise ValueError("Selected X and Y rasters do not spatially overlap.")

    aspect = (ix_max - ix_min) / max(1e-12, (iy_max - iy_min))
    sh = max(16, int(round(math.sqrt(target_pixels / max(0.05, aspect)))))
    sw = max(16, int(round(sh * aspect)))

    warp_opts = {
        "format": "MEM",
        "outputBounds": [ix_min, iy_min, ix_max, iy_max],
        "width": sw,
        "height": sh,
        "resampleAlg": gdal.GRA_NearestNeighbour,
    }
    if srs_x:
        warp_opts["dstSRS"] = srs_x

    wx = gdal.Warp("", ds_x, **warp_opts)
    wy = gdal.Warp("", ds_y, **warp_opts)
    if wx is None or wy is None:
        raise RuntimeError("Failed to spatially align X and Y rasters over overlapping extent.")

    bx = wx.GetRasterBand(band_x_idx)
    by = wy.GetRasterBand(band_y_idx)
    arr_x = bx.ReadAsArray().astype(np.float64)
    arr_y = by.ReadAsArray().astype(np.float64)
    nd_x = ds_x.GetRasterBand(band_x_idx).GetNoDataValue()
    nd_y = ds_y.GetRasterBand(band_y_idx).GetNoDataValue()
    wx = None
    wy = None
    return arr_x, arr_y, nd_x, nd_y


def task_sar_scatter(args):
    """Computes aligned SAR scatter samples, optional dB conversion, and regression statistics."""
    from osgeo import gdal

    gdal.UseExceptions()

    report_progress(5, "Validating SAR inputs...")
    x_file = args.input
    if not x_file or not os.path.exists(x_file):
        raise ValueError(f"X-axis raster not found: {x_file}")

    cfg = parse_json_param(args.param1)
    y_file = cfg.get("y_file") or x_file
    if not os.path.exists(y_file):
        raise ValueError(f"Y-axis raster not found: {y_file}")

    x_band = max(1, int(cfg.get("x_band", 1)))
    y_band = max(1, int(cfg.get("y_band", 1)))
    x_db = bool(cfg.get("x_db", False))
    y_db = bool(cfg.get("y_db", False))
    max_points = max(100, min(500000, int(cfg.get("max_points", 15000))))
    clip_pct = float(cfg.get("clip_pct", 0.0))

    ds_x = gdal.Open(x_file, gdal.GA_ReadOnly)
    ds_y = gdal.Open(y_file, gdal.GA_ReadOnly) if os.path.abspath(y_file) != os.path.abspath(x_file) else ds_x

    if ds_x is None:
        raise RuntimeError(f"Unable to open X raster: {x_file}")
    if ds_y is None:
        raise RuntimeError(f"Unable to open Y raster: {y_file}")

    if x_band > ds_x.RasterCount:
        x_band = 1
    if y_band > ds_y.RasterCount:
        y_band = 1

    report_progress(25, "Sampling aligned SAR pixels...")
    arr_x, arr_y, nd_x, nd_y = _sample_aligned_arrays(ds_x, x_band, ds_y, y_band, max_points)

    x_band_count = ds_x.RasterCount
    y_band_count = ds_y.RasterCount
    ds_x = None
    ds_y = None

    report_progress(55, "Filtering NoData and applying dB transform...")
    x_flat = arr_x.ravel()
    y_flat = arr_y.ravel()

    valid = np.isfinite(x_flat) & np.isfinite(y_flat)
    if nd_x is not None and math.isfinite(nd_x):
        valid &= ~np.isclose(x_flat, nd_x, rtol=1e-6, atol=1e-9)
    if nd_y is not None and math.isfinite(nd_y):
        valid &= ~np.isclose(y_flat, nd_y, rtol=1e-6, atol=1e-9)

    if x_db:
        valid &= x_flat > 0.0
    if y_db:
        valid &= y_flat > 0.0

    xv = x_flat[valid]
    yv = y_flat[valid]

    if xv.size < 2:
        raise ValueError("Fewer than 2 valid overlapping pixels found (check NoData or dB > 0 constraint).")

    if x_db:
        xv = 10.0 * np.log10(xv)
    if y_db:
        yv = 10.0 * np.log10(yv)

    if clip_pct > 0.0 and clip_pct < 25.0 and xv.size > 20:
        x_lo, x_hi = np.percentile(xv, [clip_pct, 100.0 - clip_pct])
        y_lo, y_hi = np.percentile(yv, [clip_pct, 100.0 - clip_pct])
        keep = (xv >= x_lo) & (xv <= x_hi) & (yv >= y_lo) & (yv <= y_hi)
        if np.count_nonzero(keep) >= 2:
            xv = xv[keep]
            yv = yv[keep]

    if xv.size > max_points:
        rng = np.random.default_rng(42)
        idx = rng.choice(xv.size, size=max_points, replace=False)
        idx.sort()
        xv = xv[idx]
        yv = yv[idx]

    report_progress(80, "Computing correlation & regression...")
    x_mean = float(np.mean(xv))
    y_mean = float(np.mean(yv))
    x_std = float(np.std(xv))
    y_std = float(np.std(yv))
    x_min = float(np.min(xv))
    x_max = float(np.max(xv))
    y_min = float(np.min(yv))
    y_max = float(np.max(yv))

    dx = xv - x_mean
    dy = yv - y_mean
    var_x = float(np.sum(dx * dx))
    var_y = float(np.sum(dy * dy))

    if var_x > 1e-18 and var_y > 1e-18:
        cov_xy = float(np.sum(dx * dy))
        r = max(-1.0, min(1.0, cov_xy / math.sqrt(var_x * var_y)))
        r2 = r * r
        slope = cov_xy / var_x
        intercept = y_mean - slope * x_mean
        resid = yv - (slope * xv + intercept)
        rmse = float(math.sqrt(float(np.mean(resid * resid))))
    else:
        r = 0.0
        r2 = 0.0
        slope = 0.0
        intercept = y_mean
        rmse = y_std

    report_progress(100, "SAR scatter analysis complete")
    report_result(True, {
        "count": int(xv.size),
        "x_band_count": int(x_band_count),
        "y_band_count": int(y_band_count),
        "x_min": round(x_min, 4),
        "x_max": round(x_max, 4),
        "x_mean": round(x_mean, 4),
        "x_std": round(x_std, 4),
        "y_min": round(y_min, 4),
        "y_max": round(y_max, 4),
        "y_mean": round(y_mean, 4),
        "y_std": round(y_std, 4),
        "r": round(r, 4),
        "r2": round(r2, 4),
        "slope": round(slope, 5),
        "intercept": round(intercept, 4),
        "rmse": round(rmse, 4),
        "x": np.round(xv, 4).tolist(),
        "y": np.round(yv, 4).tolist(),
    })
