# -*- coding: utf-8 -*-
"""
GeoStudio - SAR Radiometric Backscatter Calibration & Thermal Noise Removal
Implements:
  - Sentinel-1 Level-1 GRD Calibration (Sigma0, Gamma0, Beta0) from calibration-*.xml LUTs
  - Sentinel-1 Thermal Noise Removal from noise-*.xml (Range + Azimuth LUTs)
  - Generic DN / Linear <-> dB Conversion
"""

from __future__ import annotations

import os
import glob
import xml.etree.ElementTree as ET
import numpy as np

_EPS = 1e-10


class Sentinel1LutGrid:
    """Bilinearly interpolates a sparse Sentinel-1 (line, pixel) LUT onto arbitrary tile coordinates."""

    def __init__(self, lines: np.ndarray, grids: list[tuple[np.ndarray, np.ndarray]]):
        order = np.argsort(lines)
        self.lines = lines[order].astype(np.float64)
        self.grids = [grids[i] for i in order]

    def evaluate_tile(self, y0: int, y1: int, x0: int, x1: int) -> np.ndarray:
        """Evaluate bilinearly interpolated LUT for tile [y0:y1, x0:x1] -> float32 (th, tw)."""
        th = y1 - y0
        tw = x1 - x0
        ys = np.arange(y0, y1, dtype=np.float64)
        xs = np.arange(x0, x1, dtype=np.float64)

        # Interpolate each azimuth vector along range (x) for xs, then along azimuth (y)
        n_vec = len(self.lines)
        if n_vec == 1:
            px, val = self.grids[0]
            row = np.interp(xs, px, val).astype(np.float32)
            return np.broadcast_to(row[np.newaxis, :], (th, tw)).copy()

        # Find bounding azimuth indices for each y in ys
        idx_hi = np.searchsorted(self.lines, ys, side="right")
        idx_hi = np.clip(idx_hi, 1, n_vec - 1)
        idx_lo = idx_hi - 1

        # Cache range-interpolated rows only for the few azimuth vectors touched by this tile
        needed = np.unique(np.concatenate([idx_lo, idx_hi]))
        row_cache: dict[int, np.ndarray] = {}
        for idx in needed:
            px, val = self.grids[int(idx)]
            row_cache[int(idx)] = np.interp(xs, px, val).astype(np.float64)

        l0 = self.lines[idx_lo]
        l1 = self.lines[idx_hi]
        denom = np.where(l1 > l0, l1 - l0, 1.0)
        wy = np.clip((ys - l0) / denom, 0.0, 1.0)[:, np.newaxis]

        row_stack = np.stack([row_cache[int(idx)] for idx in needed], axis=0)
        inv_map = np.empty(int(needed[-1]) + 1, dtype=np.intp)
        inv_map[needed] = np.arange(len(needed))
        r0 = row_stack[inv_map[idx_lo]]
        r1 = row_stack[inv_map[idx_hi]]
        return ((1.0 - wy) * r0 + wy * r1).astype(np.float32)


class Sentinel1AzimuthNoiseGrid:
    """Evaluates Sentinel-1 IPF >= 2.90 <noiseAzimuthVectorList> blocks over a tile."""

    def __init__(self, blocks: list[tuple[int, int, int, int, np.ndarray, np.ndarray]]):
        # Each block: (first_line, last_line, first_sample, last_sample, lines, lut_vals)
        self.blocks = blocks

    def evaluate_tile(self, y0: int, y1: int, x0: int, x1: int) -> np.ndarray:
        th = y1 - y0
        tw = x1 - x0
        out = np.ones((th, tw), dtype=np.float32)
        if not self.blocks:
            return out

        ys = np.arange(y0, y1, dtype=np.float64)
        for fl, ll, fs, ls, lines, vals in self.blocks:
            iy0 = max(y0, fl)
            iy1 = min(y1, ll + 1)
            ix0 = max(x0, fs)
            ix1 = min(x1, ls + 1)
            if iy0 >= iy1 or ix0 >= ix1:
                continue
            az_vals = np.interp(ys[iy0 - y0 : iy1 - y0], lines, vals).astype(np.float32)
            out[iy0 - y0 : iy1 - y0, ix0 - x0 : ix1 - x0] = az_vals[:, np.newaxis]
        return out


def parse_sentinel1_calibration_xml(xml_path: str, cal_type: str = "sigma0") -> Sentinel1LutGrid:
    """Parse Sentinel-1 calibration-*.xml for sigmaNought, gamma, or betaNought LUT."""
    tag_map = {
        "sigma0": "sigmaNought",
        "sigmanought": "sigmaNought",
        "gamma0": "gamma",
        "gamma": "gamma",
        "beta0": "betaNought",
        "betanought": "betaNought",
        "dn": "dn",
    }
    target_tag = tag_map.get(cal_type.strip().lower(), "sigmaNought")

    tree = ET.parse(xml_path)
    root = tree.getroot()
    vec_list = root.find("calibrationVectorList")
    if vec_list is None:
        raise ValueError(f"Missing <calibrationVectorList> in {xml_path}")

    lines_list: list[int] = []
    grids: list[tuple[np.ndarray, np.ndarray]] = []
    for vec in vec_list.findall("calibrationVector"):
        line_el = vec.find("line")
        pix_el = vec.find("pixel")
        val_el = vec.find(target_tag)
        if line_el is None or pix_el is None or val_el is None:
            continue
        if not (pix_el.text and val_el.text):
            continue
        lines_list.append(int(line_el.text.strip()))
        px = np.fromstring(pix_el.text, sep=" ", dtype=np.float64)
        vals = np.fromstring(val_el.text, sep=" ", dtype=np.float64)
        grids.append((px, vals))

    if not lines_list:
        raise ValueError(f"No valid <calibrationVector> entries for '{target_tag}' in {xml_path}")

    return Sentinel1LutGrid(np.array(lines_list, dtype=np.int32), grids)


def parse_sentinel1_noise_xml(
    xml_path: str,
) -> tuple[Sentinel1LutGrid, Sentinel1AzimuthNoiseGrid | None]:
    """Parse Sentinel-1 noise-*.xml (both modern Range+Azimuth and legacy noiseVectorList)."""
    tree = ET.parse(xml_path)
    root = tree.getroot()

    range_list = root.find("noiseRangeVectorList")
    range_tag = "noiseRangeVector"
    lut_tag = "noiseRangeLut"
    if range_list is None:
        range_list = root.find("noiseVectorList")
        range_tag = "noiseVector"
        lut_tag = "noiseLut"

    if range_list is None:
        raise ValueError(f"Missing <noiseRangeVectorList> / <noiseVectorList> in {xml_path}")

    lines_list: list[int] = []
    grids: list[tuple[np.ndarray, np.ndarray]] = []
    for vec in range_list.findall(range_tag):
        line_el = vec.find("line")
        pix_el = vec.find("pixel")
        val_el = vec.find(lut_tag)
        if line_el is None or pix_el is None or val_el is None:
            continue
        if not (pix_el.text and val_el.text):
            continue
        lines_list.append(int(line_el.text.strip()))
        px = np.fromstring(pix_el.text, sep=" ", dtype=np.float64)
        vals = np.fromstring(val_el.text, sep=" ", dtype=np.float64)
        grids.append((px, vals))

    if not lines_list:
        raise ValueError(f"No valid noise range vectors in {xml_path}")

    range_grid = Sentinel1LutGrid(np.array(lines_list, dtype=np.int32), grids)

    az_list = root.find("noiseAzimuthVectorList")
    az_grid = None
    if az_list is not None:
        blocks = []
        for vec in az_list.findall("noiseAzimuthVector"):
            fl = vec.findtext("firstAzimuthLine")
            ll = vec.findtext("lastAzimuthLine")
            fs = vec.findtext("firstRangeSample")
            ls = vec.findtext("lastRangeSample")
            line_txt = vec.findtext("line")
            lut_txt = vec.findtext("noiseAzimuthLut")
            if None in (fl, ll, fs, ls, line_txt, lut_txt):
                continue
            lines_arr = np.fromstring(line_txt, sep=" ", dtype=np.float64)
            vals_arr = np.fromstring(lut_txt, sep=" ", dtype=np.float64)
            if lines_arr.size > 0 and vals_arr.size == lines_arr.size:
                blocks.append((int(fl), int(ll), int(fs), int(ls), lines_arr, vals_arr))
        if blocks:
            az_grid = Sentinel1AzimuthNoiseGrid(blocks)

    return range_grid, az_grid


def discover_sentinel1_support_xmls(tiff_path: str) -> tuple[str | None, str | None]:
    """
    Given a Sentinel-1 measurement/*.tiff, auto-locate its matching
    annotation/calibration/calibration-*.xml and noise-*.xml files.
    """
    tiff_abs = os.path.abspath(tiff_path)
    meas_dir = os.path.dirname(tiff_abs)
    safe_dir = os.path.dirname(meas_dir)
    cal_dir = os.path.join(safe_dir, "annotation", "calibration")
    if not os.path.isdir(cal_dir):
        return None, None

    stem = os.path.splitext(os.path.basename(tiff_abs))[0].lower()
    pol = None
    for candidate in ("-vv-", "-vh-", "-hh-", "-hv-"):
        if candidate in stem:
            pol = candidate
            break

    def _find_match(prefix: str) -> str | None:
        files = sorted(glob.glob(os.path.join(cal_dir, f"{prefix}*.xml")))
        if not files:
            return None
        if pol:
            for f in files:
                if pol in os.path.basename(f).lower():
                    return f
        return files[0]

    return _find_match("calibration-"), _find_match("noise-")


def calibrate_s1_tile(
    dn_tile: np.ndarray,
    cal_lut: np.ndarray,
    noise_lut: np.ndarray | None = None,
    output_db: bool = False,
) -> np.ndarray:
    """
    Calibrate a Sentinel-1 DN tile:
      val = (DN^2 - noise) / cal_lut^2  (with optional 10*log10 conversion).
    """
    dn = dn_tile.astype(np.float32, copy=False)
    valid = np.isfinite(dn) & (dn > 0) & np.isfinite(cal_lut) & (cal_lut > _EPS)
    power = np.zeros_like(dn, dtype=np.float32)
    power[valid] = dn[valid] * dn[valid]

    if noise_lut is not None:
        noise_valid = valid & np.isfinite(noise_lut)
        power[noise_valid] = np.maximum(0.0, power[noise_valid] - noise_lut[noise_valid])

    lin = np.full_like(dn, np.nan, dtype=np.float32)
    lin[valid] = power[valid] / (cal_lut[valid] * cal_lut[valid])

    if not output_db:
        return lin

    db = np.full_like(dn, np.nan, dtype=np.float32)
    pos = valid & (lin > 0)
    db[pos] = 10.0 * np.log10(np.maximum(lin[pos], _EPS))
    return db


def remove_s1_thermal_noise_tile(
    dn_tile: np.ndarray,
    noise_lut: np.ndarray,
    output_unit: str = "amplitude",
) -> np.ndarray:
    """
    Subtract Sentinel-1 thermal noise LUT from raw DN^2:
      - amplitude: sqrt(max(0, DN^2 - noise))  (preserves DN scale for subsequent Calibration)
      - intensity: max(0, DN^2 - noise)
    """
    dn = dn_tile.astype(np.float32, copy=False)
    valid = np.isfinite(dn) & (dn > 0)
    power = np.full_like(dn, np.nan, dtype=np.float32)
    power[valid] = dn[valid] * dn[valid]

    n_valid = valid & np.isfinite(noise_lut)
    power[n_valid] = np.maximum(0.0, power[n_valid] - noise_lut[n_valid])

    if output_unit.strip().lower() == "intensity":
        return power

    amp = np.full_like(dn, np.nan, dtype=np.float32)
    amp[valid] = np.sqrt(np.maximum(0.0, power[valid]))
    return amp


def calibrate_generic_tile(
    tile: np.ndarray,
    mode: str = "linear_to_db",
    power_exp: float = 2.0,
    offset_db: float = 0.0,
) -> np.ndarray:
    """Convert between linear/DN and dB: 10*log10(x^p) + offset_db, or dB -> linear."""
    arr = tile.astype(np.float32, copy=False)
    out = np.full_like(arr, np.nan, dtype=np.float32)
    key = mode.strip().lower()

    if key == "db_to_linear":
        valid = np.isfinite(arr)
        out[valid] = np.power(10.0, np.clip(arr[valid], -60.0, 20.0) / 10.0)
        return out

    valid = np.isfinite(arr) & (arr > 0)
    if key == "linear_to_db":
        out[valid] = 10.0 * np.log10(np.maximum(arr[valid], _EPS)) + float(offset_db)
        return out

    # generic_dn -> dB
    out[valid] = 10.0 * float(power_exp) * np.log10(np.maximum(arr[valid], _EPS)) + float(offset_db)
    return out
