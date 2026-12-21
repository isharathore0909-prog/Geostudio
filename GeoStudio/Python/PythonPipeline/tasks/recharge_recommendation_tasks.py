# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Layer-Based Artificial Recharge Recommendation (corrected)

Evaluates the MJSY "QUERIES" sheet and Annexure-1 output representations
(Point, Line + spaced Point, Polygon 1-5 Ha + Point) directly from GIS input layers.

Main corrections vs. the previous version
  1. Stream rules no longer dead-end: a stream that fails one rule falls through to the next (first match wins).
  2. Sub Surface Barrier now really checks aquifer depth (<=10 m bgl) and thickness (>5 m).
  3. "Best level first" selection for EVERY constraint (slope, catchment, fetch, rainfall, rocky foundation...):
     per activity and per local cell only the best level is kept; the next level is used only if the
     best one leaves fewer than `pref_min_per_cell` sites.  (Replaces the old "top 30 %" cut.)
  4. Every candidate carries the values it was judged on (Slope_Pct, Stream_Order, Rocky_Foundation,
     Annual_Rainfall_mm, Catchment_Source, Slope_Source).
  5. MultiLineString streams are fully used (previously only the first part).
  6. Water-body / depression area was wrong for geographic rasters - now computed from the lon/lat ring.
  7. CCT no longer excludes large flat polygons; Johad is evaluated independently.
  8. Bank Stabilisation: drain must adjoin arable land; optional soil-erodibility raster.
  9. Pasture: optional soil-suitability raster and minimum rainfall.
 10. Optional: region filter for Nadi / Johad / Talai, slope raster in degrees, piezometer D/S of Percolation Tank,
     skip sites judged on assumed (not measured) slope / catchment.
"""

import os
import json
import math
import numpy as np

from common import report_progress, report_result


def _haversine_meters(lon1, lat1, lon2, lat2):
    r = 6371000.0
    p1, p2 = math.radians(lat1), math.radians(lat2)
    dp = math.radians(lat2 - lat1)
    dl = math.radians(lon2 - lon1)
    a = math.sin(dp / 2.0) ** 2 + math.cos(p1) * math.cos(p2) * math.sin(dl / 2.0) ** 2
    return 2.0 * r * math.asin(min(1.0, math.sqrt(a)))


def _linestring_length_m(coords):
    total = 0.0
    for i in range(len(coords) - 1):
        total += _haversine_meters(coords[i][0], coords[i][1], coords[i + 1][0], coords[i + 1][1])
    return total


def _sample_points_along_line(coords, max_spacing_m):
    """
    Generates worksite Point coordinates along a LineString such that
    consecutive points are at most max_spacing_m apart (minimum 1 point).
    """
    if not coords:
        return []
    if len(coords) == 1:
        return [list(coords[0][:2])]

    total_len = _linestring_length_m(coords)
    if total_len <= max_spacing_m or max_spacing_m <= 0:
        mid = coords[len(coords) // 2]
        return [[mid[0], mid[1]]]

    num_pts = max(1, math.ceil(total_len / max_spacing_m))
    step = total_len / num_pts
    targets = [(i + 0.5) * step for i in range(num_pts)]

    points = []
    cum = 0.0
    t_idx = 0
    for i in range(len(coords) - 1):
        seg_len = _haversine_meters(coords[i][0], coords[i][1], coords[i + 1][0], coords[i + 1][1])
        if seg_len <= 0:
            continue
        while t_idx < len(targets) and cum + seg_len >= targets[t_idx]:
            frac = (targets[t_idx] - cum) / seg_len
            lon = coords[i][0] + frac * (coords[i + 1][0] - coords[i][0])
            lat = coords[i][1] + frac * (coords[i + 1][1] - coords[i][1])
            points.append([lon, lat])
            t_idx += 1
        cum += seg_len

    while len(points) < num_pts:
        points.append([coords[-1][0], coords[-1][1]])
    return points


def _ring_area_ha(ring):
    """Approximate polygon area in hectares from WGS84 lon/lat ring."""
    if len(ring) < 3:
        return 0.0
    lat0 = sum(p[1] for p in ring) / len(ring)
    m_per_deg_lat = 111132.92
    m_per_deg_lon = 111319.9 * math.cos(math.radians(lat0))
    pts = [(p[0] * m_per_deg_lon, p[1] * m_per_deg_lat) for p in ring]
    area_m2 = 0.0
    for i in range(len(pts)):
        x1, y1 = pts[i]
        x2, y2 = pts[(i + 1) % len(pts)]
        area_m2 += x1 * y2 - x2 * y1
    return abs(area_m2) * 0.5 / 10000.0


def _centroid_of_ring(ring):
    if not ring:
        return [0.0, 0.0]
    n = len(ring) - (1 if len(ring) > 1 and ring[0] == ring[-1] else 0)
    if n <= 0:
        n = len(ring)
    lon = sum(p[0] for p in ring[:n]) / n
    lat = sum(p[1] for p in ring[:n]) / n
    return [lon, lat]


def _subdivide_polygon_to_max_ha(ring, max_ha=5.0):
    """
    Splits a large polygon bounding-box into grid tiles <= max_ha each
    and returns list of (tile_ring, centroid_lonlat, area_ha).
    """
    area_ha = _ring_area_ha(ring)
    if area_ha <= max_ha or area_ha <= 0:
        return [(ring, _centroid_of_ring(ring), area_ha)]

    try:
        from osgeo import ogr
        poly = ogr.Geometry(ogr.wkbPolygon)
        r = ogr.Geometry(ogr.wkbLinearRing)
        for p in ring:
            r.AddPoint(p[0], p[1])
        poly.AddGeometry(r)
        min_x, max_x, min_y, max_y = poly.GetEnvelope()
        n_tiles = max(2, math.ceil(area_ha / max_ha))
        cols = max(1, math.ceil(math.sqrt(n_tiles)))
        rows = max(1, math.ceil(n_tiles / cols))
        dx = (max_x - min_x) / cols
        dy = (max_y - min_y) / rows
        out = []
        for ix in range(cols):
            for iy in range(rows):
                x0, x1 = min_x + ix * dx, min_x + (ix + 1) * dx
                y0, y1 = min_y + iy * dy, min_y + (iy + 1) * dy
                box = ogr.Geometry(ogr.wkbPolygon)
                br = ogr.Geometry(ogr.wkbLinearRing)
                for bx, by in [(x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0, y0)]:
                    br.AddPoint(bx, by)
                box.AddGeometry(br)
                inter = poly.Intersection(box)
                if inter is not None and not inter.IsEmpty():
                    gtype = inter.GetGeometryType() & 0xFF
                    geoms = [inter] if gtype == ogr.wkbPolygon else [inter.GetGeometryRef(k) for k in range(inter.GetGeometryCount())]
                    for g in geoms:
                        if g is None or (g.GetGeometryType() & 0xFF) != ogr.wkbPolygon:
                            continue
                        ext = g.GetGeometryRef(0)
                        if ext is None:
                            continue
                        sub_ring = [[ext.GetX(k), ext.GetY(k)] for k in range(ext.GetPointCount())]
                        sub_area = _ring_area_ha(sub_ring)
                        if sub_area >= 0.25:
                            out.append((sub_ring, _centroid_of_ring(sub_ring), sub_area))
        if out:
            return out
    except Exception:
        pass

    return [(ring, _centroid_of_ring(ring), area_ha)]


def _normalize_land_category(raw_val):
    if not raw_val:
        return "Non Arable"
    s = str(raw_val).strip().lower()
    if any(k in s for k in ("water", "pond", "lake", "river", "reservoir", "talab", "nadi")):
        return "Existing Water Body"
    if any(k in s for k in ("forest", "tree", "dense veg")):
        return "Forest"
    if any(k in s for k in ("pasture", "grass", "grazing")):
        return "Pasture"
    if any(k in s for k in ("junction",)):
        return "Junction"
    if any(k in s for k in ("non arable", "non-arable", "nonarable", "wasteland", "barren", "mining", "scrub")):
        return "Non Arable"
    if any(k in s for k in ("arable", "agri", "crop", "farm", "cultivat")):
        return "Arable"
    return "Non Arable"


def _load_vector_wgs84(path, bbox_wgs84=None):
    """Loads any OGR vector file (or GeoJSON fallback) and returns list of (geometry_dict, props_dict) in EPSG:4326."""
    if not path or not os.path.exists(path):
        return []
    try:
        from osgeo import ogr, osr
    except ImportError:
        if path.lower().endswith((".geojson", ".json")):
            with open(path, "r", encoding="utf-8") as f:
                data = json.load(f)
            return [(feat.get("geometry") or {}, feat.get("properties") or {}) for feat in data.get("features", []) if feat.get("geometry")]
        raise
    ds = ogr.Open(path)
    if ds is None:
        return []
    layer = ds.GetLayer(0)
    if layer is None:
        return []

    src_srs = layer.GetSpatialRef()
    dst_srs = osr.SpatialReference()
    dst_srs.ImportFromEPSG(4326)
    dst_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    transform = None
    if src_srs is not None:
        src_clone = src_srs.Clone()
        src_clone.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
        if not src_clone.IsSame(dst_srs):
            transform = osr.CoordinateTransformation(src_clone, dst_srs)
            if bbox_wgs84 is not None:
                try:
                    inv_ct = osr.CoordinateTransformation(dst_srs, src_clone)
                    p1 = inv_ct.TransformPoint(bbox_wgs84[0], bbox_wgs84[1])
                    p2 = inv_ct.TransformPoint(bbox_wgs84[2], bbox_wgs84[3])
                    layer.SetSpatialFilterRect(min(p1[0], p2[0]), min(p1[1], p2[1]), max(p1[0], p2[0]), max(p1[1], p2[1]))
                except Exception:
                    pass
        elif bbox_wgs84 is not None:
            layer.SetSpatialFilterRect(bbox_wgs84[0], bbox_wgs84[1], bbox_wgs84[2], bbox_wgs84[3])

    features = []
    for feat in layer:
        geom = feat.GetGeometryRef()
        if geom is None:
            continue
        g = geom.Clone()
        if transform is not None:
            g.Transform(transform)
        gjson = json.loads(g.ExportToJson())
        props = {feat.GetFieldDefnRef(i).GetName(): feat.GetField(i) for i in range(feat.GetFieldCount())}
        features.append((gjson, props))
    return features


def _sample_raster_at_lonlat(ds, inv_gt, lonlat_to_ds, lon, lat):
    if ds is None:
        return None
    try:
        x, y = lon, lat
        if lonlat_to_ds is not None:
            x, y, _ = lonlat_to_ds.TransformPoint(lon, lat)
        px = int(inv_gt[0] + inv_gt[1] * x + inv_gt[2] * y)
        py = int(inv_gt[3] + inv_gt[4] * x + inv_gt[5] * y)
        if 0 <= px < ds.RasterXSize and 0 <= py < ds.RasterYSize:
            val = ds.GetRasterBand(1).ReadAsArray(px, py, 1, 1)[0, 0]
            nodata = ds.GetRasterBand(1).GetNoDataValue()
            if nodata is not None and val == nodata:
                return None
            if np.isnan(val):
                return None
            return float(val)
    except Exception:
        return None
    return None


def _open_raster_sampler(path):
    if not path or not os.path.exists(path):
        return None, None, None
    from osgeo import gdal, osr
    ds = gdal.Open(path)
    if ds is None:
        return None, None, None
    gt = ds.GetGeoTransform()
    inv_gt = gdal.InvGeoTransform(gt)
    wgs84 = osr.SpatialReference()
    wgs84.ImportFromEPSG(4326)
    wgs84.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    srs = osr.SpatialReference()
    proj = ds.GetProjection()
    ct = None
    if proj:
        srs.ImportFromWkt(proj)
        srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
        if not srs.IsSame(wgs84):
            ct = osr.CoordinateTransformation(wgs84, srs)
    return ds, inv_gt, ct


def _is_raster_path(path):
    return bool(path) and path.lower().endswith((".tif", ".tiff", ".img", ".vrt"))


def _map_lulc_code(code):
    if code in (10, 11, 12, 13):
        return "Forest"
    if code == 30:
        return "Pasture"
    if code in (40, 41, 42):
        return "Arable"
    if code in (80, 82, 90, 91):
        return "Existing Water Body"
    return "Non Arable"


def _build_catchment_lookup(catchment_path, bbox_wgs84=None):
    """Build a spatial grid of catchment polygons so stream points can read real Area_ha / UpstreamArea_ha."""
    if not catchment_path or not os.path.exists(catchment_path):
        return None
    from shapely.geometry import shape
    feats = _load_vector_wgs84(catchment_path, bbox_wgs84=bbox_wgs84)
    grid = {}
    for g, props in feats:
        try:
            area_val = props.get("UpstreamArea_ha") or props.get("Area_ha") or props.get("AREA_HA") or props.get("catchment_ha")
            if area_val is None:
                continue
            catch_ha = float(area_val)
            if catch_ha <= 0:
                continue
            geom = shape(g)
            minx, miny, maxx, maxy = geom.bounds
            for gx in range(int(math.floor(minx * 20)), int(math.floor(maxx * 20)) + 1):
                for gy in range(int(math.floor(miny * 20)), int(math.floor(maxy * 20)) + 1):
                    grid.setdefault((gx, gy), []).append((geom, catch_ha))
        except Exception:
            continue
    return grid or None


def _lookup_catchment_ha(grid, lon, lat):
    if not grid:
        return None
    from shapely.geometry import Point
    pt = Point(lon, lat)
    for geom, catch_ha in grid.get((int(math.floor(lon * 20)), int(math.floor(lat * 20))), []):
        if geom.contains(pt):
            return catch_ha
    return None


# Scoring targets per activity: (ideal catchment/area ha, slope_lo, slope_hi, slope preference, weights catch/slope/order).
# The hard eligibility rules come from the MJSY sheet; this table only orders sites that already qualify
# (within one slope/catchment level - see _CONSTRAINT_ORDER for the "best level first" selection).
_PRIORITY_PREFS = {
    "Percolation Tank":              (500.0, 0.0, 6.0, "high", (0.50, 0.35, 0.15)),
    "Mini Percolation Tank":         (20.0, 0.0, 6.0, "high", (0.50, 0.35, 0.15)),
    "Dry Stone Masonry Pond":        (20.0, 0.0, 6.0, "high", (0.50, 0.35, 0.15)),
    "Earthen Checkdam (ECD)":        (50.0, 0.0, 5.0, "high", (0.50, 0.35, 0.15)),
    "Gabion Structure":              (50.0, 2.0, 5.0, "high", (0.50, 0.35, 0.15)),
    "LSCD":                          (100.0, 6.0, 25.0, "high", (0.20, 0.65, 0.15)),
    "Sub Surface Barrier":           (100.0, 0.0, 2.0, "high", (0.50, 0.30, 0.20)),
    "Pakka Checkdam":                (100.0, 2.0, 3.0, "high", (0.50, 0.30, 0.20)),
    "Anicut":                        (500.0, 2.0, 3.0, "high", (0.50, 0.30, 0.20)),
    "Micro Storage Tank":            (2000.0, 0.0, 6.0, "high", (0.60, 0.20, 0.20)),
    "Water Harvesting Structure":    (100.0, 2.0, 5.0, "high", (0.50, 0.30, 0.20)),
    "Nadi/WHS Deepening/De-Silting": (5.0, 0.0, 2.0, "high", (0.85, 0.05, 0.10)),
    "Talai":                         (5.0, 0.0, 3.0, "high", (0.70, 0.30, 0.00)),
    "Sunken Pond":                   (10.0, 0.0, 3.0, "high", (0.70, 0.30, 0.00)),
    "Johad":                         (50.0, 0.0, 3.0, "high", (0.70, 0.30, 0.00)),
    "Farm Pond / Khet Talai":        (5.0, 0.0, 3.0, "high", (0.70, 0.30, 0.00)),
    "Khadin":                        (10.0, 0.0, 2.0, "high", (0.70, 0.30, 0.00)),
    "Recharging Shaft Aquifer":      (100.0, 0.0, 6.0, "high", (0.60, 0.30, 0.10)),
    "Staggered Trench":              (5.0, 6.0, 20.0, "high", (0.40, 0.60, 0.00)),
    "Contour Continuous Trench (CCT)": (5.0, 0.0, 6.0, "high", (0.60, 0.40, 0.00)),
    "Deep CCT":                      (5.0, 0.0, 3.0, "high", (0.60, 0.40, 0.00)),
    "Field Bunding":                 (5.0, 0.0, 6.0, "high", (0.60, 0.40, 0.00)),
    "Peripheral Bund":               (5.0, 0.0, 6.0, "high", (0.60, 0.40, 0.00)),
    "PRT":                           (5.0, 1.0, 3.0, "high", (0.60, 0.40, 0.00)),
    "Bank Stabilisation":            (500.0, 0.0, 5.0, "high", (0.50, 0.20, 0.30)),
    "Afforestation":                 (20.0, 0.0, 20.0, "high", (1.00, 0.00, 0.00)),
    "Pasture Development":           (20.0, 0.0, 20.0, "high", (1.00, 0.00, 0.00)),
}


# ---------------------------------------------------------------------------------------------
# "Best level first" selection, applied to EVERY constraint of an activity (most important first).
#   (property, mode, step, log)
#   mode "high": best level = top of the rule's range      (e.g. "up to 6 %" -> 6 % first, then 5 %, 4 % ...)
#   mode "low" : best level = bottom of the range
#   mode "true": sites where the flag is True first, False only if there are none
#   step       : width of one level (slope 1 = whole percent; catchment log2 step 0.5 = half-octave bins)
# Within an activity and a local cell only the best level survives; the next level is added only if the
# best one leaves fewer than `pref_min_per_cell` sites.  Edit order / mode here per activity.
# ---------------------------------------------------------------------------------------------
_S = ("Slope_Pct", "high", 1, False)
_C = ("Catchment_Area_Ha", "high", 0.5, True)
_C5 = ("Catchment_Area_Ha", "high", 5, False)
_FETCH = ("Fetch_Length_M", "high", 100, False)
_FETCH50 = ("Fetch_Length_M", "high", 50, False)
_RAIN = ("Annual_Rainfall_mm", "high", 100, False)
_ROCK = ("Rocky_Foundation", "true", 1, False)

_CONSTRAINT_ORDER = {
    "Sub Surface Barrier":             [_S, _C],
    "Gabion Structure":                [_S, _C5],
    "Mini Percolation Tank":           [_S, _C],
    "Dry Stone Masonry Pond":          [_S, _C],
    "LSCD":                            [_S, _C],
    "Pakka Checkdam":                  [_RAIN, _S, _C5],
    "Anicut":                          [_ROCK, _RAIN, _S, _C],
    "Micro Storage Tank":              [_S, _C],
    "Percolation Tank":                [_S, _C],
    "Earthen Checkdam (ECD)":          [_S, _C],
    "Water Harvesting Structure":      [_S, _C],
    "Nadi/WHS Deepening/De-Silting":   [_FETCH50, _C],
    "Talai":                           [_S, _C],
    "Sunken Pond":                     [_S, _C],
    "Johad":                           [_S, _C],
    "Farm Pond / Khet Talai":          [_S, _C],
    "Khadin":                          [_S, _FETCH],
    "Recharging Shaft Aquifer":        [_S, _C],
    "Bank Stabilisation":              [_C, _S],
    "Staggered Trench":                [_S, _C5],
    "Contour Continuous Trench (CCT)": [_S, _C5],
    "Deep CCT":                        [_S, _C5],
    "Field Bunding":                   [_S, _C5],
    "Peripheral Bund":                 [_S, _C5],
    "PRT":                             [_S, _C5],
    "Afforestation":                   [_C],
    "Pasture Development":             [_C],
}


def _level(v, mode, step, log):
    if v is None:
        return None
    if mode == "true":
        return 1 if v else 0
    try:
        x = (math.log2(1.0 + float(v)) if log else float(v)) / step
    except (TypeError, ValueError):
        return None
    return int(round(x))


def _prefer_best(items, spec, min_keep, get_props):
    """Applies each constraint in turn; keeps the best level, stepping down only while fewer than min_keep remain."""
    pool = items
    for key, mode, step, log in spec:
        lv = {id(it): _level(get_props(it).get(key), mode, step, log) for it in pool}
        known = sorted({l for l in lv.values() if l is not None}, reverse=(mode != "low"))
        order = known + ([None] if any(l is None for l in lv.values()) else [])
        chosen = []
        for l in order:
            chosen += [it for it in pool if lv[id(it)] == l]
            if len(chosen) >= min_keep:
                break
        pool = chosen
    return pool


def _apply_preferences(items, get_act, get_xy, get_props, cell_km, min_keep, specs):
    """Groups candidates per activity and per local cell (cell_km) and keeps only the best level of each constraint."""
    cell = max(cell_km, 0.05) / 111.0
    groups = {}
    for it in items:
        xy = get_xy(it)
        if xy is None or xy[0] is None or xy[1] is None:
            groups.setdefault((get_act(it), None, None), []).append(it)
            continue
        groups.setdefault((get_act(it), int(xy[0] // cell), int(xy[1] // cell)), []).append(it)
    out = []
    for (act, _, _), lst in groups.items():
        out.extend(_prefer_best(lst, specs.get(act, []), min_keep, get_props))
    return out


def _score_primary_candidate(activity, slope_pct, catch_ha, order=1, flow_len=0.0, prefs=None):
    """
    0-100 priority score used to order sites inside the surviving level (and to resolve spacing conflicts).
    """
    table = prefs or _PRIORITY_PREFS
    ideal_c, lo, hi, mode, (wc, ws, wo) = table.get(activity, (100.0, 0.0, 6.0, "high", (0.5, 0.35, 0.15)))
    c = max(0.0, float(catch_ha or 0.0))
    c_score = min(1.0, math.log1p(c) / math.log1p(max(ideal_c, 1e-6)))
    s = float(slope_pct or 0.0)
    span = max(hi - lo, 1e-6)
    s_frac = min(1.0, max(0.0, (s - lo) / span))
    s_score = s_frac if mode == "high" else 1.0 - s_frac
    o_score = min(float(order or 1), 4.0) / 4.0 * 0.8 + min(float(flow_len or 0.0) / 1000.0, 1.0) * 0.2
    return round(100.0 * (wc * c_score + ws * s_score + wo * o_score), 2)


def _can_place_spaced(grid, lon, lat, min_dist_m=500.0, register=True):
    """True if no point in grid is within min_dist_m; registers (lon, lat) when register=True."""
    r = max(1, int(math.ceil(min_dist_m / 950.0)))
    gx, gy = int(math.floor(lon * 100)), int(math.floor(lat * 100))
    for dx in range(-r, r + 1):
        for dy in range(-r, r + 1):
            for px, py in grid.get((gx + dx, gy + dy), ()):
                if _haversine_meters(lon, lat, px, py) < min_dist_m:
                    return False
    if register:
        grid.setdefault((gx, gy), []).append((lon, lat))
    return True


def _ring_max_extent_m(ring):
    """Longest side of the bounding box of a lon/lat ring, in metres."""
    if not ring:
        return 0.0
    lons = [p[0] for p in ring]
    lats = [p[1] for p in ring]
    lat0 = sum(lats) / len(lats)
    dx = (max(lons) - min(lons)) * 111319.9 * math.cos(math.radians(lat0))
    dy = (max(lats) - min(lats)) * 111132.92
    return max(dx, dy)


def _vertex_grid_from_feats(feats):
    """Grid of line vertices (same layout as _build_canal_grid) from already-loaded features."""
    grid = {}
    for gjson, _ in feats:
        gtype = gjson.get("type")
        lines = [gjson.get("coordinates", [])] if gtype == "LineString" else (gjson.get("coordinates", []) if gtype == "MultiLineString" else [])
        for coords in lines:
            for c in coords:
                if len(c) >= 2:
                    grid.setdefault((int(math.floor(c[0] * 100)), int(math.floor(c[1] * 100))), []).append((c[0], c[1]))
    return grid


def _polygonize_mask_to_wgs84_rings(ds, mask):
    """Polygonizes a 0/1 mask of raster `ds` and returns a list of closed WGS84 rings (lon/lat) plus their centroids."""
    from osgeo import gdal, ogr, osr
    mem_drv = gdal.GetDriverByName("MEM")
    mds = mem_drv.Create("", ds.RasterXSize, ds.RasterYSize, 1, gdal.GDT_Byte)
    mds.SetGeoTransform(ds.GetGeoTransform())
    mds.SetProjection(ds.GetProjection())
    mb = mds.GetRasterBand(1)
    mb.WriteArray(mask)

    vdrv = ogr.GetDriverByName("MEM")
    vds = vdrv.CreateDataSource("")
    srs = osr.SpatialReference()
    if ds.GetProjection():
        srs.ImportFromWkt(ds.GetProjection())
        srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    vlyr = vds.CreateLayer("m", srs, ogr.wkbPolygon)
    vlyr.CreateField(ogr.FieldDefn("val", ogr.OFTInteger))
    gdal.Polygonize(mb, mb, vlyr, 0)

    wgs84 = osr.SpatialReference()
    wgs84.ImportFromEPSG(4326)
    wgs84.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    ct = osr.CoordinateTransformation(srs, wgs84) if (ds.GetProjection() and not srs.IsSame(wgs84)) else None

    out = []
    for feat in vlyr:
        if feat.GetField("val") != 1:
            continue
        g = feat.GetGeometryRef()
        if g is None:
            continue
        gc = g.Clone()
        if ct is not None:
            gc.Transform(ct)
        ext = gc.GetGeometryRef(0)
        if ext is None:
            continue
        ring = [[ext.GetX(k), ext.GetY(k)] for k in range(ext.GetPointCount())]
        c = gc.Centroid()
        out.append((ring, c.GetX(), c.GetY()))
    return out


def _extract_waterbody_points_from_raster(lulc_path, min_area_ha=0.5, min_fetch_m=50.0):
    """Extracts connected Existing Water Body (codes 80,82,90,91) patches from LULC raster; area/fetch from the WGS84 ring."""
    if not _is_raster_path(lulc_path) or not os.path.exists(lulc_path):
        return []
    try:
        from osgeo import gdal
        ds = gdal.Open(lulc_path)
        if ds is None:
            return []
        arr = ds.GetRasterBand(1).ReadAsArray()
        mask = np.isin(arr, [80, 82, 90, 91]).astype(np.uint8)
        if not np.any(mask):
            return []
        pts = []
        for ring, cx, cy in _polygonize_mask_to_wgs84_rings(ds, mask):
            area_ha = _ring_area_ha(ring)
            if area_ha < min_area_ha:
                continue
            if _ring_max_extent_m(ring) < min_fetch_m:
                continue
            pts.append((cx, cy, area_ha))
        return pts
    except Exception:
        return []


def _extract_dem_depressions(dem_path, filled_dem_path, min_depth_m=0.5, min_area_ha=0.25):
    """Finds natural topographic depressions (filled_dem - raw_dem >= min_depth_m) for Talai siting."""
    if not dem_path or not filled_dem_path or not os.path.exists(dem_path) or not os.path.exists(filled_dem_path):
        return []
    try:
        from osgeo import gdal
        raw_ds = gdal.Open(dem_path)
        fil_ds = gdal.Open(filled_dem_path)
        if raw_ds is None or fil_ds is None:
            return []
        if raw_ds.RasterXSize != fil_ds.RasterXSize or raw_ds.RasterYSize != fil_ds.RasterYSize:
            return []
        raw_arr = raw_ds.GetRasterBand(1).ReadAsArray().astype(np.float32)
        fil_arr = fil_ds.GetRasterBand(1).ReadAsArray().astype(np.float32)
        diff = fil_arr - raw_arr
        mask = (diff >= float(min_depth_m)).astype(np.uint8)
        if not np.any(mask):
            return []
        out = []
        for ring, cx, cy in _polygonize_mask_to_wgs84_rings(raw_ds, mask):
            area_ha = _ring_area_ha(ring)
            if area_ha < min_area_ha:
                continue
            out.append((cx, cy, area_ha))
        return out
    except Exception:
        return []


def _get_raster_bbox_wgs84(ds):
    if ds is None:
        return None
    try:
        from osgeo import osr
        gt = ds.GetGeoTransform()
        xs = [gt[0], gt[0] + gt[1] * ds.RasterXSize]
        ys = [gt[3], gt[3] + gt[5] * ds.RasterYSize]
        wgs84 = osr.SpatialReference()
        wgs84.ImportFromEPSG(4326)
        wgs84.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
        proj = ds.GetProjection()
        if proj:
            srs = osr.SpatialReference()
            srs.ImportFromWkt(proj)
            srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
            if not srs.IsSame(wgs84):
                ct = osr.CoordinateTransformation(srs, wgs84)
                p1 = ct.TransformPoint(min(xs), min(ys))
                p2 = ct.TransformPoint(max(xs), max(ys))
                return (min(p1[0], p2[0]) - 0.02, min(p1[1], p2[1]) - 0.02, max(p1[0], p2[0]) + 0.02, max(p1[1], p2[1]) + 0.02)
        return (min(xs) - 0.02, min(ys) - 0.02, max(xs) + 0.02, max(ys) + 0.02)
    except Exception:
        return None


def _build_aquifer_lookup(aquifer_path, bbox_wgs84=None):
    """Builds a spatial grid index of aquifer polygons (with their attributes) in WGS84 for fast lookup."""
    feats = _load_vector_wgs84(aquifer_path, bbox_wgs84=bbox_wgs84)
    if not feats:
        return None
    from osgeo import ogr
    grid = {}
    for gjson, props in feats:
        aq_name = str(props.get("Aquifer") or props.get("AQUIFER") or props.get("aquifer") or "").strip()
        if not aq_name:
            continue
        geom = ogr.CreateGeometryFromJson(json.dumps(gjson))
        if geom is None:
            continue
        env = geom.GetEnvelope()
        for gx in range(int(math.floor(env[0] * 10)), int(math.floor(env[1] * 10)) + 1):
            for gy in range(int(math.floor(env[2] * 10)), int(math.floor(env[3] * 10)) + 1):
                grid.setdefault((gx, gy), []).append((geom, aq_name, props))
    return grid


def _lookup_aquifer_full(grid, lon, lat):
    """Returns (aquifer_name, attributes) at the point, or (None, {})."""
    if not grid:
        return None, {}
    from osgeo import ogr
    pt = ogr.Geometry(ogr.wkbPoint)
    pt.AddPoint(lon, lat)
    for geom, aq_name, aq_props in grid.get((int(math.floor(lon * 10)), int(math.floor(lat * 10))), ()):
        if geom.Contains(pt):
            return aq_name, aq_props
    return None, {}


def _lookup_aquifer(grid, lon, lat):
    return _lookup_aquifer_full(grid, lon, lat)[0]


def _is_recharge_shaft_aquifer(aq_name):
    """Alluvial sand & gravel, sandstone, weathered / fractured hard rock (notes S.No 16)."""
    if not aq_name:
        return False
    s = aq_name.lower()
    return any(k in s for k in ("alluvium", "sand", "gravel", "sandstone", "schist", "gneiss", "phyllite",
                                "limestone", "hard", "weathered", "fractur"))


def _is_rocky_aquifer(aq_name):
    if not aq_name:
        return False
    s = aq_name.lower()
    return any(k in s for k in ("schist", "gneiss", "limestone", "sandstone", "bgc", "hills", "quartzite", "granite", "basalt", "hard"))


def _first_number(props, keys):
    for k in keys:
        v = props.get(k)
        if v is None:
            continue
        try:
            return float(v)
        except (TypeError, ValueError):
            continue
    return None


def _is_subsurface_barrier_aquifer(aq_name, aq_props=None):
    """Shallow unconfined / alluvial aquifer: depth <= 10 m bgl and thickness > 5 m (when the attributes exist)."""
    if aq_props:
        depth = _first_number(aq_props, ("Aquifer_Depth_M", "DEPTH_M", "depth_bgl", "Depth_bgl", "DEPTH_BGL"))
        thick = _first_number(aq_props, ("Aquifer_Thickness_M", "THICKNESS_M", "thickness", "Thickness"))
        if depth is not None and depth > 10.0:
            return False
        if thick is not None and thick <= 5.0:
            return False
    if not aq_name:
        return False
    s = aq_name.lower()
    return any(k in s for k in ("alluvi", "unconfined", "shallow", "sand", "gravel", "valley fill"))


def _build_khasara_lookup(khasara_path, bbox_wgs84=None):
    """Builds a spatial grid index of Khasara/cadastral polygons in WGS84."""
    feats = _load_vector_wgs84(khasara_path, bbox_wgs84=bbox_wgs84)
    if not feats:
        return None
    from shapely.geometry import shape
    grid = {}
    for gjson, props in feats:
        khasara_no = (
            props.get("Khasara_No") or props.get("KHASRA_NO") or props.get("khasra_no")
            or props.get("KHASRA") or props.get("Khasra") or props.get("PLOT_NO")
        )
        farmer = (
            props.get("Name_of_Farmer") or props.get("FARMER_NAME") or props.get("Farmer")
            or props.get("OWNER") or props.get("Khatedar") or props.get("KHATEDAR")
        )
        if khasara_no is None and farmer is None:
            continue
        try:
            geom = shape(gjson)
            minx, miny, maxx, maxy = geom.bounds
            k_str = str(khasara_no).strip() if khasara_no is not None else None
            f_str = str(farmer).strip() if farmer is not None else None
            for gx in range(int(math.floor(minx * 20)), int(math.floor(maxx * 20)) + 1):
                for gy in range(int(math.floor(miny * 20)), int(math.floor(maxy * 20)) + 1):
                    grid.setdefault((gx, gy), []).append((geom, k_str, f_str))
        except Exception:
            continue
    return grid or None


def _lookup_khasara(grid, lon, lat):
    if not grid:
        return None, None
    from shapely.geometry import Point
    pt = Point(lon, lat)
    for geom, k_str, f_str in grid.get((int(math.floor(lon * 20)), int(math.floor(lat * 20))), ()):
        if geom.contains(pt):
            return k_str, f_str
    return None, None


def _estimate_runoff_cum(catch_ha, rainfall_mm, runoff_coeff=0.25):
    """Estimates annual runoff volume in cubic meters from catchment area (ha) and rainfall (mm)."""
    if catch_ha is None or rainfall_mm is None:
        return None
    try:
        c = float(catch_ha)
        r = float(rainfall_mm)
        if c <= 0 or r <= 0:
            return None
        return round(c * 10000.0 * (r / 1000.0) * runoff_coeff, 1)
    except (TypeError, ValueError):
        return None


def _build_canal_grid(canals_path, bbox_wgs84=None):
    feats = _load_vector_wgs84(canals_path, bbox_wgs84=bbox_wgs84)
    if not feats:
        return None
    grid = {}
    for gjson, _ in feats:
        gtype = gjson.get("type")
        lines = [gjson.get("coordinates", [])] if gtype == "LineString" else (gjson.get("coordinates", []) if gtype == "MultiLineString" else [])
        for coords in lines:
            for c in coords:
                if len(c) >= 2:
                    key = (int(math.floor(c[0] * 100)), int(math.floor(c[1] * 100)))
                    grid.setdefault(key, []).append((c[0], c[1]))
    return grid


def _near_canal(grid, lon, lat, buf_m=50.0):
    if not grid:
        return False
    gx, gy = int(math.floor(lon * 100)), int(math.floor(lat * 100))
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for cx, cy in grid.get((gx + dx, gy + dy), ()):
                if _haversine_meters(lon, lat, cx, cy) <= buf_m:
                    return True
    return False


def _build_annexure_props(
    category, sub_category, activity_name, short_name, symbol,
    lon, lat, feature_role, catchment_ha=None, elev_diff=None,
    flow_len_m=None, struct_len_m=None, width=None, height_m=None,
    submergence=None, storage=None, farmer_name=None, khasara_no=None,
    is_uav=True, run_off=None, fetch_len_m=None
):
    return {
        "Category": category,
        "Sub_Category": sub_category,
        "List_of_Activity": activity_name,
        "Short_Name": short_name,
        "Symbol": symbol,
        "Feature_Role": feature_role,
        "Latitude": round(lat, 6),
        "Longitude": round(lon, 6),
        "Catchment_Area_Ha": round(catchment_ha, 2) if catchment_ha is not None else None,
        "Elevation_Difference_M": round(elev_diff, 2) if elev_diff is not None else None,
        "Run_Off": round(run_off, 1) if run_off is not None else None,
        "Length_of_Flow_M": round(flow_len_m, 1) if flow_len_m is not None else None,
        "Fetch_Length_M": round(fetch_len_m, 1) if fetch_len_m is not None else None,
        "Submergence_Area": submergence,
        "Storage_Capacity": storage,
        "Length_of_Structure_M": round(struct_len_m, 1) if struct_len_m is not None else None,
        "Width": ("UAV" if (width == "UAV" and is_uav) else width),
        "Structure_Height_Depth_M": height_m,
        "Name_of_Farmer": farmer_name,
        "Khasara_No": khasara_no
    }


def _emit_point(features, lon, lat, props):
    features.append({
        "type": "Feature",
        "geometry": {"type": "Point", "coordinates": [round(lon, 6), round(lat, 6)]},
        "properties": props
    })


def _emit_line_and_points(features, coords, max_spacing_m, base_props):
    line_props = dict(base_props)
    line_props["Feature_Role"] = "LineStructure"
    features.append({
        "type": "Feature",
        "geometry": {"type": "LineString", "coordinates": [[round(c[0], 6), round(c[1], 6)] for c in coords]},
        "properties": line_props
    })
    pts = _sample_points_along_line(coords, max_spacing_m)
    for idx, (plon, plat) in enumerate(pts, start=1):
        pt_props = dict(base_props)
        pt_props["Feature_Role"] = "WorksitePoint"
        pt_props["Worksite_Index"] = idx
        pt_props["Latitude"] = round(plat, 6)
        pt_props["Longitude"] = round(plon, 6)
        _emit_point(features, plon, plat, pt_props)
    return len(pts)


def _midpoint_along_line(coords):
    """Returns [lon, lat] at half the total arc length of coords."""
    if not coords:
        return [0.0, 0.0]
    if len(coords) == 1:
        return [coords[0][0], coords[0][1]]
    total = _linestring_length_m(coords)
    if total <= 0:
        mid = coords[len(coords) // 2]
        return [mid[0], mid[1]]
    half = total * 0.5
    cum = 0.0
    for i in range(len(coords) - 1):
        seg = _haversine_meters(coords[i][0], coords[i][1], coords[i + 1][0], coords[i + 1][1])
        if seg <= 0:
            continue
        if cum + seg >= half:
            frac = (half - cum) / seg
            return [
                coords[i][0] + frac * (coords[i + 1][0] - coords[i][0]),
                coords[i][1] + frac * (coords[i + 1][1] - coords[i][1]),
            ]
        cum += seg
    return [coords[-1][0], coords[-1][1]]


def _split_line_into_trenches(coords, trench_len_m, gap_len_m, offset_m=0.0):
    """
    Splits a contour LineString into individual trench LineString segments of length
    trench_len_m separated by gap_len_m (with optional initial offset_m for staggering).
    """
    if len(coords) < 2 or trench_len_m <= 0:
        return []
    total_len = _linestring_length_m(coords)
    if total_len < min(2.0, trench_len_m * 0.35):
        return []

    cycle = trench_len_m + max(0.0, gap_len_m)
    intervals = []
    cur = offset_m % cycle if cycle > 0 else 0.0
    while cur < total_len:
        end = min(total_len, cur + trench_len_m)
        if end - cur >= min(2.5, trench_len_m * 0.4):
            intervals.append((cur, end))
        cur += cycle

    if not intervals:
        return []

    cum_d = [0.0]
    for i in range(len(coords) - 1):
        cum_d.append(cum_d[-1] + _haversine_meters(coords[i][0], coords[i][1], coords[i + 1][0], coords[i + 1][1]))

    def _interp_at(dist):
        if dist <= 0.0:
            return [coords[0][0], coords[0][1]]
        if dist >= cum_d[-1]:
            return [coords[-1][0], coords[-1][1]]
        for idx in range(len(cum_d) - 1):
            if cum_d[idx] <= dist <= cum_d[idx + 1]:
                span = cum_d[idx + 1] - cum_d[idx]
                if span <= 0:
                    return [coords[idx][0], coords[idx][1]]
                frac = (dist - cum_d[idx]) / span
                return [
                    coords[idx][0] + frac * (coords[idx + 1][0] - coords[idx][0]),
                    coords[idx][1] + frac * (coords[idx + 1][1] - coords[idx][1]),
                ]
        return [coords[-1][0], coords[-1][1]]

    segments = []
    for s_dist, e_dist in intervals:
        seg = [_interp_at(s_dist)]
        for idx in range(1, len(coords) - 1):
            if s_dist < cum_d[idx] < e_dist:
                seg.append([coords[idx][0], coords[idx][1]])
        seg.append(_interp_at(e_dist))
        if len(seg) >= 2:
            segments.append(seg)
    return segments


def _extract_contour_lines_in_ring(ring, dem_ds, dem_inv, dem_ct, fallback_spacing_m=25.0):
    """
    Extracts contour LineStrings from the DEM inside a WGS84 polygon ring.
    Falls back to parallel contour-like scanlines if no DEM or flat terrain.
    """
    if len(ring) < 3:
        return []

    lons = [p[0] for p in ring]
    lats = [p[1] for p in ring]
    min_lon, max_lon = min(lons), max(lons)
    min_lat, max_lat = min(lats), max(lats)

    def _collect_lines_from_ogr(geom):
        out = []
        if geom is None or geom.IsEmpty():
            return out
        from osgeo import ogr
        gtype = geom.GetGeometryType() & 0xFF
        if gtype == ogr.wkbLineString:
            pts = [[geom.GetX(k), geom.GetY(k)] for k in range(geom.GetPointCount())]
            if len(pts) >= 2:
                out.append(pts)
        elif gtype in (ogr.wkbMultiLineString, ogr.wkbGeometryCollection):
            for k in range(geom.GetGeometryCount()):
                out.extend(_collect_lines_from_ogr(geom.GetGeometryRef(k)))
        return out

    try:
        from osgeo import gdal, ogr, osr
        poly = ogr.Geometry(ogr.wkbPolygon)
        r = ogr.Geometry(ogr.wkbLinearRing)
        for p in ring:
            r.AddPoint(p[0], p[1])
        poly.AddGeometry(r)
        if not poly.IsValid():
            poly = poly.Buffer(0)

        lines = []
        if dem_ds is not None and dem_inv is not None:
            corners = [(min_lon, min_lat), (max_lon, min_lat), (max_lon, max_lat), (min_lon, max_lat)]
            pxs, pys = [], []
            for cx, cy in corners:
                x, y = (dem_ct.TransformPoint(cx, cy)[:2] if dem_ct is not None else (cx, cy))
                px = int(dem_inv[0] + dem_inv[1] * x + dem_inv[2] * y)
                py = int(dem_inv[3] + dem_inv[4] * x + dem_inv[5] * y)
                pxs.append(px)
                pys.append(py)
            x0 = max(0, min(pxs) - 2)
            y0 = max(0, min(pys) - 2)
            x1 = min(dem_ds.RasterXSize, max(pxs) + 3)
            y1 = min(dem_ds.RasterYSize, max(pys) + 3)
            w, h = x1 - x0, y1 - y0
            if w >= 3 and h >= 3:
                band = dem_ds.GetRasterBand(1)
                arr = band.ReadAsArray(x0, y0, w, h).astype(np.float32)
                nodata = band.GetNoDataValue()
                valid = ~np.isnan(arr)
                if nodata is not None:
                    valid &= (arr != float(nodata))
                if np.any(valid):
                    zmin = float(np.min(arr[valid]))
                    zmax = float(np.max(arr[valid]))
                    span = zmax - zmin
                    if span >= 0.8:
                        interval = 2.0 if span <= 16.0 else round(max(2.0, span / 8.0), 1)
                        gt = dem_ds.GetGeoTransform()
                        sub_gt = (
                            gt[0] + x0 * gt[1] + y0 * gt[2], gt[1], gt[2],
                            gt[3] + x0 * gt[4] + y0 * gt[5], gt[4], gt[5],
                        )
                        mem_drv = gdal.GetDriverByName("MEM")
                        mem_ds = mem_drv.Create("", w, h, 1, gdal.GDT_Float32)
                        mem_ds.SetGeoTransform(sub_gt)
                        proj = dem_ds.GetProjection()
                        if proj:
                            mem_ds.SetProjection(proj)
                        mb = mem_ds.GetRasterBand(1)
                        if nodata is not None:
                            mb.SetNoDataValue(float(nodata))
                        mb.WriteArray(arr)

                        v_drv = ogr.GetDriverByName("Memory")
                        v_ds = v_drv.CreateDataSource("contours")
                        srs = osr.SpatialReference()
                        if proj:
                            srs.ImportFromWkt(proj)
                            srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
                        else:
                            srs.ImportFromEPSG(4326)
                        v_lyr = v_ds.CreateLayer("c", srs, ogr.wkbLineString)
                        v_lyr.CreateField(ogr.FieldDefn("ELEV", ogr.OFTReal))
                        gdal.ContourGenerate(
                            mb, interval, zmin, [],
                            1 if nodata is not None else 0,
                            float(nodata) if nodata is not None else 0.0,
                            v_lyr, -1, 0,
                        )

                        ds_to_wgs84 = None
                        if proj:
                            wgs84 = osr.SpatialReference()
                            wgs84.ImportFromEPSG(4326)
                            wgs84.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
                            if not srs.IsSame(wgs84):
                                ds_to_wgs84 = osr.CoordinateTransformation(srs, wgs84)

                        for feat in v_lyr:
                            g = feat.GetGeometryRef()
                            if g is None:
                                continue
                            gc = g.Clone()
                            if ds_to_wgs84 is not None:
                                gc.Transform(ds_to_wgs84)
                            clipped = poly.Intersection(gc)
                            lines.extend(_collect_lines_from_ogr(clipped))

        if lines:
            return lines

        # Fallback: parallel scanlines spaced ~fallback_spacing_m apart
        dlat = fallback_spacing_m / 111132.92
        n_lines = min(20, max(1, int((max_lat - min_lat) / max(dlat, 1e-7))))
        step = (max_lat - min_lat) / (n_lines + 1)
        for i in range(1, n_lines + 1):
            y = min_lat + i * step
            ln = ogr.Geometry(ogr.wkbLineString)
            ln.AddPoint(min_lon - 1e-5, y)
            ln.AddPoint(max_lon + 1e-5, y)
            clipped = poly.Intersection(ln)
            lines.extend(_collect_lines_from_ogr(clipped))
        return lines
    except Exception:
        return []


def _emit_trenches_and_points(
    features, ring, dem_ds, dem_inv, dem_ct, base_props,
    trench_len_m=8.0, gap_len_m=5.0, staggered=True, max_trenches=120
):
    """
    Emits contour-aligned trench LineStrings inside `ring` and 1 WorksitePoint
    at the midpoint of each trench segment (matching Trench.shp / Trench_point.shp).
    """
    contour_lines = _extract_contour_lines_in_ring(ring, dem_ds, dem_inv, dem_ct)
    if not contour_lines:
        return 0, 0

    cycle = trench_len_m + max(0.0, gap_len_m)
    trench_idx = 0
    for c_idx, line_coords in enumerate(contour_lines):
        offset = (0.5 * cycle) if (staggered and (c_idx % 2 == 1)) else 0.0
        segs = _split_line_into_trenches(line_coords, trench_len_m, gap_len_m, offset_m=offset)
        for seg in segs:
            trench_idx += 1
            mid = _midpoint_along_line(seg)
            seg_len = round(_linestring_length_m(seg), 2)

            line_props = dict(base_props)
            line_props["Feature_Role"] = "LineStructure"
            line_props["Trench_Index"] = trench_idx
            line_props["Structure_Length_M"] = seg_len
            line_props["Latitude"] = round(mid[1], 6)
            line_props["Longitude"] = round(mid[0], 6)
            features.append({
                "type": "Feature",
                "geometry": {"type": "LineString", "coordinates": [[round(c[0], 6), round(c[1], 6)] for c in seg]},
                "properties": line_props
            })

            pt_props = dict(line_props)
            pt_props["Feature_Role"] = "WorksitePoint"
            pt_props["Worksite_Index"] = trench_idx
            _emit_point(features, mid[0], mid[1], pt_props)

            if trench_idx >= max_trenches:
                return trench_idx, trench_idx

    return trench_idx, trench_idx


def _emit_polygon_and_point(features, ring, base_props):
    tiles = _subdivide_polygon_to_max_ha(ring, max_ha=5.0)
    pt_count = 0
    for idx, (tile_ring, centroid, area_ha) in enumerate(tiles, start=1):
        poly_props = dict(base_props)
        poly_props["Feature_Role"] = "PolygonArea"
        poly_props["Polygon_Index"] = idx
        poly_props["Area_Ha"] = round(area_ha, 2)
        poly_props["Latitude"] = round(centroid[1], 6)
        poly_props["Longitude"] = round(centroid[0], 6)
        features.append({
            "type": "Feature",
            "geometry": {"type": "Polygon", "coordinates": [[[round(c[0], 6), round(c[1], 6)] for c in tile_ring]]},
            "properties": poly_props
        })
        pt_props = dict(poly_props)
        pt_props["Feature_Role"] = "WorksitePoint"
        _emit_point(features, centroid[0], centroid[1], pt_props)
        pt_count += 1
    return pt_count


_REGION_ACTIVITIES = {
    # notes: Nadi -> western Rajasthan, Johad -> north-eastern, Talai -> south-eastern
    "western": "Nadi/WHS Deepening/De-Silting",
    "north_eastern": "Johad",
    "south_eastern": "Talai",
}


def task_recommend_recharge(args):
    """
    Layer-based Artificial Recharge Structure Recommendation Engine.
    """
    report_progress(5, "Loading input GIS layers for recharge recommendation...")
    cfg = {}
    if args.param1:
        try:
            cfg = json.loads(args.param1)
        except Exception:
            cfg = {}

    dem_path = cfg.get("dem_path") or args.input
    slope_path = cfg.get("slope_path")
    streams_path = cfg.get("streams_path")
    catchment_path = cfg.get("catchment_path")
    lulc_path = cfg.get("lulc_path")
    existing_path = cfg.get("existing_structures_path")
    khasara_path = cfg.get("khasara_path")
    aquifer_path = cfg.get("aquifer_path")
    canals_path = cfg.get("canals_path")
    filled_dem_path = cfg.get("filled_dem_path")
    annual_rainfall_mm = cfg.get("annual_rainfall_mm")
    is_uav = bool(cfg.get("is_uav_project", True))

    if not filled_dem_path and dem_path:
        dem_dir = os.path.dirname(dem_path)
        dem_base = os.path.splitext(os.path.basename(dem_path))[0]
        for cand in [os.path.join(dem_dir, f"{dem_base}_fill.tif")]:
            if os.path.exists(cand):
                filled_dem_path = cand
                break

    out_path = args.output
    if not out_path:
        base_dir = os.path.dirname(dem_path or streams_path or lulc_path or ".")
        out_path = os.path.join(base_dir, "recommended_recharge_structures.geojson")

    dem_ds, dem_inv, dem_ct = _open_raster_sampler(dem_path)
    slope_ds, slope_inv, slope_ct = _open_raster_sampler(slope_path)
    lulc_ds, lulc_inv, lulc_ct = _open_raster_sampler(lulc_path) if _is_raster_path(lulc_path) else (None, None, None)
    ero_ds, ero_inv, ero_ct = _open_raster_sampler(cfg.get("soil_erodibility_path"))
    soil_ds, soil_inv, soil_ct = _open_raster_sampler(cfg.get("soil_suitability_path"))

    study_bbox = _get_raster_bbox_wgs84(dem_ds) or _get_raster_bbox_wgs84(lulc_ds) or _get_raster_bbox_wgs84(slope_ds)
    whs_only = str(cfg.get("activity_filter") or "all").lower() == "whs_only"

    aquifer_grid = _build_aquifer_lookup(aquifer_path, bbox_wgs84=study_bbox) if aquifer_path else None
    canal_grid = _build_canal_grid(canals_path, bbox_wgs84=study_bbox) if canals_path else None
    catchment_grid = _build_catchment_lookup(catchment_path, bbox_wgs84=study_bbox) if catchment_path else None
    min_spacing_m = float(cfg.get("min_spacing_m") or 500.0)

    # ---- Hard rules follow the MJSY sheet. The settings below only add optional extras. ----
    restrict_non_arable = bool(cfg.get("restrict_tanks_to_non_arable", True))   # sheet: PT/MPT/MST on non-arable land
    avoid_rocky = bool(cfg.get("avoid_rocky_terrain", True))                   # sheet S.No 1,3,4,5: avoid rocky terrain
    allow_shaft_fallback = bool(cfg.get("allow_shaft_fallback", False))        # sheet S.No 21: shafts only near H/P & bore wells
    shaft_drain_dist_m = float(cfg.get("shaft_max_dist_to_drain_m", 0.0))      # 0 = off
    nadi_min_ha = float(cfg.get("nadi_min_area_ha", 0.5))
    nadi_min_fetch_m = float(cfg.get("nadi_min_fetch_m", 50.0))                # sheet S.No 23: fetch length > 50 m
    khadin_min_len_m = float(cfg.get("khadin_min_length_m", 200.0))            # sheet S.No 31: length > 200 m
    khadin_min_ha = float(cfg.get("khadin_min_area_ha", 0.0))
    min_polygon_ha = float(cfg.get("min_polygon_ha", 0.2))
    type_spacing = {k: float(v) for k, v in (cfg.get("activity_spacing_m") or {}).items()}   # optional per-activity spacing
    prefs = dict(_PRIORITY_PREFS)
    for k, v in (cfg.get("priority_prefs") or {}).items():                      # override scoring targets
        prefs[k] = tuple(v[:4]) + (tuple(v[4]),)
    specs = dict(_CONSTRAINT_ORDER)
    for k, v in (cfg.get("constraint_order") or {}).items():                    # override "best level first" order per activity
        specs[k] = [tuple(x) for x in v]

    # ---- Optional extras ----
    slope_is_deg = str(cfg.get("slope_unit") or "percent").lower().startswith("deg")
    skip_assumed = bool(cfg.get("skip_assumed_values", False))                 # skip sites judged on assumed slope / catchment
    region = str(cfg.get("region") or "").strip().lower().replace("-", "_").replace(" ", "_") or None
    include_piezometer = bool(cfg.get("include_piezometer", False))           # sheet S.No 26: D/S of PT
    ero_min = float(cfg.get("soil_erodibility_min", 0.5))
    soil_min = float(cfg.get("soil_suitability_min", 0.5))
    pasture_min_rain = float(cfg.get("pasture_min_rainfall_mm", 0.0))
    cell_km = float(cfg.get("pref_cell_km", 2.0))
    min_keep = max(1, int(cfg.get("pref_min_per_cell", 1)))

    area_deferred = []
    cur_stamp = {}
    ds_points = {}     # id(props) -> (lon, lat) downstream end of the stream segment (for Piezometer)

    def _slope_at(lon, lat):
        """Slope in PERCENT at a point (converts from degrees if the raster is in degrees)."""
        v = _sample_raster_at_lonlat(slope_ds, slope_inv, slope_ct, lon, lat)
        if v is None:
            return None
        return math.tan(math.radians(v)) * 100.0 if slope_is_deg else v

    def _set_stamp(**kw):
        cur_stamp.clear()
        for k, v in kw.items():
            if v is not None:
                cur_stamp[k] = round(v, 2) if isinstance(v, float) else v
        if annual_rainfall_mm is not None:
            cur_stamp["Annual_Rainfall_mm"] = annual_rainfall_mm

    def _stamp(props):
        for k, v in cur_stamp.items():
            props.setdefault(k, v)

    def _region_ok(activity):
        if not region or region not in _REGION_ACTIVITIES:
            return True
        if activity in _REGION_ACTIVITIES.values():
            return activity == _REGION_ACTIVITIES[region]
        return True

    def _score_site(activity, slope_pct, catch_ha, order=1, flow_len=0.0):
        return _score_primary_candidate(activity, slope_pct, catch_ha, order, flow_len, prefs)

    def _defer_area(key, bp, run, slope_pct, size_ha, order=1, flow_len=0.0):
        sc = _score_site(key[0], slope_pct, size_ha, order, flow_len)
        bp["Priority_Score"] = sc
        _stamp(bp)
        area_deferred.append((sc, key[0], bp, run))

    def _lulc_cat_at(lon, lat):
        if lulc_ds is None:
            return None
        code = _sample_raster_at_lonlat(lulc_ds, lulc_inv, lulc_ct, lon, lat)
        return _map_lulc_code(int(code)) if code is not None else None

    def _adjoins_arable(lon, lat, dist_m=40.0):
        """True if arable land lies within ~dist_m of the point (sheet S.No 24: farmers' land adjoining)."""
        dlat = dist_m / 111132.92
        dlon = dist_m / max(1.0, 111319.9 * math.cos(math.radians(lat)))
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)):
            if _lulc_cat_at(lon + dx * dlon, lat + dy * dlat) == "Arable":
                return True
        return False

    existing_pts = []
    for g, _ in _load_vector_wgs84(existing_path):
        if g.get("type") == "Point":
            existing_pts.append(g["coordinates"][:2])

    khasara_grid = _build_khasara_lookup(khasara_path, bbox_wgs84=study_bbox) if khasara_path else None
    out_features = []
    summary_counts = {}
    primary_candidates = []
    shaft_candidates = []
    global_primary_grid = {}
    shaft_grid = {}

    def _queue_primary(score, lon, lat, props, bump_tuple):
        if not _region_ok(bump_tuple[0]):
            return
        _stamp(props)
        props["Priority_Score"] = score
        primary_candidates.append((score, lon, lat, props, bump_tuple))

    def _bump(activity, short_name, cat, sub_cat, symbol, feat_inc=1, pt_inc=0):
        key = (activity, short_name, cat, sub_cat, symbol)
        if key not in summary_counts:
            summary_counts[key] = {"FeatureCount": 0, "PointCount": 0}
        summary_counts[key]["FeatureCount"] += feat_inc
        summary_counts[key]["PointCount"] += pt_inc

    # 1. Evaluate Drainage / Stream Network Layer
    report_progress(30, "Evaluating drainage network rules...")
    streams = _load_vector_wgs84(streams_path)
    stream_vertex_grid = _vertex_grid_from_feats(streams)

    line_parts = []   # every LineString part (MultiLineString parts are no longer dropped)
    for g, props in streams:
        gtype = g.get("type")
        if gtype == "LineString":
            line_parts.append((g.get("coordinates", []), props))
        elif gtype == "MultiLineString":
            for part in g.get("coordinates", []):
                line_parts.append((part, props))

    for coords, props in line_parts:
        if len(coords) < 2:
            continue

        order_raw = props.get("ORDER") or props.get("Order") or props.get("order") or props.get("stream_order") or props.get("STRAHLER") or props.get("StrahlerOrder") or 1
        try:
            order = int(order_raw)
        except Exception:
            order = 1

        mid = coords[len(coords) // 2]
        lon, lat = mid[0], mid[1]

        explicit_catch = props.get("catchment_ha") or props.get("AREA_HA") or props.get("Area_ha") or props.get("UpstreamArea_ha")
        if explicit_catch is not None:
            catch_ha = float(explicit_catch)
            has_explicit_catch = True
        else:
            looked_up_ha = _lookup_catchment_ha(catchment_grid, lon, lat)
            if looked_up_ha is not None:
                catch_ha = looked_up_ha
                has_explicit_catch = True
            else:
                catch_ha = 15.0 if order <= 2 else (65.0 if order == 3 else 150.0)
                has_explicit_catch = False
        flow_len = _linestring_length_m(coords)

        slope_pct = _slope_at(lon, lat)
        slope_assumed = slope_pct is None
        if slope_pct is None:
            slope_pct = 2.5 if order >= 3 else 4.0
        if skip_assumed and (slope_assumed or not has_explicit_catch):
            continue

        z_start = _sample_raster_at_lonlat(dem_ds, dem_inv, dem_ct, coords[0][0], coords[0][1])
        z_end = _sample_raster_at_lonlat(dem_ds, dem_inv, dem_ct, coords[-1][0], coords[-1][1])
        elev_diff = abs(z_start - z_end) if (z_start is not None and z_end is not None) else None
        # downstream end of this segment = lower end (falls back to the last vertex)
        if z_start is not None and z_end is not None and z_start < z_end:
            ds_lonlat = (coords[0][0], coords[0][1])
        else:
            ds_lonlat = (coords[-1][0], coords[-1][1])

        near_existing = any(_haversine_meters(lon, lat, ex[0], ex[1]) <= 50.0 for ex in existing_pts)
        if _near_canal(canal_grid, lon, lat, 50.0):
            continue
        aq_name, aq_props = _lookup_aquifer_full(aquifer_grid, lon, lat)
        rocky_aq = _is_rocky_aquifer(aq_name)

        _set_stamp(Slope_Pct=float(slope_pct), Stream_Order=order, Rocky_Foundation=bool(rocky_aq),
                   Catchment_Source=("Layer" if has_explicit_catch else "Assumed"),
                   Slope_Source=("Assumed" if slope_assumed else "Raster"))

        # Bank Stabilisation (S.No 24): high flow accumulation (order >= 3 or long drain), drain adjoins farmers' land,
        # optional erodible-soil raster
        if not whs_only and (order >= 3 or flow_len >= 500.0) and slope_pct <= 5.0:
            bank_ok = True
            if lulc_ds is not None:
                bank_ok = _adjoins_arable(lon, lat)
            if bank_ok and ero_ds is not None:
                ev = _sample_raster_at_lonlat(ero_ds, ero_inv, ero_ct, lon, lat)
                bank_ok = (ev is None) or (ev >= ero_min)
            if bank_ok:
                bs_sym = "Line & 01 Point for Max. Per 600 Mtr"
                bp = _build_annexure_props("DLT", "Conservation-DLT", "Bank Stabilisation", "", bs_sym, lon, lat, "LineStructure", catch_ha, elev_diff, flow_len, flow_len, is_uav=is_uav)
                if aq_name:
                    bp["Aquifer"] = aq_name

                def _run_bs(bp=bp, coords=coords, bs_sym=bs_sym):
                    n_bs = _emit_line_and_points(out_features, coords, 600.0, bp)
                    _bump("Bank Stabilisation", "", "DLT", "Conservation-DLT", bs_sym, 1 + n_bs, n_bs)
                _defer_area(("Bank Stabilisation",), bp, _run_bs, slope_pct, catch_ha, order, flow_len)

        emitted_whs_for_shaft = False
        stream_land = _lulc_cat_at(lon, lat)
        tank_land_ok = not (restrict_non_arable and stream_land in ("Arable", "Existing Water Body"))
        rocky_block = avoid_rocky and rocky_aq

        # S.No 22: Sub Surface Barrier - evaluated independently (shallow unconfined / alluvial aquifer,
        # depth <= 10 m bgl, thickness > 5 m checked from the aquifer attributes)
        if slope_pct <= 2.0 and order <= 2 and (not aquifer_grid or _is_subsurface_barrier_aquifer(aq_name, aq_props)):
            sym = "Point"
            p = _build_annexure_props("DLT", "Conservation-DLT", "Sub Surface Barrier", "", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav, fetch_len_m=flow_len)
            if aq_name:
                p["Aquifer"] = aq_name
            sc = _score_site("Sub Surface Barrier", slope_pct, catch_ha, order, flow_len)
            _queue_primary(sc, lon, lat, p, ("Sub Surface Barrier", "", "DLT", "Conservation-DLT", sym))

        # MJSY Sheet1 drainage rules - first matching rule wins; a stream that fails one rule falls through to the next.
        mpt_catch_ok = (not has_explicit_catch) or (order == 1 and catch_ha <= 5.0) or (order == 2 and 10.0 <= catch_ha <= 20.0)
        placed = False

        if order in (1, 2) and 2.0 <= slope_pct <= 5.0 and 20.0 < catch_ha <= 50.0:
            sym = "Point"
            p = _build_annexure_props("DLT", "Conservation-DLT", "Gabion Structure", "", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav, fetch_len_m=flow_len)
            sc = _score_site("Gabion Structure", slope_pct, catch_ha, order, flow_len)
            _queue_primary(sc, lon, lat, p, ("Gabion Structure", "", "DLT", "Conservation-DLT", sym))
            placed = True

        if not placed and order in (1, 2) and slope_pct <= 6.0 and catch_ha <= 20.0 and tank_land_ok and mpt_catch_ok:
            if not rocky_block:
                sym = "Point"
                p = _build_annexure_props("Non Arable", "Water Harvesting", "Mini Percolation Tank", "MPT", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, min(100.0, flow_len), "UAV", 3, is_uav=is_uav, fetch_len_m=flow_len)
                sc = _score_site("Mini Percolation Tank", slope_pct, catch_ha, order, flow_len)
                _queue_primary(sc, lon, lat, p, ("Mini Percolation Tank", "MPT", "Non Arable", "Water Harvesting", sym))
            else:
                # S.No 20: Dry Stone Masonry Pond in hilly/rocky 1st & 2nd order drains (max 100 m length, 3 m height)
                sym = "Point"
                p = _build_annexure_props("Non Arable", "Water Harvesting", "Dry Stone Masonry Pond", "DSMP", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, min(100.0, flow_len), "UAV", 3, is_uav=is_uav, fetch_len_m=flow_len)
                if aq_name:
                    p["Aquifer"] = aq_name
                sc = _score_site("Dry Stone Masonry Pond", slope_pct, catch_ha, order, flow_len)
                _queue_primary(sc, lon, lat, p, ("Dry Stone Masonry Pond", "DSMP", "Non Arable", "Water Harvesting", sym))
            placed = True

        if not placed and order in (1, 2) and slope_pct > 6.0:
            sym = "Point"
            p = _build_annexure_props("DLT", "Conservation-DLT", "LSCD", "LSCD", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav, fetch_len_m=flow_len)
            if elev_diff is not None:
                p["Recommended_Count"] = max(1, round(elev_diff * 0.75))
            sc = _score_site("LSCD", slope_pct, catch_ha, order, flow_len)
            _queue_primary(sc, lon, lat, p, ("LSCD", "LSCD", "DLT", "Conservation-DLT", sym))
            placed = True

        if not placed and order in (3, 4) and catch_ha <= 100.0 and 2.0 <= slope_pct <= 3.0 and not near_existing:
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Pakka Checkdam", "PCD", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", 1, is_uav=is_uav, fetch_len_m=flow_len)
            sc = _score_site("Pakka Checkdam", slope_pct, catch_ha, order, flow_len)
            _queue_primary(sc, lon, lat, p, ("Pakka Checkdam", "PCD", "DLT", "WHS", sym))
            placed = True

        if not placed and order >= 4 and catch_ha > 100.0 and 2.0 <= slope_pct <= 3.0 and not near_existing:
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Anicut", "PCD", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", 1.5, is_uav=is_uav, fetch_len_m=flow_len)
            if aq_name:
                p["Aquifer"] = aq_name
                if rocky_aq:
                    p["Foundation"] = "Rocky"
            sc = _score_site("Anicut", slope_pct, catch_ha, order, flow_len)
            _queue_primary(sc, lon, lat, p, ("Anicut", "PCD", "DLT", "WHS", sym))
            placed = True

        if not placed and order in (2, 3) and catch_ha >= 500.0 and slope_pct <= 6.0 and tank_land_ok:
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Micro Storage Tank", "MST", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", "3.40-16", is_uav=is_uav, fetch_len_m=flow_len)
            sc = _score_site("Micro Storage Tank", slope_pct, catch_ha, order, flow_len)
            _queue_primary(sc, lon, lat, p, ("Micro Storage Tank", "MST", "DLT", "WHS", sym))
            placed = True

        if not placed and catch_ha > 20.0 and slope_pct <= 6.0 and tank_land_ok and not rocky_block:
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Percolation Tank", "PT", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", 3, is_uav=is_uav, fetch_len_m=flow_len)
            sc = _score_site("Percolation Tank", slope_pct, catch_ha, order, flow_len)
            _queue_primary(sc, lon, lat, p, ("Percolation Tank", "PT", "DLT", "WHS", sym))
            ds_points[id(p)] = ds_lonlat
            emitted_whs_for_shaft = True
            placed = True

        if not placed and order in (1, 2) and stream_land == "Arable" and slope_pct <= 5.0 and not near_existing:
            # S.No 7: Earthen Checkdam (ECD) in arable valley portion, length upto 30 m, height 1.5 m
            sym = "Point"
            p = _build_annexure_props("Arable", "Moisture Conservation", "Earthen Checkdam (ECD)", "ECD", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, min(30.0, flow_len), "UAV", 1.5, is_uav=is_uav, fetch_len_m=flow_len)
            sc = _score_site("Earthen Checkdam (ECD)", slope_pct, catch_ha, order, flow_len)
            _queue_primary(sc, lon, lat, p, ("Earthen Checkdam (ECD)", "ECD", "Arable", "Moisture Conservation", sym))
            placed = True

        if not placed and order in (2, 3) and tank_land_ok:
            # S.No 14: Water Harvesting Structure (WHS) in 2nd & 3rd order drain on Non-Arable land
            sym = "Point"
            p = _build_annexure_props("Non Arable", "Water Harvesting", "Water Harvesting Structure", "WHS", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", 2, is_uav=is_uav, fetch_len_m=flow_len)
            sc = _score_site("Water Harvesting Structure", slope_pct, catch_ha, order, flow_len)
            _queue_primary(sc, lon, lat, p, ("Water Harvesting Structure", "WHS", "Non Arable", "Water Harvesting", sym))
            placed = True

        if allow_shaft_fallback and not existing_pts and emitted_whs_for_shaft and _is_recharge_shaft_aquifer(aq_name):
            rs_sym = "Point"
            rs = _build_annexure_props("DLT", "Conservation-DLT", "Recharging Shaft Aquifer", "", rs_sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav)
            rs["Aquifer"] = aq_name
            sc_rs = _score_site("Recharging Shaft Aquifer", slope_pct, catch_ha, order, flow_len)
            rs["Priority_Score"] = sc_rs
            _stamp(rs)
            shaft_candidates.append((sc_rs, lon, lat, rs, ("Recharging Shaft Aquifer", "", "DLT", "Conservation-DLT", rs_sym)))

    # MJSY S.No 21: Recharge shaft near existing Hand Pumps / Borewells on valid aquifer
    for ex_lon, ex_lat in existing_pts:
        if _near_canal(canal_grid, ex_lon, ex_lat, 50.0):
            continue
        aq_ex = _lookup_aquifer(aquifer_grid, ex_lon, ex_lat)
        if not aquifer_grid or _is_recharge_shaft_aquifer(aq_ex):
            rs_sym = "Point"
            if shaft_drain_dist_m > 0 and not _near_canal(stream_vertex_grid, ex_lon, ex_lat, shaft_drain_dist_m):
                continue   # shaft needs runoff: well must be on / next to a drain
            ex_catch = _lookup_catchment_ha(catchment_grid, ex_lon, ex_lat)
            ex_slope = _slope_at(ex_lon, ex_lat)
            _set_stamp(Slope_Pct=(float(ex_slope) if ex_slope is not None else None),
                       Rocky_Foundation=bool(_is_rocky_aquifer(aq_ex)))
            rs = _build_annexure_props("DLT", "Conservation-DLT", "Recharging Shaft Aquifer", "", rs_sym, ex_lon, ex_lat, "PrimaryStructure", ex_catch, is_uav=is_uav)
            if aq_ex:
                rs["Aquifer"] = aq_ex
            sc_ex = _score_site("Recharging Shaft Aquifer", ex_slope if ex_slope is not None else 3.0, ex_catch or 0.0, 1, 0.0)
            rs["Priority_Score"] = sc_ex
            _stamp(rs)
            shaft_candidates.append((sc_ex, ex_lon, ex_lat, rs, ("Recharging Shaft Aquifer", "", "DLT", "Conservation-DLT", rs_sym)))

    # 2. Evaluate LULC / Catchment Polygons (supports both vector and raster LULC)
    report_progress(65, "Evaluating LULC & slope rules for Polygon, Line, and Point structures...")
    if lulc_ds is not None:
        for wx, wy, w_ha in _extract_waterbody_points_from_raster(lulc_path, min_area_ha=nadi_min_ha, min_fetch_m=nadi_min_fetch_m):
            if _near_canal(canal_grid, wx, wy, 50.0):
                continue
            w_slope = _slope_at(wx, wy)
            _set_stamp(Slope_Pct=(float(w_slope) if w_slope is not None else None))
            sym = "Point"
            p = _build_annexure_props("Non Arable", "Water Harvesting", "Nadi/WHS Deepening/De-Silting", "", sym, wx, wy, "PrimaryStructure", w_ha, None, None, None, "UAV", 2, is_uav=is_uav)
            aq_name = _lookup_aquifer(aquifer_grid, wx, wy)
            if aq_name:
                p["Aquifer"] = aq_name
            sc = _score_site("Nadi/WHS Deepening/De-Silting", 0.5, w_ha, 2, 0.0)
            _queue_primary(sc, wx, wy, p, ("Nadi/WHS Deepening/De-Silting", "", "Non Arable", "Water Harvesting", sym))

    if filled_dem_path:
        for dx, dy, d_ha in _extract_dem_depressions(dem_path, filled_dem_path):
            if _near_canal(canal_grid, dx, dy, 50.0):
                continue
            dep_land = _lulc_cat_at(dx, dy)
            if dep_land not in (None, "Non Arable", "Forest"):
                continue
            slope_d = _slope_at(dx, dy)
            if slope_d is not None and slope_d > 3.0:
                continue
            _set_stamp(Slope_Pct=(float(slope_d) if slope_d is not None else None))
            sym = "Point"
            p = _build_annexure_props("Non Arable", "Water Harvesting", "Talai", "", sym, dx, dy, "PrimaryStructure", d_ha, None, None, None, "UAV", 2, is_uav=is_uav)
            aq_name = _lookup_aquifer(aquifer_grid, dx, dy)
            if aq_name:
                p["Aquifer"] = aq_name
            sc = _score_site("Talai", slope_d or 1.0, d_ha, 1, 0.0)
            _queue_primary(sc, dx, dy, p, ("Talai", "", "Non Arable", "Water Harvesting", sym))

    area_source = ([] if lulc_ds is not None else _load_vector_wgs84(lulc_path)) or _load_vector_wgs84(catchment_path)

    # Index arable polygon vertices for S.No 3 (Deep CCT at arable / non-arable junction)
    arable_vertex_grid = {}
    for g_a, props_a in area_source:
        raw_a = props_a.get("CLASS") or props_a.get("LULC") or props_a.get("land_use") or props_a.get("Category")
        if _normalize_land_category(raw_a or "") == "Arable":
            gt_a = g_a.get("type")
            rings_a = [g_a["coordinates"][0]] if gt_a == "Polygon" else ([poly[0] for poly in g_a["coordinates"]] if gt_a == "MultiPolygon" else [])
            for r_a in rings_a:
                for c in r_a:
                    if len(c) >= 2:
                        arable_vertex_grid.setdefault((int(math.floor(c[0] * 100)), int(math.floor(c[1] * 100))), []).append((c[0], c[1]))

    for g, props in area_source:
        gtype = g.get("type")
        if gtype == "Polygon":
            rings = [g["coordinates"][0]]
        elif gtype == "MultiPolygon":
            rings = [poly[0] for poly in g["coordinates"]]
        else:
            continue

        land_raw = props.get("CLASS") or props.get("LULC") or props.get("land_use") or props.get("Category")
        if not land_raw and lulc_ds is not None:
            cx0, cy0 = _centroid_of_ring(rings[0])
            code = _sample_raster_at_lonlat(lulc_ds, lulc_inv, lulc_ct, cx0, cy0)
            land_cat = _map_lulc_code(int(code)) if code is not None else "Non Arable"
        else:
            land_cat = _normalize_land_category(land_raw or "Non Arable")

        for ring in rings:
            area_ha = _ring_area_ha(ring)
            if area_ha < 0.2:
                continue
            cx, cy = _centroid_of_ring(ring)
            if land_cat != "Existing Water Body" and area_ha < min_polygon_ha:
                continue
            if _near_canal(canal_grid, cx, cy, 50.0):
                continue
            slope_pct = _slope_at(cx, cy)
            slope_assumed = slope_pct is None
            if slope_pct is None:
                slope_pct = 3.0
            if skip_assumed and slope_assumed:
                continue
            aq_poly = _lookup_aquifer(aquifer_grid, cx, cy)
            poly_rocky = avoid_rocky and _is_rocky_aquifer(aq_poly)
            ring_fetch_m = _ring_max_extent_m(ring)
            _set_stamp(Slope_Pct=float(slope_pct), Rocky_Foundation=bool(_is_rocky_aquifer(aq_poly)),
                       Slope_Source=("Assumed" if slope_assumed else "Raster"))

            if land_cat == "Existing Water Body":
                if area_ha >= nadi_min_ha and ring_fetch_m >= nadi_min_fetch_m and slope_pct <= 2.0:
                    sym = "Point"
                    p = _build_annexure_props("Non Arable", "Water Harvesting", "Nadi/WHS Deepening/De-Silting", "", sym, cx, cy, "PrimaryStructure", area_ha, None, None, None, "UAV", 2, is_uav=is_uav, fetch_len_m=ring_fetch_m)
                    sc = _score_site("Nadi/WHS Deepening/De-Silting", slope_pct, area_ha, 2, 0.0)
                    _queue_primary(sc, cx, cy, p, ("Nadi/WHS Deepening/De-Silting", "", "Non Arable", "Water Harvesting", sym))
            elif not whs_only and land_cat in ("Non Arable", "Forest") and 6.0 <= slope_pct <= 20.0 and not poly_rocky:
                sym = "Polygon 01-05 Ha. & 01 Point Per Polygon"
                bp = _build_annexure_props("Non Arable", "Conservation", "Staggered Trench", "SGT", sym, cx, cy, "PolygonArea", area_ha, struct_len_m=round(area_ha * 500.0, 1), is_uav=is_uav)

                def _run_sgt(bp=bp, ring=ring, sym=sym):
                    pt_cnt = _emit_polygon_and_point(out_features, ring, bp)
                    _bump("Staggered Trench", "SGT", "Non Arable", "Conservation", sym, pt_cnt * 2, pt_cnt)
                _defer_area(("Staggered Trench",), bp, _run_sgt, slope_pct, area_ha)
            elif land_cat == "Non Arable" and slope_pct <= 6.0:
                if not whs_only:
                    near_arable = bool(arable_vertex_grid) and any(_near_canal(arable_vertex_grid, pt[0], pt[1], 40.0) for pt in ring[::max(1, len(ring) // 8)])
                    if near_arable and slope_pct <= 3.0 and not poly_rocky:
                        dcct_sym = "Line & 01 Point for Max. Per 1100 Mtr"
                        dcct_bp = _build_annexure_props("Non Arable", "Conservation", "Deep CCT", "DCCT", dcct_sym, cx, cy, "LineStructure", area_ha, struct_len_m=round(area_ha * 400.0, 1), is_uav=is_uav)

                        def _run_dcct_adj(bp=dcct_bp, ring=ring, sym=dcct_sym):
                            n_pts = _emit_line_and_points(out_features, ring, 1100.0, bp)
                            _bump("Deep CCT", "DCCT", "Non Arable", "Conservation", sym, 1 + n_pts, n_pts)
                        _defer_area(("Deep CCT",), dcct_bp, _run_dcct_adj, slope_pct, area_ha)
                    else:
                        sym = "Polygon 01-05 Ha. & 01 Point Per Polygon"
                        bp = _build_annexure_props("Non Arable", "Conservation", "Contour Continuous Trench (CCT)", "CCT", sym, cx, cy, "PolygonArea", area_ha, struct_len_m=round(area_ha * 600.0, 1), is_uav=is_uav)

                        def _run_cct(bp=bp, ring=ring, sym=sym):
                            pt_cnt = _emit_polygon_and_point(out_features, ring, bp)
                            _bump("Contour Continuous Trench (CCT)", "CCT", "Non Arable", "Conservation", sym, pt_cnt * 2, pt_cnt)
                        _defer_area(("Contour Continuous Trench (CCT)",), bp, _run_cct, slope_pct, area_ha)
                has_stream = (props.get("StreamId") is not None and props.get("StreamId") != 0)
                if not has_stream and slope_pct <= 3.0 and area_ha >= 2.0:
                    sp_sym = "Point"
                    sp = _build_annexure_props("Non Arable", "Conservation", "Sunken Pond", "", sp_sym, cx, cy, "PrimaryStructure", area_ha, struct_len_m=20.0, width=20.0, height_m=4.0, is_uav=is_uav, fetch_len_m=ring_fetch_m)
                    sc = _score_site("Sunken Pond", slope_pct, area_ha, 1, 0.0)
                    _queue_primary(sc, cx, cy, sp, ("Sunken Pond", "", "Non Arable", "Conservation", sp_sym))
            elif not whs_only and land_cat == "Junction" and slope_pct <= 3.0 and not poly_rocky:
                sym = "Line & 01 Point for Max. Per 1100 Mtr"
                bp = _build_annexure_props("Non Arable", "Conservation", "Deep CCT", "DCCT", sym, cx, cy, "LineStructure", area_ha, struct_len_m=round(area_ha * 400.0, 1), is_uav=is_uav)

                def _run_dcct(bp=bp, ring=ring, sym=sym):
                    n_pts = _emit_line_and_points(out_features, ring, 1100.0, bp)
                    _bump("Deep CCT", "DCCT", "Non Arable", "Conservation", sym, 1 + n_pts, n_pts)
                _defer_area(("Deep CCT",), bp, _run_dcct, slope_pct, area_ha)
            elif land_cat == "Arable" and slope_pct <= 6.0:
                if not whs_only:
                    sym = "Line & 01 Point for Max. Per 500 Mtr"
                    bp = _build_annexure_props("Arable", "Moisture Conservation", "Field Bunding", "FB", sym, cx, cy, "LineStructure", area_ha, struct_len_m=round(area_ha * 120.0, 1), is_uav=is_uav)

                    def _run_fb(bp=bp, ring=ring, sym=sym):
                        n_pts = _emit_line_and_points(out_features, ring, 500.0, bp)
                        _bump("Field Bunding", "FB", "Arable", "Moisture Conservation", sym, 1 + n_pts, n_pts)
                    _defer_area(("Field Bunding",), bp, _run_fb, slope_pct, area_ha)
                    # S.No 10: Peripheral Bund (PB) on arable land adjoining rivers/drains/ravines
                    adjoins_drain = bool(stream_vertex_grid) and any(_near_canal(stream_vertex_grid, pt[0], pt[1], 60.0) for pt in ring[::max(1, len(ring) // 8)])
                    if adjoins_drain:
                        pb_sym = "Line & 01 Point for Max. Per 600 Mtr"
                        pb_bp = _build_annexure_props("Arable", "Moisture Conservation", "Peripheral Bund", "PB", pb_sym, cx, cy, "LineStructure", area_ha, struct_len_m=round(_linestring_length_m(ring), 1), is_uav=is_uav)

                        def _run_pb(bp=pb_bp, ring=ring, sym=pb_sym):
                            n_pb = _emit_line_and_points(out_features, ring, 600.0, bp)
                            _bump("Peripheral Bund", "PB", "Arable", "Moisture Conservation", sym, 1 + n_pb, n_pb)
                        _defer_area(("Peripheral Bund",), pb_bp, _run_pb, slope_pct, area_ha)
                    if 1.0 <= slope_pct <= 3.0:
                        prt_sym = "Line & 01 Point for Max. Per 600 Mtr"
                        prt = _build_annexure_props("Arable", "Moisture Conservation", "PRT", "PRT", prt_sym, cx, cy, "LineStructure", area_ha, struct_len_m=round(area_ha * 100.0, 1), is_uav=is_uav)

                        def _run_prt(prt=prt, ring=ring, prt_sym=prt_sym):
                            n_prt = _emit_line_and_points(out_features, ring, 600.0, prt)
                            _bump("PRT", "PRT", "Arable", "Moisture Conservation", prt_sym, 1 + n_prt, n_prt)
                        _defer_area(("PRT",), prt, _run_prt, slope_pct, area_ha)
                if slope_pct <= 3.0:
                    fp_sym = "Point"
                    fp = _build_annexure_props("Arable", "Water Harvesting", "Farm Pond / Khet Talai", "FP", fp_sym, cx, cy, "PrimaryStructure", area_ha, struct_len_m=20.0, width=20.0, height_m=3.0, submergence=400, storage=1200, is_uav=is_uav, fetch_len_m=ring_fetch_m)
                    sc = _score_site("Farm Pond / Khet Talai", slope_pct, area_ha, 1, 0.0)
                    _queue_primary(sc, cx, cy, fp, ("Farm Pond / Khet Talai", "FP", "Arable", "Water Harvesting", fp_sym))
                if slope_pct <= 2.0 and area_ha >= khadin_min_ha and ring_fetch_m >= khadin_min_len_m:
                    kh_sym = "Point"
                    kh_len = _linestring_length_m(ring)
                    kh = _build_annexure_props("Arable", "Water Harvesting", "Khadin", "", kh_sym, cx, cy, "PrimaryStructure", area_ha, None, kh_len, None, "UAV", 2, is_uav=is_uav, fetch_len_m=ring_fetch_m)
                    sc = _score_site("Khadin", slope_pct, area_ha, 1, kh_len)
                    _queue_primary(sc, cx, cy, kh, ("Khadin", "", "Arable", "Water Harvesting", kh_sym))

            # S.No 27: Johad - non arable, plain (<= 3 % slope); evaluated independently of CCT so large flat
            # non-arable polygons are no longer excluded from CCT
            if land_cat == "Non Arable" and slope_pct <= 3.0 and area_ha > 20.0:
                sym = "Point"
                p = _build_annexure_props("Non Arable", "Water Harvesting", "Johad", "", sym, cx, cy, "PrimaryStructure", area_ha, None, None, None, "UAV", is_uav=is_uav, fetch_len_m=ring_fetch_m)
                sc = _score_site("Johad", slope_pct, area_ha, 2, 0.0)
                _queue_primary(sc, cx, cy, p, ("Johad", "", "Non Arable", "Water Harvesting", sym))

            # S.No 24 & 25/26: Afforestation (Forest / Non-arable with scrub) & Pasture Development (>= 5 Ha)
            is_scrub = bool(land_raw) and "scrub" in str(land_raw).lower()
            if not whs_only and area_ha >= 5.0 and (land_cat in ("Forest", "Pasture") or (land_cat == "Non Arable" and is_scrub)):
                act = "Pasture Development" if land_cat == "Pasture" else "Afforestation"
                suitable = True
                if act == "Pasture Development":
                    if annual_rainfall_mm is not None and float(annual_rainfall_mm) < pasture_min_rain:
                        suitable = False
                    if suitable and soil_ds is not None:
                        sv = _sample_raster_at_lonlat(soil_ds, soil_inv, soil_ct, cx, cy)
                        if sv is not None and sv < soil_min:
                            suitable = False
                if suitable:
                    sym = "01 Point Max. 05 Ha."
                    meta = _build_annexure_props("Non Arable", "Production Activity", act, "", sym, cx, cy, "PrimaryStructure", area_ha, is_uav=is_uav)

                    def _run_aff(meta=meta, ring=ring, act=act, sym=sym):
                        tiles = _subdivide_polygon_to_max_ha(ring, max_ha=5.0)
                        for _, centroid, sub_ha in tiles:
                            p = dict(meta)
                            p["Latitude"], p["Longitude"], p["Catchment_Area_Ha"] = round(centroid[1], 6), round(centroid[0], 6), round(sub_ha, 2)
                            _emit_point(out_features, centroid[0], centroid[1], p)
                        _bump(act, "", "Non Arable", "Production Activity", sym, len(tiles), len(tiles))
                    _defer_area((act,), meta, _run_aff, slope_pct, area_ha)

    # Pass 2: best level of every constraint first, then spacing, then rank
    report_progress(86, f"Selecting best-level sites from {len(primary_candidates)} candidates...")
    top_pct = float(cfg.get("priority_top_percent", 100.0))         # optional extra cut; 100 = keep everything that survived
    shaft_top_pct = float(cfg.get("shaft_top_percent", 100.0))
    min_score = cfg.get("min_priority_score")                       # optional absolute score cut-off
    max_total = cfg.get("max_structures")                           # optional hard cap on primary structures
    min_score = float(min_score) if min_score is not None else None
    max_total = int(max_total) if max_total else None

    # per activity + local cell: keep only the best level of slope / catchment / fetch / rainfall / foundation ...
    primary_candidates = _apply_preferences(
        primary_candidates, lambda it: it[4][0], lambda it: (it[1], it[2]), lambda it: it[3],
        cell_km, min_keep, specs)
    shaft_candidates = _apply_preferences(
        shaft_candidates, lambda it: it[4][0], lambda it: (it[1], it[2]), lambda it: it[3],
        cell_km, min_keep, specs)
    area_deferred = _apply_preferences(
        area_deferred, lambda it: it[1],
        lambda it: (it[2].get("Longitude"), it[2].get("Latitude")), lambda it: it[2],
        cell_km, min_keep, specs)

    act_grids = {}

    def _select_by_priority(cands, grid, spacing_m, pct):
        cands.sort(key=lambda item: item[0], reverse=True)
        spaced = []
        for item in cands:
            if min_score is not None and item[0] < min_score:
                continue
            act_sp = max(spacing_m, type_spacing.get(item[4][0], 0.0))
            if _can_place_spaced(grid, item[1], item[2], spacing_m, register=False) and \
               _can_place_spaced(act_grids.setdefault(item[4][0], {}), item[1], item[2], act_sp):
                _can_place_spaced(grid, item[1], item[2], spacing_m)
                spaced.append(item)
        by_act = {}
        for item in spaced:
            by_act.setdefault(item[4][0], []).append(item)
        kept = []
        for act, lst in by_act.items():
            n_keep = max(1, math.ceil(len(lst) * pct / 100.0))   # lst already sorted high -> low
            kept.extend(lst[:n_keep])
        kept.sort(key=lambda item: item[0], reverse=True)
        return kept

    selected = _select_by_priority(primary_candidates, global_primary_grid, min_spacing_m, top_pct)
    selected_shafts = _select_by_priority(shaft_candidates, shaft_grid, max(1000.0, min_spacing_m), shaft_top_pct)
    combined = sorted(selected + selected_shafts, key=lambda item: item[0], reverse=True)
    if max_total:
        combined = combined[:max_total]

    n_sel = len(combined)
    for rank, (sc, lon, lat, props, bump_tuple) in enumerate(combined, start=1):
        props["Priority_Rank"] = rank
        frac = rank / max(1, n_sel)
        props["Priority_Class"] = "High" if frac <= 1 / 3 else ("Medium" if frac <= 2 / 3 else "Low")
        _emit_point(out_features, lon, lat, props)
        _bump(bump_tuple[0], bump_tuple[1], bump_tuple[2], bump_tuple[3], bump_tuple[4], 1, 1)

        # S.No 26: Piezometer on the D/S side of each recommended Percolation Tank (optional, "Other Departments")
        if include_piezometer and bump_tuple[0] == "Percolation Tank" and id(props) in ds_points:
            plon, plat = ds_points[id(props)]
            pz = _build_annexure_props("Other Departments", "Other", "Piezometer", "", "Point", plon, plat, "PrimaryStructure", is_uav=is_uav)
            _emit_point(out_features, plon, plat, pz)
            _bump("Piezometer", "", "Other Departments", "Other", "Point", 1, 1)

    # Line / polygon / production activities
    by_act_area = {}
    for it in area_deferred:
        by_act_area.setdefault(it[1], []).append(it)
    for act, lst in by_act_area.items():
        lst.sort(key=lambda it: it[0], reverse=True)
        lst = [it for it in lst if min_score is None or it[0] >= min_score]
        n_keep = max(1, math.ceil(len(lst) * top_pct / 100.0)) if lst else 0
        for k, (sc, _a, bp, run) in enumerate(lst[:n_keep], start=1):
            frac = k / max(1, n_keep)
            bp["Priority_Class"] = "High" if frac <= 1 / 3 else ("Medium" if frac <= 2 / 3 else "Low")
            run()

    # Populate Khasara_No, Name_of_Farmer, and Run_Off uniformly across all emitted features
    for feat in out_features:
        f_props = feat.get("properties") or {}
        flon = f_props.get("Longitude")
        flat = f_props.get("Latitude")
        if khasara_grid is not None and flon is not None and flat is not None:
            k_no, f_name = _lookup_khasara(khasara_grid, flon, flat)
            if f_props.get("Khasara_No") is None and k_no is not None:
                f_props["Khasara_No"] = k_no
            if f_props.get("Name_of_Farmer") is None and f_name is not None:
                f_props["Name_of_Farmer"] = f_name
        if f_props.get("Run_Off") is None and annual_rainfall_mm is not None:
            ro = _estimate_runoff_cum(f_props.get("Catchment_Area_Ha"), annual_rainfall_mm)
            if ro is not None:
                f_props["Run_Off"] = ro

    report_progress(92, "Writing recommended structures GeoJSON...")
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    fc = {"type": "FeatureCollection", "features": out_features}
    with open(out_path, "w", encoding="utf-8") as f:
        json.dump(fc, f, separators=(",", ":"))

    summary_list = [
        {
            "ActivityName": k[0],
            "ShortName": k[1],
            "Category": k[2],
            "SubCategory": k[3],
            "Symbol": k[4],
            "FeatureCount": v["FeatureCount"],
            "PointCount": v["PointCount"],
        }
        for k, v in summary_counts.items()
    ]

    report_progress(100, "Recharge recommendation complete.")
    report_result(True, {
        "output_path": out_path,
        "total_features": len(out_features),
        "summary": summary_list
    }, f"Generated {len(out_features)} recharge structure features.")
