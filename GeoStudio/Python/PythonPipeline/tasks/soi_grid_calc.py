# -*- coding: utf-8 -*-
"""
Survey of India (SOI) Toposheet Indexing & Coordinate Calculations.
Calculates exact bounding box coordinates, corners, and internal grid ticks.
"""

from typing import Dict, Tuple, Any

MILLION_SHEET_MAP: Dict[int, Tuple[float, float, float, float]] = {
    39: (68.0, 72.0, 24.0, 28.0), 40: (68.0, 72.0, 20.0, 24.0), 41: (68.0, 72.0, 16.0, 20.0),
    42: (72.0, 76.0, 36.0, 40.0), 43: (72.0, 76.0, 32.0, 36.0), 44: (72.0, 76.0, 28.0, 32.0),
    45: (72.0, 76.0, 24.0, 28.0), 46: (72.0, 76.0, 20.0, 24.0), 47: (72.0, 76.0, 16.0, 20.0),
    48: (72.0, 76.0, 12.0, 16.0), 49: (72.0, 76.0, 8.0, 12.0),  50: (72.0, 76.0, 4.0, 8.0),
    51: (76.0, 80.0, 36.0, 40.0), 52: (76.0, 80.0, 32.0, 36.0), 53: (76.0, 80.0, 28.0, 32.0),
    54: (76.0, 80.0, 24.0, 28.0), 55: (76.0, 80.0, 20.0, 24.0), 56: (76.0, 80.0, 16.0, 20.0),
    57: (76.0, 80.0, 12.0, 16.0), 58: (76.0, 80.0, 8.0, 12.0),  59: (76.0, 80.0, 4.0, 8.0),
    60: (80.0, 84.0, 36.0, 40.0), 61: (80.0, 84.0, 32.0, 36.0), 62: (80.0, 84.0, 28.0, 32.0),
    63: (80.0, 84.0, 24.0, 28.0), 64: (80.0, 84.0, 20.0, 24.0), 65: (80.0, 84.0, 16.0, 20.0),
    66: (80.0, 84.0, 12.0, 16.0), 67: (80.0, 84.0, 8.0, 12.0),  68: (80.0, 84.0, 4.0, 8.0),
    70: (84.0, 88.0, 32.0, 36.0), 71: (84.0, 88.0, 28.0, 32.0), 72: (84.0, 88.0, 24.0, 28.0),
    73: (84.0, 88.0, 20.0, 24.0), 74: (84.0, 88.0, 16.0, 20.0), 75: (84.0, 88.0, 12.0, 16.0),
    78: (88.0, 92.0, 24.0, 28.0), 79: (88.0, 92.0, 20.0, 24.0),
    83: (92.0, 96.0, 24.0, 28.0), 84: (92.0, 96.0, 20.0, 24.0)
}


def dd_to_dms(val: float, is_lat: bool) -> str:
    direction = ('N' if val >= 0 else 'S') if is_lat else ('E' if val >= 0 else 'W')
    abs_val = abs(val)
    deg = int(abs_val)
    rem = (abs_val - deg) * 60.0
    minutes = int(rem)
    sec = round((rem - minutes) * 60.0, 2)
    return f"{deg:02d}° {minutes:02d}' {sec:05.2f}\" {direction}"


def parse_dms_or_dd(s: Any) -> float:
    if isinstance(s, (int, float)):
        return float(s)
    if not isinstance(s, str):
        raise ValueError(f"Invalid coordinate format: {s}")
    s = s.strip()
    if not s:
        raise ValueError("Coordinate string is empty.")
    try:
        return float(s)
    except ValueError:
        pass
    is_neg = ('S' in s.upper() or 'W' in s.upper())
    for char in ['°', 'd', 'D', '\'', 'm', 'M', '"', 's', 'S', 'N', 'E', 'W']:
        s = s.replace(char, ' ')
    parts = [float(p) for p in s.split() if p]
    if len(parts) == 1:
        val = parts[0]
    elif len(parts) == 2:
        val = parts[0] + parts[1] / 60.0
    elif len(parts) >= 3:
        val = parts[0] + parts[1] / 60.0 + parts[2] / 3600.0
    else:
        raise ValueError(f"Could not parse coordinate: {s}")
    return -val if is_neg else val


def calculate_soi_toposheet_bounds(sheet_code: str) -> Dict[str, Any]:
    import re
    cleaned = sheet_code.strip().upper().replace(" ", "").replace("-", "/")
    m = re.match(r"^(\d{2,3})(?:/?([A-P]))?(?:/(\d{1,2}))?(?:/([A-Z]{2}))?$", cleaned)
    if not m:
        raise ValueError(f"Invalid SOI sheet code '{sheet_code}'. Expected format e.g. 45D/10, 53H/2.")

    million_num = int(m.group(1))
    degree_letter = m.group(2)
    fifty_k_num = int(m.group(3)) if m.group(3) else None
    twenty_five_k = m.group(4) if m.group(4) else None

    if million_num not in MILLION_SHEET_MAP:
        raise ValueError(f"SOI million sheet {million_num} not indexed (Supported: 39-84).")

    min_lon, max_lon, min_lat, max_lat = MILLION_SHEET_MAP[million_num]

    # Degree Sheet (1° x 1°): A to P column-wise
    if degree_letter:
        deg_idx = ord(degree_letter) - ord('A')
        if not (0 <= deg_idx <= 15):
            raise ValueError(f"Invalid degree letter '{degree_letter}'. Must be between A and P.")
        col = deg_idx // 4
        row = deg_idx % 4
        deg_min_lon = min_lon + col * 1.0
        deg_max_lat = max_lat - row * 1.0
        min_lon, max_lon = deg_min_lon, deg_min_lon + 1.0
        min_lat, max_lat = deg_max_lat - 1.0, deg_max_lat

    # 1:50,000 Sheet (15' x 15' = 0.25°): 1 to 16 column-wise
    if fifty_k_num is not None:
        if not (1 <= fifty_k_num <= 16):
            raise ValueError(f"Invalid 1:50k index '{fifty_k_num}'. Must be 1-16.")
        idx = fifty_k_num - 1
        col, row = idx // 4, idx % 4
        s_min_lon = min_lon + col * 0.25
        s_max_lat = max_lat - row * 0.25
        min_lon, max_lon = s_min_lon, s_min_lon + 0.25
        min_lat, max_lat = s_max_lat - 0.25, s_max_lat

    # 1:25,000 Sheet (7'30" x 7'30" = 0.125°)
    if twenty_five_k:
        mid_lon, mid_lat = min_lon + 0.125, min_lat + 0.125
        if twenty_five_k == "NW": max_lon, min_lat = mid_lon, mid_lat
        elif twenty_five_k == "NE": min_lon, min_lat = mid_lon, mid_lat
        elif twenty_five_k == "SW": max_lon, max_lat = mid_lon, mid_lat
        elif twenty_five_k == "SE": min_lon, max_lat = mid_lon, mid_lat
        else: raise ValueError(f"Invalid 1:25k quadrant '{twenty_five_k}'.")

    c_lon, c_lat = (min_lon + max_lon) / 2.0, (min_lat + max_lat) / 2.0
    utm_zone = int((c_lon + 180.0) / 6.0) + 1

    corners = {
        "NW": {"lon": min_lon, "lat": max_lat, "dms_lon": dd_to_dms(min_lon, False), "dms_lat": dd_to_dms(max_lat, True)},
        "NE": {"lon": max_lon, "lat": max_lat, "dms_lon": dd_to_dms(max_lon, False), "dms_lat": dd_to_dms(max_lat, True)},
        "SE": {"lon": max_lon, "lat": min_lat, "dms_lon": dd_to_dms(max_lon, False), "dms_lat": dd_to_dms(min_lat, True)},
        "SW": {"lon": min_lon, "lat": min_lat, "dms_lon": dd_to_dms(min_lon, False), "dms_lat": dd_to_dms(min_lat, True)},
    }

    grid_ticks = []
    if fifty_k_num is not None:
        step = 5.0 / 60.0
        for i in range(4):
            t_lon = min_lon + i * step
            for j in range(4):
                t_lat = min_lat + j * step
                grid_ticks.append({
                    "name": f"Grid_{i}_{j}", "lon": round(t_lon, 6), "lat": round(t_lat, 6),
                    "dms_lon": dd_to_dms(t_lon, False), "dms_lat": dd_to_dms(t_lat, True)
                })

    return {
        "sheet_code": cleaned, "min_lon": round(min_lon, 6), "max_lon": round(max_lon, 6),
        "min_lat": round(min_lat, 6), "max_lat": round(max_lat, 6),
        "center_lon": round(c_lon, 6), "center_lat": round(c_lat, 6),
        "corners": corners, "grid_ticks": grid_ticks,
        "recommended_crs": {
            "geographic": "EPSG:4326", "utm": f"EPSG:{32600 + utm_zone}",
            "utm_zone": f"UTM {utm_zone}N", "everest": "EPSG:24378" if c_lat > 24 else "EPSG:24379"
        }
    }
