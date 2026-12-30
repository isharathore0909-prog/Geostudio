# -*- coding: utf-8 -*-
"""
GeoStudio - High-Performance Python Processing Pipeline Bridge
CLI entry point and task dispatcher for LiDAR, Terrain, Hydrology, Remote Sensing, and Vector processing.
Communicates progress and JSON results back to the .NET host process.
"""

import os
import sys
import json
import argparse
import traceback
import importlib
import importlib.util

import common
from common import report_progress, report_result

# Task mapping for lazy dynamic importing (avoids loading unneeded heavy ML/3D modules)
TASK_MODULE_MAP = {
    # LiDAR Tasks
    "classify_ground": ("lidar_tasks", "task_classify_ground"),
    "classify_buildings": ("lidar_tasks", "task_classify_buildings"),
    "classify_buildings_vector": ("lidar_tasks", "task_classify_buildings_vector"),
    "individual_tree_detection": ("lidar_tasks", "task_individual_tree_detection"),
    "classify_veg": ("lidar_tasks", "task_classify_veg"),
    "thin": ("lidar_tasks", "task_thin_pointcloud"),

    # Terrain & Earthwork Tasks
    "terrain": ("terrain_tasks", "task_terrain_analysis"),
    "elevation_relief": ("terrain_tasks", "task_elevation_relief"),
    "cut_fill": ("terrain_tasks", "task_cut_fill"),
    "viewshed": ("raster_tasks", "task_viewshed"),

    # Hydrological Modeling Tasks
    "watershed": ("hydrology_tasks", "task_watershed"),
    "hydrology": ("hydrology_tasks", "task_watershed"),
    "recommend_recharge": ("recharge_recommendation_tasks", "task_recommend_recharge"),

    # Raster & Satellite Remote Sensing Tasks
    "satellite": ("raster_tasks", "task_satellite_index"),
    "band_math": ("raster_tasks", "task_band_math"),
    "raster_pca": ("raster_tasks", "task_raster_pca"),
    "clip_raster": ("raster_tasks", "task_clip_raster"),
    "detect_raster_boundary": ("raster_tasks", "task_detect_raster_boundary"),
    "raster_stats": ("raster_tasks", "task_raster_stats"),
    "landsat_lst": ("landsat_tasks", "task_landsat_lst"),
    "split_window_lst": ("landsat_tasks", "task_landsat_lst"),
    "lulc": ("lulc_tasks", "task_lulc_intelligence"),
    "lulc_intelligence": ("lulc_tasks", "task_lulc_intelligence"),
    "flood_s1": ("flood_s1_tasks", "task_flood_s1"),
    "speckle_filter": ("speckle_tasks", "task_speckle_filter"),
    "radar_backscatter": ("radar_calibration_tasks", "task_radar_backscatter"),
    "thermal_noise_removal": ("radar_calibration_tasks", "task_thermal_noise_removal"),
    "range_doppler_tc": ("range_doppler_tasks", "task_range_doppler_tc"),
    "sar_scatter": ("sar_scatter_tasks", "task_sar_scatter"),
    "toposheet_georeference": ("toposheet_tasks", "task_toposheet_georeference"),
    "soi_calc": ("toposheet_tasks", "task_soi_calc"),

    # Vector & Attribute Geoprocessing Tasks
    "vector_geoprocessing": ("vector_tasks", "task_vector_geoprocessing"),
    "vector_io": ("vector_tasks", "task_vector_io"),

    # Spatial Interpolation & Kriging Tasks
    "spatial_interpolation": ("interpolation_tasks", "task_spatial_interpolation"),
}


def _get_plugin_storage_paths():
    """Return candidate (plugins_dir, installed_config_path) pairs, preferring %LocalAppData%\\GeoStudio."""
    base_dir = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
    local_app_data = os.environ.get("LOCALAPPDATA") or os.path.join(os.path.expanduser("~"), "AppData", "Local")
    user_data_dir = os.path.join(local_app_data, "GeoStudio")
    return [
        (os.path.join(user_data_dir, "Plugins"), os.path.join(user_data_dir, "Config", "installed_plugins.json")),
        (os.path.join(base_dir, "Plugins"), os.path.join(base_dir, "Config", "installed_plugins.json")),
    ]


def _get_task_runner(task_name, owner_id=None):
    if task_name not in TASK_MODULE_MAP:
        return None
    mod_name, func_name = TASK_MODULE_MAP[task_name]

    if owner_id:
        for plugins_dir, _ in _get_plugin_storage_paths():
            plugin_py_dir = os.path.join(plugins_dir, owner_id, "python")
            plugin_mod_file = os.path.join(plugin_py_dir, f"{mod_name}.py")
            if os.path.exists(plugin_mod_file):
                if plugin_py_dir not in sys.path:
                    sys.path.insert(0, plugin_py_dir)
                spec = importlib.util.spec_from_file_location(f"tasks.{mod_name}", plugin_mod_file)
                if spec and spec.loader:
                    mod = importlib.util.module_from_spec(spec)
                    spec.loader.exec_module(mod)
                    return getattr(mod, func_name)

    mod = importlib.import_module(f"tasks.{mod_name}")
    return getattr(mod, func_name)


def _check_plugin_task_allowed(task_name):
    """If task_name belongs to a plugin in plugin_catalog.json, ensure it is installed on disk and active."""
    base_dir = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
    catalog_path = os.path.join(base_dir, "Config", "plugin_catalog.json")

    if not os.path.exists(catalog_path):
        return True, None, None

    try:
        with open(catalog_path, "r", encoding="utf-8") as f:
            catalog = json.load(f)
    except Exception:
        return True, None, None

    owner_id = None
    owner_name = None
    for p in catalog.get("plugins", []):
        if task_name in (p.get("tasks") or []):
            owner_id = p.get("id")
            owner_name = p.get("name") or owner_id
            break

    if not owner_id:
        return True, None, None

    storage_paths = _get_plugin_storage_paths()
    manifest_on_disk = any(
        os.path.exists(os.path.join(plugins_dir, owner_id, "plugin.json"))
        for plugins_dir, _ in storage_paths
    )
    if not manifest_on_disk:
        return False, owner_id, f"Plugin '{owner_name}' ({owner_id}) is not installed. Install it from the Extension & Plugin Hub."

    active_ids = set()
    for _, installed_path in storage_paths:
        if os.path.exists(installed_path):
            try:
                with open(installed_path, "r", encoding="utf-8") as f:
                    data = json.load(f)
                    active_ids = {str(x).lower() for x in data.get("active_plugins", [])}
                break
            except Exception:
                pass

    if owner_id.lower() not in active_ids:
        return False, owner_id, f"Plugin '{owner_name}' ({owner_id}) is disabled. Enable it in the Extension & Plugin Hub."

    return True, owner_id, None


def main():
    parser = argparse.ArgumentParser(description="GeoStudio Python Pipeline Bridge")
    parser.add_argument("--task", required=True, help="Task identifier")
    parser.add_argument("--input", help="Primary input file path")
    parser.add_argument("--output", help="Output file path")
    parser.add_argument("--mode", default=None, help="Sub-mode identifier")
    parser.add_argument("--param1", help="Generic parameter 1")
    parser.add_argument("--param2", help="Generic parameter 2")

    args = parser.parse_args()

    allowed, owner_id, err_msg = _check_plugin_task_allowed(args.task)
    if not allowed:
        report_result(False, {}, err_msg)
        sys.exit(1)

    runner = _get_task_runner(args.task, owner_id=owner_id)
    if not runner:
        report_result(False, {}, f"Unknown task: {args.task}")
        sys.exit(1)

    try:
        runner(args)
    except Exception as ex:
        traceback.print_exc(file=sys.stderr)
        report_result(False, {}, str(ex))
        sys.exit(1)


if __name__ == "__main__":
    main()
