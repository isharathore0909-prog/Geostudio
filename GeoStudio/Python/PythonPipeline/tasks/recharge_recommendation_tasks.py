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


def _can_place_spaced(grid, lon, lat, min_dist_m=500.0):
    """Returns True and registers (lon, lat) if no existing point in grid is within min_dist_m."""
    gx, gy = int(math.floor(lon * 100)), int(math.floor(lat * 100))
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for px, py in grid.get((gx + dx, gy + dy), ()):
                if _haversine_meters(lon, lat, px, py) < min_dist_m:
                    return False
    grid.setdefault((gx, gy), []).append((lon, lat))
    return True


def _extract_waterbody_points_from_raster(lulc_path, min_area_ha=0.5):
    """Extracts connected Existing Water Body (codes 80,82,90,91) patches from LULC raster in WGS84."""
    if not _is_raster_path(lulc_path) or not os.path.exists(lulc_path):
        return []
    try:
        from osgeo import gdal, ogr, osr
        ds = gdal.Open(lulc_path)
        if ds is None:
            return []
        arr = ds.GetRasterBand(1).ReadAsArray()
        mask = np.isin(arr, [80, 82, 90, 91]).astype(np.uint8)
        if not np.any(mask):
            return []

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
        vlyr = vds.CreateLayer("wb", srs, ogr.wkbPolygon)
        vlyr.CreateField(ogr.FieldDefn("val", ogr.OFTInteger))
        gdal.Polygonize(mb, mb, vlyr, 0)

        wgs84 = osr.SpatialReference()
        wgs84.ImportFromEPSG(4326)
        wgs84.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
        ct = osr.CoordinateTransformation(srs, wgs84) if (ds.GetProjection() and not srs.IsSame(wgs84)) else None

        gt = ds.GetGeoTransform()
        px_area_ha = abs(gt[1] * gt[5]) / 10000.0
        pts = []
        for feat in vlyr:
            if feat.GetField("val") != 1:
                continue
            g = feat.GetGeometryRef()
            if g is None:
                continue
            area_ha = g.GetArea() / 10000.0 if (srs and srs.IsProjected()) else px_area_ha
            if area_ha < min_area_ha:
                continue
            gc = g.Clone()
            if ct is not None:
                gc.Transform(ct)
            c = gc.Centroid()
            pts.append((c.GetX(), c.GetY(), area_ha))
        return pts
    except Exception:
        return []


def _extract_dem_depressions(dem_path, filled_dem_path, min_depth_m=0.5, min_area_ha=0.25):
    """Finds natural topographic depressions (filled_dem - raw_dem >= min_depth_m) for Talai siting."""
    if not dem_path or not filled_dem_path or not os.path.exists(dem_path) or not os.path.exists(filled_dem_path):
        return []
    try:
        from osgeo import gdal, ogr, osr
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

        mem_drv = gdal.GetDriverByName("MEM")
        mds = mem_drv.Create("", raw_ds.RasterXSize, raw_ds.RasterYSize, 1, gdal.GDT_Byte)
        mds.SetGeoTransform(raw_ds.GetGeoTransform())
        mds.SetProjection(raw_ds.GetProjection())
        mb = mds.GetRasterBand(1)
        mb.WriteArray(mask)

        vdrv = ogr.GetDriverByName("MEM")
        vds = vdrv.CreateDataSource("")
        srs = osr.SpatialReference()
        if raw_ds.GetProjection():
            srs.ImportFromWkt(raw_ds.GetProjection())
            srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
        vlyr = vds.CreateLayer("dep", srs, ogr.wkbPolygon)
        vlyr.CreateField(ogr.FieldDefn("val", ogr.OFTInteger))
        gdal.Polygonize(mb, mb, vlyr, 0)

        wgs84 = osr.SpatialReference()
        wgs84.ImportFromEPSG(4326)
        wgs84.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
        ct = osr.CoordinateTransformation(srs, wgs84) if (raw_ds.GetProjection() and not srs.IsSame(wgs84)) else None

        out = []
        for feat in vlyr:
            if feat.GetField("val") != 1:
                continue
            g = feat.GetGeometryRef()
            if g is None:
                continue
            area_ha = g.GetArea() / 10000.0 if (srs and srs.IsProjected()) else 1.0
            if area_ha < min_area_ha:
                continue
            gc = g.Clone()
            if ct is not None:
                gc.Transform(ct)
            c = gc.Centroid()
            out.append((c.GetX(), c.GetY(), area_ha))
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
    """Builds a spatial grid index of aquifer polygons in WGS84 for fast lookup."""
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
                grid.setdefault((gx, gy), []).append((geom, aq_name))
    return grid


def _lookup_aquifer(grid, lon, lat):
    if not grid:
        return None
    from osgeo import ogr
    pt = ogr.Geometry(ogr.wkbPoint)
    pt.AddPoint(lon, lat)
    for geom, aq_name in grid.get((int(math.floor(lon * 10)), int(math.floor(lat * 10))), ()):
        if geom.Contains(pt):
            return aq_name
    return None


def _is_recharge_shaft_aquifer(aq_name):
    if not aq_name:
        return False
    s = aq_name.lower()
    return any(k in s for k in ("alluvium", "sand", "gravel", "sandstone", "schist", "gneiss", "phyllite", "limestone", "hard"))


def _is_rocky_aquifer(aq_name):
    if not aq_name:
        return False
    s = aq_name.lower()
    return any(k in s for k in ("schist", "gneiss", "limestone", "sandstone", "bgc", "hills", "quartzite", "granite"))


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

    study_bbox = _get_raster_bbox_wgs84(dem_ds) or _get_raster_bbox_wgs84(lulc_ds) or _get_raster_bbox_wgs84(slope_ds)
    whs_only = str(cfg.get("activity_filter") or "all").lower() == "whs_only"

    aquifer_grid = _build_aquifer_lookup(aquifer_path, bbox_wgs84=study_bbox) if aquifer_path else None
    canal_grid = _build_canal_grid(canals_path, bbox_wgs84=study_bbox) if canals_path else None

    existing_pts = []
    for g, _ in _load_vector_wgs84(existing_path):
        if g.get("type") == "Point":
            existing_pts.append(g["coordinates"][:2])

    khasara_polys = _load_vector_wgs84(khasara_path)
    out_features = []
    summary_counts = {}
    mpt_grid = {}
    pt_grid = {}
    nadi_grid = {}
    pond_grid = {}
    shaft_grid = {}
    checkdam_grid = {}
    ssb_grid = {}
    lscd_grid = {}
    whs_grid = {}
    gabion_grid = {}
    mst_grid = {}
    fp_grid = {}
    khadin_grid = {}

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

        order_raw = props.get("ORDER") or props.get("Order") or props.get("order") or props.get("stream_order") or props.get("STRAHLER") or props.get("StrahlerOrder") or 1
        try:
            order = int(order_raw)
        except Exception:
            order = 1

        catch_ha = float(props.get("catchment_ha") or props.get("AREA_HA") or props.get("Area_ha") or props.get("UpstreamArea_ha") or (15.0 if order <= 2 else (65.0 if order == 3 else 150.0)))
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
        if _near_canal(canal_grid, lon, lat, 50.0):
            continue
        aq_name = _lookup_aquifer(aquifer_grid, lon, lat)

        # Bank Stabilisation on high flow-accumulation drains (order >= 3 or flow_len >= 500 m)
        if not whs_only and (order >= 3 or flow_len >= 500.0) and slope_pct <= 5.0:
            bs_sym = "Line & 01 Point for Max. Per 600 Mtr"
            bp = _build_annexure_props("DLT", "Conservation-DLT", "Bank Stabilisation", "", bs_sym, lon, lat, "LineStructure", catch_ha, elev_diff, flow_len, flow_len, is_uav=is_uav)
            if aq_name:
                bp["Aquifer"] = aq_name
            n_bs = _emit_line_and_points(out_features, coords, 600.0, bp)
            _bump("Bank Stabilisation", "", "DLT", "Conservation-DLT", bs_sym, 1 + n_bs, n_bs)

        # Apply MJSY Sheet1 drainage rules (ordered from most specific / flattest to steeper)
        emitted_whs_for_shaft = False
        if slope_pct <= 2.0 and order <= 2 and _can_place_spaced(ssb_grid, lon, lat, 500.0):
            sym = "Point"
            p = _build_annexure_props("DLT", "Conservation-DLT", "Sub Surface Barrier", "", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav)
            if aq_name:
                p["Aquifer"] = aq_name
            _emit_point(out_features, lon, lat, p)
            _bump("Sub Surface Barrier", "", "DLT", "Conservation-DLT", sym, 1, 1)
        elif order in (1, 2) and 2.0 <= slope_pct <= 5.0 and 20.0 < catch_ha <= 50.0 and _can_place_spaced(gabion_grid, lon, lat, 500.0):
            sym = "Point"
            p = _build_annexure_props("DLT", "Conservation-DLT", "Gabion Structure", "", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav)
            _emit_point(out_features, lon, lat, p)
            _bump("Gabion Structure", "", "DLT", "Conservation-DLT", sym, 1, 1)
        elif order in (1, 2) and slope_pct <= 6.0 and catch_ha <= 20.0:
            has_explicit_catch = any(k in props for k in ("catchment_ha", "AREA_HA", "Area_ha", "UpstreamArea_ha"))
            mpt_catch_ok = (not has_explicit_catch) or (order == 1 and catch_ha <= 5.0) or (order == 2 and 10.0 <= catch_ha <= 20.0)
            if mpt_catch_ok and _can_place_spaced(mpt_grid, lon, lat, 500.0):
                sym = "Point"
                p = _build_annexure_props("Non Arable", "Water Harvesting", "Mini Percolation Tank", "MPT", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, min(100.0, flow_len), "UAV", 3, is_uav=is_uav)
                _emit_point(out_features, lon, lat, p)
                _bump("Mini Percolation Tank", "MPT", "Non Arable", "Water Harvesting", sym, 1, 1)
        elif order in (1, 2) and slope_pct > 6.0 and _can_place_spaced(lscd_grid, lon, lat, 500.0):
            sym = "Point"
            p = _build_annexure_props("DLT", "Conservation-DLT", "LSCD", "LSCD", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav)
            if elev_diff is not None:
                p["Recommended_Count"] = max(1, round(elev_diff * 0.75))
            _emit_point(out_features, lon, lat, p)
            _bump("LSCD", "LSCD", "DLT", "Conservation-DLT", sym, 1, 1)
        elif order in (3, 4) and catch_ha <= 100.0 and 2.0 <= slope_pct <= 3.0 and not near_existing and _can_place_spaced(checkdam_grid, lon, lat, 500.0):
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Pakka Checkdam", "PCD", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", 1, is_uav=is_uav)
            if annual_rainfall_mm is not None:
                p["Annual_Rainfall_mm"] = annual_rainfall_mm
            _emit_point(out_features, lon, lat, p)
            _bump("Pakka Checkdam", "PCD", "DLT", "WHS", sym, 1, 1)
        elif order >= 4 and catch_ha > 100.0 and 2.0 <= slope_pct <= 3.0 and not near_existing and _can_place_spaced(checkdam_grid, lon, lat, 500.0):
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Anicut", "PCD", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", 1.5, is_uav=is_uav)
            if aq_name:
                p["Aquifer"] = aq_name
                if _is_rocky_aquifer(aq_name):
                    p["Foundation"] = "Rocky"
            _emit_point(out_features, lon, lat, p)
            _bump("Anicut", "PCD", "DLT", "WHS", sym, 1, 1)
        elif order in (2, 3) and catch_ha >= 500.0 and _can_place_spaced(mst_grid, lon, lat, 500.0):
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Micro Storage Tank", "MST", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", "3.40-16", is_uav=is_uav)
            _emit_point(out_features, lon, lat, p)
            _bump("Micro Storage Tank", "MST", "DLT", "WHS", sym, 1, 1)
        elif catch_ha > 20.0 and slope_pct <= 6.0 and _can_place_spaced(pt_grid, lon, lat, 500.0):
            sym = "Point"
            p = _build_annexure_props("DLT", "WHS", "Percolation Tank", "PT", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", 3, is_uav=is_uav)
            _emit_point(out_features, lon, lat, p)
            _bump("Percolation Tank", "PT", "DLT", "WHS", sym, 1, 1)
            emitted_whs_for_shaft = True
        elif order in (2, 3) and _can_place_spaced(whs_grid, lon, lat, 500.0):
            sym = "Point"
            p = _build_annexure_props("Arable", "Water Harvesting", "Water Harvesting Structure", "WHS", sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, None, "UAV", 2, is_uav=is_uav)
            _emit_point(out_features, lon, lat, p)
            _bump("Water Harvesting Structure", "WHS", "Arable", "Water Harvesting", sym, 1, 1)

        if not existing_pts and emitted_whs_for_shaft and _is_recharge_shaft_aquifer(aq_name) and _can_place_spaced(shaft_grid, lon, lat, 1000.0):
            rs_sym = "Point"
            rs = _build_annexure_props("DLT", "Conservation-DLT", "Recharging Shaft Aquifer", "", rs_sym, lon, lat, "PrimaryStructure", catch_ha, elev_diff, flow_len, is_uav=is_uav)
            rs["Aquifer"] = aq_name
            _emit_point(out_features, lon, lat, rs)
            _bump("Recharging Shaft Aquifer", "", "DLT", "Conservation-DLT", rs_sym, 1, 1)

    # MJSY S.No 21: Recharge shaft near existing Hand Pumps / Borewells on valid aquifer
    for ex_lon, ex_lat in existing_pts:
        if _near_canal(canal_grid, ex_lon, ex_lat, 50.0):
            continue
        aq_ex = _lookup_aquifer(aquifer_grid, ex_lon, ex_lat)
        if not aquifer_grid or _is_recharge_shaft_aquifer(aq_ex):
            rs_sym = "Point"
            rs = _build_annexure_props("DLT", "Conservation-DLT", "Recharging Shaft Aquifer", "", rs_sym, ex_lon, ex_lat, "PrimaryStructure", is_uav=is_uav)
            if aq_ex:
                rs["Aquifer"] = aq_ex
            _emit_point(out_features, ex_lon, ex_lat, rs)
            _bump("Recharging Shaft Aquifer", "", "DLT", "Conservation-DLT", rs_sym, 1, 1)

    # 2. Evaluate LULC / Catchment Polygons (supports both vector and raster LULC)
    report_progress(65, "Evaluating LULC & slope rules for Polygon, Line, and Point structures...")
    if lulc_ds is not None:
        for wx, wy, w_ha in _extract_waterbody_points_from_raster(lulc_path, min_area_ha=0.5):
            if _near_canal(canal_grid, wx, wy, 50.0) or not _can_place_spaced(nadi_grid, wx, wy, 500.0):
                continue
            sym = "Point"
            p = _build_annexure_props("Non Arable", "Water Harvesting", "Nadi/WHS Deepening/De-Silting", "", sym, wx, wy, "PrimaryStructure", w_ha, None, None, None, "UAV", 2, is_uav=is_uav)
            aq_name = _lookup_aquifer(aquifer_grid, wx, wy)
            if aq_name:
                p["Aquifer"] = aq_name
            _emit_point(out_features, wx, wy, p)
            _bump("Nadi/WHS Deepening/De-Silting", "", "Non Arable", "Water Harvesting", sym, 1, 1)

    if filled_dem_path:
        for dx, dy, d_ha in _extract_dem_depressions(dem_path, filled_dem_path):
            if _near_canal(canal_grid, dx, dy, 50.0):
                continue
            slope_d = _sample_raster_at_lonlat(slope_ds, slope_inv, slope_ct, dx, dy)
            if slope_d is not None and slope_d > 3.0:
                continue
            if not _can_place_spaced(pond_grid, dx, dy, 500.0):
                continue
            sym = "Point"
            p = _build_annexure_props("Non Arable", "Water Harvesting", "Talai", "", sym, dx, dy, "PrimaryStructure", d_ha, None, None, None, "UAV", 2, is_uav=is_uav)
            aq_name = _lookup_aquifer(aquifer_grid, dx, dy)
            if aq_name:
                p["Aquifer"] = aq_name
            _emit_point(out_features, dx, dy, p)
            _bump("Talai", "", "Non Arable", "Water Harvesting", sym, 1, 1)

    area_source = ([] if lulc_ds is not None else _load_vector_wgs84(lulc_path)) or _load_vector_wgs84(catchment_path)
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
            if _near_canal(canal_grid, cx, cy, 50.0):
                continue
            slope_pct = _sample_raster_at_lonlat(slope_ds, slope_inv, slope_ct, cx, cy)
            if slope_pct is None:
                slope_pct = 3.0

            if land_cat == "Existing Water Body":
                if area_ha >= 0.5 and _can_place_spaced(nadi_grid, cx, cy, 500.0):
                    sym = "Point"
                    p = _build_annexure_props("Non Arable", "Water Harvesting", "Nadi/WHS Deepening/De-Silting", "", sym, cx, cy, "PrimaryStructure", area_ha, None, None, None, "UAV", 2, is_uav=is_uav)
                    _emit_point(out_features, cx, cy, p)
                    _bump("Nadi/WHS Deepening/De-Silting", "", "Non Arable", "Water Harvesting", sym, 1, 1)
            elif not whs_only and land_cat in ("Non Arable", "Forest") and 6.0 <= slope_pct <= 20.0:
                sym = "Polygon 01-05 Ha & 01 Point Per Polygon"
                bp = _build_annexure_props("Non Arable", "Conservation", "Staggered Trench", "SGT", sym, cx, cy, "PolygonArea", area_ha, struct_len_m=round(area_ha * 500.0, 1), is_uav=is_uav)
                n_pts = _emit_polygon_and_point(out_features, ring, bp)
                _bump("Staggered Trench", "SGT", "Non Arable", "Conservation", sym, n_pts, n_pts)
            elif land_cat == "Non Arable" and slope_pct <= 6.0 and area_ha <= 20.0:
                if not whs_only:
                    sym = "Polygon 01-05 Ha & 01 Point Per Polygon"
                    bp = _build_annexure_props("Non Arable", "Conservation", "Contour Continuous Trench (CCT)", "CCT", sym, cx, cy, "PolygonArea", area_ha, struct_len_m=round(area_ha * 600.0, 1), is_uav=is_uav)
                    n_pts = _emit_polygon_and_point(out_features, ring, bp)
                    _bump("Contour Continuous Trench (CCT)", "CCT", "Non Arable", "Conservation", sym, n_pts, n_pts)
                has_stream = (props.get("StreamId") is not None and props.get("StreamId") != 0)
                if not has_stream and slope_pct <= 3.0 and area_ha >= 2.0 and _can_place_spaced(pond_grid, cx, cy, 500.0):
                    sp_sym = "Point"
                    sp = _build_annexure_props("Non Arable", "Conservation", "Sunken Pond", "", sp_sym, cx, cy, "PrimaryStructure", area_ha, struct_len_m=20.0, width=20.0, height_m=4.0, is_uav=is_uav)
                    _emit_point(out_features, cx, cy, sp)
                    _bump("Sunken Pond", "", "Non Arable", "Conservation", sp_sym, 1, 1)
            elif land_cat == "Non Arable" and slope_pct <= 3.0 and area_ha > 20.0 and _can_place_spaced(pond_grid, cx, cy, 500.0):
                sym = "Point"
                p = _build_annexure_props("Non Arable", "Water Harvesting", "Johad", "", sym, cx, cy, "PrimaryStructure", area_ha, None, None, None, "UAV", is_uav=is_uav)
                _emit_point(out_features, cx, cy, p)
                _bump("Johad", "", "Non Arable", "Water Harvesting", sym, 1, 1)
            elif not whs_only and land_cat == "Junction" and slope_pct <= 3.0:
                sym = "Line & 01 Point for Max. Per 1100 Mtr"
                bp = _build_annexure_props("Non Arable", "Conservation", "Deep CCT", "DCCT", sym, cx, cy, "LineStructure", area_ha, struct_len_m=round(area_ha * 400.0, 1), is_uav=is_uav)
                n_pts = _emit_line_and_points(out_features, ring, 1100.0, bp)
                _bump("Deep CCT", "DCCT", "Non Arable", "Conservation", sym, 1 + n_pts, n_pts)
            elif land_cat == "Arable" and slope_pct <= 6.0:
                if not whs_only:
                    sym = "Line & 01 Point for Max. Per 500 Mtr"
                    bp = _build_annexure_props("Arable", "Moisture Conservation", "Field Bunding", "FB", sym, cx, cy, "LineStructure", area_ha, struct_len_m=round(area_ha * 120.0, 1), is_uav=is_uav)
                    n_pts = _emit_line_and_points(out_features, ring, 500.0, bp)
                    _bump("Field Bunding", "FB", "Arable", "Moisture Conservation", sym, 1 + n_pts, n_pts)
                    if 1.0 <= slope_pct <= 3.0:
                        prt_sym = "Line & 01 Point for Max. Per 600 Mtr"
                        prt = _build_annexure_props("Arable", "Moisture Conservation", "PRT", "PRT", prt_sym, cx, cy, "LineStructure", area_ha, struct_len_m=round(area_ha * 100.0, 1), is_uav=is_uav)
                        n_prt = _emit_line_and_points(out_features, ring, 600.0, prt)
                        _bump("PRT", "PRT", "Arable", "Moisture Conservation", prt_sym, 1 + n_prt, n_prt)
                if slope_pct <= 3.0 and _can_place_spaced(fp_grid, cx, cy, 500.0):
                    fp_sym = "Point"
                    fp = _build_annexure_props("Arable", "Water Harvesting", "Farm Pond / Khet Talai", "FP", fp_sym, cx, cy, "PrimaryStructure", area_ha, struct_len_m=20.0, width=20.0, height_m=3.0, submergence=400, storage=1200, is_uav=is_uav)
                    _emit_point(out_features, cx, cy, fp)
                    _bump("Farm Pond / Khet Talai", "FP", "Arable", "Water Harvesting", fp_sym, 1, 1)
                if slope_pct <= 2.0 and _linestring_length_m(ring) > 200.0 and _can_place_spaced(khadin_grid, cx, cy, 500.0):
                    kh_sym = "Point"
                    kh = _build_annexure_props("Arable", "Water Harvesting", "Khadin", "", kh_sym, cx, cy, "PrimaryStructure", area_ha, None, _linestring_length_m(ring), None, "UAV", 2, is_uav=is_uav)
                    _emit_point(out_features, cx, cy, kh)
                    _bump("Khadin", "", "Arable", "Water Harvesting", kh_sym, 1, 1)
            elif not whs_only and land_cat in ("Forest", "Pasture") and area_ha >= 5.0:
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
