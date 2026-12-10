# -*- coding: utf-8 -*-
"""
GeoStudio - Adaptive Speckle & Noise Filters
Implements ENVI-compatible local-statistics adaptive filters (vectorized NumPy/SciPy):
  - Enhanced Lee (Lopes et al. 1990)
  - Additive Lee (Lee 1980)
  - Multiplicative Lee (Lee 1980)
  - Enhanced Frost (Lopes et al. 1990)
  - Kuan (Kuan 1985 / Shi & Fung 1994)
  - Local Sigma (Eliason & McEwen 1990)
  - Median (standard non-linear)
"""

from __future__ import annotations

import numpy as np
from scipy.ndimage import median_filter, uniform_filter

SPECKLE_METHODS = (
    "none",
    "median",
    "enhanced_lee",
    "additive_lee",
    "multiplicative_lee",
    "enhanced_frost",
    "kuan",
    "local_sigma",
)

_EPS = 1e-12


def _local_stats(arr: np.ndarray, window_size: int) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Compute NaN-aware local mean, variance, and std dev over a square window (GPU-accelerated if CUDA available)."""
    try:
        from core.shared.gpu_utils import gpu_local_stats
        gpu_res = gpu_local_stats(arr, window_size)
        if gpu_res is not None:
            return gpu_res
    except Exception:
        pass

    valid = np.isfinite(arr)
    filled = np.where(valid, arr, 0.0).astype(np.float32)
    count = uniform_filter(valid.astype(np.float32), size=window_size, mode="reflect")
    safe_count = np.maximum(count, _EPS)

    mean = uniform_filter(filled, size=window_size, mode="reflect") / safe_count
    mean_sq = uniform_filter(filled * filled, size=window_size, mode="reflect") / safe_count
    var = np.maximum(0.0, mean_sq - mean * mean)
    std = np.sqrt(var)
    return mean, var, std


def _padded_views(arr: np.ndarray, window_size: int):
    """Yield ((dy, dx), shifted_2d_array) for each offset in an NxN window."""
    pad = window_size // 2
    padded = np.pad(arr, pad, mode="reflect")
    h, w = arr.shape
    for dy in range(-pad, pad + 1):
        y0 = pad + dy
        for dx in range(-pad, pad + 1):
            x0 = pad + dx
            yield dy, dx, padded[y0 : y0 + h, x0 : x0 + w]


def filter_median(arr: np.ndarray, window_size: int = 3) -> np.ndarray:
    """Apply NaN-preserving square median filter."""
    valid = np.isfinite(arr)
    if not valid.any():
        return arr.astype(np.float32, copy=True)
    fill_val = float(np.nanmedian(arr))
    filled = np.where(valid, arr, fill_val).astype(np.float32)
    out = median_filter(filled, size=window_size).astype(np.float32)
    out[~valid] = np.nan
    return out


def filter_enhanced_lee(
    arr: np.ndarray,
    window_size: int = 5,
    homogeneous_cutoff: float = 0.523,
    heterogeneous_cutoff: float = 1.73,
    damping_factor: float = 1.0,
) -> np.ndarray:
    """Enhanced Lee adaptive speckle filter (Lopes et al. 1990)."""
    valid = np.isfinite(arr)
    if not valid.any():
        return arr.astype(np.float32, copy=True)

    mean, _, std = _local_stats(arr, window_size)
    ci = std / np.maximum(np.abs(mean), _EPS)

    cu = float(homogeneous_cutoff)
    cmax = max(float(heterogeneous_cutoff), cu + 1e-6)
    k = float(damping_factor)

    out = arr.astype(np.float32, copy=True)
    homo = valid & (ci <= cu)
    hetero = valid & (ci > cu) & (ci < cmax)

    out[homo] = mean[homo]
    if hetero.any():
        denom = np.maximum(cmax - ci[hetero], _EPS)
        w = np.exp(-k * (ci[hetero] - cu) / denom)
        out[hetero] = mean[hetero] * w + arr[hetero] * (1.0 - w)

    out[~valid] = np.nan
    return out


def filter_additive_lee(
    arr: np.ndarray,
    window_size: int = 5,
    noise_std: float = 0.25,
) -> np.ndarray:
    """Additive Lee adaptive filter (Lee 1980)."""
    valid = np.isfinite(arr)
    if not valid.any():
        return arr.astype(np.float32, copy=True)

    mean, var, _ = _local_stats(arr, window_size)
    noise_var = float(noise_std) ** 2
    w = np.maximum(0.0, var - noise_var) / np.maximum(var, _EPS)
    out = mean + w * (arr - mean)
    out[~valid] = np.nan
    return out.astype(np.float32)


def filter_multiplicative_lee(
    arr: np.ndarray,
    window_size: int = 5,
    noise_mean: float = 1.0,
    noise_std: float = 0.25,
) -> np.ndarray:
    """Multiplicative Lee adaptive filter (Lee 1980)."""
    valid = np.isfinite(arr)
    if not valid.any():
        return arr.astype(np.float32, copy=True)

    mean, var, _ = _local_stats(arr, window_size)
    mu_n = float(noise_mean) if abs(noise_mean) > _EPS else 1.0
    sigma_n_ratio_sq = (float(noise_std) / mu_n) ** 2

    q_var = (mean * mean) * sigma_n_ratio_sq
    var_x = np.maximum(0.0, var - q_var) / (1.0 + sigma_n_ratio_sq)
    w = var_x / np.maximum(var_x + q_var, _EPS)

    out = (mean / mu_n) + w * ((arr - mean) / mu_n)
    out[~valid] = np.nan
    return out.astype(np.float32)


def filter_enhanced_frost(
    arr: np.ndarray,
    window_size: int = 5,
    homogeneous_cutoff: float = 0.523,
    heterogeneous_cutoff: float = 1.73,
    damping_factor: float = 1.0,
) -> np.ndarray:
    """Enhanced Frost adaptive speckle filter (Lopes et al. 1990)."""
    valid = np.isfinite(arr)
    if not valid.any():
        return arr.astype(np.float32, copy=True)

    mean, _, std = _local_stats(arr, window_size)
    ci = std / np.maximum(np.abs(mean), _EPS)

    cu = float(homogeneous_cutoff)
    cmax = max(float(heterogeneous_cutoff), cu + 1e-6)
    k = float(damping_factor)

    out = arr.astype(np.float32, copy=True)
    homo = valid & (ci <= cu)
    hetero = valid & (ci > cu) & (ci < cmax)

    out[homo] = mean[homo]
    if hetero.any():
        ci_h = ci[hetero]
        decay_k = k * (ci_h - cu) / np.maximum(cmax - ci_h, _EPS)
        num = np.zeros(ci_h.shape, dtype=np.float32)
        den = np.zeros(ci_h.shape, dtype=np.float32)
        for dy, dx, shifted in _padded_views(arr, window_size):
            dist = float(np.hypot(dy, dx))
            vals = shifted[hetero]
            ok = np.isfinite(vals)
            if not ok.any():
                continue
            wt = np.exp(-decay_k[ok] * dist)
            num[ok] += wt * vals[ok]
            den[ok] += wt
        good = den > _EPS
        res = out[hetero]
        res[good] = num[good] / den[good]
        out[hetero] = res

    out[~valid] = np.nan
    return out


def filter_kuan(
    arr: np.ndarray,
    window_size: int = 5,
    looks: float = 1.0,
) -> np.ndarray:
    """Kuan adaptive speckle filter (Kuan 1985 / Shi & Fung 1994)."""
    valid = np.isfinite(arr)
    if not valid.any():
        return arr.astype(np.float32, copy=True)

    mean, var, _ = _local_stats(arr, window_size)
    cu2 = 1.0 / max(float(looks), 1e-3)
    ci2 = var / np.maximum(mean * mean, _EPS)

    w = np.clip((1.0 - cu2 / np.maximum(ci2, _EPS)) / (1.0 + cu2), 0.0, 1.0)
    w = np.where(ci2 <= cu2, 0.0, w)
    out = mean + w * (arr - mean)
    out[~valid] = np.nan
    return out.astype(np.float32)


def filter_local_sigma(
    arr: np.ndarray,
    window_size: int = 5,
    noise_std_devs: float = 1.0,
) -> np.ndarray:
    """Local Sigma adaptive filter (Eliason & McEwen 1990)."""
    valid = np.isfinite(arr)
    if not valid.any():
        return arr.astype(np.float32, copy=True)

    mean, _, std = _local_stats(arr, window_size)
    k = float(noise_std_devs)
    lo = mean - k * std
    hi = mean + k * std

    acc = np.zeros_like(arr, dtype=np.float32)
    cnt = np.zeros_like(arr, dtype=np.float32)
    for _, _, shifted in _padded_views(arr, window_size):
        in_range = valid & np.isfinite(shifted) & (shifted >= lo) & (shifted <= hi)
        acc[in_range] += shifted[in_range]
        cnt[in_range] += 1.0

    out = np.where(cnt > 0, acc / np.maximum(cnt, 1.0), arr)
    out[~valid] = np.nan
    return out.astype(np.float32)


def _dispatch_filter(arr: np.ndarray, key: str, win: int, **kwargs) -> np.ndarray:
    """Run the selected filter on a single 2D tile/array."""
    if key == "median":
        return filter_median(arr, window_size=win)
    if key == "enhanced_lee":
        return filter_enhanced_lee(
            arr,
            window_size=win,
            homogeneous_cutoff=float(kwargs.get("homogeneous_cutoff", 0.523)),
            heterogeneous_cutoff=float(kwargs.get("heterogeneous_cutoff", 1.73)),
            damping_factor=float(kwargs.get("damping_factor", 1.0)),
        )
    if key == "additive_lee":
        return filter_additive_lee(
            arr,
            window_size=win,
            noise_std=float(kwargs.get("noise_std", 0.25)),
        )
    if key == "multiplicative_lee":
        return filter_multiplicative_lee(
            arr,
            window_size=win,
            noise_mean=float(kwargs.get("noise_mean", 1.0)),
            noise_std=float(kwargs.get("noise_std", 0.25)),
        )
    if key == "enhanced_frost":
        return filter_enhanced_frost(
            arr,
            window_size=win,
            homogeneous_cutoff=float(kwargs.get("homogeneous_cutoff", 0.523)),
            heterogeneous_cutoff=float(kwargs.get("heterogeneous_cutoff", 1.73)),
            damping_factor=float(kwargs.get("damping_factor", 1.0)),
        )
    if key == "kuan":
        return filter_kuan(
            arr,
            window_size=win,
            looks=float(kwargs.get("looks", 1.0)),
        )
    if key == "local_sigma":
        return filter_local_sigma(
            arr,
            window_size=win,
            noise_std_devs=float(kwargs.get("noise_std_devs", 1.0)),
        )
    raise ValueError(f"Unknown speckle filter method: {key}")


def apply_speckle_filter(
    arr: np.ndarray,
    method: str = "enhanced_lee",
    window_size: int = 5,
    tile_size: int = 1024,
    **kwargs,
) -> np.ndarray:
    """Dispatch a 2D array to the selected speckle/noise filter, auto-tiling large arrays."""
    key = (method or "none").strip().lower()
    if key in ("none", "", "off"):
        return arr.astype(np.float32, copy=True)

    win = max(3, int(window_size))
    if win % 2 == 0:
        win += 1

    h, w = arr.shape
    if h <= tile_size and w <= tile_size:
        return _dispatch_filter(arr, key, win, **kwargs)

    halo = win // 2
    out = np.empty((h, w), dtype=np.float32)
    for y0 in range(0, h, tile_size):
        y1 = min(h, y0 + tile_size)
        ry0 = max(0, y0 - halo)
        ry1 = min(h, y1 + halo)
        for x0 in range(0, w, tile_size):
            x1 = min(w, x0 + tile_size)
            rx0 = max(0, x0 - halo)
            rx1 = min(w, x1 + halo)
            res = _dispatch_filter(arr[ry0:ry1, rx0:rx1], key, win, **kwargs)
            out[y0:y1, x0:x1] = res[y0 - ry0 : y1 - ry0, x0 - rx0 : x1 - rx0]
    return out
