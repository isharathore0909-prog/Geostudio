# -*- coding: utf-8 -*-
"""
Shared PyTorch CUDA GPU acceleration helpers with automatic CPU fallback.
"""

from __future__ import annotations

import math
import numpy as np

_CUDA_CHECKED = False
_CUDA_DEVICE = None
_CUDA_NAME = "CPU"


def get_cuda_device():
    """Return (torch.device('cuda'), device_name) if CUDA is available, else (None, 'CPU')."""
    global _CUDA_CHECKED, _CUDA_DEVICE, _CUDA_NAME
    if not _CUDA_CHECKED:
        _CUDA_CHECKED = True
        try:
            import torch
            if torch.cuda.is_available():
                _CUDA_DEVICE = torch.device("cuda")
                _CUDA_NAME = torch.cuda.get_device_name(0)
        except Exception:
            _CUDA_DEVICE = None
            _CUDA_NAME = "CPU"
    return _CUDA_DEVICE, _CUDA_NAME


def gpu_local_stats(arr: np.ndarray, window_size: int) -> tuple[np.ndarray, np.ndarray, np.ndarray] | None:
    """Compute NaN-aware (mean, var, std) on CUDA via avg_pool2d, or return None if unavailable."""
    device, _ = get_cuda_device()
    if device is None or arr.size < 4096:
        return None
    try:
        import torch
        import torch.nn.functional as F

        t_arr = torch.from_numpy(np.ascontiguousarray(arr, dtype=np.float32)).to(device)
        valid = torch.isfinite(t_arr)
        filled = torch.where(valid, t_arr, torch.zeros_like(t_arr))
        pad = window_size // 2

        stack = torch.stack([valid.float(), filled, filled * filled], dim=0).unsqueeze(0)
        padded = F.pad(stack, (pad, pad, pad, pad), mode="reflect")
        pooled = F.avg_pool2d(padded, kernel_size=window_size, stride=1).squeeze(0)

        safe_count = torch.clamp(pooled[0], min=1e-12)
        mean = pooled[1] / safe_count
        mean_sq = pooled[2] / safe_count
        var = torch.clamp(mean_sq - mean * mean, min=0.0)
        std = torch.sqrt(var)
        return mean.cpu().numpy(), var.cpu().numpy(), std.cpu().numpy()
    except Exception:
        return None


def gpu_gaussian_maximum_peaks(
    chm: np.ndarray, valid: np.ndarray, sigma: float, filter_size: int, min_height: float
) -> tuple[np.ndarray, np.ndarray] | None:
    """Run separable Gaussian smoothing + local maximum peak detection on CUDA."""
    device, _ = get_cuda_device()
    if device is None:
        return None
    try:
        import torch
        import torch.nn.functional as F

        t_chm = torch.from_numpy(np.ascontiguousarray(chm, dtype=np.float32)).to(device).unsqueeze(0).unsqueeze(0)
        t_valid = torch.from_numpy(np.ascontiguousarray(valid, dtype=bool)).to(device)

        radius = max(1, int(math.ceil(4.0 * sigma)))
        coords = torch.arange(-radius, radius + 1, device=device, dtype=torch.float32)
        k1d = torch.exp(-0.5 * (coords / sigma) ** 2)
        k1d = k1d / k1d.sum()

        pad_chm = F.pad(t_chm, (radius, radius, radius, radius), mode="reflect")
        smooth = F.conv2d(pad_chm, k1d.view(1, 1, 1, -1))
        smooth = F.conv2d(smooth, k1d.view(1, 1, -1, 1))

        p = filter_size // 2
        extra = 1 if filter_size % 2 == 0 else 0
        pad_s = F.pad(smooth, (p, p + extra, p, p + extra), mode="replicate")
        max_filt = F.max_pool2d(pad_s, kernel_size=filter_size, stride=1)

        s2d = smooth.squeeze(0).squeeze(0)
        m2d = max_filt.squeeze(0).squeeze(0)
        peaks = (m2d == s2d) & (s2d >= min_height) & t_valid
        return peaks.cpu().numpy(), s2d.cpu().numpy()
    except Exception:
        return None


def gpu_batched_solve(a_mats: np.ndarray, rhs_vecs: np.ndarray, chunk_size: int = 16384) -> np.ndarray | None:
    """Solve batched linear systems A @ x = b on CUDA in float64 chunks."""
    device, _ = get_cuda_device()
    if device is None or len(a_mats) < 256:
        return None
    try:
        import torch

        n = len(a_mats)
        out = np.empty_like(rhs_vecs, dtype=np.float64)
        for s in range(0, n, chunk_size):
            e = min(n, s + chunk_size)
            a_t = torch.from_numpy(np.ascontiguousarray(a_mats[s:e], dtype=np.float64)).to(device)
            b_t = torch.from_numpy(np.ascontiguousarray(rhs_vecs[s:e], dtype=np.float64)).to(device).unsqueeze(-1)
            sol = torch.linalg.solve(a_t, b_t).squeeze(-1)
            out[s:e] = sol.cpu().numpy()
        return out
    except Exception:
        return None
