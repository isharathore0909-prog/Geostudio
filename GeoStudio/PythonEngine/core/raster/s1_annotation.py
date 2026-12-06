# -*- coding: utf-8 -*-
"""
GeoStudio - Sentinel-1 Annotation XML Parser
Parses Sentinel-1 Level-1 annotation/s1-*.xml metadata needed for
Range-Doppler Ellipsoid Geocoding & DEM Terrain Correction:
  - <imageInformation> (timing, pixel spacing, dimensions)
  - <orbitList> (ECEF state vectors: time, position, velocity)
  - <coordinateConversionList> (SRGR polynomials for GRD products)
  - <geolocationGridPointList> (corner/bounds fallback)
"""

from __future__ import annotations

import os
import glob
from dataclasses import dataclass
from datetime import datetime, timezone
import xml.etree.ElementTree as ET
import numpy as np


def _parse_utc_iso(ts: str) -> float:
    """Parse Sentinel-1 ISO-8601 UTC timestamp string into POSIX seconds."""
    s = ts.strip()
    if s.endswith("Z"):
        s = s[:-1] + "+00:00"
    dt = datetime.fromisoformat(s)
    if dt.tzinfo is None:
        dt = dt.replace(tzinfo=timezone.utc)
    return dt.timestamp()


def discover_sentinel1_annotation_xml(tiff_path: str) -> str | None:
    """
    Given a Sentinel-1 measurement/*.tiff (or a calibrated GeoTIFF inside or
    sibling to a .SAFE folder), locate the matching annotation/s1-*.xml file.
    """
    tiff_abs = os.path.abspath(tiff_path)
    parent = os.path.dirname(tiff_abs)
    safe_dir = os.path.dirname(parent)

    # Check both ../annotation (standard .SAFE layout) and ./annotation
    candidate_dirs = [
        os.path.join(safe_dir, "annotation"),
        os.path.join(parent, "annotation"),
    ]
    ann_dir = next((d for d in candidate_dirs if os.path.isdir(d)), None)
    if ann_dir is None:
        return None

    files = sorted(glob.glob(os.path.join(ann_dir, "s1*.xml")))
    if not files:
        files = sorted(glob.glob(os.path.join(ann_dir, "*.xml")))
    if not files:
        return None

    stem = os.path.splitext(os.path.basename(tiff_abs))[0].lower()
    pol = None
    for candidate in ("-vv-", "-vh-", "-hh-", "-hv-"):
        if candidate in stem:
            pol = candidate
            break
    if pol:
        for f in files:
            if pol in os.path.basename(f).lower():
                return f
    return files[0]


@dataclass
class S1AnnotationMetadata:
    """Parsed Sentinel-1 annotation metadata for Range-Doppler geocoding."""

    ref_epoch_utc: float
    first_line_time_s: float
    last_line_time_s: float
    azimuth_time_interval: float
    range_pixel_spacing: float
    azimuth_pixel_spacing: float
    slant_range_time: float
    num_lines: int
    num_samples: int
    product_type: str
    pass_direction: str
    orbit_times_s: np.ndarray
    orbit_pos: np.ndarray
    orbit_vel: np.ndarray
    srgr_times_s: np.ndarray
    srgr_sr0: np.ndarray
    srgr_gr0: np.ndarray
    srgr_coeffs: np.ndarray
    geo_lon: np.ndarray
    geo_lat: np.ndarray

    @property
    def is_grd(self) -> bool:
        return self.product_type.upper() == "GRD" and len(self.srgr_times_s) > 0

    @property
    def bounds_lonlat(self) -> tuple[float, float, float, float]:
        """Return (min_lon, min_lat, max_lon, max_lat) from geolocationGridPointList."""
        return (
            float(np.min(self.geo_lon)),
            float(np.min(self.geo_lat)),
            float(np.max(self.geo_lon)),
            float(np.max(self.geo_lat)),
        )


def parse_sentinel1_annotation_xml(xml_path: str) -> S1AnnotationMetadata:
    """Parse Sentinel-1 annotation/s1-*.xml into an S1AnnotationMetadata object."""
    if not os.path.exists(xml_path):
        raise FileNotFoundError(f"Sentinel-1 annotation XML not found: {xml_path}")

    tree = ET.parse(xml_path)
    root = tree.getroot()

    prod_id = root.find("adsHeader/productType")
    product_type = prod_id.text.strip().upper() if prod_id is not None and prod_id.text else "GRD"

    pass_el = root.find("generalAnnotation/productInformation/pass")
    pass_direction = pass_el.text.strip().upper() if pass_el is not None and pass_el.text else "DESCENDING"

    img_info = root.find("imageAnnotation/imageInformation")
    if img_info is None:
        raise ValueError(f"Missing <imageAnnotation><imageInformation> in {xml_path}")

    t_first_utc = _parse_utc_iso(img_info.findtext("productFirstLineUtcTime") or "")
    t_last_utc = _parse_utc_iso(img_info.findtext("productLastLineUtcTime") or "")
    ref_epoch = t_first_utc

    az_interval = float(img_info.findtext("azimuthTimeInterval") or "0")
    rg_spacing = float(img_info.findtext("rangePixelSpacing") or "10.0")
    az_spacing = float(img_info.findtext("azimuthPixelSpacing") or "10.0")
    slant_range_time = float(img_info.findtext("slantRangeTime") or "0.0")
    num_lines = int(img_info.findtext("numberOfLines") or "0")
    num_samples = int(img_info.findtext("numberOfSamples") or "0")

    # Parse orbit state vectors
    orbit_list = root.find("generalAnnotation/orbitList")
    if orbit_list is None:
        raise ValueError(f"Missing <generalAnnotation><orbitList> in {xml_path}")

    orb_t, orb_p, orb_v = [], [], []
    for orb in orbit_list.findall("orbit"):
        t_txt = orb.findtext("time")
        pos_el = orb.find("position")
        vel_el = orb.find("velocity")
        if not t_txt or pos_el is None or vel_el is None:
            continue
        t_rel = _parse_utc_iso(t_txt) - ref_epoch
        px = float(pos_el.findtext("x") or 0.0)
        py = float(pos_el.findtext("y") or 0.0)
        pz = float(pos_el.findtext("z") or 0.0)
        vx = float(vel_el.findtext("x") or 0.0)
        vy = float(vel_el.findtext("y") or 0.0)
        vz = float(vel_el.findtext("z") or 0.0)
        orb_t.append(t_rel)
        orb_p.append((px, py, pz))
        orb_v.append((vx, vy, vz))

    if len(orb_t) < 4:
        raise ValueError(f"Insufficient orbit state vectors ({len(orb_t)}) in {xml_path}")

    order = np.argsort(orb_t)
    orbit_times_s = np.asarray(orb_t, dtype=np.float64)[order]
    orbit_pos = np.asarray(orb_p, dtype=np.float64)[order]
    orbit_vel = np.asarray(orb_v, dtype=np.float64)[order]

    # Parse SRGR coordinate conversion polynomials (for GRD)
    srgr_times, srgr_sr0, srgr_gr0, srgr_coeffs_list = [], [], [], []
    cc_list = root.find("coordinateConversion/coordinateConversionList")
    if cc_list is not None:
        for cc in cc_list.findall("coordinateConversion"):
            az_t_txt = cc.findtext("azimuthTime")
            coeff_txt = cc.findtext("srgrCoefficients")
            if not az_t_txt or not coeff_txt:
                continue
            sr0_txt = cc.findtext("sr0") or cc.findtext("slantRangeOrigin") or "0.0"
            gr0_txt = cc.findtext("gr0") or cc.findtext("groundRangeOrigin") or "0.0"
            coeffs = np.fromstring(coeff_txt, sep=" ", dtype=np.float64)
            if coeffs.size == 0:
                continue
            srgr_times.append(_parse_utc_iso(az_t_txt) - ref_epoch)
            srgr_sr0.append(float(sr0_txt))
            srgr_gr0.append(float(gr0_txt))
            srgr_coeffs_list.append(coeffs)

    if srgr_coeffs_list:
        max_deg = max(c.size for c in srgr_coeffs_list)
        padded_coeffs = np.zeros((len(srgr_coeffs_list), max_deg), dtype=np.float64)
        for i, c in enumerate(srgr_coeffs_list):
            padded_coeffs[i, : c.size] = c
        sr_order = np.argsort(srgr_times)
        srgr_times_s = np.asarray(srgr_times, dtype=np.float64)[sr_order]
        srgr_sr0_arr = np.asarray(srgr_sr0, dtype=np.float64)[sr_order]
        srgr_gr0_arr = np.asarray(srgr_gr0, dtype=np.float64)[sr_order]
        srgr_coeffs_arr = padded_coeffs[sr_order]
    else:
        srgr_times_s = np.empty((0,), dtype=np.float64)
        srgr_sr0_arr = np.empty((0,), dtype=np.float64)
        srgr_gr0_arr = np.empty((0,), dtype=np.float64)
        srgr_coeffs_arr = np.empty((0, 0), dtype=np.float64)

    # Parse geolocationGridPointList for quick scene bounds
    geo_lons, geo_lats = [], []
    geo_list = root.find("geolocationGrid/geolocationGridPointList")
    if geo_list is not None:
        for pt in geo_list.findall("geolocationGridPoint"):
            lon_txt = pt.findtext("longitude")
            lat_txt = pt.findtext("latitude")
            if lon_txt and lat_txt:
                geo_lons.append(float(lon_txt))
                geo_lats.append(float(lat_txt))

    return S1AnnotationMetadata(
        ref_epoch_utc=ref_epoch,
        first_line_time_s=0.0,
        last_line_time_s=t_last_utc - ref_epoch,
        azimuth_time_interval=az_interval,
        range_pixel_spacing=rg_spacing,
        azimuth_pixel_spacing=az_spacing,
        slant_range_time=slant_range_time,
        num_lines=num_lines,
        num_samples=num_samples,
        product_type=product_type,
        pass_direction=pass_direction,
        orbit_times_s=orbit_times_s,
        orbit_pos=orbit_pos,
        orbit_vel=orbit_vel,
        srgr_times_s=srgr_times_s,
        srgr_sr0=srgr_sr0_arr,
        srgr_gr0=srgr_gr0_arr,
        srgr_coeffs=srgr_coeffs_arr,
        geo_lon=np.asarray(geo_lons, dtype=np.float64),
        geo_lat=np.asarray(geo_lats, dtype=np.float64),
    )
