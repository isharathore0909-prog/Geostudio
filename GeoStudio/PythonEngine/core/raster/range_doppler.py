# -*- coding: utf-8 -*-
"""
GeoStudio - Range-Doppler Ellipsoid Geocoding & DEM Terrain Correction
Implements ESA SNAP-equivalent backward Range-Doppler geocoding:
  - WGS84 Geodetic (lat, lon, h) -> 3D ECEF
  - Continuous polynomial orbit state vector interpolation (P, V, A)
  - Vectorized Newton-Raphson zero-Doppler solver (CUDA PyTorch + NumPy CPU fallback)
  - GRD (SRGR polynomial) & SLC slant-range mapping to source (line, sample)
  - Optional Local Incidence Angle (LIA) & Shadow/Layover mask
"""

from __future__ import annotations

import numpy as np
from scipy.ndimage import map_coordinates

from core.raster.s1_annotation import S1AnnotationMetadata

_WGS84_A = 6378137.0
_WGS84_F = 1.0 / 298.257223563
_WGS84_E2 = 2.0 * _WGS84_F - _WGS84_F * _WGS84_F
_C_LIGHT = 299792458.0


class OrbitInterpolator:
    """Normalized polynomial interpolator for Sentinel-1 ECEF orbit state vectors."""

    def __init__(self, times_s: np.ndarray, pos: np.ndarray, vel: np.ndarray, degree: int = 5):
        self.t_mid = 0.5 * (float(times_s[0]) + float(times_s[-1]))
        self.t_half = max(1.0, 0.5 * (float(times_s[-1]) - float(times_s[0])))
        u = (times_s - self.t_mid) / self.t_half
        deg = min(int(degree), max(1, len(times_s) - 1))

        # Fit P(u) and V(u) per axis (x, y, z) in descending power order for polyval
        self.pos_coeffs = np.stack([np.polyfit(u, pos[:, i], deg) for i in range(3)], axis=0)
        self.vel_coeffs = np.stack([np.polyfit(u, vel[:, i], deg) for i in range(3)], axis=0)
        # Analytical derivative dV/dt = (dV/du) / t_half
        self.acc_coeffs = np.stack([np.polyder(self.vel_coeffs[i]) / self.t_half for i in range(3)], axis=0)


def _eval_poly_horner_np(coeffs: np.ndarray, u: np.ndarray) -> np.ndarray:
    """Evaluate 3x(deg+1) polynomials at array u -> shape (3, *u.shape)."""
    out = np.zeros((3,) + u.shape, dtype=np.float64)
    for k in range(coeffs.shape[1]):
        out = out * u + coeffs[:, k].reshape((3,) + (1,) * u.ndim)
    return out


def _geodetic_to_ecef_np(lat_rad: np.ndarray, lon_rad: np.ndarray, h_m: np.ndarray) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    sin_lat = np.sin(lat_rad)
    cos_lat = np.cos(lat_rad)
    n_curv = _WGS84_A / np.sqrt(1.0 - _WGS84_E2 * sin_lat * sin_lat)
    x = (n_curv + h_m) * cos_lat * np.cos(lon_rad)
    y = (n_curv + h_m) * cos_lat * np.sin(lon_rad)
    z = (n_curv * (1.0 - _WGS84_E2) + h_m) * sin_lat
    return x, y, z


def _solve_range_doppler_np(
    lat_rad: np.ndarray,
    lon_rad: np.ndarray,
    h_m: np.ndarray,
    meta: S1AnnotationMetadata,
    orbit: OrbitInterpolator,
    n_iter: int = 6,
) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """CPU/NumPy vectorized Newton-Raphson zero-Doppler solver."""
    px_t, py_t, pz_t = _geodetic_to_ecef_np(lat_rad, lon_rad, h_m)
    pt = np.stack([px_t, py_t, pz_t], axis=0)  # (3, H, W)

    t = np.full(lat_rad.shape, 0.5 * (meta.first_line_time_s + meta.last_line_time_s), dtype=np.float64)
    for _ in range(n_iter):
        u = (t - orbit.t_mid) / orbit.t_half
        ps = _eval_poly_horner_np(orbit.pos_coeffs, u)
        vs = _eval_poly_horner_np(orbit.vel_coeffs, u)
        acc = _eval_poly_horner_np(orbit.acc_coeffs, u)
        dp = pt - ps
        f_val = np.sum(vs * dp, axis=0)
        f_der = np.sum(acc * dp, axis=0) - np.sum(vs * vs, axis=0)
        step = np.where(np.abs(f_der) > 1e-6, f_val / f_der, 0.0)
        t = t - step

    u = (t - orbit.t_mid) / orbit.t_half
    ps = _eval_poly_horner_np(orbit.pos_coeffs, u)
    dp = pt - ps
    slant_range = np.sqrt(np.sum(dp * dp, axis=0))

    line_idx = (t - meta.first_line_time_s) / meta.azimuth_time_interval
    sample_idx = _slant_range_to_sample_np(t, slant_range, meta)
    return line_idx, sample_idx, t, slant_range, pt, ps


def _slant_range_to_sample_np(t: np.ndarray, slant_range: np.ndarray, meta: S1AnnotationMetadata) -> np.ndarray:
    if not meta.is_grd:
        r_near = 0.5 * _C_LIGHT * meta.slant_range_time
        return (slant_range - r_near) / meta.range_pixel_spacing

    times = meta.srgr_times_s
    if len(times) == 1:
        sr0 = meta.srgr_sr0[0]
        gr0 = meta.srgr_gr0[0]
        coeffs = np.broadcast_to(meta.srgr_coeffs[0].reshape((-1, 1, 1)), (meta.srgr_coeffs.shape[1],) + t.shape)
    else:
        idx_hi = np.clip(np.searchsorted(times, t, side="right"), 1, len(times) - 1)
        idx_lo = idx_hi - 1
        t0 = times[idx_lo]
        t1 = times[idx_hi]
        w = np.clip((t - t0) / np.where(t1 > t0, t1 - t0, 1.0), 0.0, 1.0)
        sr0 = (1.0 - w) * meta.srgr_sr0[idx_lo] + w * meta.srgr_sr0[idx_hi]
        gr0 = (1.0 - w) * meta.srgr_gr0[idx_lo] + w * meta.srgr_gr0[idx_hi]
        # Interpolate coefficients across azimuth time
        c_lo = np.moveaxis(meta.srgr_coeffs[idx_lo], -1, 0)  # (K, H, W)
        c_hi = np.moveaxis(meta.srgr_coeffs[idx_hi], -1, 0)
        coeffs = (1.0 - w)[np.newaxis, :, :] * c_lo + w[np.newaxis, :, :] * c_hi

    dr = slant_range - sr0
    ground_range = np.zeros_like(slant_range, dtype=np.float64)
    dr_pow = np.ones_like(slant_range, dtype=np.float64)
    for k in range(coeffs.shape[0]):
        ground_range += coeffs[k] * dr_pow
        dr_pow *= dr

    return (ground_range - gr0) / meta.range_pixel_spacing


def _solve_range_doppler_torch(
    lat_rad: np.ndarray,
    lon_rad: np.ndarray,
    h_m: np.ndarray,
    meta: S1AnnotationMetadata,
    orbit: OrbitInterpolator,
    n_iter: int = 6,
):
    """PyTorch CUDA-accelerated Newton-Raphson zero-Doppler solver."""
    import torch

    device = torch.device("cuda")
    lat_t = torch.from_numpy(lat_rad).to(device=device, dtype=torch.float64)
    lon_t = torch.from_numpy(lon_rad).to(device=device, dtype=torch.float64)
    h_t = torch.from_numpy(h_m).to(device=device, dtype=torch.float64)

    sin_lat = torch.sin(lat_t)
    cos_lat = torch.cos(lat_t)
    n_curv = _WGS84_A / torch.sqrt(1.0 - _WGS84_E2 * sin_lat * sin_lat)
    pt_x = (n_curv + h_t) * cos_lat * torch.cos(lon_t)
    pt_y = (n_curv + h_t) * cos_lat * torch.sin(lon_t)
    pt_z = (n_curv * (1.0 - _WGS84_E2) + h_t) * sin_lat
    pt = torch.stack([pt_x, pt_y, pt_z], dim=0)

    pos_c = torch.from_numpy(orbit.pos_coeffs).to(device=device, dtype=torch.float64)
    vel_c = torch.from_numpy(orbit.vel_coeffs).to(device=device, dtype=torch.float64)
    acc_c = torch.from_numpy(orbit.acc_coeffs).to(device=device, dtype=torch.float64)

    def _eval_poly(c_mat, u_arr):
        out = torch.zeros((3,) + u_arr.shape, device=device, dtype=torch.float64)
        for k in range(c_mat.shape[1]):
            out = out * u_arr + c_mat[:, k].view(3, 1, 1)
        return out

    t = torch.full(lat_t.shape, 0.5 * (meta.first_line_time_s + meta.last_line_time_s), device=device, dtype=torch.float64)
    for _ in range(n_iter):
        u = (t - orbit.t_mid) / orbit.t_half
        ps = _eval_poly(pos_c, u)
        vs = _eval_poly(vel_c, u)
        acc = _eval_poly(acc_c, u)
        dp = pt - ps
        f_val = torch.sum(vs * dp, dim=0)
        f_der = torch.sum(acc * dp, dim=0) - torch.sum(vs * vs, dim=0)
        step = torch.where(torch.abs(f_der) > 1e-6, f_val / f_der, torch.zeros_like(f_val))
        t = t - step

    u = (t - orbit.t_mid) / orbit.t_half
    ps = _eval_poly(pos_c, u)
    dp = pt - ps
    slant_range = torch.sqrt(torch.sum(dp * dp, dim=0))
    line_idx = (t - meta.first_line_time_s) / meta.azimuth_time_interval

    t_np = t.cpu().numpy()
    sr_np = slant_range.cpu().numpy()
    line_np = line_idx.cpu().numpy()
    sample_np = _slant_range_to_sample_np(t_np, sr_np, meta)
    return line_np, sample_np, t_np, sr_np, pt.cpu().numpy(), ps.cpu().numpy()


def solve_range_doppler_tile(
    lat_rad: np.ndarray,
    lon_rad: np.ndarray,
    h_m: np.ndarray,
    meta: S1AnnotationMetadata,
    orbit: OrbitInterpolator,
    use_cuda: bool = True,
) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """
    Solve backward Range-Doppler coordinates (line, sample) for an output tile.
    Returns:
      line_idx, sample_idx, slant_range, pt_ecef (3,H,W), ps_ecef (3,H,W)
    """
    if use_cuda:
        try:
            import torch
            if torch.cuda.is_available():
                line, samp, _, sr, pt, ps = _solve_range_doppler_torch(lat_rad, lon_rad, h_m, meta, orbit)
                return line, samp, sr, pt, ps
        except Exception:
            pass

    line, samp, _, sr, pt, ps = _solve_range_doppler_np(lat_rad, lon_rad, h_m, meta, orbit)
    return line, samp, sr, pt, ps


def resample_sar_subwindow(
    src_patch: np.ndarray,
    line_local: np.ndarray,
    sample_local: np.ndarray,
    valid_mask: np.ndarray,
    method: str = "bilinear",
    nodata_val: float = -9999.0,
) -> np.ndarray:
    """
    Resample a float32 source SAR sub-window at local (line, sample) coordinates
    preserving NaN/NoData boundaries.
    """
    order_map = {"nearest": 0, "bilinear": 1, "bicubic": 3}
    order = order_map.get((method or "bilinear").strip().lower(), 1)

    arr = src_patch.astype(np.float32, copy=True)
    finite = np.isfinite(arr)
    if np.isfinite(nodata_val):
        finite &= arr != float(nodata_val)
    if not finite.any():
        return np.full(line_local.shape, np.nan, dtype=np.float32)

    fill_v = float(np.nanmedian(arr[finite]))
    arr[~finite] = fill_v

    coords = np.stack([line_local, sample_local], axis=0)
    sampled = map_coordinates(arr, coords, order=order, mode="constant", cval=np.nan, prefilter=(order == 3)).astype(np.float32)

    # Mask out pixels whose 2x2 neighborhood contained NoData in source
    if order > 0:
        f_mask = map_coordinates(finite.astype(np.float32), coords, order=1, mode="constant", cval=0.0)
        sampled[f_mask < 0.99] = np.nan

    sampled[~valid_mask] = np.nan
    return sampled


def compute_lia_and_shadow_layover(
    lat_rad: np.ndarray,
    lon_rad: np.ndarray,
    h_m: np.ndarray,
    pt_ecef: np.ndarray,
    ps_ecef: np.ndarray,
    pixel_spacing_m_x: float,
    pixel_spacing_m_y: float,
) -> tuple[np.ndarray, np.ndarray]:
    """
    Compute Local Incidence Angle (degrees) and Shadow/Layover mask:
      0 = Normal, 1 = Shadow (LIA > 90 deg), 2 = Layover (slope toward radar > incidence angle).
    """
    dh_dy, dh_dx = np.gradient(h_m, pixel_spacing_m_y, pixel_spacing_m_x)
    # East-North-Up normal vector (note: image Y increases southward, so d/dN = -dh_dy)
    nx_e = -dh_dx
    ny_n = dh_dy
    nz_u = np.ones_like(h_m)
    norm_len = np.sqrt(nx_e * nx_e + ny_n * ny_n + nz_u * nz_u)
    nx_e /= norm_len
    ny_n /= norm_len
    nz_u /= norm_len

    sin_lat, cos_lat = np.sin(lat_rad), np.cos(lat_rad)
    sin_lon, cos_lon = np.sin(lon_rad), np.cos(lon_rad)

    # Rotate ENU normal -> ECEF normal
    n_x = -sin_lon * nx_e - sin_lat * cos_lon * ny_n + cos_lat * cos_lon * nz_u
    n_y = cos_lon * nx_e - sin_lat * sin_lon * ny_n + cos_lat * sin_lon * nz_u
    n_z = cos_lat * ny_n + sin_lat * nz_u

    # Look vector from target to satellite
    u_vec = ps_ecef - pt_ecef
    u_len = np.maximum(1.0, np.sqrt(np.sum(u_vec * u_vec, axis=0)))
    ux, uy, uz = u_vec[0] / u_len, u_vec[1] / u_len, u_vec[2] / u_len

    cos_lia = np.clip(n_x * ux + n_y * uy + n_z * uz, -1.0, 1.0)
    lia_deg = np.degrees(np.arccos(cos_lia)).astype(np.float32)

    # Ellipsoid normal (up) dot look vector -> nominal incidence angle
    up_x = cos_lat * cos_lon
    up_y = cos_lat * sin_lon
    up_z = sin_lat
    cos_inc = np.clip(up_x * ux + up_y * uy + up_z * uz, -1.0, 1.0)
    inc_deg = np.degrees(np.arccos(cos_inc))

    # Project surface slope along horizontal look direction to detect layover
    look_e = -sin_lon * ux + cos_lon * uy
    look_n = -sin_lat * cos_lon * ux - sin_lat * sin_lon * uy + cos_lat * uz
    horiz_len = np.maximum(1e-6, np.sqrt(look_e * look_e + look_n * look_n))
    slope_along_look = (dh_dx * look_e + (-dh_dy) * look_n) / horiz_len
    slope_deg = np.degrees(np.arctan(slope_along_look))

    mask = np.zeros(h_m.shape, dtype=np.uint8)
    mask[lia_deg > 90.0] = 1         # Shadow (facing away from radar)
    mask[slope_deg > inc_deg] = 2    # Layover (front slope steeper than incidence angle)
    return lia_deg, mask
