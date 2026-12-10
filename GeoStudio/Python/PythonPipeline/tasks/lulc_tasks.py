# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - LULC Intelligence Classification Engine
Refined Land Use & Land Cover mapping integrating Copernicus Sentinel-2 MSI,
USGS Landsat 8/9, Google Dynamic World priors, SRTM DEM slope, and GEDI LiDAR structure.
Calibrated to LULC_Intelligence.ipynb standards.
"""

import os
import sys
import json
import math
import numpy as np
from osgeo import gdal

from common import report_progress, report_result, parse_json_param
from tasks.spectral_helpers import find_sibling_band
from core.shared.raster_io import (
    read_band_float32,
    load_external_raster,
    write_geotiff,
    derive_slope_deg as _derive_slope,
)

# 22-class taxonomy and color specification (hex to RGB)
LULC_CLASSES = {
    0:   ("Outside AOI",               "#00000000", (255, 255, 255)),
    10:  ("Tree Cover",                "#228B22",   (34, 139, 34)),
    11:  ("Dense Forest",              "#006400",   (0, 100, 0)),
    12:  ("Sparse Forest / Plantation","#90EE90",   (144, 238, 144)),
    13:  ("Degraded Forest",           "#808000",   (128, 128, 0)),
    20:  ("Shrubland",                 "#BDB76B",   (189, 183, 107)),
    30:  ("Grassland",                 "#ADFF2F",   (173, 255, 47)),
    40:  ("Cropland",                  "#FFA500",   (255, 165, 0)),
    41:  ("Irrigated Cropland",        "#FFD700",   (255, 215, 0)),
    42:  ("Fallow / Rainfed Cropland", "#D2B48C",   (210, 180, 140)),
    50:  ("Built-up / Urban",          "#FF4500",   (255, 69, 0)),
    60:  ("Bare / Sparse Veg",         "#C0C0C0",   (192, 192, 192)),
    61:  ("Rocky / Barren",            "#696969",   (105, 105, 105)),
    62:  ("Sandy / Alluvial",          "#F5DEB3",   (245, 222, 179)),
    70:  ("Snow / Ice",                "#FFFFFF",   (255, 255, 255)),
    80:  ("Water",                     "#0040FF",   (0, 64, 255)),
    81:  ("Permanent Water",           "#0000CD",   (0, 0, 205)),
    82:  ("Seasonal Water",            "#4682B4",   (70, 130, 180)),
    90:  ("Wetland",                   "#00CED1",   (0, 206, 209)),
    91:  ("Flooded Vegetation",        "#008080",   (0, 128, 128)),
    92:  ("Mudflat / Bare Wetland",    "#A0522D",   (160, 82, 45)),
    95:  ("Mangroves",                 "#006666",   (0, 102, 102)),
    100: ("Moss / Lichen",             "#98FF98",   (152, 255, 152)),
}

DW_TO_LULC = {0: 80, 1: 10, 2: 30, 3: 90, 4: 40, 5: 20, 6: 50, 7: 60, 8: 70}


def _read_band_safe(ds, idx, target_shape):
    """Safely reads raster band and resamples to target shape if dimensions differ."""
    try:
        return read_band_float32(ds, idx, target_shape=target_shape, nodata_to_nan=True)
    except Exception:
        return None


def _load_band_or_file(ds, band_idx, file_path, target_shape):
    """Loads a band array from an individual file path or from dataset band index."""
    if file_path and os.path.exists(file_path):
        try:
            arr = load_external_raster(file_path, target_shape=target_shape, nodata_to_nan=True)
            if arr is not None:
                return arr
        except Exception:
            pass
    return _read_band_safe(ds, band_idx, target_shape)


def _modal_filter_fast(arr):
    """Fast exact 3x3 modal majority filter for discrete LULC class IDs, preserving 0 (outside AOI)."""
    codes = np.unique(arr)
    codes = codes[codes > 0]
    if len(codes) == 0:
        return arr.astype(np.uint8)
    padded = np.pad(arr, 1, mode='edge')
    h, w = arr.shape
    best_code = arr.copy()
    best_count = np.zeros((h, w), dtype=np.uint8)
    for code in codes:
        cnt = np.zeros((h, w), dtype=np.uint8)
        for dy in range(3):
            for dx in range(3):
                cnt += (padded[dy:dy + h, dx:dx + w] == code)
        better = cnt > best_count
        best_count[better] = cnt[better]
        best_code[better] = code
    best_code[arr == 0] = 0
    return best_code.astype(np.uint8)


def task_lulc_intelligence(args):
    """Executes multi-sensor LULC Intelligence classification and refinement."""
    gdal.UseExceptions()
    input_file = args.input
    if not input_file or not os.path.exists(input_file):
        raise FileNotFoundError(f"Input satellite raster not found: {input_file}")

    options = parse_json_param(args.param2)

    report_progress(5, "Opening primary satellite imagery...")
    s2_ds = gdal.Open(input_file, gdal.GA_ReadOnly)
    geo_xform = s2_ds.GetGeoTransform()
    proj_ref = s2_ds.GetProjection()
    h, w = s2_ds.RasterYSize, s2_ds.RasterXSize
    band_count = s2_ds.RasterCount

    # Resolve individual band files if single-band raster selected (e.g. Landsat LC09/LC08 or Sentinel-2)
    b2_file = find_sibling_band(input_file, ["B2", "B02", "2"]) if band_count == 1 else None
    b3_file = find_sibling_band(input_file, ["B3", "B03", "3"]) if band_count == 1 else None
    b4_file = find_sibling_band(input_file, ["B4", "B04", "4"]) if band_count == 1 else None
    b8_file = find_sibling_band(input_file, ["B5", "B8", "B08", "5", "8"]) if band_count == 1 else None
    b11_file = find_sibling_band(input_file, ["B6", "B11", "6"]) if band_count == 1 else None
    b12_file = find_sibling_band(input_file, ["B7", "B12", "7"]) if band_count == 1 else None

    report_progress(15, "Reading multispectral bands...")
    has_nir = False
    has_swir = False

    if band_count == 1:
        b2 = _load_band_or_file(s2_ds, 1, b2_file, (h, w)) if b2_file else None
        b3 = _load_band_or_file(s2_ds, 1, b3_file, (h, w)) if b3_file else None
        b4 = _load_band_or_file(s2_ds, 1, b4_file, (h, w)) if b4_file else None
        b8 = _load_band_or_file(s2_ds, 1, b8_file, (h, w)) if b8_file else None
        b11 = _load_band_or_file(s2_ds, 1, b11_file, (h, w)) if b11_file else None
        b12 = _load_band_or_file(s2_ds, 1, b12_file, (h, w)) if b12_file else None
        has_nir = b8 is not None
        has_swir = b11 is not None
    elif band_count == 3:
        # Standard 3-band RGB GeoTIFF (Band 1=Red, Band 2=Green, Band 3=Blue)
        b4 = _read_band_safe(s2_ds, 1, (h, w))
        b3 = _read_band_safe(s2_ds, 2, (h, w))
        b2 = _read_band_safe(s2_ds, 3, (h, w))
        b8 = None
        b11 = None
        b12 = None
    else:
        # Multi-band satellite stack (4-band B/G/R/NIR, 6-7 band, 10-band, or 12+ band Sentinel-2)
        if band_count >= 12:
            idx_b2, idx_b3, idx_b4, idx_b8, idx_b11, idx_b12 = 2, 3, 4, 8, 11, 12
        elif band_count == 10:
            idx_b2, idx_b3, idx_b4, idx_b8, idx_b11, idx_b12 = 1, 2, 3, 7, 9, 10
        elif band_count >= 8:
            idx_b2, idx_b3, idx_b4, idx_b8, idx_b11, idx_b12 = 2, 3, 4, 8, None, None
        elif band_count >= 6:
            idx_b2, idx_b3, idx_b4, idx_b8, idx_b11, idx_b12 = 1, 2, 3, 4, 5, 6
        else:
            # 4 or 5 bands: B2(Blue)=1, B3(Green)=2, B4(Red)=3, B8(NIR)=4
            idx_b2, idx_b3, idx_b4, idx_b8, idx_b11, idx_b12 = 1, 2, 3, 4, None, None

        b2 = _read_band_safe(s2_ds, idx_b2, (h, w))
        b3 = _read_band_safe(s2_ds, idx_b3, (h, w))
        b4 = _read_band_safe(s2_ds, idx_b4, (h, w))
        b8 = _read_band_safe(s2_ds, idx_b8, (h, w))
        b11 = _read_band_safe(s2_ds, idx_b11, (h, w)) if idx_b11 else None
        b12 = _read_band_safe(s2_ds, idx_b12, (h, w)) if idx_b12 else None
        has_nir = b8 is not None
        has_swir = b11 is not None

    # Fallback guarantees for primary optical band
    base_arr = b3 if b3 is not None else (b4 if b4 is not None else _read_band_safe(s2_ds, 1, (h, w)))
    if base_arr is None:
        base_arr = np.zeros((h, w), dtype=np.float32)

    if b2 is None: b2 = base_arr
    if b3 is None: b3 = base_arr
    if b4 is None: b4 = base_arr

    # Normalize reflectance to [0, 1] for Tasseled Cap & brightness rules (handles 0..255 and 0..10000)
    sample_max = float(np.nanpercentile(base_arr[np.isfinite(base_arr)], 98)) if np.any(np.isfinite(base_arr)) else 1.0
    scale = 10000.0 if sample_max > 300.0 else (255.0 if sample_max > 2.0 else 1.0)
    b2_n = b2 / scale
    b3_n = b3 / scale
    b4_n = b4 / scale
    b8_n = (b8 / scale) if b8 is not None else None
    b11_n = (b11 / scale) if b11 is not None else None
    b12_n = (b12 / scale) if b12 is not None else None

    report_progress(25, "Deriving spectral indices (NDVI, NDWI, MNDWI, BSI, TCW)...")
    np.seterr(divide='ignore', invalid='ignore')
    if has_nir and b8_n is not None:
        ndvi = (b8_n - b4_n) / np.maximum(b8_n + b4_n, 1e-4)
        ndwi = (b3_n - b8_n) / np.maximum(b3_n + b8_n, 1e-4)
    else:
        # Visible-spectrum proxy for 3-band RGB imagery (ExG + NGRDI)
        ngrdi = (b3_n - b4_n) / np.maximum(b3_n + b4_n, 1e-4)
        exg = (2.0 * b3_n - b4_n - b2_n) / np.maximum(b2_n + b3_n + b4_n, 1e-4)
        ndvi = np.clip(ngrdi * 1.8 + exg * 1.2, -1.0, 1.0)
        ndwi = (b2_n - b4_n) / np.maximum(b2_n + b4_n, 1e-4)

    if has_swir and b11_n is not None:
        mndwi = (b3_n - b11_n) / np.maximum(b3_n + b11_n, 1e-4)
        bsi = ((b11_n + b4_n) - ((b8_n if b8_n is not None else b3_n) + b2_n)) / np.maximum((b11_n + b4_n) + ((b8_n if b8_n is not None else b3_n) + b2_n), 1e-4)
    else:
        mndwi = ndwi
        bsi = (b4_n - b3_n) / np.maximum(b4_n + b3_n, 1e-4)

    if b8_n is not None and b11_n is not None and b12_n is not None:
        tcw = 0.1509 * b2_n + 0.1973 * b3_n + 0.3279 * b4_n + 0.3406 * b8_n - 0.7112 * b11_n - 0.4572 * b12_n
    else:
        tcw = ndwi * 0.5

    # Load optional DEM for slope
    slope = None
    dem_path = options.get("dem_path")
    if dem_path and os.path.exists(dem_path):
        report_progress(35, "Deriving topographic slope from DEM...")
        dem_ds = gdal.Open(dem_path, gdal.GA_ReadOnly)
        dem_arr = _read_band_safe(dem_ds, 1, (h, w))
        slope = _derive_slope(dem_arr, geo_xform)

    # Initial baseline classification (DW or Spectral)
    report_progress(45, "Formulating baseline land cover prior...")
    lulc = np.full((h, w), 60.0, dtype=np.float32)
    dw_trees_prob = None
    dw_shrub_prob = None
    dw_path = options.get("dw_path")
    if dw_path and os.path.exists(dw_path):
        dw_ds = gdal.Open(dw_path, gdal.GA_ReadOnly)
        dw_lbl = _read_band_safe(dw_ds, 1, (h, w))
        if dw_lbl is not None:
            for dw_code, l_code in DW_TO_LULC.items():
                lulc[dw_lbl == dw_code] = l_code
        if dw_ds.RasterCount >= 10:
            # Dynamic World 10-band export: band 3 = trees prob, band 7 = shrub_and_scrub prob
            dw_trees_prob = _read_band_safe(dw_ds, 3, (h, w))
            dw_shrub_prob = _read_band_safe(dw_ds, 7, (h, w))
    else:
        brightness = (b2_n + b3_n + b4_n) / 3.0
        lulc[(ndvi > 0.28)] = 10
        lulc[(ndvi >= 0.10) & (ndvi <= 0.28)] = 40
        lulc[(ndvi >= 0.02) & (ndvi < 0.10)] = 30
        lulc[(mndwi > 0.05) | ((ndwi > 0.05) & (brightness < 0.35))] = 80
        lulc[(ndvi < 0.02) & (brightness > 0.45) & (bsi <= 0.05)] = 50
        lulc[(ndvi < 0.05) & (bsi > 0.05)] = 60

    # Multi-sensor Refinement Rules
    if options.get("enable_refinement", True):
        report_progress(60, "Executing physics-based LULC intelligence refinement...")
        refined = np.zeros((h, w), dtype=bool)

        def refine(orig_class, cond, new_class):
            mask = (~refined) & (lulc == orig_class) & cond
            lulc[mask] = new_class
            refined[mask] = True

        # 1. Forest Refinement (10 -> 11 Dense, 12 Sparse, 13 Degraded)
        refine(10, (~np.isnan(bsi)) & (~np.isnan(ndvi)) & (bsi > 0.10) & (ndvi < 0.40), 13)
        if dw_trees_prob is not None and dw_shrub_prob is not None:
            refine(10, (~np.isnan(ndvi)) & (ndvi > 0.55) & (dw_trees_prob >= dw_shrub_prob), 11)
        else:
            refine(10, (~np.isnan(ndvi)) & (ndvi > 0.55), 11)
        refine(10, (~np.isnan(ndvi)) & (ndvi >= 0.45) & (ndvi <= 0.55), 11)
        refine(10, (~np.isnan(ndvi)) & (ndvi >= 0.30) & (ndvi < 0.45), 12)
        if dw_trees_prob is not None and dw_shrub_prob is not None:
            refine(10, (~np.isnan(ndvi)) & (dw_shrub_prob > dw_trees_prob), 13)
        refine(10, (~np.isnan(ndvi)) & (ndvi < 0.30), 13)
        lulc[lulc == 10] = 11

        # 2. Shrubland Refinement (20 -> 61 Rocky)
        if slope is not None:
            refine(20, (~np.isnan(bsi)) & (~np.isnan(slope)) & (bsi > 0.10) & (slope > 5.0) & (ndvi < 0.30), 61)

        # 3. Cropland Refinement (40 -> 41 Irrigated, 42 Fallow, 13 Degraded)
        refine(40, (~np.isnan(bsi)) & (~np.isnan(ndvi)) & (bsi > 0.08) & (ndvi < 0.35), 13)
        refine(40, (~np.isnan(mndwi)) & (~np.isnan(ndvi)) & (mndwi > -0.05) & (ndvi > 0.30), 41)
        refine(40, (~np.isnan(ndvi)) & (~np.isnan(mndwi)) & (ndvi < 0.25) & (mndwi <= -0.20), 42)

        # 4. Water Refinement (80 -> 81 Permanent, 82 Seasonal)
        refine(80, (~np.isnan(mndwi)) & (mndwi > 0.20), 81)
        refine(80, (~np.isnan(mndwi)) & (mndwi >= 0.0) & (mndwi <= 0.20), 82)

        # 5. Wetland Refinement (90 -> 91 Flooded Veg, 92 Mudflat)
        refine(90, (~np.isnan(ndvi)) & (~np.isnan(tcw)) & (ndvi > 0.20) & (tcw > 0.0), 91)
        refine(90, (~np.isnan(ndvi)) & (ndvi < 0.15), 92)

        # 6. Bare Ground Refinement (60 -> 61 Rocky, 62 Sandy)
        if slope is not None:
            refine(60, (~np.isnan(slope)) & (slope > 8.0), 61)
            refine(60, (~np.isnan(bsi)) & (~np.isnan(slope)) & (bsi > 0.10) & (slope < 5.0), 62)

        # Water Proximity Override
        lulc[(lulc == 12) & (mndwi > 0.0)] = 91
        lulc[(lulc == 12) & (ndwi > 0.10)] = 91

    # Outside AOI mask where optical reflectance is invalid
    valid_data_mask = (base_arr > 0) & np.isfinite(base_arr)
    lulc[~valid_data_mask] = 0

    # Apply 3x3 modal majority filter if requested
    lulc_final = lulc.astype(np.uint8)
    if options.get("apply_majority_filter", True):
        report_progress(78, "Applying 3x3 modal majority filter...")
        lulc_final = _modal_filter_fast(lulc_final)

    # Calculate Area Statistics
    report_progress(88, "Calculating area statistics and class distributions...")
    px_x = abs(geo_xform[1])
    lat = geo_xform[3] + (h * geo_xform[5] / 2.0)
    m_per_deg = 111320.0 * max(0.1, math.cos(math.radians(lat)))
    cell_m = px_x * m_per_deg if px_x < 1.0 else px_x
    cell_ha = (cell_m * cell_m) / 10000.0

    valid_mask = (lulc_final > 0)
    total_px = int(np.sum(valid_mask))
    stats = []
    forest_ha = 0.0
    crop_ha = 0.0
    water_ha = 0.0

    for code, (name, hexcol, rgb) in LULC_CLASSES.items():
        if code == 0: continue
        px = int(np.sum(lulc_final == code))
        if px == 0: continue
        ha = round(px * cell_ha, 2)
        pct = round((px / max(1, total_px)) * 100.0, 2)
        stats.append({"code": code, "name": name, "pixels": px, "hectares": ha, "percent": pct, "hex": hexcol})
        if code in (10, 11, 12, 13): forest_ha += ha
        elif code in (40, 41, 42): crop_ha += ha
        elif code in (80, 81, 82, 90, 91, 92): water_ha += ha

    # Write Output GeoTIFFs
    out_file = args.output or os.path.splitext(input_file)[0] + "_LULC_Refined.tif"
    report_progress(92, f"Writing classified GeoTIFF: {os.path.basename(out_file)}...")
    ct = gdal.ColorTable()
    for code, (name, hexcol, rgb) in LULC_CLASSES.items():
        ct.SetColorEntry(code, (rgb[0], rgb[1], rgb[2], 0 if code == 0 else 255))
    write_geotiff(
        out_file,
        lulc_final,
        geo_xform,
        proj_ref,
        dtype=gdal.GDT_Byte,
        nodata=0,
        color_table=ct,
    )

    # Optional 3-band visual RGB export
    visual_file = os.path.splitext(out_file)[0] + "_Visual.tif"
    if options.get("export_visual_rgb", True):
        report_progress(96, "Generating 3-band RGB GeoTIFF...")
        rgb_grid = np.zeros((3, h, w), dtype=np.uint8)
        for code, (_, _, rgb) in LULC_CLASSES.items():
            if code == 0: continue
            m = (lulc_final == code)
            rgb_grid[0][m] = rgb[0]
            rgb_grid[1][m] = rgb[1]
            rgb_grid[2][m] = rgb[2]
        write_geotiff(
            visual_file,
            rgb_grid,
            geo_xform,
            proj_ref,
            dtype=gdal.GDT_Byte,
        )

    report_progress(100, "LULC Intelligence Classification Complete")
    report_result(True, {
        "output_file": out_file,
        "visual_file": visual_file,
        "total_area_ha": round(total_px * cell_ha, 2),
        "forest_area_ha": round(forest_ha, 2),
        "crop_area_ha": round(crop_ha, 2),
        "water_area_ha": round(water_ha, 2),
        "classes": stats,
    })
