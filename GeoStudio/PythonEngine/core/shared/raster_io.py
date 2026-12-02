# -*- coding: utf-8 -*-
"""
Shared GeoTIFF raster reading, writing, alignment, and terrain math helpers.
"""

import os
import math
import numpy as np


def align_shapes(arr, target_shape):
    """Align a 2D numpy array to target (height, width) using nearest-neighbor zoom."""
    if arr.shape == target_shape:
        return arr
    try:
        from scipy.ndimage import zoom
        zy = target_shape[0] / arr.shape[0]
        zx = target_shape[1] / arr.shape[1]
        return zoom(arr, (zy, zx), order=0)
    except Exception:
        out = np.zeros(target_shape, dtype=arr.dtype)
        min_y = min(arr.shape[0], target_shape[0])
        min_x = min(arr.shape[1], target_shape[1])
        out[:min_y, :min_x] = arr[:min_y, :min_x]
        return out


def read_band_float32(ds, band_idx: int = 1, target_shape=None, nodata_to_nan: bool = True):
    """Read a GDAL band as float32, optionally converting NoData/non-finite values to NaN and aligning shape."""
    if ds is None or band_idx < 1 or band_idx > ds.RasterCount:
        return None
    band = ds.GetRasterBand(band_idx)
    arr = band.ReadAsArray().astype(np.float32)
    if nodata_to_nan:
        nd = band.GetNoDataValue()
        if nd is not None and not np.isnan(nd):
            arr[arr == nd] = np.nan
        arr[~np.isfinite(arr)] = np.nan
    if target_shape is not None and arr.shape != target_shape:
        arr = align_shapes(arr, target_shape)
    return arr


def load_external_raster(path: str | None, target_shape=None, band_idx: int = 1, nodata_to_nan: bool = True):
    """Load a band from an external GeoTIFF and optionally align it to target_shape."""
    if not path or not os.path.exists(path):
        return None
    from osgeo import gdal
    ds = gdal.Open(path, gdal.GA_ReadOnly)
    if ds is None:
        return None
    try:
        return read_band_float32(ds, band_idx, target_shape=target_shape, nodata_to_nan=nodata_to_nan)
    finally:
        ds = None


def write_geotiff(
    out_path: str,
    arr: np.ndarray,
    geo_transform,
    proj_ref: str | None = None,
    dtype=None,
    nodata=None,
    color_table=None,
    compress: str = "LZW",
    tiled: bool = True,
):
    """Write a 2D or 3D (bands, H, W) numpy array to a GeoTIFF file."""
    from osgeo import gdal

    out_dir = os.path.dirname(os.path.abspath(out_path))
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)

    if arr.ndim == 2:
        bands = 1
        h, w = arr.shape
    elif arr.ndim == 3:
        bands, h, w = arr.shape
    else:
        raise ValueError(f"Expected 2D or 3D array, got shape {arr.shape}")

    if dtype is None:
        if arr.dtype == np.uint8:
            dtype = gdal.GDT_Byte
        elif arr.dtype == np.int16:
            dtype = gdal.GDT_Int16
        elif arr.dtype == np.uint16:
            dtype = gdal.GDT_UInt16
        elif arr.dtype == np.int32:
            dtype = gdal.GDT_Int32
        else:
            dtype = gdal.GDT_Float32

    options = []
    if compress:
        options.append(f"COMPRESS={compress}")
    if tiled:
        options.append("TILED=YES")

    driver = gdal.GetDriverByName("GTiff")
    ds = driver.Create(out_path, w, h, bands, dtype, options=options)
    if ds is None:
        raise RuntimeError(f"Failed to create GeoTIFF at {out_path}")

    try:
        if geo_transform is not None:
            ds.SetGeoTransform(geo_transform)
        if proj_ref:
            ds.SetProjection(proj_ref)

        for b in range(bands):
            band = ds.GetRasterBand(b + 1)
            if nodata is not None:
                band.SetNoDataValue(nodata)
            if color_table is not None and b == 0:
                band.SetColorTable(color_table)
            data = arr if bands == 1 else arr[b]
            band.WriteArray(data)
            band.FlushCache()
    finally:
        ds = None


def pixel_area_m2(geo_transform, shape) -> float:
    """Estimate single pixel area in square meters from a GDAL GeoTransform."""
    px_x = abs(geo_transform[1])
    px_y = abs(geo_transform[5])
    if px_x < 1.0 and px_y < 1.0:
        lat = geo_transform[3] + (shape[0] * geo_transform[5] / 2.0)
        m_per_deg_lon = 111320.0 * max(0.1, math.cos(math.radians(lat)))
        m_per_deg_lat = 110540.0
        return (px_x * m_per_deg_lon) * (px_y * m_per_deg_lat)
    return px_x * px_y


def derive_slope_deg(dem_arr: np.ndarray | None, geo_transform) -> np.ndarray | None:
    """Derive terrain slope in degrees from a DEM array."""
    if dem_arr is None:
        return None
    px_x = abs(geo_transform[1])
    if px_x < 1.0:
        lat = geo_transform[3] + (dem_arr.shape[0] * geo_transform[5] / 2.0)
        m_per_deg = 111320.0 * max(0.1, math.cos(math.radians(lat)))
        cell_m = px_x * m_per_deg
    else:
        cell_m = px_x
    cell_m = max(cell_m, 0.5)

    nan_mask = np.isnan(dem_arr)
    if nan_mask.any():
        valid_any = ~nan_mask
        fill_val = float(np.nanmedian(dem_arr)) if valid_any.any() else 0.0
        filled = np.where(nan_mask, fill_val, dem_arr)
    else:
        filled = dem_arr

    dy, dx = np.gradient(filled, cell_m)
    slope = np.degrees(np.arctan(np.sqrt(dx * dx + dy * dy))).astype(np.float32)
    if nan_mask.any():
        slope[nan_mask] = np.nan
    return slope
