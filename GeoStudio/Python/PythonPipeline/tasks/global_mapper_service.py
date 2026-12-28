# -*- coding: utf-8 -*-
"""
Global Mapper Script (.gms) and Batch File Generation Service.
Generates automated workflows for Global Mapper 23.
"""

import os
from typing import Dict, List, Any, Optional

def generate_global_mapper_script(
    input_raster: str,
    output_raster: str,
    gcps: List[Dict[str, Any]],
    crs: str,
    boundary_file: Optional[str] = None,
    transform_method: str = "AFFINE",
    crop_to_cutline: bool = True,
    gms_path: Optional[str] = None
) -> str:
    if not gms_path:
        base, _ = os.path.splitext(output_raster)
        gms_path = f"{base}_global_mapper.gms"

    os.makedirs(os.path.dirname(os.path.abspath(gms_path)), exist_ok=True)
    crs_upper = crs.upper()

    if "4326" in crs_upper or "WGS84" in crs_upper:
        proj_lines = [
            "DEFINE_PROJ PROJ_NAME=\"GEO_WGS84\"",
            "PROJECTION GEOGRAPHIC", "DATUM WGS84", "ZUNITS METERS",
            "END_DEFINE_PROJ", "LOAD_PROJECTION PROJ_NAME=\"GEO_WGS84\""
        ]
    elif "326" in crs_upper:
        try:
            zone = int(crs_upper.split("326")[-1])
            proj_lines = [
                f"DEFINE_PROJ PROJ_NAME=\"UTM_ZONE_{zone}N\"",
                "PROJECTION UTM", "DATUM WGS84", f"ZONE={zone}", "ZUNITS METERS",
                "END_DEFINE_PROJ", f"LOAD_PROJECTION PROJ_NAME=\"UTM_ZONE_{zone}N\""
            ]
        except Exception:
            proj_lines = [f"LOAD_PROJECTION EPSG=\"{crs}\""]
    else:
        proj_lines = [f"LOAD_PROJECTION EPSG=\"{crs}\""]

    gm_rectify = "AFFINE"
    if "POLY" in transform_method.upper() or "2" in transform_method:
        gm_rectify = "POLYNOMIAL"
    elif "TPS" in transform_method.upper() or "SPLINE" in transform_method.upper():
        gm_rectify = "TRIANGULATION"

    script = [
        "GLOBAL_MAPPER_SCRIPT VERSION=\"1.00\"",
        "// SOI Toposheet Georeferencer & Boundary Cropper Workflow",
        "UNLOAD_ALL\n"
    ]
    script.extend(proj_lines)
    script.append("\n// Rectify Scanned Toposheet with Ground Control Points")
    
    import_cmd = [f"IMPORT FILENAME=\"{os.path.abspath(input_raster)}\" \\", f"    RECTIFY=\"{gm_rectify}\" \\"]
    for i, gcp in enumerate(gcps):
        name = gcp.get("name", f"Point_{i+1}")
        px, py = gcp.get("pixel_x", 0), gcp.get("pixel_y", 0)
        gx, gy = gcp.get("ground_x", 0.0), gcp.get("ground_y", 0.0)
        continuation = " \\" if i < len(gcps) - 1 else ""
        import_cmd.append(f"    GCP=\"{name}, {px}, {py}, {gx:.6f}, {gy:.6f}\"{continuation}")
    script.extend(import_cmd)

    has_boundary = boundary_file and os.path.exists(boundary_file)
    if has_boundary:
        script.append(f"\n// Import Boundary Clipping Mask\nIMPORT FILENAME=\"{os.path.abspath(boundary_file)}\"")

    script.append("\n// Export Rectified & Cropped Toposheet as GeoTIFF")
    export_cmd = [
        f"EXPORT_RASTER FILENAME=\"{os.path.abspath(output_raster)}\" \\",
        "    TYPE=\"GEOTIFF\" \\", "    COMPRESSION=\"DEFLATE\" \\",
        "    GEN_WORLD_FILE=YES \\", "    GEN_PRJ_FILE=YES \\"
    ]
    if has_boundary and crop_to_cutline:
        export_cmd.append(f"    POLYGON_CROP_FILE=\"{os.path.abspath(boundary_file)}\" \\")
        export_cmd.append("    POLYGON_CROP_USE_ALL=YES \\")
        export_cmd.append("    POLYGON_CROP_EXCLUDE=NO \\")

    export_cmd.append("    INC_OVERVIEW_LAYERS=YES")
    script.extend(export_cmd)

    with open(gms_path, "w", encoding="utf-8") as f:
        f.write("\n".join(script) + "\n")

    bat_path = os.path.splitext(gms_path)[0] + "_run.bat"
    from project_paths import GLOBAL_MAPPER_EXE
    gm_exe = GLOBAL_MAPPER_EXE
    bat_content = f"""@echo off
if exist "{gm_exe}" (
    "{gm_exe}" "{os.path.abspath(gms_path)}"
) else (
    echo Global Mapper 23 executable not found at default path.
    echo Please load script manually: {os.path.abspath(gms_path)}
)
pause
"""
    with open(bat_path, "w", encoding="utf-8") as f:
        f.write(bat_content)

    return gms_path
