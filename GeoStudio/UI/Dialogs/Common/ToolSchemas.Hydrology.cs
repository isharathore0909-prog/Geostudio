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

            var presetMap = new Dictionary<string, string>
            {
                ["Standard (0.25 ha / 2,500 m² — medium channels)"] = "area:0.25",
                ["Detailed (0.05 ha / 500 m² — minor gullies & rills)"] = "area:0.05",
                ["Major Catchments (1.0 ha / 10,000 m² — principal basins)"] = "area:1.0",
                ["Regional / Satellite DEM (10 ha — coarse terrain)"] = "area:10.0",
                ["Custom Cell Threshold..."] = "custom"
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
                ActionText = "💧 Delineate Watershed",
                RunningStatus = "Initializing hydrological modeling pipeline...",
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
                        Key = "preset",
                        Label = "Stream Initiation Threshold (Drainage Area):",
                        Type = ToolParamType.Choice,
                        Choices = new[]
                        {
                            "Standard (0.25 ha / 2,500 m² — medium channels)",
                            "Detailed (0.05 ha / 500 m² — minor gullies & rills)",
                            "Major Catchments (1.0 ha / 10,000 m² — principal basins)",
                            "Regional / Satellite DEM (10 ha — coarse terrain)",
                            "Custom Cell Threshold..."
                        },
                        DefaultValue = "Standard (0.25 ha / 2,500 m² — medium channels)",
                        OnChanged = ctx =>
                        {
                            string p = presetMap.GetValueOrDefault(ctx.GetValue("preset") ?? string.Empty, "area:0.25");
                            string? suggestedLen = p switch
                            {
                                "area:0.05" => "10",
                                "area:0.25" => "20",
                                "area:1.0" => "35",
                                "area:10.0" => "100",
                                _ => null
                            };
                            if (suggestedLen != null) ctx.SetValue("min_stream_len", suggestedLen);
                        }
                    },
                    new()
                    {
                        Key = "threshold",
                        Label = "Custom Threshold (Cells):",
                        Type = ToolParamType.Number,
                        DefaultValue = "2000",
                        EnabledWhen = v => presetMap.GetValueOrDefault(v.GetValueOrDefault("preset") ?? string.Empty, "area:0.25") == "custom"
                    },
                    new()
                    {
                        Key = "mode_label",
                        Label = "Delineation Mode & Output Format:",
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
                    new() { Key = "min_stream_len", Label = "Min Stream Length:", Type = ToolParamType.Number, DefaultValue = "20", UnitSuffix = "m" },
                    new() { Key = "create_catchments", Label = "Create watershed areas showing drainage to streams", Type = ToolParamType.Bool, DefaultChecked = true },
                    new() { Key = "generate_streams", Label = "Generate drainage stream network (vector lines)", Type = ToolParamType.Bool, DefaultChecked = true },
                    new() { Key = "smooth_streams", Label = "Smooth streams to improve appearance", Type = ToolParamType.Bool, DefaultChecked = true },
                    new() { Key = "breach_depressions", Label = "Breach road embankments (Least-Cost) before filling", Type = ToolParamType.Bool, DefaultChecked = false },
                    new() { Key = "auto_fill", Label = "Fill remaining sinks & flats (Wang & Liu Priority-Flood)", Type = ToolParamType.Bool, DefaultChecked = true },
                    new() { Key = "smooth_dsm", Label = "Apply Gaussian filter to eliminate DSM noise", Type = ToolParamType.Bool, DefaultChecked = false },
                    new() { Key = "load_to_map", Label = "Add resulting layer to map canvas", Type = ToolParamType.Bool, DefaultChecked = true },
                    new() { Key = "zoom_to", Label = "Zoom to delineated watershed extent", Type = ToolParamType.Bool, DefaultChecked = true },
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
                    string p = presetMap.GetValueOrDefault(v.GetValueOrDefault("preset") ?? string.Empty, "area:0.25");
                    if (p == "custom" && (!int.TryParse(v.GetValueOrDefault("threshold"), out int th) || th <= 0))
                        return "Please enter a valid positive stream accumulation threshold (e.g. 500, 2000, 10000).";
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

                    string presetVal = presetMap.GetValueOrDefault(v.GetValueOrDefault("preset") ?? string.Empty, "area:0.25");
                    double? thresholdAreaHa = null;
                    if (presetVal.StartsWith("area:") && double.TryParse(presetVal.Substring(5), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double parsedArea))
                        thresholdAreaHa = parsedArea;

                    var optionsObj = new
                    {
                        auto_fill = IsTrue(v, "auto_fill"),
                        breach_depressions = IsTrue(v, "breach_depressions"),
                        smooth_surface = IsTrue(v, "smooth_dsm"),
                        format = outputFormat,
                        vectorize = vectorize && IsTrue(v, "create_catchments"),
                        generate_streams = IsTrue(v, "generate_streams"),
                        smooth_streams = IsTrue(v, "smooth_streams"),
                        min_stream_len = minLen,
                        threshold_area_ha = thresholdAreaHa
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
