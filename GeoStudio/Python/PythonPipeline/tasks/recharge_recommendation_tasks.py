# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Layer-Based Artificial Recharge Recommendation
Evaluates Artificial recharge rules.xlsx (Sheet1: QUERIES) and Annexure-1
output representations (Point, Line + spaced Point, Polygon 1-5 Ha + Point)
directly from GIS input layers (DEM, Slope, Streams, Catchment, LULC, etc.).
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
    if any(k in s for k in ("arable", "agri", "crop", "farm", "cultivat")):
        return "Arable"
    if any(k in s for k in ("junction",)):
        return "Junction"
    return "Non Arable"


def _load_vector_wgs84(path):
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


def _build_annexure_props(
    category, sub_category, activity_name, short_name, symbol,
    lon, lat, feature_role, catchment_ha=None, elev_diff=None,
    flow_len_m=None, struct_len_m=None, width=None, height_m=None,
    submergence=None, storage=None, farmer_name=None, khasara_no=None,
    is_uav=True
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
        "Run_Off": None,
        "Length_of_Flow_M": round(flow_len_m, 1) if flow_len_m is not None else None,
        "Fetch_Length_M": None,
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
    is_uav = bool(cfg.get("is_uav_project", True))

    out_path = args.output
    if not out_path:
        base_dir = os.path.dirname(dem_path or streams_path or lulc_path or ".")
        out_path = os.path.join(base_dir, "recommended_recharge_structures.geojson")

    dem_ds, dem_inv, dem_ct = _open_raster_sampler(dem_path)
    slope_ds, slope_inv, slope_ct = _open_raster_sampler(slope_path)

    existing_pts = []
    for g, _ in _load_vector_wgs84(existing_path):
        if g.get("type") == "Point":
            existing_pts.append(g["coordinates"][:2])

    khasara_polys = _load_vector_wgs84(khasara_path)
    out_features = []
    summary_counts = {}

    def _bump(activity, short_name, cat, sub_cat, symbol, feat_inc=1, pt_inc=0):
        key = (activity, short_name, cat, sub_cat, symbol)
        if key not in summary_counts:
            summary_counts[key] = {"FeatureCount": 0, "PointCount": 0}
        summary_counts[key]["FeatureCount"] += feat_inc
        summary_counts[key]["PointCount"] += pt_inc

    # 1. Evaluate Drainage / Stream Network Layer
    report_progress(30, "Evaluating drainage network rules...")
    streams = _load_vector_wgs84(streams_path)
    for g, props in streams:
        gtype = g.get("type")
        coords = g.get("coordinates", []) if gtype == "LineString" else (g.get("coordinates", [[]])[0] if gtype == "MultiLineString" else [])
        if len(coords) < 2:
            continue

        order_raw = props.get("ORDER") or props.get("order") or props.get("stream_order") or props.get("STRAHLER") or 1
        try:
            order = int(order_raw)
        except Exception:
            order = 1

        catch_ha = float(props.get("catchment_ha") or props.get("AREA_HA") or (15.0 if order <= 2 else (65.0 if order == 3 else 150.0)))
        flow_len = _linestring_length_m(coords)
        mid = coords[len(coords) // 2]
        lon, lat = mid[0], mid[1]

        slope_pct = _sample_raster_at_lonlat(slope_ds, slope_inv, slope_ct, lon, lat)
        if slope_pct is None:
            slope_pct = 2.5 if order >= 3 else 4.0

        z_start = _sample_raster_at_lonlat(dem_ds, dem_inv, dem_ct, coords[0][0], coords[0][1])
        z_end = _sample_raster_at_lonlat(dem_ds, dem_inv, dem_ct, coords[-1][0], coords[-1][1])
        elev_diff = abs(z_start - z_end) if (z_start is not None and z_end is not None) else None

        near_existing = any(_haversine_meters(lon, lat, ex[0], ex[1]) <= 50.0 for ex in existing_pts)

        # Apply Sheet1 drainage rules
        if order in (1, 2) and slope_pct <= 6.0 and catch_ha <= 20.0:
            sym = "Point"
            p = _build_annexure_props("Non Arable", "Water Harvesting", "Mini Percolation Tank", "MPT", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, min(100.0, flow_len), "UAV", 3, is_uav=is_uav)
            _emit_point(out_features, lon, lat, p)
            _bump("Mini Percolation Tank", "MPT", "Non Arable", "Water Harvesting", sym, 1, 1)
        elif order in (1, 2) and 2.0 <= slope_pct <= 5.0 and 20.0 <= catch_ha <= 25.0:
            sym = "Point"
            p = _build_annexure_props("DLT", "Conservation-DLT", "Gabion Structure", "", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav)
            _emit_point(out_features, lon, lat, p)
            _bump("Gabion Structure", "", "DLT", "Conservation-DLT", sym, 1, 1)
        elif order in (1, 2) and slope_pct > 6.0:
            sym = "Point"
            p = _build_annexure_props("DLT", "Conservation-DLT", "LSCD", "LSCD", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav)
            if elev_diff is not None:
                p["Recommended_Count"] = max(1, round(elev_diff * 7.75))
            _emit_point(out_features, lon, lat, p)
            _bump("LSCD", "LSCD", "DLT", "Conservation-DLT", sym, 1, 1)
        elif order in (3, 4) and catch_ha <= 100.0 and 2.0 <= slope_pct <= 3.0 and not near_existing:
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Pakka Checkdam", "PCD", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", 1, is_uav=is_uav)
            _emit_point(out_features, lon, lat, p)
            _bump("Pakka Checkdam", "PCD", "DLT", "WHS", sym, 1, 1)
        elif order >= 4 and catch_ha > 100.0 and 2.0 <= slope_pct <= 3.0 and not near_existing:
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Anicut", "PCD", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", 1.5, is_uav=is_uav)
            _emit_point(out_features, lon, lat, p)
            _bump("Anicut", "PCD", "DLT", "WHS", sym, 1, 1)
        elif order in (2, 3) and catch_ha >= 500.0:
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Micro Storage Tank", "MST", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", "3.40-16", is_uav=is_uav)
            _emit_point(out_features, lon, lat, p)
            _bump("Micro Storage Tank", "MST", "DLT", "WHS", sym, 1, 1)
        elif slope_pct <= 2.0 and order <= 2:
            sym = "Point"
            p = _build_annexure_props("DLT", "Conservation-DLT", "Sub Surface Barrier", "", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav)
            _emit_point(out_features, lon, lat, p)
            _bump("Sub Surface Barrier", "", "DLT", "Conservation-DLT", sym, 1, 1)

    # 2. Evaluate LULC / Catchment Polygons
    report_progress(65, "Evaluating LULC & slope rules for Polygon, Line, and Point structures...")
    area_source = _load_vector_wgs84(lulc_path) or _load_vector_wgs84(catchment_path)
    for g, props in area_source:
        gtype = g.get("type")
        if gtype == "Polygon":
            rings = [g["coordinates"][0]]
        elif gtype == "MultiPolygon":
            rings = [poly[0] for poly in g["coordinates"]]
        else:
            continue

        land_raw = props.get("CLASS") or props.get("LULC") or props.get("land_use") or props.get("Category") or "Non Arable"
        land_cat = _normalize_land_category(land_raw)

        for ring in rings:
            area_ha = _ring_area_ha(ring)
            if area_ha < 0.2:
                continue
            cx, cy = _centroid_of_ring(ring)
            slope_pct = _sample_raster_at_lonlat(slope_ds, slope_inv, slope_ct, cx, cy)
            if slope_pct is None:
                slope_pct = 3.0

            if land_cat in ("Non Arable", "Forest") and 6.0 <= slope_pct <= 20.0:
                sym = "Polygon 01-05 Ha & 01 Point Per Polygon"
                bp = _build_annexure_props("Non Arable", "Conservation", "Staggered Trench", "SGT", sym, cx, cy, "PolygonArea", area_ha, is_uav=is_uav)
                n_pts = _emit_polygon_and_point(out_features, ring, bp)
                _bump("Staggered Trench", "SGT", "Non Arable", "Conservation", sym, n_pts, n_pts)
            elif land_cat == "Non Arable" and slope_pct <= 6.0 and area_ha <= 20.0:
                sym = "Polygon 01-05 Ha & 01 Point Per Polygon"
                bp = _build_annexure_props("Non Arable", "Conservation", "Contour Continuous Trench (CCT)", "CCT", sym, cx, cy, "PolygonArea", area_ha, is_uav=is_uav)
                n_pts = _emit_polygon_and_point(out_features, ring, bp)
                _bump("Contour Continuous Trench (CCT)", "CCT", "Non Arable", "Conservation", sym, n_pts, n_pts)
            elif land_cat == "Junction" and slope_pct <= 3.0:
                sym = "Line & 01 Point for Max. Per 1100 Mtr"
                bp = _build_annexure_props("Non Arable", "Conservation", "Deep CCT", "DCCT", sym, cx, cy, "LineStructure", area_ha, struct_len_m=_linestring_length_m(ring), is_uav=is_uav)
                n_pts = _emit_line_and_points(out_features, ring, 1100.0, bp)
                _bump("Deep CCT", "DCCT", "Non Arable", "Conservation", sym, 1 + n_pts, n_pts)
            elif land_cat == "Arable" and slope_pct <= 6.0:
                sym = "Line & 01 Point for Max. Per 500 Mtr"
                bp = _build_annexure_props("Arable", "Moisture Conservation", "Field Bunding", "FB", sym, cx, cy, "LineStructure", area_ha, struct_len_m=_linestring_length_m(ring), is_uav=is_uav)
                n_pts = _emit_line_and_points(out_features, ring, 500.0, bp)
                _bump("Field Bunding", "FB", "Arable", "Moisture Conservation", sym, 1 + n_pts, n_pts)
                if slope_pct <= 3.0:
                    fp_sym = "Point"
                    fp = _build_annexure_props("Arable", "Water Harvesting", "Farm Pond / Khet Talai", "FP", fp_sym, cx, cy, "PrimaryStructure", area_ha, struct_len_m=20.0, width=20.0, height_m=3.0, submergence=400, storage=1200, is_uav=is_uav)
                    _emit_point(out_features, cx, cy, fp)
                    _bump("Farm Pond / Khet Talai", "FP", "Arable", "Water Harvesting", fp_sym, 1, 1)
            elif land_cat in ("Forest", "Pasture") and area_ha >= 5.0:
                act = "Afforestation" if land_cat == "Forest" else "Pasture Development"
                sym = "01 Point Max. 05 Ha."
                tiles = _subdivide_polygon_to_max_ha(ring, max_ha=5.0)
                for _, centroid, sub_ha in tiles:
                    p = _build_annexure_props("Non Arable", "Production Activity", act, "", sym, centroid[0], centroid[1], "PrimaryStructure", sub_ha, is_uav=is_uav)
                    _emit_point(out_features, centroid[0], centroid[1], p)
                _bump(act, "", "Non Arable", "Production Activity", sym, len(tiles), len(tiles))

    report_progress(92, "Writing recommended structures GeoJSON...")
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    fc = {"type": "FeatureCollection", "features": out_features}
    with open(out_path, "w", encoding="utf-8") as f:
        json.dump(fc, f, indent=2)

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
