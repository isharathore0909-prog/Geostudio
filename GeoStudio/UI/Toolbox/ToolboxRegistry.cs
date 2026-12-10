using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using GeoStudio.Models;
using GeoStudio.UI.Dialogs;
using GeoStudio.UI.Dialogs.Common;
using GeoStudio.UI.Dialogs.Hydrology;
using GeoStudio.UI.Dialogs.Raster;
using GeoStudio.UI.Dialogs.Routing;

namespace GeoStudio.UI.Toolbox
{
    /// <summary>
    /// Registry of GeoStudio's existing geospatial tools and dialog boxes,
    /// presented in a unified QGIS / ArcGIS-style Processing Toolbox tree.
    /// </summary>
    public static class ToolboxRegistry
    {
        private static List<ToolboxAlgorithm>? _algorithms;

        public static IReadOnlyList<ToolboxAlgorithm> GetAllAlgorithms()
        {
            if (_algorithms != null) return _algorithms;

            var dummyArgs = new RoutedEventArgs();

            _algorithms = new List<ToolboxAlgorithm>
            {
                // =========================================================
                // 1. TERRAIN & EARTHWORK
                // =========================================================
                Tool("slope", "Slope Analysis", "Terrain & Earthwork", "⛰️",
                    "Compute terrain slope shader on the active DEM.",
                    mw => mw.MenuSlope_Click(mw, dummyArgs)),
                Tool("aspect", "Aspect Analysis", "Terrain & Earthwork", "🧭",
                    "Compute downslope aspect azimuth shader on the active DEM.",
                    mw => mw.MenuAspect_Click(mw, dummyArgs)),
                Tool("hillshade", "Hillshade", "Terrain & Earthwork", "🌄",
                    "Render shaded relief hillshade on the active DEM.",
                    mw => mw.MenuHillshade_Click(mw, dummyArgs)),
                Tool("elevation_atlas", "3D Shaded Relief (Atlas)", "Terrain & Earthwork", "🗺️",
                    "Apply color-ramped Atlas elevation shading.",
                    mw => mw.MenuElevation_Click(mw, dummyArgs)),
                Tool("tri", "Terrain Ruggedness Index (TRI)", "Terrain & Earthwork", "🪨",
                    "Compute Terrain Ruggedness Index on the active DEM.",
                    mw => mw.MenuTri_Click(mw, dummyArgs)),
                Tool("tpi", "Topographic Position Index (TPI)", "Terrain & Earthwork", "📐",
                    "Compute Topographic Position Index on the active DEM.",
                    mw => mw.MenuTpi_Click(mw, dummyArgs)),
                Tool("twi", "Topographic Wetness Index (TWI)", "Terrain & Earthwork", "💧",
                    "Compute Topographic Wetness Index on the active DEM.",
                    mw => mw.MenuTwi_Click(mw, dummyArgs)),
                Tool("curvature", "Terrain Curvature", "Terrain & Earthwork", "〰️",
                    "Compute surface curvature on the active DEM.",
                    mw => mw.MenuCurvature_Click(mw, dummyArgs)),
                Tool("elevation_profile", "Elevation Profile Transect", "Terrain & Earthwork", "📈",
                    "Draw a cross-section line across a DEM to extract elevation profile.",
                    mw => mw.MenuProfile_Click(mw, dummyArgs)),
                Tool("contour", "Contour Generator", "Terrain & Earthwork", "〰️",
                    "Generate vector elevation contours from a DEM.",
                    mw => mw.MenuContour_Click(mw, dummyArgs)),
                Tool("cut_fill", "Cut & Fill Volume", "Terrain & Earthwork", "🚜",
                    "Calculate earthwork cut & fill volumes between DEM surfaces.",
                    mw => mw.MenuCutFill_Click(mw, dummyArgs)),
                Tool("volumetric", "Volumetric & Stage-Storage Analysis", "Terrain & Earthwork", "📦",
                    "Compute reservoir volume and stage-storage capacity.",
                    mw => mw.MenuVolumetric_Click(mw, dummyArgs)),
                Tool("viewshed", "Viewshed Line-of-Sight Analysis", "Terrain & Earthwork", "👁️",
                    "Determine visible terrain areas from an observer point.",
                    mw => mw.MenuViewshed_Click(mw, dummyArgs)),

                // =========================================================
                // 2. HYDROLOGY
                // =========================================================
                Tool("watershed", "Watershed & Stream Delineation", "Hydrology", "💧",
                    "Delineate watershed basins, flow accumulation, and stream networks.",
                    mw => mw.MenuWatershed_Click(mw, dummyArgs)),
                Tool("flood_s1", "Sentinel-1 SAR Flood Mapping", "Hydrology", "🌊",
                    "Detect flood inundation extent from Sentinel-1 SAR imagery.",
                    mw => ShowOwned(new FloodMappingWindow(mw), mw)),
                Tool("crop_water", "Crop Water Planner", "Hydrology", "🌾",
                    "Plan crop irrigation and water demand budgets.",
                    mw => ShowOwned(new CropWaterPlannerWindow(), mw)),
                Tool("recharge_boq", "Groundwater Recharge BOQ", "Hydrology", "🏗️",
                    "Calculate groundwater recharge structure BOQ estimates.",
                    mw => ShowOwned(new RechargeBoqWindow(), mw)),

                // =========================================================
                // 3. LIDAR & POINT CLOUD
                // =========================================================
                Tool("lidar_ground", "Classify Ground (SMRF)", "LiDAR & Point Cloud", "☁️",
                    "Segment bare-earth ground points (ASPRS Class 2).",
                    mw => mw.BtnLidarClassifyGround_Click(mw, dummyArgs)),
                Tool("lidar_buildings", "Classify Buildings", "LiDAR & Point Cloud", "🏢",
                    "Classify building roof points (ASPRS Class 6).",
                    mw => mw.BtnLidarClassifyBuildings_Click(mw, dummyArgs)),
                Tool("lidar_buildings_vec", "Extract Building Footprints", "LiDAR & Point Cloud", "🏘️",
                    "Extract vector building footprints from classified LiDAR.",
                    mw => mw.BtnLidarClassifyBuildingsVector_Click(mw, dummyArgs)),
                Tool("lidar_trees", "Individual Tree Detection", "LiDAR & Point Cloud", "🌳",
                    "Detect individual tree crowns and heights from LiDAR.",
                    mw => mw.BtnLidarDetectTrees_Click(mw, dummyArgs)),
                Tool("lidar_veg", "Classify Vegetation", "LiDAR & Point Cloud", "🌲",
                    "Classify low, medium, and high vegetation (ASPRS Classes 3–5).",
                    mw => mw.BtnLidarClassifyVeg_Click(mw, dummyArgs)),
                Tool("lidar_filter", "LiDAR Class Filter & Export", "LiDAR & Point Cloud", "🔍",
                    "Filter and export specific ASPRS point cloud classes.",
                    mw => mw.BtnLidarFilterClasses_Click(mw, dummyArgs)),
                Tool("lidar_3d", "Open 3D Point Cloud / Terrain Viewer", "LiDAR & Point Cloud", "🧊",
                    "Launch the interactive 3D Point Cloud & Terrain visualizer.",
                    mw => mw.Btn3dMesh_Click(mw, dummyArgs)),

                // =========================================================
                // 4. RASTER & REMOTE SENSING
                // =========================================================
                Tool("ndvi", "Spectral Indices (NDVI / NDWI / NDBI / EVI)", "Raster & Remote Sensing", "🛰️",
                    "Compute multispectral vegetation, water, and built-up indices.",
                    mw => mw.OpenSpectralIndicesDialog("NDVI")),
                Tool("savi", "SAVI (Soil Adjusted Vegetation Index)", "Raster & Remote Sensing", "🌱",
                    "Compute Soil Adjusted Vegetation Index (L = 0.5) for sparse canopies.",
                    mw => mw.OpenSpectralIndicesDialog("SAVI")),
                Tool("ndsi", "NDSI (Normalized Difference Snow Index)", "Raster & Remote Sensing", "❄️",
                    "Delineate snow and ice cover using Green and SWIR1 bands.",
                    mw => mw.OpenSpectralIndicesDialog("NDSI")),
                Tool("band_math", "Raster Band Math Calculator", "Raster & Remote Sensing", "🧮",
                    "Evaluate custom numpy band-math expressions (e.g. (B4 - B3) / (B4 + B3)).",
                    mw => ShowOwned(new RasterMathPcaWindow(mw, "band_math"), mw)),
                Tool("raster_pca", "Principal Component Analysis (PCA)", "Raster & Remote Sensing", "📉",
                    "Compute multi-band raster Principal Component Analysis.",
                    mw => ShowOwned(new RasterMathPcaWindow(mw, "raster_pca"), mw)),
                Tool("clip_raster", "Clip Raster by Mask / Extent", "Raster & Remote Sensing", "✂️",
                    "Clip a raster dataset using a vector polygon mask or extent.",
                    mw => mw.MenuClipRaster_Click(mw, dummyArgs)),
                Tool("raster_stats", "Raster Band Statistics", "Raster & Remote Sensing", "📊",
                    "Inspect min, max, mean, std dev, and band statistics.",
                    mw => mw.MenuRasterStats_Click(mw, dummyArgs)),
                Tool("compress_raster", "Compress & Convert Raster (COG/TIFF)", "Raster & Remote Sensing", "🗜️",
                    "Compress or re-encode raster layers with DEFLATE/LZW/ZSTD.",
                    mw => mw.MenuCompressRaster_Click(mw, dummyArgs)),
                Tool("landsat_lst", "Landsat Land Surface Temperature (LST)", "Raster & Remote Sensing", "🌡️",
                    "Estimate Land Surface Temperature from Landsat thermal bands.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.LandsatLst(mw)), mw)),
                Tool("lulc", "LULC Land Cover Intelligence", "Raster & Remote Sensing", "🗺️",
                    "Automated Land Use / Land Cover classification.",
                    mw => mw.MenuLulc_Click(mw, dummyArgs)),
                Tool("toposheet", "Toposheet Georeferencer", "Raster & Remote Sensing", "📍",
                    "Georeference scanned Survey of India / topographic map sheets.",
                    mw => mw.MenuToposheetTool_Click(mw, dummyArgs)),

                // =========================================================
                // 5. RADAR & SAR PROCESSING
                // =========================================================
                Tool("speckle_filter", "SAR Speckle Filter", "Radar & SAR Processing", "📡",
                    "Reduce SAR speckle noise using Lee, Frost, or Gamma-MAP filtering.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.SpeckleFilter(mw, mw.ActiveRasterFilePath)), mw)),
                Tool("radar_calibration", "Radiometric Calibration (Sigma0)", "Radar & SAR Processing", "📶",
                    "Calibrate SAR digital numbers to Sigma0 backscatter.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.RadarCalibration(mw, mw.ActiveRasterFilePath)), mw)),
                Tool("thermal_noise", "SAR Thermal Noise Removal", "Radar & SAR Processing", "🔇",
                    "Remove additive thermal noise from Sentinel-1 SAR products.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.ThermalNoiseRemoval(mw, mw.ActiveRasterFilePath)), mw)),
                Tool("range_doppler_tc", "Range-Doppler Terrain Correction", "Radar & SAR Processing", "🌐",
                    "Orthorectify SAR imagery using Range-Doppler geometry and DEM.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.SarTerrainCorrection(mw, mw.ActiveRasterFilePath)), mw)),
                Tool("sar_scatter", "SAR Backscatter Scatter Plot", "Radar & SAR Processing", "📈",
                    "Analyze dual-pol SAR backscatter distribution.",
                    mw => ShowOwned(new SarScatterPlotWindow(mw), mw)),

                // =========================================================
                // 6. VECTOR & GEOPROCESSING
                // =========================================================
                Tool("vec_buffer", "Buffer", "Vector & Geoprocessing", "⭕",
                    "Create fixed-distance buffer polygons around vector features.",
                    mw => mw.MenuBuffer_Click(mw, dummyArgs)),
                Tool("vec_clip", "Clip Vector", "Vector & Geoprocessing", "✂️",
                    "Clip vector features using an overlay polygon layer.",
                    mw => mw.MenuClipVector_Click(mw, dummyArgs)),
                Tool("vec_intersect", "Intersect", "Vector & Geoprocessing", "✖️",
                    "Compute geometric intersection of two vector layers.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.VectorGeoprocessing(mw, "intersect")), mw)),
                Tool("vec_union", "Union", "Vector & Geoprocessing", "🔗",
                    "Compute geometric union of two vector layers.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.VectorGeoprocessing(mw, "union")), mw)),
                Tool("vec_difference", "Difference / Erase", "Vector & Geoprocessing", "➖",
                    "Erase overlay features from the input vector layer.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.VectorGeoprocessing(mw, "difference")), mw)),
                Tool("vec_csv_import", "Import CSV XY Points", "Vector & Geoprocessing", "📄",
                    "Load a delimited CSV table with X/Y columns as a point vector layer.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.VectorIo(mw, "csv_import")), mw)),
                Tool("vec_export", "Export / Convert Vector Layer", "Vector & Geoprocessing", "💾",
                    "Export vector layers to GeoJSON, GeoPackage, Shapefile, KML, or CSV.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.VectorIo(mw, "export")), mw)),
                Tool("vec_reproject", "Reproject Vector Layer", "Vector & Geoprocessing", "🌐",
                    "Reproject a vector layer to a target EPSG/CRS.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.VectorIo(mw, "reproject")), mw)),
                Tool("vec_merge", "Merge Vector Layers", "Vector & Geoprocessing", "📥",
                    "Combine two vector layers into a single feature collection.",
                    mw => ShowOwned(new GenericToolDialog(mw, ToolSchemas.VectorIo(mw, "merge")), mw)),
                Tool("vec_dissolve", "Dissolve", "Vector & Geoprocessing", "🧩",
                    "Merge adjacent or matching vector geometries.",
                    mw => mw.MenuDissolve_Click(mw, dummyArgs)),
                Tool("vec_convex_hull", "Convex Hull", "Vector & Geoprocessing", "🔷",
                    "Generate minimum bounding convex hull polygons.",
                    mw => mw.MenuConvexHull_Click(mw, dummyArgs)),
                Tool("vec_centroids", "Feature Centroids", "Vector & Geoprocessing", "🎯",
                    "Extract geometric centroid points from polygons/lines.",
                    mw => mw.MenuCentroids_Click(mw, dummyArgs)),
                Tool("vec_voronoi", "Voronoi Polygons", "Vector & Geoprocessing", "🕸️",
                    "Generate Thiessen / Voronoi polygons from point features.",
                    mw => mw.MenuVoronoi_Click(mw, dummyArgs)),
                Tool("vec_transpose", "Transpose Attribute Fields", "Vector & Geoprocessing", "📋",
                    "Pivot or transpose vector attribute table columns and rows.",
                    mw =>
                    {
                        var vecLayers = mw.Layers.Where(l => l.Type == LayerType.Vector).ToList();
                        var dlg = new TransposeFieldsWindow(vecLayers, vecLayers.FirstOrDefault(), path =>
                        {
                            _ = mw.OpenDroppedFilesAsync(new[] { path });
                        });
                        ShowOwned(dlg, mw);
                    }),

                // =========================================================
                // 7. SPATIAL INTERPOLATION & ROUTING
                // =========================================================
                Tool("spatial_interp", "Spatial Interpolation (IDW / Kriging)", "Spatial Interpolation", "🎯",
                    "Interpolate continuous raster surfaces from point observations.",
                    mw => mw.MenuSpatialInterpolation_Click(mw, dummyArgs)),
                Tool("routing", "Network Routing & Shortest Path", "Network & Routing", "🛣️",
                    "Compute shortest path and network routing on road layers.",
                    mw => ShowOwned(new RoutingWindow(mw), mw)),

                // =========================================================
                // 8. CARTOGRAPHY & LAYOUT
                // =========================================================
                Tool("map_layout", "Print & Map Layout Composer", "Cartography & Layout", "🖨️",
                    "Open the standalone cartographic print layout designer.",
                    mw => mw.BtnPrint_Click(mw, dummyArgs)),
            };

            return _algorithms;
        }

        public static List<ToolboxCategoryGroup> GetGroupedAlgorithms(string? searchQuery = null)
        {
            var all = GetAllAlgorithms();
            string q = (searchQuery ?? string.Empty).Trim().ToLowerInvariant();

            var filtered = string.IsNullOrEmpty(q)
                ? all
                : all.Where(a => a.SearchText.Contains(q)).ToList();

            return filtered
                .GroupBy(a => a.Category)
                .Select(g => new ToolboxCategoryGroup
                {
                    Name = g.Key,
                    Icon = g.First().Icon,
                    IsExpanded = !string.IsNullOrEmpty(q),
                    Algorithms = new System.Collections.ObjectModel.ObservableCollection<ToolboxAlgorithm>(g)
                })
                .ToList();
        }

        private static ToolboxAlgorithm Tool(string id, string name, string category, string icon, string desc, Action<MainWindow> launch) => new()
        {
            Id = id,
            Name = name,
            Category = category,
            Icon = icon,
            Description = desc,
            Launch = launch
        };

        private static void ShowOwned(Window dlg, MainWindow owner)
        {
            dlg.Owner = owner;
            dlg.Show();
        }
    }
}
