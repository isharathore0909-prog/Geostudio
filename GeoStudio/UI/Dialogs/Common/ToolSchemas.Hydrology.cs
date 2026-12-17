using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace GeoStudio.UI.Dialogs.Common
{
    public static partial class ToolSchemas
    {
        public static ToolSchema Watershed(MainWindow main, string? initialRasterPath = null)
        {
            var modeMap = new Dictionary<string, string>
            {
                ["Both (Vector Catchment Polygons & Raster GeoTIFF)"] = "watershed_both",
                ["Catchment Basins - Vector Polygons (GeoJSON)"] = "watershed_vector",
                ["Catchment Basins - Raster Grid (GeoTIFF)"] = "watershed_raster",
                ["Stream Channel Network (Strahler Orders)"] = "stream_network",
                ["D8 Flow Direction (ESRI Direction Codes)"] = "flowdir",
                ["Topological Flow Accumulation Grid"] = "flowaccum",
                ["Sink-Filled Surface (Barnes Priority-Flood)"] = "fillsinks"
            };

            var engineMap = new Dictionary<string, string>
            {
                ["GRASS"] = "grass",
                ["Whitebox"] = "whitebox"
            };

            void UpdateOutputSuffix(ToolFieldContext ctx)
            {
                string modeChoice = ctx.GetValue("mode_label") ?? string.Empty;
                string tag = modeMap.GetValueOrDefault(modeChoice, "watershed_both");
                string suffix = tag switch
                {
                    "watershed_vector" => "_watersheds.geojson",
                    "watershed_raster" => "_watersheds.tif",
                    "stream_network" => "_streams.geojson",
                    "flowdir" => "_flowdir.tif",
                    "flowaccum" => "_flowaccum.tif",
                    "fillsinks" => "_filled.tif",
                    _ => "_watersheds.tif"
                };
                ctx.SetOutputAutoPath("output", ctx.GetValue("input"), suffix);
            }

            return new()
            {
                Title = "Watershed & Basin Delineation",
                TaskName = "watershed",
                ActionText = "Run",
                RunningStatus = "Running hydrological modeling pipeline...",
                LoadOutputToMap = false,
                CloseOnSuccess = false,
                OnInit = UpdateOutputSuffix,
                Fields = new List<ToolParamField>
                {
                    new()
                    {
                        Key = "input",
                        Label = "Input Elevation Surface (DEM / DSM):",
                        Type = ToolParamType.Layer,
                        Filter = RasterFilter,
                        LayerFilter = IsRasterOrElevation,
                        InitialLayerPath = initialRasterPath,
                        OnChanged = UpdateOutputSuffix
                    },
                    new()
                    {
                        Key = "mode_label",
                        Label = "Output Type / Mode:",
                        Type = ToolParamType.Choice,
                        Choices = new[]
                        {
                            "Both (Vector Catchment Polygons & Raster GeoTIFF)",
                            "Catchment Basins - Vector Polygons (GeoJSON)",
                            "Catchment Basins - Raster Grid (GeoTIFF)",
                            "Stream Channel Network (Strahler Orders)",
                            "D8 Flow Direction (ESRI Direction Codes)",
                            "Topological Flow Accumulation Grid",
                            "Sink-Filled Surface (Barnes Priority-Flood)"
                        },
                        DefaultValue = "Both (Vector Catchment Polygons & Raster GeoTIFF)",
                        OnChanged = UpdateOutputSuffix
                    },
                    new()
                    {
                        Key = "threshold",
                        Label = "Custom Threshold (Cells):",
                        Type = ToolParamType.Number,
                        DefaultValue = "2000"
                    },
                    new()
                    {
                        Key = "engine_label",
                        Label = "Hydrology Engine:",
                        Type = ToolParamType.Choice,
                        IsAdvanced = true,
                        Choices = new[]
                        {
                            "GRASS",
                            "Whitebox"
                        },
                        DefaultValue = "GRASS"
                    },
                    new() { Key = "min_stream_len", Label = "Minimum Stream Length:", Type = ToolParamType.Number, DefaultValue = "20", UnitSuffix = "m", IsAdvanced = true },
                    new() { Key = "create_catchments", Label = "Create catchment basin polygons", Type = ToolParamType.Bool, DefaultChecked = true, IsAdvanced = true },
                    new() { Key = "generate_streams", Label = "Extract drainage stream network (vector lines)", Type = ToolParamType.Bool, DefaultChecked = true, IsAdvanced = true },
                    new() { Key = "smooth_streams", Label = "Smooth stream geometry", Type = ToolParamType.Bool, DefaultChecked = true, IsAdvanced = true },
                    new() { Key = "breach_depressions", Label = "Breach depressions before filling", Type = ToolParamType.Bool, DefaultChecked = false, IsAdvanced = true },
                    new() { Key = "auto_fill", Label = "Fill remaining sinks & flats", Type = ToolParamType.Bool, DefaultChecked = true, IsAdvanced = true },
                    new() { Key = "smooth_dsm", Label = "Apply Gaussian smoothing to DEM", Type = ToolParamType.Bool, DefaultChecked = false, IsAdvanced = true },
                    new() { Key = "load_to_map", Label = "Open output file after running algorithm", Type = ToolParamType.Bool, DefaultChecked = true },
                    new() { Key = "zoom_to", Label = "Zoom to delineated extent", Type = ToolParamType.Bool, DefaultChecked = true },
                    new()
                    {
                        Key = "output",
                        Label = "Output Dataset Path:",
                        Type = ToolParamType.OutputFile,
                        Filter = "GeoTIFF / GeoJSON (*.tif;*.geojson)|*.tif;*.geojson|All Files (*.*)|*.*",
                        SourceFieldKey = "input",
                        AutoOutputSuffix = "_watersheds.tif"
                    }
                },
                Validate = v =>
                {
                    if (!int.TryParse(v.GetValueOrDefault("threshold"), out int th) || th <= 0)
                        return "Please enter a valid positive stream accumulation threshold (e.g. 500, 2000, 50000).";
                    return null;
                },
                BuildArgs = v =>
                {
                    string modeTag = modeMap.GetValueOrDefault(v.GetValueOrDefault("mode_label") ?? string.Empty, "watershed_both");
                    string taskMode = modeTag switch
                    {
                        "stream_network" => "stream_network",
                        "flowdir" => "flowdir",
                        "flowaccum" => "flowaccum",
                        "fillsinks" => "fillsinks",
                        _ => "watershed"
                    };
                    string outputFormat = modeTag switch
                    {
                        "watershed_raster" => "raster",
                        "watershed_vector" => "vector",
                        _ => "both"
                    };
                    bool vectorize = modeTag != "watershed_raster" && modeTag != "flowdir" && modeTag != "flowaccum" && modeTag != "fillsinks";
                    double minLen = ParseDouble(v, "min_stream_len", 30.0);

                    string engineTag = engineMap.GetValueOrDefault(v.GetValueOrDefault("engine_label") ?? string.Empty, "grass");

                    var optionsObj = new
                    {
                        engine = engineTag,
                        auto_fill = IsTrue(v, "auto_fill"),
                        breach_depressions = IsTrue(v, "breach_depressions"),
                        smooth_surface = IsTrue(v, "smooth_dsm"),
                        format = outputFormat,
                        vectorize = vectorize && IsTrue(v, "create_catchments"),
                        generate_streams = IsTrue(v, "generate_streams"),
                        smooth_streams = IsTrue(v, "smooth_streams"),
                        min_stream_len = minLen,
                        threshold_area_ha = (double?)null
                    };
                    return new ToolPipelineArgs(
                        Task: "watershed",
                        InputFile: v.GetValueOrDefault("input"),
                        OutputFile: v.GetValueOrDefault("output"),
                        Mode: taskMode,
                        Param1: v.GetValueOrDefault("threshold"),
                        Param2: JsonSerializer.Serialize(optionsObj));
                },
                OnSuccessAsync = async (res, v, ctx) =>
                {
                    string modeTag = modeMap.GetValueOrDefault(v.GetValueOrDefault("mode_label") ?? string.Empty, "watershed_both");
                    bool loadToMap = IsTrue(v, "load_to_map");
                    bool zoom = IsTrue(v, "zoom_to");
                    bool genStreams = IsTrue(v, "generate_streams");

                    int numBasins = 0;
                    double totalAreaHa = 0;
                    string? vectorFile = null, rasterFile = null, streamsFile = null;
                    if (!string.IsNullOrEmpty(res.OutputData))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(res.OutputData);
                            var root = doc.RootElement;
                            if (root.TryGetProperty("num_basins", out var nb)) numBasins = nb.GetInt32();
                            if (root.TryGetProperty("total_area_ha", out var ta)) totalAreaHa = ta.GetDouble();
                            if (root.TryGetProperty("vector_file", out var vf)) vectorFile = vf.GetString();
                            if (root.TryGetProperty("raster_file", out var rf)) rasterFile = rf.GetString();
                            if (root.TryGetProperty("streams_file", out var sf)) streamsFile = sf.GetString();
                        }
                        catch { }
                    }

                    if (numBasins > 0 || totalAreaHa > 0)
                        ctx.SetStatus($"Delineated {numBasins:N0} basins ({totalAreaHa:N1} ha).");

                    if (loadToMap)
                    {
                        if (!string.IsNullOrEmpty(vectorFile) && File.Exists(vectorFile) && (modeTag == "watershed_vector" || modeTag == "watershed_both"))
                            main.LoadVectorFile(vectorFile, zoomTo: zoom);
                        else if (!string.IsNullOrEmpty(rasterFile) && File.Exists(rasterFile))
                            await main.LoadRasterFile(rasterFile);
                        else if (!string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                        {
                            if (res.OutputFilePath.EndsWith(".geojson", System.StringComparison.OrdinalIgnoreCase))
                                main.LoadVectorFile(res.OutputFilePath, zoomTo: zoom);
                            else
                                await main.LoadRasterFile(res.OutputFilePath);
                        }

                        if (genStreams && !string.IsNullOrEmpty(streamsFile) && File.Exists(streamsFile))
                        {
                            await Task.Delay(200);
                            main.LoadVectorFile(streamsFile, customColor: "#1D4ED8", zoomTo: false);
                        }
                    }
                }
            };
        }
    }
}
