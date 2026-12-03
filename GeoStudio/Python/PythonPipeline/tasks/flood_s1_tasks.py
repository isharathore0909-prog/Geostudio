# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Sentinel-1 SAR Flood Mapping Engine
Implements tiled deep learning inference (local PyTorch .pth / .pt)
trained on Sen1Floods11 (VV + VH), with optional pre-flood permanent water subtraction,
DEM slope shadow masking, morphological cleanup, and GeoJSON polygon vectorization.
"""

import os
import numpy as np
from scipy.ndimage import binary_opening, binary_closing

try:
    from osgeo import gdal
    from common import report_progress, report_result, parse_json_param
    from core.shared.raster_io import (
        read_band_float32,
        load_external_raster,
        write_geotiff,
        pixel_area_m2,
        derive_slope_deg,
    )
    from core.shared.vector_io import polygonize_binary_mask
    from core.shared.torch_inference import run_tiled_pytorch_inference
    from core.raster.speckle_filters import apply_speckle_filter
except ImportError:
    gdal = None
    def report_progress(pct, msg=""): pass
    def report_result(ok, data, err=""): pass
    def parse_json_param(raw, default=None): return {} if default is None else dict(default)

# Sen1Floods11 standard dB normalization statistics (VV, VH)
SEN1_MEAN = np.array([-10.8, -17.9], dtype=np.float32)
SEN1_STD = np.array([4.6, 4.9], dtype=np.float32)


def _to_decibels(arr):
    """Convert linear sigma0 backscatter to dB if values appear to be linear."""
    valid = arr[np.isfinite(arr)]
    if valid.size == 0:
        return arr
    sample = valid[:: max(1, valid.size // 65536)]
    med = float(np.median(sample))
    # Linear SAR sigma0 typically has median in (0, 2.0); dB is typically in [-30, +5]
    if 0.0 < med <= 2.0 and float(np.percentile(sample, 5)) >= 0.0:
        out = np.full_like(arr, np.nan, dtype=np.float32)
        pos = np.isfinite(arr) & (arr > 0)
        out[pos] = 10.0 * np.log10(np.clip(arr[pos], 1e-6, None))
        return out
    return arr


def _to_linear(arr):
    """Convert dB backscatter to linear sigma0 if values appear to be in decibels."""
    valid = arr[np.isfinite(arr)]
    if valid.size == 0:
        return arr
    sample = valid[:: max(1, valid.size // 65536)]
    med = float(np.median(sample))
    if med < 0.0 and float(np.percentile(sample, 5)) < 0.0:
        out = np.full_like(arr, np.nan, dtype=np.float32)
        out[np.isfinite(arr)] = np.power(10.0, np.clip(arr[np.isfinite(arr)], -50.0, 20.0) / 10.0)
        return out
    return arr


def _prepare_sar_bands(vv_raw, vh_raw, speckle_method: str = "median"):
    """Apply speckle filtering (in linear space for adaptive filters) and convert VV/VH to dB."""
    method = (speckle_method or "none").strip().lower()
    valid_mask = np.isfinite(vv_raw)

    if method in ("enhanced_lee", "enhanced_frost", "kuan", "multiplicative_lee", "local_sigma", "additive_lee"):
        vv_lin = _to_linear(vv_raw)
        vv_lin = apply_speckle_filter(vv_lin, method=method, window_size=5)
        vv_db = _to_decibels(vv_lin)
        if vh_raw is not None:
            vh_lin = _to_linear(vh_raw)
            vh_lin = apply_speckle_filter(vh_lin, method=method, window_size=5)
            vh_db = _to_decibels(vh_lin)
        else:
            vh_db = None
        return vv_db, vh_db, np.isfinite(vv_db)

    vv_db = _to_decibels(vv_raw)
    vh_db = _to_decibels(vh_raw) if vh_raw is not None else None
    valid_mask = np.isfinite(vv_db)

    if method == "median":
        vv_db = apply_speckle_filter(vv_db, method="median", window_size=3)
        if vh_db is not None:
            vh_db = apply_speckle_filter(vh_db, method="median", window_size=3)

    return vv_db, vh_db, valid_mask


def _build_sar_stack(vv_db, vh_db, valid_mask) -> np.ndarray:
    """Normalize VV (and optional VH) dB bands into a (C, H, W) float32 tensor."""
    vv_norm = (np.clip(np.where(valid_mask, vv_db, SEN1_MEAN[0]), -35.0, 5.0) - SEN1_MEAN[0]) / SEN1_STD[0]
    if vh_db is not None:
        vh_norm = (np.clip(np.where(valid_mask, vh_db, SEN1_MEAN[1]), -38.0, 2.0) - SEN1_MEAN[1]) / SEN1_STD[1]
        return np.stack([vv_norm, vh_norm], axis=0).astype(np.float32)
    return vv_norm[np.newaxis, :, :].astype(np.float32)


def _write_flood_geotiff(out_path, mask_arr, geo_xform, proj_ref):
    """Write uint8 binary flood mask GeoTIFF (0=Land, 1=Flood, 255=NoData) with ColorTable."""
    ct = gdal.ColorTable()
    ct.SetColorEntry(0, (0, 0, 0, 0))        # Non-flooded / Land (transparent)
    ct.SetColorEntry(1, (0, 102, 255, 210))  # Flooded water (vivid blue)
    write_geotiff(
        out_path,
        mask_arr,
        geo_xform,
        proj_ref,
        dtype=gdal.GDT_Byte,
        nodata=255,
        color_table=ct,
    )


def task_flood_s1(args):
    """Execute Sentinel-1 SAR Deep Learning flood extent mapping."""
    gdal.UseExceptions()
    input_file = args.input
    if not input_file or not os.path.exists(input_file):
        raise FileNotFoundError(f"Input Sentinel-1 SAR raster not found: {input_file}")

    options = parse_json_param(args.param2)

    vh_path = options.get("vh_path") or None
    pre_sar_path = options.get("pre_sar_path") or None
    model_path = options.get("model_path") or None
    dem_path = options.get("dem_path") or None
    tile_size = int(options.get("tile_size", 256))
    tile_overlap = int(options.get("tile_overlap", 32))
    prob_threshold = float(options.get("prob_threshold", 0.5))
    slope_mask_deg = float(options.get("slope_mask_deg", 10.0))
    apply_speckle = bool(options.get("apply_speckle_filter", True))
    speckle_method = str(options.get("speckle_filter") or ("median" if apply_speckle else "none")).strip().lower()
    apply_morph = bool(options.get("apply_morph_cleanup", True))
    min_area_m2 = float(options.get("min_area_m2", 1000.0))
    export_prob = bool(options.get("export_probability", True))
    export_vector = bool(options.get("export_vector", True))

    report_progress(5, "Reading Sentinel-1 SAR backscatter bands...")
    s1_ds = gdal.Open(input_file, gdal.GA_ReadOnly)
    geo_xform = s1_ds.GetGeoTransform()
    proj_ref = s1_ds.GetProjection()
    w, h = s1_ds.RasterXSize, s1_ds.RasterYSize

    vv_raw = read_band_float32(s1_ds, 1)
    vh_raw = load_external_raster(vh_path, (h, w)) if vh_path else read_band_float32(s1_ds, 2)
    s1_ds = None

    if vv_raw is None:
        raise ValueError("Failed to read primary VV band from input Sentinel-1 raster.")

    report_progress(15, f"Calibrating backscatter & filtering speckle ({speckle_method})...")
    vv_db, vh_db, valid_mask = _prepare_sar_bands(vv_raw, vh_raw, speckle_method)

    if not model_path or not os.path.exists(model_path):
        raise FileNotFoundError(
            "A valid PyTorch flood segmentation model (.pth / .pt) is required."
        )

    report_progress(30, f"Loading PyTorch model: {os.path.basename(model_path)}...")
    img_stack = _build_sar_stack(vv_db, vh_db, valid_mask)
    prob_map, method_used, loaded_model = run_tiled_pytorch_inference(
        img_stack,
        valid_mask,
        model_path,
        tile_size=tile_size,
        overlap=tile_overlap,
        progress_cb=report_progress,
    )

    # Optional Pre-Flood SAR permanent water subtraction (reuses loaded_model when in-process)
    if pre_sar_path and os.path.exists(pre_sar_path):
        report_progress(75, "Running pre-flood SAR baseline to subtract permanent water...")
        pre_ds = gdal.Open(pre_sar_path, gdal.GA_ReadOnly)
        if pre_ds is not None:
            pre_vv = read_band_float32(pre_ds, 1, target_shape=(h, w))
            pre_vh = read_band_float32(pre_ds, 2, target_shape=(h, w))
            pre_ds = None
            if pre_vv is not None:
                pre_vv_db, pre_vh_db, pre_valid = _prepare_sar_bands(pre_vv, pre_vh, speckle_method)
                pre_stack = _build_sar_stack(pre_vv_db, pre_vh_db, pre_valid)
                pre_prob, _, _ = run_tiled_pytorch_inference(
                    pre_stack,
                    pre_valid,
                    model_path,
                    tile_size=tile_size,
                    overlap=tile_overlap,
                    loaded_model=loaded_model,
                )
                perm_water = (pre_prob >= prob_threshold) & pre_valid
                prob_map = np.where(perm_water, 0.0, prob_map)

    # Optional DEM slope shadow masking
    if dem_path and os.path.exists(dem_path):
        report_progress(82, "Applying DEM terrain slope shadow mask...")
        dem_arr = load_external_raster(dem_path, (h, w))
        slope_deg = derive_slope_deg(dem_arr, geo_xform)
        if slope_deg is not None:
            steep = np.isfinite(slope_deg) & (slope_deg > slope_mask_deg)
            prob_map[steep] = 0.0

    report_progress(88, "Generating binary flood mask & cleaning noise...")
    flood_bin = (prob_map >= prob_threshold) & valid_mask
    if apply_morph:
        struct = np.ones((3, 3), dtype=bool)
        flood_bin = binary_opening(flood_bin, structure=struct)
        flood_bin = binary_closing(flood_bin, structure=struct)

    out_mask = np.where(valid_mask, flood_bin.astype(np.uint8), 255).astype(np.uint8)

    out_path = args.output
    if not out_path:
        base, _ = os.path.splitext(input_file)
        out_path = f"{base}_FloodMask.tif"

    _write_flood_geotiff(out_path, out_mask, geo_xform, proj_ref)

    prob_path = None
    if export_prob:
        base, _ = os.path.splitext(out_path)
        prob_path = f"{base}_prob.tif"
        prob_out = np.where(valid_mask, prob_map, -9999.0).astype(np.float32)
        write_geotiff(prob_path, prob_out, geo_xform, proj_ref, dtype=gdal.GDT_Float32, nodata=-9999.0)

    px_area = pixel_area_m2(geo_xform, (h, w))
    flood_pixels = int(np.sum(out_mask == 1))
    valid_pixels = int(np.sum(valid_mask))
    flood_area_ha = (flood_pixels * px_area) / 10000.0
    flood_pct = 100.0 * flood_pixels / max(1, valid_pixels)

    vector_path = None
    polygon_count = 0
    if export_vector:
        report_progress(94, "Vectorizing flood extent polygons...")
        base, _ = os.path.splitext(out_path)
        vector_path = f"{base}.geojson"
        polygon_count = polygonize_binary_mask(
            out_mask, geo_xform, proj_ref, vector_path, min_area_m2, px_area, class_label="Flood Water"
        )

    report_progress(100, "Sentinel-1 flood mapping complete.")
    report_result(True, {
        "output_file": out_path,
        "prob_file": prob_path,
        "vector_file": vector_path,
        "polygon_count": polygon_count,
        "flood_area_ha": round(flood_area_ha, 2),
        "flood_percent": round(flood_pct, 2),
        "method_used": method_used,
    })
