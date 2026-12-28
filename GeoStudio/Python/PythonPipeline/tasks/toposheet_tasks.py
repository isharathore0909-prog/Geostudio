# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Toposheet Georeferencer Task Runner.
Bridges GDAL processing with SOI calculations and Global Mapper Scripting.
"""

import os, sys, json, subprocess
from common import report_progress, report_result
from tasks.soi_grid_calc import calculate_soi_toposheet_bounds, parse_dms_or_dd
from tasks.global_mapper_service import generate_global_mapper_script

def task_toposheet_georeference(args):
    report_progress(5, "Initializing SOI Toposheet Engine...")
    from osgeo import gdal, osr, ogr
    gdal.UseExceptions()

    in_file = args.input
    if not in_file or not os.path.exists(in_file):
        raise ValueError(f"Input scanned toposheet not found: {in_file}")

    options = json.loads(args.param2) if args.param2 else {}
    out_file = args.output or f"{os.path.splitext(in_file)[0]}_georef_cropped.tif"
    os.makedirs(os.path.dirname(os.path.abspath(out_file)), exist_ok=True)

    gcps_raw = options.get("gcps", [])
    if len(gcps_raw) < 3:
        raise ValueError("At least 3 Ground Control Points (GCPs) are required.")

    crs = options.get("crs", "EPSG:4326")
    transform_method = options.get("transform_method", "affine").lower()
    resample_alg = options.get("resample_alg", "bilinear").lower()
    crop_to_neatline = options.get("crop_to_neatline", False)
    crop_to_cutline = options.get("crop_to_cutline", True)
    boundary_file = args.param1 or options.get("boundary_file")

    report_progress(10, "Inspecting raster geometry...")
    src_ds = gdal.Open(in_file, gdal.GA_ReadOnly)
    width, height, num_bands = src_ds.RasterXSize, src_ds.RasterYSize, src_ds.RasterCount
    src_ds = None

    report_progress(15, f"Assembling {len(gcps_raw)} Ground Control Points...")
    gdal_gcps, sanitized_gcps = [], []
    min_x, max_x = float('inf'), float('-inf')
    min_y, max_y = float('inf'), float('-inf')

    for i, p in enumerate(gcps_raw):
        name = str(p.get("name", f"GCP_{i+1}"))
        px, py = float(p.get("pixel_x", 0)), float(p.get("pixel_y", 0))
        gx = parse_dms_or_dd(p.get("ground_x", 0.0))
        gy = parse_dms_or_dd(p.get("ground_y", 0.0))
        min_x, max_x = min(min_x, gx), max(max_x, gx)
        min_y, max_y = min(min_y, gy), max(max_y, gy)

        sanitized_gcps.append({"name": name, "pixel_x": px, "pixel_y": py, "ground_x": gx, "ground_y": gy})
        gdal_gcps.append(gdal.GCP(gx, gy, 0.0, px, py, name, str(i + 1)))

    report_progress(25, f"Configuring Target Projection ({crs})...")
    srs = osr.SpatialReference()
    if crs.upper().startswith("EPSG:"):
        srs.ImportFromEPSG(int(crs.upper().replace("EPSG:", "").strip()))
    else:
        srs.SetFromUserInput(crs)
    if srs.IsGeographic():
        srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)

    temp_vrt = os.path.splitext(out_file)[0] + "_temp_gcp.vrt"
    report_progress(35, "Binding GCPs to raster frame...")
    gdal.Translate(temp_vrt, in_file, options=gdal.TranslateOptions(GCPs=gdal_gcps, outputSRS=srs.ExportToWkt(), format="VRT"))

    if (not boundary_file or not os.path.exists(boundary_file)) and crop_to_neatline:
        report_progress(45, "Generating neatline bounding polygon...")
        neatline_file = os.path.splitext(out_file)[0] + "_neatline.geojson"
        feat = {
            "type": "FeatureCollection",
            "features": [{"type": "Feature", "geometry": {"type": "Polygon", "coordinates": [[[min_x, min_y], [max_x, min_y], [max_x, max_y], [min_x, max_y], [min_x, min_y]]]}, "properties": {}}]
        }
        with open(neatline_file, "w", encoding="utf-8") as f:
            json.dump(feat, f)
        boundary_file = neatline_file

    report_progress(50, "Warping & cropping raster...")
    resample_map = {"near": gdal.GRA_NearestNeighbour, "bilinear": gdal.GRA_Bilinear, "cubic": gdal.GRA_Cubic, "lanczos": gdal.GRA_Lanczos}
    warp_kwargs = {
        "dstSRS": srs.ExportToWkt(), "resampleAlg": resample_map.get(resample_alg, gdal.GRA_Bilinear),
        "format": "GTiff", "creationOptions": ["TILED=YES", "COMPRESS=DEFLATE", "PREDICTOR=2", "BIGTIFF=IF_SAFER"],
        "callback": lambda pct, msg, x: report_progress(int(50 + pct * 35), f"Warping: {int(pct * 100)}%") or 1
    }
    if "tps" in transform_method: warp_kwargs["tps"] = True
    elif "2" in transform_method or "poly" in transform_method: warp_kwargs["polynomialOrder"] = 2
    else: warp_kwargs["polynomialOrder"] = 1

    if boundary_file and os.path.exists(boundary_file) and crop_to_cutline:
        warp_kwargs["cutlineDSName"] = boundary_file
        warp_kwargs["cropToCutline"] = True
        warp_kwargs["dstNodata"] = 0

    out_ext = os.path.splitext(out_file)[1].lower()
    driver_map = {
        ".jpg": "JPEG",
        ".jpeg": "JPEG",
        ".png": "PNG",
        ".bmp": "BMP",
        ".webp": "WEBP",
    }
    target_driver = driver_map.get(out_ext, "GTiff")
    warp_target = out_file if target_driver == "GTiff" else os.path.splitext(out_file)[0] + "_temp_warp.tif"

    gdal.Warp(warp_target, temp_vrt, options=gdal.WarpOptions(**warp_kwargs))

    try:
        if os.path.exists(temp_vrt): os.remove(temp_vrt)
    except Exception: pass

    if target_driver != "GTiff":
        report_progress(86, f"Converting rectified raster to {target_driver}...")
        trans_opts = ["WORLDFILE=YES"] if target_driver in ("JPEG", "PNG") else []
        if target_driver == "JPEG":
            trans_opts.append("QUALITY=95")
        # Ensure 3-band RGB/Grayscale compatibility for JPEG/PNG/BMP/WEBP
        gdal.Translate(out_file, warp_target, options=gdal.TranslateOptions(format=target_driver, creationOptions=trans_opts))
        try:
            if os.path.exists(warp_target): os.remove(warp_target)
        except Exception: pass
    else:
        report_progress(88, "Building multi-resolution overviews...")
        out_ds = gdal.Open(out_file, gdal.GA_Update)
        if out_ds:
            out_ds.BuildOverviews("AVERAGE", [2, 4, 8, 16, 32])
            out_ds = None

    gms_path = None
    if options.get("generate_gms", True):
        report_progress(92, "Generating Global Mapper Script (.gms)...")
        gms_path = generate_global_mapper_script(
            input_raster=in_file, output_raster=out_file, gcps=sanitized_gcps,
            crs=crs, boundary_file=boundary_file, transform_method=transform_method, crop_to_cutline=crop_to_cutline
        )

    if options.get("run_global_mapper", False) and gms_path:
        from project_paths import GLOBAL_MAPPER_EXE
        gm_exe = GLOBAL_MAPPER_EXE
        if os.path.exists(gm_exe):
            try: subprocess.Popen([gm_exe, gms_path])
            except Exception: pass

    report_progress(100, "Georeferencing & boundary cropping complete!")
    report_result(True, {
        "input_raster": in_file, "output_geotiff": out_file,
        "width": width, "height": height, "num_bands": num_bands,
        "crs": crs, "gcp_count": len(sanitized_gcps),
        "bounds": {"min_lon": min_x, "max_lon": max_x, "min_lat": min_y, "max_lat": max_y},
        "boundary_applied": bool(boundary_file), "gms_script_path": gms_path
    })

def task_soi_calc(args):
    sheet_code = args.param1 or ""
    if not sheet_code:
        report_result(False, {}, "Toposheet code required in param1")
        return
    try:
        report_result(True, calculate_soi_toposheet_bounds(sheet_code))
    except Exception as ex:
        report_result(False, {}, str(ex))
