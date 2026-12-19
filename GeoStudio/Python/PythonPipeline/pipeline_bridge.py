# -*- coding: utf-8 -*-
"""
GeoStudio - High-Performance Python Processing Pipeline Bridge
CLI entry point and task dispatcher for LiDAR, Terrain, Hydrology, Remote Sensing, and Vector processing.
Communicates progress and JSON results back to the .NET host process.
"""

import os
import sys
import argparse
import traceback
import importlib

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


def _get_task_runner(task_name):
    if task_name not in TASK_MODULE_MAP:
        return None
    mod_name, func_name = TASK_MODULE_MAP[task_name]
    mod = importlib.import_module(f"tasks.{mod_name}")
    return getattr(mod, func_name)


def main():
    parser = argparse.ArgumentParser(description="GeoStudio Python Pipeline Bridge")
    parser.add_argument("--task", required=True, help="Task identifier")
    parser.add_argument("--input", help="Primary input file path")
    parser.add_argument("--output", help="Output file path")
    parser.add_argument("--mode", default=None, help="Sub-mode identifier")
    parser.add_argument("--param1", help="Generic parameter 1")
    parser.add_argument("--param2", help="Generic parameter 2")

    args = parser.parse_args()

    runner = _get_task_runner(args.task)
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
