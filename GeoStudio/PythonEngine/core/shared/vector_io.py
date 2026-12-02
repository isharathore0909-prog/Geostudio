# -*- coding: utf-8 -*-
"""
Shared OGR/OSR vectorization, CRS transformation, and GeoJSON export helpers.
"""

import os
import json
import numpy as np


def create_wgs84_transform(src_srs_or_wkt):
    """
    Create an osr.CoordinateTransformation from a source SpatialReference or WKT string to EPSG:4326
    using traditional GIS axis order (lon, lat). Returns None if source is empty or already WGS84.
    """
    from osgeo import osr

    if not src_srs_or_wkt:
        return None

    if isinstance(src_srs_or_wkt, str):
        src_srs = osr.SpatialReference()
        src_srs.ImportFromWkt(src_srs_or_wkt)
    else:
        src_srs = src_srs_or_wkt

    if hasattr(src_srs, "SetAxisMappingStrategy"):
        src_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)

    dst_srs = osr.SpatialReference()
    dst_srs.ImportFromEPSG(4326)
    if hasattr(dst_srs, "SetAxisMappingStrategy"):
        dst_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)

    if src_srs.IsSame(dst_srs):
        return None
    return osr.CoordinateTransformation(src_srs, dst_srs)


def write_geojson_features(
    out_path: str,
    features: list,
    crs_name: str | None = "urn:ogc:def:crs:OGC:1.3:CRS84",
):
    """Write a GeoJSON FeatureCollection dict to disk."""
    out_dir = os.path.dirname(os.path.abspath(out_path))
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)
    fc = {"type": "FeatureCollection", "features": features}
    if crs_name:
        fc["crs"] = {"type": "name", "properties": {"name": crs_name}}
    with open(out_path, "w", encoding="utf-8") as f:
        json.dump(fc, f)


def polygonize_binary_mask(
    mask_arr: np.ndarray,
    geo_transform,
    proj_ref: str | None,
    geojson_path: str,
    min_area_m2: float,
    px_area_m2: float,
    class_label: str = "Flood Water",
) -> int:
    """
    Polygonize an in-memory binary uint8 mask (1 = target, 0/255 = ignored) directly to GeoJSON,
    filtering out polygons smaller than min_area_m2.
    """
    from osgeo import gdal, ogr, osr

    h, w = mask_arr.shape
    mem_rast_drv = gdal.GetDriverByName("MEM")
    src_ds = mem_rast_drv.Create("", w, h, 1, gdal.GDT_Byte)
    src_ds.SetGeoTransform(geo_transform)
    if proj_ref:
        src_ds.SetProjection(proj_ref)
    src_band = src_ds.GetRasterBand(1)
    binary = (mask_arr == 1).astype(np.uint8)
    src_band.WriteArray(binary)

    # Mask band where 1 = valid target pixels, 0 = skip background/NoData
    mask_ds = mem_rast_drv.Create("", w, h, 1, gdal.GDT_Byte)
    mask_band = mask_ds.GetRasterBand(1)
    mask_band.WriteArray(binary)

    drv = ogr.GetDriverByName("GeoJSON")
    if os.path.exists(geojson_path):
        drv.DeleteDataSource(geojson_path)

    tmp_drv = ogr.GetDriverByName("MEM")
    mem_ds = tmp_drv.CreateDataSource("mem")
    srs = osr.SpatialReference()
    if proj_ref:
        srs.ImportFromWkt(proj_ref)
    mem_layer = mem_ds.CreateLayer("mask", srs=srs, geom_type=ogr.wkbPolygon)
    mem_layer.CreateField(ogr.FieldDefn("class_id", ogr.OFTInteger))

    gdal.Polygonize(src_band, mask_band, mem_layer, 0, [], callback=None)

    out_ds = drv.CreateDataSource(geojson_path)
    out_layer = out_ds.CreateLayer("extent", srs=srs, geom_type=ogr.wkbPolygon)
    out_layer.CreateField(ogr.FieldDefn("class", ogr.OFTString))
    out_layer.CreateField(ogr.FieldDefn("area_ha", ogr.OFTReal))

    is_geo = bool(srs.IsGeographic()) if proj_ref else False
    deg2_per_px = max(abs(geo_transform[1] * geo_transform[5]), 1e-12)

    kept = 0
    for feat in mem_layer:
        if feat.GetField("class_id") != 1:
            continue
        geom = feat.GetGeometryRef()
        if geom is None:
            continue
        area_raw = geom.GetArea()
        est_m2 = (area_raw / deg2_per_px) * px_area_m2 if is_geo else area_raw
        if est_m2 < min_area_m2:
            continue
        new_feat = ogr.Feature(out_layer.GetLayerDefn())
        new_feat.SetField("class", class_label)
        new_feat.SetField("area_ha", round(est_m2 / 10000.0, 4))
        new_feat.SetGeometry(geom.Clone())
        out_layer.CreateFeature(new_feat)
        kept += 1

    out_ds = None
    mem_ds = None
    mask_ds = None
    src_ds = None
    return kept
