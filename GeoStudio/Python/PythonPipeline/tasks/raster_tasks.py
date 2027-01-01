# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Raster Processing & Remote Sensing Tasks
Calculates Spectral Indices (NDVI, NDWI, EVI, NDBI, NBR, False-Color),
clips raster datasets using vector masks, and computes detailed statistics & histograms.
"""

import os
import json
import numpy as np

from common import report_progress, report_result, parse_json_param
from core.shared.raster_io import write_geotiff
from core.shared.geo_env import configure_gdal_environment


def task_satellite_index(args):
    """Calculates Spectral Indices: NDVI, EVI, NDWI, NDBI, NBR, and False Color Composite."""
    from osgeo import gdal
    gdal.UseExceptions()

    raster_path = args.input
    if not raster_path or not os.path.exists(raster_path):
        raise FileNotFoundError(f"Input raster not found: {raster_path}")

    index_name = (args.mode or args.param1 or "ndvi").upper().replace("-", "_").replace(" ", "_")
    out_path = args.output or os.path.splitext(raster_path)[0] + f"_{index_name}.tif"

    report_progress(15, f"Opening multispectral raster for {index_name}...")
    ds = gdal.Open(raster_path, gdal.GA_ReadOnly)
    band_count = ds.RasterCount
    if band_count < 1:
        raise ValueError(f"Raster dataset has no bands: {raster_path}")

    # Parse custom band mapping if provided in param2 as JSON
    band_map = {}
    if args.param2:
        try:
            band_map = json.loads(args.param2)
        except Exception:
            pass

    from core.shared.raster_io import align_shapes
    from tasks.spectral_helpers import find_sibling_band, read_band_array

    # Resolve individual band files if single-band raster or explicitly provided
    nir_file = band_map.get("nir_file") or (find_sibling_band(raster_path, ["B5", "B8", "B08", "5", "8"]) if band_count == 1 else None)
    red_file = band_map.get("red_file") or (find_sibling_band(raster_path, ["B4", "B04", "4"]) if band_count == 1 else None)
    green_file = band_map.get("green_file") or (find_sibling_band(raster_path, ["B3", "B03", "3"]) if band_count == 1 else None)
    blue_file = band_map.get("blue_file") or (find_sibling_band(raster_path, ["B2", "B02", "2"]) if band_count == 1 else None)
    swir1_file = band_map.get("swir1_file") or (find_sibling_band(raster_path, ["B6", "B11", "6"]) if band_count == 1 else None)
    swir2_file = band_map.get("swir2_file") or (find_sibling_band(raster_path, ["B7", "B12", "7"]) if band_count == 1 else None)

    if band_count == 1 and not nir_file and not red_file:
        raise ValueError(
            f"The selected raster '{os.path.basename(raster_path)}' contains only 1 band. "
            f"NDVI requires NIR and Red bands. Sibling band files (_B5/_B4) were not found in this folder."
        )

    # Defaults according to sensor preset or available band count
    nir_band = max(1, min(band_count, int(band_map.get("nir", 8 if band_count >= 8 else (5 if band_count >= 5 else 1)))))
    red_band = max(1, min(band_count, int(band_map.get("red", 4 if band_count >= 4 else (3 if band_count >= 3 else 1)))))
    green_band = max(1, min(band_count, int(band_map.get("green", 3 if band_count >= 3 else (2 if band_count >= 2 else 1)))))
    blue_band = max(1, min(band_count, int(band_map.get("blue", 2 if band_count >= 2 else 1))))
    swir1_band = max(1, min(band_count, int(band_map.get("swir1", 11 if band_count >= 11 else (6 if band_count >= 6 else 1)))))
    swir2_band = max(1, min(band_count, int(band_map.get("swir2", 12 if band_count >= 12 else (7 if band_count >= 7 else 1)))))

    # Reference dataset for dimensions and projection
    ref_file = nir_file or red_file or green_file or swir1_file or swir2_file or blue_file
    ref_ds = gdal.Open(ref_file, gdal.GA_ReadOnly) if ref_file else ds
    driver = gdal.GetDriverByName("GTiff")
    geo_xform = ref_ds.GetGeoTransform()
    proj_ref = ref_ds.GetProjection()
    x_size = ref_ds.RasterXSize
    y_size = ref_ds.RasterYSize
    if ref_ds != ds:
        ref_ds = None

    np.seterr(divide='ignore', invalid='ignore')

    if index_name in ("FALSE_COLOR", "FALSECOLOR", "COMPOSITE"):
        report_progress(35, "Generating False-Color Infrared Composite (NIR / Red / Green)...")
        arr_r = read_band_array(ds, nir_band, nir_file)
        report_progress(55, "Enhancing color contrast dynamics...")
        arr_g = read_band_array(ds, red_band, red_file)
        arr_b = read_band_array(ds, green_band, green_file)

        def stretch(arr):
            valid = arr[np.isfinite(arr)]
            if valid.size == 0:
                return np.zeros_like(arr, dtype=np.uint8)
            p2, p98 = np.percentile(valid, (2, 98))
            if p98 <= p2:
                p2, p98 = valid.min(), valid.max()
            if p98 <= p2:
                p98 = p2 + 1e-5
            scaled = (np.clip(arr, p2, p98) - p2) / (p98 - p2) * 255.0
            return np.nan_to_num(scaled, nan=0.0).astype(np.uint8)

        rgb_arr = np.stack([stretch(arr_r), stretch(arr_g), stretch(arr_b)], axis=0)
        write_geotiff(out_path, rgb_arr, geo_xform, proj_ref, dtype=gdal.GDT_Byte, compress="DEFLATE", tiled=False)
        ds = None

        report_progress(100, "False Color composite generated successfully")
        report_result(True, {"output_file": out_path, "index": index_name})
        return

    report_progress(40, f"Reading spectral bands for {index_name} calculation...")
    nir = read_band_array(ds, nir_band, nir_file)
    target_shape = nir.shape
    x_size, y_size = target_shape[1], target_shape[0]

    report_progress(65, f"Computing {index_name} formula...")
    if index_name == "NDVI":
        red = align_shapes(read_band_array(ds, red_band, red_file), target_shape)
        denom = nir + red
        denom[denom == 0] = 1e-6
        result = (nir - red) / denom
        result = np.clip(result, -1.0, 1.0)
    elif index_name in ("NDWI", "WATER"):
        green = align_shapes(read_band_array(ds, green_band, green_file), target_shape)
        denom = green + nir
        denom[denom == 0] = 1e-6
        result = (green - nir) / denom
        result = np.clip(result, -1.0, 1.0)
    elif index_name == "EVI":
        red = align_shapes(read_band_array(ds, red_band, red_file), target_shape)
        blue = align_shapes(read_band_array(ds, blue_band, blue_file), target_shape)
        denom = nir + 6.0 * red - 7.5 * blue + 1.0
        denom[denom == 0] = 1e-6
        result = 2.5 * (nir - red) / denom
        result = np.clip(result, -1.5, 1.5)
    elif index_name == "NDBI":
        swir1 = align_shapes(read_band_array(ds, swir1_band, swir1_file), target_shape)
        denom = swir1 + nir
        denom[denom == 0] = 1e-6
        result = (swir1 - nir) / denom
        result = np.clip(result, -1.0, 1.0)
    elif index_name in ("NBR", "BURN"):
        swir2 = align_shapes(read_band_array(ds, swir2_band, swir2_file), target_shape)
        denom = nir + swir2
        denom[denom == 0] = 1e-6
        result = (nir - swir2) / denom
        result = np.clip(result, -1.0, 1.0)
    elif index_name == "SAVI":
        red = align_shapes(read_band_array(ds, red_band, red_file), target_shape)
        L = float(band_map.get("L", 0.5))
        denom = nir + red + L
        denom[denom == 0] = 1e-6
        result = (1.0 + L) * (nir - red) / denom
        result = np.clip(result, -1.5, 1.5)
    elif index_name in ("NDSI", "SNOW"):
        green = align_shapes(read_band_array(ds, green_band, green_file), target_shape)
        swir1 = align_shapes(read_band_array(ds, swir1_band, swir1_file), target_shape)
        target_shape = green.shape
        swir1 = align_shapes(swir1, target_shape)
        denom = green + swir1
        denom[denom == 0] = 1e-6
        result = (green - swir1) / denom
        result = np.clip(result, -1.0, 1.0)
    else:
        red = align_shapes(read_band_array(ds, red_band, red_file), target_shape)
        denom = nir + red
        denom[denom == 0] = 1e-6
        result = (nir - red) / denom
        result = np.clip(result, -1.0, 1.0)

    report_progress(85, f"Writing output GeoTIFF for {index_name}...")
    result = np.nan_to_num(result, nan=-9999.0).astype(np.float32)
    write_geotiff(out_path, result, geo_xform, proj_ref, dtype=gdal.GDT_Float32, nodata=-9999.0, compress="DEFLATE", tiled=False)
    ds = None

    report_progress(100, f"{index_name} calculation finished successfully")
    report_result(True, {"output_file": out_path, "index": index_name})


def task_clip_raster(args):
    """Clips raster dataset using vector boundary polygon or bounding box."""
    report_progress(5, "Initializing Clip Raster...")
    from osgeo import gdal
    gdal.UseExceptions()

    in_file = args.input
    if not in_file or not os.path.exists(in_file):
        raise ValueError(f"Input raster file not found: {in_file}")

    mask_file = args.param1
    if not mask_file:
        raise ValueError("Clipping mask (vector polygon file or bounding box) is required.")

    out_file = args.output
    if not out_file:
        base, ext = os.path.splitext(in_file)
        out_file = f"{base}_clipped.tif"

    os.makedirs(os.path.dirname(os.path.abspath(out_file)), exist_ok=True)
    report_progress(20, "Configuring GDAL Warp...")

    def _gdal_prog(pct, msg, x):
        report_progress(int(20 + pct * 75), f"Clipping: {int(pct * 100)}%")
        return 1

    if os.path.exists(mask_file):
        warp_opts = gdal.WarpOptions(
            cutlineDSName=mask_file,
            cropToCutline=True,
            callback=_gdal_prog
        )
    else:
        parts = [float(p.strip()) for p in mask_file.split(",")]
        if len(parts) == 4:
            warp_opts = gdal.WarpOptions(
                outputBounds=parts,
                outputBoundsSRS='EPSG:4326',
                callback=_gdal_prog
            )
        else:
            raise ValueError(f"Mask file not found and not a valid bounding box: {mask_file}")

    gdal.Warp(out_file, in_file, options=warp_opts)
    report_progress(100, "Raster clip complete")
    report_result(True, {"output_file": out_file})


def _strip_interior_rings(geom):
    """Returns a Polygon or MultiPolygon containing only exterior rings (no interior holes)."""
    from osgeo import ogr
    gtype = ogr.GT_Flatten(geom.GetGeometryType())
    if gtype == ogr.wkbPolygon:
        ext = geom.GetGeometryRef(0)
        if ext is None:
            return None
        poly = ogr.Geometry(ogr.wkbPolygon)
        poly.AddGeometry(ext.Clone())
        return poly
    if gtype in (ogr.wkbMultiPolygon, ogr.wkbGeometryCollection):
        polys = []
        for i in range(geom.GetGeometryCount()):
            sub = _strip_interior_rings(geom.GetGeometryRef(i))
            if sub is not None:
                if ogr.GT_Flatten(sub.GetGeometryType()) == ogr.wkbMultiPolygon:
                    for j in range(sub.GetGeometryCount()):
                        polys.append(sub.GetGeometryRef(j).Clone())
                else:
                    polys.append(sub)
        if not polys:
            return None
        if len(polys) == 1:
            return polys[0]
        mp = ogr.Geometry(ogr.wkbMultiPolygon)
        for p in polys:
            mp.AddGeometry(p)
        return mp
    return None


def _collect_polygons(geom, out_list):
    """Recursively collects 2D valid Polygon geometries from any OGR geometry."""
    from osgeo import ogr
    if geom is None or geom.IsEmpty():
        return
    gtype = ogr.GT_Flatten(geom.GetGeometryType())
    if gtype == ogr.wkbPolygon:
        g = geom.Clone()
        g.FlattenTo2D()
        if not g.IsValid():
            g = g.Buffer(0)
        if g is not None and not g.IsEmpty():
            out_list.append(g)
    elif gtype in (ogr.wkbMultiPolygon, ogr.wkbGeometryCollection):
        for i in range(geom.GetGeometryCount()):
            _collect_polygons(geom.GetGeometryRef(i), out_list)


def task_detect_raster_boundary(args):
    """Extracts the dissolved outer boundary of the given clipping mask vector file as EPSG:4326 GeoJSON."""
    import json
    from osgeo import ogr, osr
    ogr.UseExceptions()

    in_file = args.input
    if not in_file or not os.path.exists(in_file):
        raise ValueError(f"Clipping mask vector file not found: {in_file}")

    out_file = args.output
    if not out_file:
        base, _ = os.path.splitext(in_file)
        out_file = f"{base}_outer_boundary.geojson"

    os.makedirs(os.path.dirname(os.path.abspath(out_file)), exist_ok=True)
    report_progress(15, "Reading clipping mask vector...")

    ds = ogr.Open(in_file)
    if ds is None:
        raise ValueError(f"Unable to open vector mask file: {in_file}")

    layer = ds.GetLayer(0)
    if layer is None:
        raise ValueError(f"No vector layer found in: {in_file}")

    src_srs = layer.GetSpatialRef()
    if src_srs is None:
        src_srs = osr.SpatialReference()
        src_srs.ImportFromEPSG(4326)
    else:
        src_srs = src_srs.Clone()
    src_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)

    polygons = []
    other_geoms = []
    for feat in layer:
        geom = feat.GetGeometryRef()
        if geom is None or geom.IsEmpty():
            continue
        prev_count = len(polygons)
        _collect_polygons(geom, polygons)
        if len(polygons) == prev_count:
            g = geom.Clone()
            g.FlattenTo2D()
            other_geoms.append(g)
    ds = None

    report_progress(50, "Dissolving features to outer boundary...")
    combined = None
    if polygons:
        multi = ogr.Geometry(ogr.wkbMultiPolygon)
        for p in polygons:
            multi.AddGeometry(p)
        combined = multi.UnionCascaded()
        if combined is None or combined.IsEmpty():
            combined = polygons[0]
            for p in polygons[1:]:
                combined = combined.Union(p)
        outer = _strip_interior_rings(combined)
        if outer is not None and not outer.IsEmpty():
            combined = outer
    elif other_geoms:
        coll = ogr.Geometry(ogr.wkbGeometryCollection)
        for g in other_geoms:
            coll.AddGeometry(g)
        polygonized = coll.Polygonize()
        if polygonized is not None and not polygonized.IsEmpty():
            outer = _strip_interior_rings(polygonized)
            combined = outer if outer is not None and not outer.IsEmpty() else polygonized
        else:
            combined = coll.ConvexHull()
    else:
        raise ValueError("No valid geometries found in the selected clipping mask file.")

    if combined is None or combined.IsEmpty():
        raise ValueError("Failed to extract outer boundary from the clipping mask file.")

    report_progress(80, "Converting outer boundary to GeoJSON...")
    dst_srs = osr.SpatialReference()
    dst_srs.ImportFromEPSG(4326)
    dst_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)

    if not src_srs.IsSame(dst_srs):
        transform = osr.CoordinateTransformation(src_srs, dst_srs)
        combined.Transform(transform)

    geojson_obj = {
        "type": "FeatureCollection",
        "features": [
            {
                "type": "Feature",
                "properties": {"source": "outer_boundary"},
                "geometry": json.loads(combined.ExportToJson())
            }
        ]
    }
    with open(out_file, "w", encoding="utf-8") as f:
        json.dump(geojson_obj, f)

    report_progress(100, "Outer boundary detected")
    report_result(True, {"output_file": out_file})


def task_raster_stats(args):
    """Computes Min, Max, Mean, StdDev, and 256-bin histogram for a raster band."""
    report_progress(10, "Opening raster dataset...")
    from osgeo import gdal
    gdal.UseExceptions()

    in_file = args.input
    if not in_file or not os.path.exists(in_file):
        raise ValueError(f"Input raster not found: {in_file}")

    ds = gdal.Open(in_file, gdal.GA_ReadOnly)
    band_idx = int(args.param1) if args.param1 and args.param1.isdigit() else 1
    if band_idx < 1 or band_idx > ds.RasterCount:
        band_idx = 1

    band = ds.GetRasterBand(band_idx)
    report_progress(40, f"Calculating statistics for Band {band_idx}...")
    stats = band.GetStatistics(True, True)

    report_progress(70, "Generating histogram...")
    min_v, max_v = stats[0], stats[1]
    if min_v == max_v:
        max_v = min_v + 1.0
    hist = band.GetHistogram(min_v, max_v, 256, False, False)

    nodata = band.GetNoDataValue()
    data_type = gdal.GetDataTypeName(band.DataType)
    w, h = ds.RasterXSize, ds.RasterYSize
    gt = ds.GetGeoTransform()
    srs = ds.GetProjection()

    report_progress(100, "Raster statistics computed")
    report_result(True, {
        "band": band_idx,
        "band_count": ds.RasterCount,
        "min": round(stats[0], 4),
        "max": round(stats[1], 4),
        "mean": round(stats[2], 4),
        "stddev": round(stats[3], 4),
        "histogram": list(hist),
        "nodata": nodata,
        "data_type": data_type,
        "width": w,
        "height": h,
        "pixel_size_x": abs(gt[1]) if gt else 0,
        "pixel_size_y": abs(gt[5]) if gt else 0,
        "crs": srs
    })
    ds = None


def task_viewshed(args):
    """Calculates 3D line-of-sight visibility / viewshed from observer point using GDAL."""
    import math
    from osgeo import gdal, osr
    gdal.UseExceptions()

    configure_gdal_environment(add_dll_dirs=False)
    proj_lib = os.environ.get("PROJ_LIB")
    if proj_lib:
        try:
            osr.SetPROJSearchPaths([proj_lib])
        except Exception:
            pass

    dem_path = args.input
    if not dem_path or not os.path.exists(dem_path):
        raise FileNotFoundError(f"Input DEM raster not found: {dem_path}")

    # Parse parameters
    params = parse_json_param(args.param1)

    out_path = args.output
    if not out_path:
        out_path = os.path.splitext(dem_path)[0] + "_viewshed.tif"

    report_progress(10, "Opening DEM for line-of-sight analysis...")
    ds = gdal.Open(dem_path, gdal.GA_ReadOnly)
    gt = ds.GetGeoTransform()

    # Determine coordinate system (Geographic vs Projected)
    is_geo = False
    srs_wkt = ds.GetProjection()
    if srs_wkt:
        try:
            srs = osr.SpatialReference(srs_wkt)
            is_geo = bool(srs.IsGeographic())
        except Exception:
            pass
    if not is_geo and abs(gt[0]) <= 180.0 and abs(gt[3]) <= 90.0:
        is_geo = True

    # Raster spatial bounds
    x_min = min(gt[0], gt[0] + ds.RasterXSize * gt[1])
    x_max = max(gt[0], gt[0] + ds.RasterXSize * gt[1])
    y_min = min(gt[3], gt[3] + ds.RasterYSize * gt[5])
    y_max = max(gt[3], gt[3] + ds.RasterYSize * gt[5])

    center_x = (x_min + x_max) / 2.0
    center_y = (y_min + y_max) / 2.0

    obs_x = float(params.get("observer_x", center_x))
    obs_y = float(params.get("observer_y", center_y))
    obs_h = float(params.get("observer_h", 2.0))
    tgt_h = float(params.get("target_h", 0.0))
    max_d_m = float(params.get("max_distance", 5000.0))
    curv_coeff = float(params.get("curvature_coeff", 0.85714))

    # Clamp observer coordinates into raster extent to prevent out-of-bounds error
    obs_x = max(x_min, min(x_max, obs_x))
    obs_y = max(y_min, min(y_max, obs_y))

    # Convert distance to native raster coordinate units and calculate cell area in m^2
    extent_diag = math.hypot(abs(x_max - x_min), abs(y_max - y_min))
    if is_geo:
        rad_lat = math.radians(min(89.0, max(-89.0, obs_y)))
        cos_lat = max(0.01, math.cos(rad_lat))
        deg_per_m_lat = 1.0 / 111320.0
        deg_per_m_lon = 1.0 / (111320.0 * cos_lat)

        max_d_native = max_d_m * max(deg_per_m_lat, deg_per_m_lon)
        if max_d_m <= 0 or max_d_native >= extent_diag:
            gdal_max_dist = 0.0  # GDAL 0.0 = compute without distance clipping error
        else:
            gdal_max_dist = float(max_d_native)

        cell_w_m = abs(gt[1]) * 111320.0 * cos_lat
        cell_h_m = abs(gt[5]) * 111320.0
        cell_area_m2 = cell_w_m * cell_h_m
    else:
        if max_d_m <= 0 or max_d_m >= extent_diag:
            gdal_max_dist = 0.0
        else:
            gdal_max_dist = float(max_d_m)
        cell_area_m2 = abs(gt[1] * gt[5])

    report_progress(25, "Optimizing surface resolution and observer geometry...")

    # Performance optimization for ultra-high-resolution drone datasets (> 4000x4000 pixels)
    vrt_ds = None
    src_band = ds.GetRasterBand(1)
    max_dim = max(ds.RasterXSize, ds.RasterYSize)
    if max_dim > 4000:
        scale_factor = int(math.ceil(max_dim / 4000.0))
        vrt_options = gdal.BuildVRTOptions(
            xRes=abs(gt[1]) * scale_factor,
            yRes=abs(gt[5]) * scale_factor,
            resampleAlg='bilinear'
        )
        vrt_ds = gdal.BuildVRT('', [dem_path], options=vrt_options)
        src_band = vrt_ds.GetRasterBand(1)
        cell_area_m2 = cell_area_m2 * (scale_factor ** 2)

    report_progress(40, f"Computing Viewshed from observer ({obs_x:.4f}, {obs_y:.4f}) radius {max_d_m:,.0f}m...")

    mode_val = getattr(gdal, "GVM_Diagonal", 2)
    vs_ds = gdal.ViewshedGenerate(
        srcBand=src_band,
        driverName="GTiff",
        targetRasterName=out_path,
        creationOptions=["TILED=YES", "COMPRESS=LZW"],
        observerX=obs_x,
        observerY=obs_y,
        observerHeight=obs_h,
        targetHeight=tgt_h,
        visibleVal=255.0,
        invisibleVal=0.0,
        outOfRangeVal=0.0,
        noDataVal=0.0,
        dfCurvCoeff=curv_coeff,
        mode=mode_val,
        maxDistance=gdal_max_dist
    )
    vs_ds = None
    src_band = None
    vrt_ds = None
    ds = None

    report_progress(80, "Calculating visibility metrics & surface coverage...")

    out_ds = gdal.Open(out_path, gdal.GA_ReadOnly)
    out_band = out_ds.GetRasterBand(1)
    arr = out_band.ReadAsArray()

    visible_count = int(np.count_nonzero(arr == 255))
    radius_area_m2 = np.pi * (max_d_m ** 2)
    visible_area_m2 = visible_count * cell_area_m2
    visible_ha = visible_area_m2 / 10000.0
    visible_km2 = visible_area_m2 / 1000000.0
    radius_km2 = radius_area_m2 / 1000000.0
    coverage_pct = (visible_area_m2 / radius_area_m2 * 100.0) if radius_area_m2 > 0 else 0.0

    out_ds = None

    report_progress(100, "Viewshed analysis complete!")
    report_result(True, {
        "output_path": out_path,
        "observer_x": obs_x,
        "observer_y": obs_y,
        "observer_h": obs_h,
        "target_h": tgt_h,
        "max_distance": max_d_m,
        "visible_cells": visible_count,
        "visible_area_m2": round(visible_area_m2, 2),
        "visible_ha": round(visible_ha, 2),
        "visible_km2": round(visible_km2, 4),
        "total_radius_km2": round(radius_km2, 4),
        "coverage_percentage": round(coverage_pct, 2)
    })



def task_band_math(args):
    """Evaluate a custom band-math expression (e.g. '(B4 - B3) / (B4 + B3)') on raster bands."""
    from osgeo import gdal
    gdal.UseExceptions()

    raster_path = args.input
    if not raster_path or not os.path.exists(raster_path):
        raise FileNotFoundError(f"Input raster not found: {raster_path}")

    formula = (args.param1 or "").strip()
    if not formula:
        raise ValueError("Band math expression is required (e.g. (B4 - B3) / (B4 + B3)).")

    out_path = args.output or os.path.splitext(raster_path)[0] + "_bandmath.tif"
    report_progress(15, "Opening raster for Band Math...")
    ds = gdal.Open(raster_path, gdal.GA_ReadOnly)
    band_count = ds.RasterCount
    if band_count < 1:
        raise ValueError("Input raster has no bands.")

    geo_xform = ds.GetGeoTransform()
    proj_ref = ds.GetProjection()

    env = {
        "__builtins__": {},
        "np": np,
        "where": np.where,
        "sqrt": np.sqrt,
        "log": np.log,
        "log10": np.log10,
        "exp": np.exp,
        "abs": np.abs,
        "clip": np.clip,
        "minimum": np.minimum,
        "maximum": np.maximum,
        "sin": np.sin,
        "cos": np.cos,
        "tan": np.tan,
        "nan_to_num": np.nan_to_num,
    }
    aliases = "ABCDEFGH"
    for b in range(1, band_count + 1):
        band = ds.GetRasterBand(b)
        nodata = band.GetNoDataValue()
        arr = band.ReadAsArray().astype(np.float32)
        if nodata is not None and np.isfinite(nodata):
            arr[arr == nodata] = np.nan
        env[f"B{b}"] = arr
        env[f"b{b}"] = arr
        if b - 1 < len(aliases):
            env[aliases[b - 1]] = arr

    report_progress(55, f"Evaluating formula: {formula}")
    np.seterr(divide="ignore", invalid="ignore")
    result = eval(formula, env, {})
    if np.isscalar(result):
        result = np.full((ds.RasterYSize, ds.RasterXSize), float(result), dtype=np.float32)
    else:
        result = np.asarray(result, dtype=np.float32)

    report_progress(85, "Writing Band Math output GeoTIFF...")
    result = np.nan_to_num(result, nan=-9999.0, posinf=-9999.0, neginf=-9999.0).astype(np.float32)
    write_geotiff(out_path, result, geo_xform, proj_ref, dtype=gdal.GDT_Float32, nodata=-9999.0, compress="DEFLATE", tiled=False)
    ds = None
    report_progress(100, "Band Math completed")
    report_result(True, {"output_file": out_path, "formula": formula})


def task_raster_pca(args):
    """Compute Principal Component Analysis (PCA) on a multi-band raster."""
    from osgeo import gdal
    gdal.UseExceptions()

    raster_path = args.input
    if not raster_path or not os.path.exists(raster_path):
        raise FileNotFoundError(f"Input raster not found: {raster_path}")

    out_path = args.output or os.path.splitext(raster_path)[0] + "_PCA.tif"
    report_progress(10, "Reading multi-band raster for PCA...")
    ds = gdal.Open(raster_path, gdal.GA_ReadOnly)
    band_count = ds.RasterCount
    if band_count < 2:
        raise ValueError("PCA requires a multi-band raster with at least 2 bands.")

    n_components = int(args.param1) if (args.param1 and str(args.param1).isdigit()) else min(band_count, 3)
    n_components = max(1, min(band_count, n_components))

    geo_xform = ds.GetGeoTransform()
    proj_ref = ds.GetProjection()
    rows, cols = ds.RasterYSize, ds.RasterXSize

    bands = []
    valid_mask = np.ones((rows, cols), dtype=bool)
    for b in range(1, band_count + 1):
        band = ds.GetRasterBand(b)
        nodata = band.GetNoDataValue()
        arr = band.ReadAsArray().astype(np.float32)
        valid_mask &= np.isfinite(arr)
        if nodata is not None and np.isfinite(nodata):
            valid_mask &= (arr != nodata)
        bands.append(arr)

    stack = np.stack(bands, axis=0).reshape(band_count, -1)
    flat_valid = valid_mask.reshape(-1)
    if not np.any(flat_valid):
        raise ValueError("No valid pixels found for PCA.")

    report_progress(45, "Computing covariance matrix and eigenvectors...")
    samples = stack[:, flat_valid].T
    if samples.shape[0] > 200000:
        step = max(1, samples.shape[0] // 200000)
        fit_samples = samples[::step]
    else:
        fit_samples = samples

    mean = np.mean(fit_samples, axis=0, dtype=np.float64)
    centered_fit = fit_samples.astype(np.float64) - mean
    cov = np.cov(centered_fit, rowvar=False)
    eigvals, eigvecs = np.linalg.eigh(cov)
    order = np.argsort(eigvals)[::-1][:n_components]
    components = eigvecs[:, order].astype(np.float32)
    explained = eigvals[order] / max(1e-12, float(np.sum(eigvals)))

    report_progress(75, f"Projecting top {n_components} principal components...")
    out_stack = np.full((n_components, rows * cols), -9999.0, dtype=np.float32)
    projected = (samples.astype(np.float32) - mean.astype(np.float32)) @ components
    out_stack[:, flat_valid] = projected.T
    out_cube = out_stack.reshape(n_components, rows, cols)

    report_progress(90, "Writing PCA GeoTIFF...")
    write_geotiff(out_path, out_cube, geo_xform, proj_ref, dtype=gdal.GDT_Float32, nodata=-9999.0, compress="DEFLATE", tiled=False)
    ds = None
    report_progress(100, "PCA completed")
    report_result(True, {
        "output_file": out_path,
        "components": n_components,
        "explained_variance_ratio": [round(float(v), 4) for v in explained]
    })
