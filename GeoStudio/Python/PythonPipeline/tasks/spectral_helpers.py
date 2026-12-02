
# -*- coding: utf-8 -*-
"""
Spectral band resolution and sibling file discovery for Landsat and Sentinel scenes.
"""
import os
import re

def find_sibling_band(base_path: str, candidates: list) -> str | None:
    """Finds matching sibling band GeoTIFF in same directory for Landsat/Sentinel."""
    if not base_path or not os.path.exists(base_path):
        return None

    dir_name = os.path.dirname(base_path)
    base_name = os.path.basename(base_path)

    # Match band identifier at end of filename, e.g. _B10, _ST_B10, _SR_B10, _B1, _B04
    match = re.search(r'(_(?:SR_|ST_|QA_)?B\d+)', base_name, re.IGNORECASE)
    if not match:
        match = re.search(r'(_B\d+)', base_name, re.IGNORECASE)

    for cand in candidates:
        # Normalize candidate to always have B prefix, e.g. B5
        c_tag = cand if cand.upper().startswith("B") else f"B{cand}"
        if match:
            # 1. Direct replacement without ST/SR
            cand_name = base_name[:match.start()] + f"_{c_tag}" + base_name[match.end():]
            cand_path = os.path.join(dir_name, cand_name)
            if os.path.exists(cand_path):
                return cand_path

            # 2. Try replacing with _SR_ (Surface Reflectance bands)
            prefix = base_name[:match.start()].replace("_ST_", "").replace("_SR_", "").rstrip("_")
            cand_name_sr = f"{prefix}_SR_{c_tag}" + base_name[match.end():]
            cand_path_sr = os.path.join(dir_name, cand_name_sr)
            if os.path.exists(cand_path_sr):
                return cand_path_sr

            # 3. Try replacing with _ST_
            cand_name_st = f"{prefix}_ST_{c_tag}" + base_name[match.end():]
            cand_path_st = os.path.join(dir_name, cand_name_st)
            if os.path.exists(cand_path_st):
                return cand_path_st

        # 4. Fallback: scan directory for matching pattern
        for f in os.listdir(dir_name):
            if f.lower().endswith(('.tif', '.tiff', '.jp2')):
                f_upper = f.upper()
                if f"_{c_tag.upper()}." in f_upper or f"_{c_tag.upper()}_" in f_upper:
                    return os.path.join(dir_name, f)

    return None

def align_shapes(arr, target_shape):
    """Aligns 2D numpy array to target (height, width) if resolutions differ."""
    from core.shared.raster_io import align_shapes as _shared_align_shapes
    return _shared_align_shapes(arr, target_shape)


def read_band_array(ds, band_idx: int, file_path: str | None = None):
    """Reads float32 numpy array from dataset or individual file."""
    from core.shared.raster_io import read_band_float32, load_external_raster

    if file_path and os.path.exists(file_path):
        arr = load_external_raster(file_path, nodata_to_nan=False)
        if arr is not None:
            return arr

    arr = read_band_float32(ds, band_idx, nodata_to_nan=False)
    if arr is not None:
        return arr

    raise ValueError(f"Unable to read band {band_idx} from dataset or file {file_path}")

