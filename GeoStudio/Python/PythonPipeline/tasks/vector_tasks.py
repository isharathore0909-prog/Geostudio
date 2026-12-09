# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Vector Geoprocessing Tasks
Executes Shapely & OGR vector geometric operations:
buffer, convex hull, centroids, dissolve, Voronoi/Thiessen diagrams, vector clipping,
and launches the standalone PyQt Transpose Fields dialog.
"""

import os
import sys
import json

from common import report_progress, report_result


def task_transpose_fields(args):
    """Launches standalone Transpose / Pivot Fields tool dialog."""
    report_progress(10, "Initializing Transpose Fields tool...")
    from PyQt5.QtWidgets import QApplication
    from ui.dialogs.transpose_fields_dialog import TransposeFieldsDialog

    app = QApplication.instance() or QApplication([sys.argv[0]])
    dlg = TransposeFieldsDialog()
    dlg.show()
    report_progress(100, "Transpose Fields tool active")
    app.exec_()


def task_vector_geoprocessing(args):
    """High-throughput vector geoprocessing via Shapely & OGR:
    buffer, convex_hull, centroids, dissolve, voronoi, clip.
    """
    mode = (args.mode or "buffer").lower()
    report_progress(10, f"Initializing Vector {mode.capitalize()}...")
    from osgeo import ogr, osr
    import shapely
    import shapely.geometry
    import shapely.ops
    ogr.UseExceptions()

    in_file = args.input
    if not in_file or not os.path.exists(in_file):
        raise ValueError(f"Input vector file not found: {in_file}")

    out_file = args.output
    if not out_file:
        base, ext = os.path.splitext(in_file)
        out_file = f"{base}_{mode}.geojson"

    os.makedirs(os.path.dirname(os.path.abspath(out_file)), exist_ok=True)

    in_ds = ogr.Open(in_file)
    in_layer = in_ds.GetLayer(0)
    in_srs = in_layer.GetSpatialRef()
    is_geographic = in_srs.IsGeographic() if in_srs else False

    features_data = []
    geometries = []

    report_progress(20, "Reading vector geometries...")
    for feat in in_layer:
        geom_ref = feat.GetGeometryRef()
        if not geom_ref:
            continue
        geom_json = json.loads(geom_ref.ExportToJson())
        shp_geom = shapely.geometry.shape(geom_json)
        if not shp_geom.is_valid:
            shp_geom = shp_geom.buffer(0)

        props = {}
        for i in range(feat.GetFieldCount()):
            fld_defn = feat.GetFieldDefnRef(i)
            props[fld_defn.GetName()] = feat.GetField(i)

        features_data.append((shp_geom, props))
        geometries.append(shp_geom)

    out_features = []
    report_progress(40, f"Executing {mode} algorithm...")

    if mode == "buffer":
        dist = float(args.param1 or 100.0)
        segments = 16
        dissolve = False
        if args.param2:
            try:
                opts = json.loads(args.param2) if args.param2.startswith("{") else {}
                segments = int(opts.get("segments", 16))
                dissolve = bool(opts.get("dissolve", False))
            except Exception:
                pass

        effective_dist = dist
        if is_geographic and dist > 0.05:
            effective_dist = dist / 111320.0

        buffered_geoms = []
        for i, (geom, props) in enumerate(features_data):
            b_geom = geom.buffer(effective_dist, quad_segs=segments)
            buffered_geoms.append(b_geom)
            if not dissolve:
                out_features.append({
                    "type": "Feature",
                    "geometry": shapely.geometry.mapping(b_geom),
                    "properties": dict(props, buffer_distance=dist)
                })

        if dissolve and buffered_geoms:
            dissolved = shapely.ops.unary_union(buffered_geoms)
            if dissolved.geom_type == "Polygon":
                dissolved_list = [dissolved]
            elif dissolved.geom_type == "MultiPolygon":
                dissolved_list = list(dissolved.geoms)
            else:
                dissolved_list = [dissolved]
            for poly in dissolved_list:
                out_features.append({
                    "type": "Feature",
                    "geometry": shapely.geometry.mapping(poly),
                    "properties": {"buffer_distance": dist, "dissolved": True}
                })

    elif mode == "convex_hull":
        target = (args.param1 or "all").lower()
        if target == "per_feature":
            for geom, props in features_data:
                hull = geom.convex_hull
                out_features.append({
                    "type": "Feature",
                    "geometry": shapely.geometry.mapping(hull),
                    "properties": dict(props, is_convex_hull=True)
                })
        else:
            union_all = shapely.ops.unary_union(geometries)
            hull = union_all.convex_hull
            out_features.append({
                "type": "Feature",
                "geometry": shapely.geometry.mapping(hull),
                "properties": {"name": "Convex Hull", "feature_count": len(geometries)}
            })

    elif mode == "centroids":
        for geom, props in features_data:
            centroid = geom.centroid
            out_features.append({
                "type": "Feature",
                "geometry": shapely.geometry.mapping(centroid),
                "properties": dict(props, centroid_x=round(centroid.x, 6), centroid_y=round(centroid.y, 6))
            })

    elif mode == "dissolve":
        dissolve_field = args.param1.strip() if args.param1 else ""
        if dissolve_field and dissolve_field.lower() != "all":
            from collections import defaultdict
            groups = defaultdict(list)
            for geom, props in features_data:
                key = str(props.get(dissolve_field, "Unknown"))
                groups[key].append(geom)

            for key, group_geoms in groups.items():
                dissolved = shapely.ops.unary_union(group_geoms)
                out_features.append({
                    "type": "Feature",
                    "geometry": shapely.geometry.mapping(dissolved),
                    "properties": {dissolve_field: key, "dissolved_count": len(group_geoms)}
                })
        else:
            dissolved = shapely.ops.unary_union(geometries)
            if dissolved.geom_type in ("Polygon", "MultiPolygon", "MultiLineString"):
                out_features.append({
                    "type": "Feature",
                    "geometry": shapely.geometry.mapping(dissolved),
                    "properties": {"name": "Dissolved Layer", "feature_count": len(geometries)}
                })
            else:
                out_features.append({
                    "type": "Feature",
                    "geometry": shapely.geometry.mapping(dissolved),
                    "properties": {"name": "Dissolved Layer"}
                })

    elif mode == "voronoi":
        all_pts = []
        for geom in geometries:
            if geom.geom_type == "Point":
                all_pts.append(geom)
            elif geom.geom_type == "MultiPoint":
                all_pts.extend(geom.geoms)
            elif hasattr(geom, 'coords'):
                for coord in geom.coords:
                    all_pts.append(shapely.geometry.Point(coord[0], coord[1]))
            elif hasattr(geom, 'exterior') and geom.exterior:
                for coord in geom.exterior.coords:
                    all_pts.append(shapely.geometry.Point(coord[0], coord[1]))

        if len(all_pts) < 3:
            raise ValueError("Voronoi requires at least 3 points to construct polygons.")

        mp = shapely.geometry.MultiPoint(all_pts)
        vor = shapely.ops.voronoi_diagram(mp)
        env = mp.envelope.buffer(0.05 if is_geographic else 200)
        for i, poly in enumerate(vor.geoms):
            clipped_cell = poly.intersection(env)
            if not clipped_cell.is_empty:
                out_features.append({
                    "type": "Feature",
                    "geometry": shapely.geometry.mapping(clipped_cell),
                    "properties": {"voronoi_id": i + 1}
                })

    elif mode == "clip":
        mask_file = args.param1
        if not mask_file or not os.path.exists(mask_file):
            raise ValueError(f"Clipping mask vector layer not found: {mask_file}")
        mask_ds = ogr.Open(mask_file)
        mask_layer = mask_ds.GetLayer(0)
        mask_geoms = []
        for feat in mask_layer:
            g_ref = feat.GetGeometryRef()
            if g_ref:
                m_shp = shapely.geometry.shape(json.loads(g_ref.ExportToJson()))
                if not m_shp.is_valid:
                    m_shp = m_shp.buffer(0)
                mask_geoms.append(m_shp)
        mask_union = shapely.ops.unary_union(mask_geoms)

        for geom, props in features_data:
            if geom.intersects(mask_union):
                clipped_geom = geom.intersection(mask_union)
                if not clipped_geom.is_empty:
                    out_features.append({
                        "type": "Feature",
                        "geometry": shapely.geometry.mapping(clipped_geom),
                        "properties": props
                    })

    elif mode in ("intersect", "union", "difference"):
        overlay_file = args.param1
        if not overlay_file or not os.path.exists(overlay_file):
            raise ValueError(f"Overlay vector layer not found: {overlay_file}")
        ov_ds = ogr.Open(overlay_file)
        ov_layer = ov_ds.GetLayer(0)
        overlay_data = []
        for feat in ov_layer:
            g_ref = feat.GetGeometryRef()
            if not g_ref:
                continue
            ov_shp = shapely.geometry.shape(json.loads(g_ref.ExportToJson()))
            if not ov_shp.is_valid:
                ov_shp = ov_shp.buffer(0)
            ov_props = {ov_layer.GetLayerDefn().GetFieldDefn(i).GetName(): feat.GetField(i) for i in range(feat.GetFieldCount())}
            overlay_data.append((ov_shp, ov_props))

        if mode == "intersect":
            for geom, props in features_data:
                for ov_geom, ov_props in overlay_data:
                    if geom.intersects(ov_geom):
                        inter = geom.intersection(ov_geom)
                        if not inter.is_empty:
                            merged_props = dict(props)
                            for k, v in ov_props.items():
                                merged_props[k if k not in merged_props else f"ov_{k}"] = v
                            out_features.append({
                                "type": "Feature",
                                "geometry": shapely.geometry.mapping(inter),
                                "properties": merged_props
                            })
        elif mode == "difference":
            ov_union = shapely.ops.unary_union([g for g, _ in overlay_data]) if overlay_data else None
            for geom, props in features_data:
                diff = geom.difference(ov_union) if ov_union is not None else geom
                if not diff.is_empty:
                    out_features.append({
                        "type": "Feature",
                        "geometry": shapely.geometry.mapping(diff),
                        "properties": props
                    })
        elif mode == "union":
            ov_union = shapely.ops.unary_union([g for g, _ in overlay_data]) if overlay_data else None
            in_union = shapely.ops.unary_union(geometries) if geometries else None
            for geom, props in features_data:
                for ov_geom, ov_props in overlay_data:
                    if geom.intersects(ov_geom):
                        inter = geom.intersection(ov_geom)
                        if not inter.is_empty:
                            merged = dict(props)
                            for k, v in ov_props.items():
                                merged[k if k not in merged else f"ov_{k}"] = v
                            out_features.append({"type": "Feature", "geometry": shapely.geometry.mapping(inter), "properties": merged})
                rem = geom.difference(ov_union) if ov_union is not None else geom
                if not rem.is_empty:
                    out_features.append({"type": "Feature", "geometry": shapely.geometry.mapping(rem), "properties": props})
            for ov_geom, ov_props in overlay_data:
                rem = ov_geom.difference(in_union) if in_union is not None else ov_geom
                if not rem.is_empty:
                    out_features.append({"type": "Feature", "geometry": shapely.geometry.mapping(rem), "properties": ov_props})

    else:
        raise ValueError(f"Unknown geoprocessing mode: {mode}")

    report_progress(85, "Writing output GeoJSON...")
    geojson_doc = {
        "type": "FeatureCollection",
        "name": os.path.splitext(os.path.basename(out_file))[0],
        "crs": {
            "type": "name",
            "properties": {"name": "urn:ogc:def:crs:OGC:1.3:CRS84" if is_geographic else "EPSG:3857"}
        },
        "features": out_features
    }

    with open(out_file, "w", encoding="utf-8") as f:
        json.dump(geojson_doc, f, indent=2)

    report_progress(100, f"Completed {mode}: {len(out_features)} features created")
    report_result(True, {
        "output_file": out_file,
        "feature_count": len(out_features),
        "mode": mode
    })


def task_vector_io(args):
    """Vector & Table I/O operations: csv_import, export, reproject, merge."""
    mode = (args.mode or "export").lower()
    in_file = args.input
    if not in_file or not os.path.exists(in_file):
        raise ValueError(f"Input file not found: {in_file}")

    os.makedirs(os.path.dirname(os.path.abspath(args.output or in_file)), exist_ok=True)
    report_progress(15, f"Running Vector I/O ({mode})...")

    if mode == "csv_import":
        import csv
        opts = json.loads(args.param1) if (args.param1 and args.param1.strip().startswith("{")) else {}
        x_col = (opts.get("x_col") or "").strip()
        y_col = (opts.get("y_col") or "").strip()
        src_crs = (opts.get("crs") or "EPSG:4326").strip()

        out_file = args.output or (os.path.splitext(in_file)[0] + "_points.geojson")
        features = []
        with open(in_file, "r", encoding="utf-8-sig", newline="") as f:
            reader = csv.DictReader(f)
            if not reader.fieldnames:
                raise ValueError("CSV file has no header row.")
            fields_lower = {c.lower(): c for c in reader.fieldnames}
            if not x_col:
                for cand in ("lon", "lng", "longitude", "x", "easting", "long"):
                    if cand in fields_lower:
                        x_col = fields_lower[cand]
                        break
            if not y_col:
                for cand in ("lat", "latitude", "y", "northing"):
                    if cand in fields_lower:
                        y_col = fields_lower[cand]
                        break
            if not x_col or not y_col:
                raise ValueError(f"Could not detect X/Y columns in CSV headers: {reader.fieldnames}")

            for row in reader:
                try:
                    x = float(row[x_col])
                    y = float(row[y_col])
                except (TypeError, ValueError, KeyError):
                    continue
                props = {}
                for k, v in row.items():
                    if k is None:
                        continue
                    try:
                        props[k] = int(v) if (v and v.lstrip("-").isdigit()) else (float(v) if v and "." in v else v)
                    except ValueError:
                        props[k] = v
                features.append({
                    "type": "Feature",
                    "geometry": {"type": "Point", "coordinates": [x, y]},
                    "properties": props
                })

        doc = {
            "type": "FeatureCollection",
            "name": os.path.splitext(os.path.basename(out_file))[0],
            "crs": {"type": "name", "properties": {"name": src_crs}},
            "features": features
        }
        with open(out_file, "w", encoding="utf-8") as f:
            json.dump(doc, f, indent=2)
        report_progress(100, f"Imported {len(features)} CSV point features")
        report_result(True, {"output_file": out_file, "feature_count": len(features), "mode": mode})
        return

    from osgeo import gdal, ogr
    gdal.UseExceptions()
    ogr.UseExceptions()

    if mode in ("export", "reproject"):
        target_crs = (args.param1 or "").strip()
        if mode == "reproject" and not target_crs:
            target_crs = "EPSG:4326"
        out_file = args.output or (os.path.splitext(in_file)[0] + f"_{mode}.geojson")
        ext = os.path.splitext(out_file)[1].lower()
        fmt = {
            ".geojson": "GeoJSON",
            ".json": "GeoJSON",
            ".shp": "ESRI Shapefile",
            ".gpkg": "GPKG",
            ".kml": "KML",
            ".csv": "CSV",
        }.get(ext, "GeoJSON")

        kwargs = {"format": fmt}
        if target_crs:
            kwargs["dstSRS"] = target_crs
            kwargs["reproject"] = True
        report_progress(50, f"Translating vector to {fmt}...")
        out_ds = gdal.VectorTranslate(out_file, in_file, **kwargs)
        if out_ds is None:
            raise RuntimeError(f"VectorTranslate failed for {in_file}")
        out_ds = None
        report_progress(100, f"Vector {mode} completed")
        report_result(True, {"output_file": out_file, "mode": mode})
        return

    if mode == "merge":
        extra_raw = (args.param1 or "").strip()
        if extra_raw.startswith("["):
            extra_files = json.loads(extra_raw)
        else:
            extra_files = [p.strip() for p in extra_raw.split(";") if p.strip()]
        all_files = [in_file] + [p for p in extra_files if os.path.exists(p)]
        if len(all_files) < 2:
            raise ValueError("Merge requires at least two valid vector files.")

        out_file = args.output or (os.path.splitext(in_file)[0] + "_merged.geojson")
        merged_features = []
        for idx, path in enumerate(all_files):
            ds = ogr.Open(path)
            lyr = ds.GetLayer(0)
            defn = lyr.GetLayerDefn()
            for feat in lyr:
                g_ref = feat.GetGeometryRef()
                if not g_ref:
                    continue
                props = {defn.GetFieldDefn(i).GetName(): feat.GetField(i) for i in range(feat.GetFieldCount())}
                props["_source_layer"] = os.path.basename(path)
                merged_features.append({
                    "type": "Feature",
                    "geometry": json.loads(g_ref.ExportToJson()),
                    "properties": props
                })
            report_progress(int(20 + 70 * (idx + 1) / len(all_files)), f"Merged {os.path.basename(path)}")

        doc = {
            "type": "FeatureCollection",
            "name": os.path.splitext(os.path.basename(out_file))[0],
            "features": merged_features
        }
        with open(out_file, "w", encoding="utf-8") as f:
            json.dump(doc, f, indent=2)
        report_progress(100, f"Merged {len(merged_features)} features from {len(all_files)} layers")
        report_result(True, {"output_file": out_file, "feature_count": len(merged_features), "mode": mode})
        return

    raise ValueError(f"Unknown vector_io mode: {mode}")
