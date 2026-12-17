using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using OSGeo.GDAL;

namespace GeoStudio.UI.Dialogs.Common
{
    public static partial class ToolSchemas
    {
        public static ToolSchema Slope(string? initialRasterPath = null, Action<string, bool>? onSlopeReady = null)
        {
            return new()
            {
                Title = "Slope Analysis",
                TaskName = "terrain",
                Mode = "slope",
                ActionText = "⛰️ Compute Slope",
                RunningStatus = "Computing slope raster...",
                LoadOutputToMap = false,
                Fields = new List<ToolParamField>
                {
                    new()
                    {
                        Key = "input",
                        Label = "Source Elevation Surface (DEM / DSM):",
                        Type = ToolParamType.Layer,
                        Filter = RasterFilter,
                        LayerFilter = IsRasterOrElevation,
                        InitialLayerPath = initialRasterPath
                    },
                    new()
                    {
                        Key = "unit",
                        Label = "Slope Format:",
                        Type = ToolParamType.Choice,
                        Choices = new[] { "Percent (%)", "Degrees (°)" },
                        DefaultValue = "Percent (%)"
                    },
                    new()
                    {
                        Key = "output",
                        Label = "Output Slope GeoTIFF (leave blank for temporary file):",
                        Type = ToolParamType.OutputFile,
                        Filter = "GeoTIFF (*.tif)|*.tif|All Files (*.*)|*.*",
                        SourceFieldKey = "input",
                        AutoOutputSuffix = "_slope.tif"
                    },
                    new() { Key = "zoom", Label = "Zoom map to slope layer when ready", Type = ToolParamType.Bool, DefaultChecked = false }
                },
                BuildArgs = v =>
                {
                    string input = v.GetValueOrDefault("input") ?? string.Empty;
                    string unit = (v.GetValueOrDefault("unit") ?? "Percent (%)").Contains("Percent", StringComparison.OrdinalIgnoreCase) ? "percent" : "degree";
                    string output = v.GetValueOrDefault("output") ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(output) && !string.IsNullOrEmpty(input))
                    {
                        string slopeDir = Path.Combine(Path.GetTempPath(), "GeoStudio", "Slope");
                        Directory.CreateDirectory(slopeDir);
                        output = Path.Combine(slopeDir, $"{Path.GetFileNameWithoutExtension(input)}_slope_{Guid.NewGuid().ToString("N")[..6]}.tif");
                    }
                    return new ToolPipelineArgs(
                        Task: "terrain",
                        InputFile: input,
                        OutputFile: output,
                        Mode: "slope",
                        Param1: unit);
                },
                OnSuccessAsync = (res, v, _) =>
                {
                    if (!string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                    {
                        onSlopeReady?.Invoke(res.OutputFilePath, IsTrue(v, "zoom"));
                    }
                    return Task.CompletedTask;
                }
            };
        }

        public static ToolSchema Contour(string? initialRasterPath = null, Action<string, string, bool, double>? onContourReady = null)
        {
            var colorMap = new Dictionary<string, string>
            {
                ["Topographic Amber (#D97706)"] = "#D97706",
                ["Deep Bronze (#92400E)"] = "#92400E",
                ["Emerald Green (#059669)"] = "#059669",
                ["Cyan Blue (#0284C7)"] = "#0284C7",
                ["Charcoal Slate (#334155)"] = "#334155"
            };

            return new()
            {
                Title = "Contour Generator",
                TaskName = "terrain",
                Mode = "contours",
                ActionText = "⚡ Generate Contours",
                RunningStatus = "Extracting contour lines...",
                LoadOutputToMap = false,
                Fields = new List<ToolParamField>
                {
                    new()
                    {
                        Key = "input",
                        Label = "Source Elevation Surface (DEM / DSM):",
                        Type = ToolParamType.Layer,
                        Filter = RasterFilter,
                        LayerFilter = IsRasterOrElevation,
                        InitialLayerPath = initialRasterPath
                    },
                    new() { Key = "param1", Label = "Contour Interval:", Type = ToolParamType.Number, DefaultValue = "10", UnitSuffix = "m" },
                    new() { Key = "param2", Label = "Base Elevation:", Type = ToolParamType.Number, DefaultValue = "0", UnitSuffix = "m" },
                    new()
                    {
                        Key = "color",
                        Label = "Contour Line Color:",
                        Type = ToolParamType.Choice,
                        Choices = new[]
                        {
                            "Topographic Amber (#D97706)",
                            "Deep Bronze (#92400E)",
                            "Emerald Green (#059669)",
                            "Cyan Blue (#0284C7)",
                            "Charcoal Slate (#334155)"
                        },
                        DefaultValue = "Topographic Amber (#D97706)"
                    },
                    new() { Key = "zoom", Label = "Zoom map to contour layer when ready", Type = ToolParamType.Bool, DefaultChecked = true }
                },
                Validate = v =>
                {
                    if (!double.TryParse(v.GetValueOrDefault("param1"), NumberStyles.Float, CultureInfo.InvariantCulture, out double iv) || iv <= 0)
                        return "Please enter a valid positive contour interval (e.g. 5, 10, 20).";
                    return null;
                },
                OnSuccessAsync = (res, v, _) =>
                {
                    if (!string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                    {
                        double.TryParse(v.GetValueOrDefault("param1"), NumberStyles.Float, CultureInfo.InvariantCulture, out double interval);
                        string colorChoice = v.GetValueOrDefault("color") ?? string.Empty;
                        string colorHex = colorMap.GetValueOrDefault(colorChoice, "#D97706");
                        bool zoomTo = IsTrue(v, "zoom");
                        onContourReady?.Invoke(res.OutputFilePath, colorHex, zoomTo, interval);
                    }
                    return Task.CompletedTask;
                }
            };
        }

        public static ToolSchema Viewshed(MainWindow main, string? initialRasterPath = null)
        {
            void UpdateDemCenter(ToolFieldContext ctx)
            {
                string? dem = ctx.GetValue("input");
                if (string.IsNullOrEmpty(dem) || !File.Exists(dem)) return;
                try
                {
                    using var ds = Gdal.Open(dem, Access.GA_ReadOnly);
                    if (ds != null)
                    {
                        double[] gt = new double[6];
                        ds.GetGeoTransform(gt);
                        double cx = gt[0] + (ds.RasterXSize * gt[1]) / 2.0;
                        double cy = gt[3] + (ds.RasterYSize * gt[5]) / 2.0;
                        string fmt = (Math.Abs(cx) <= 180 && Math.Abs(cy) <= 90) ? "F6" : "F2";
                        ctx.SetValue("obs_x", cx.ToString(fmt, CultureInfo.InvariantCulture));
                        ctx.SetValue("obs_y", cy.ToString(fmt, CultureInfo.InvariantCulture));
                        ctx.SetStatus("Observer coordinates centered on DEM extent.");
                    }
                }
                catch { }
            }

            return new()
            {
                Title = "3D Line-of-Sight Viewshed Analysis",
                TaskName = "viewshed",
                ActionText = "👁️ Compute Viewshed",
                RunningStatus = "Computing line-of-sight viewshed...",
                LoadOutputToMap = false,
                CloseOnSuccess = false,
                OnInit = UpdateDemCenter,
                Fields = new List<ToolParamField>
                {
                    new() { Key = "input", Label = "Input DEM Elevation Surface:", Type = ToolParamType.Layer, Filter = RasterFilter, LayerFilter = IsRasterOrElevation, InitialLayerPath = initialRasterPath, OnChanged = UpdateDemCenter },
                    new() { Key = "obs_x", Label = "Observer X Coordinate:", Type = ToolParamType.Number, DefaultValue = "0" },
                    new() { Key = "obs_y", Label = "Observer Y Coordinate:", Type = ToolParamType.Number, DefaultValue = "0" },
                    new() { Key = "obs_h", Label = "Observer Height Above Ground:", Type = ToolParamType.Number, DefaultValue = "2.0", UnitSuffix = "m" },
                    new() { Key = "tgt_h", Label = "Target Height Above Ground:", Type = ToolParamType.Number, DefaultValue = "0.0", UnitSuffix = "m" },
                    new() { Key = "max_dist", Label = "Max Visibility Radius:", Type = ToolParamType.Number, DefaultValue = "5000", UnitSuffix = "m" },
                    new() { Key = "curv", Label = "Earth Curvature Coefficient:", Type = ToolParamType.Number, DefaultValue = "0.85714" },
                    new() { Key = "load_to_map", Label = "Add viewshed raster to map canvas", Type = ToolParamType.Bool, DefaultChecked = true },
                    new() { Key = "output", Label = "Output GeoTIFF:", Type = ToolParamType.OutputFile, Filter = GeoTiffFilter, SourceFieldKey = "input", AutoOutputSuffix = "_Viewshed.tif" }
                },
                BuildArgs = v =>
                {
                    var vsParams = new
                    {
                        observer_x = ParseDouble(v, "obs_x", 0.0),
                        observer_y = ParseDouble(v, "obs_y", 0.0),
                        observer_h = Math.Max(0.1, ParseDouble(v, "obs_h", 2.0)),
                        target_h = Math.Max(0.0, ParseDouble(v, "tgt_h", 0.0)),
                        max_distance = Math.Max(1.0, ParseDouble(v, "max_dist", 5000.0)),
                        curvature_coeff = ParseDouble(v, "curv", 0.85714)
                    };
                    return new ToolPipelineArgs("viewshed", v.GetValueOrDefault("input"), v.GetValueOrDefault("output"), null, JsonSerializer.Serialize(vsParams));
                },
                OnSuccessAsync = async (res, v, ctx) =>
                {
                    if (!string.IsNullOrEmpty(res.OutputData))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(res.OutputData);
                            var root = doc.RootElement;
                            double visKm2 = root.TryGetProperty("visible_km2", out var pVk) ? pVk.GetDouble() : 0.0;
                            double covPct = root.TryGetProperty("coverage_percentage", out var pCp) ? pCp.GetDouble() : 0.0;
                            ctx.SetStatus($"Viewshed complete! Visible: {visKm2:N2} km² ({covPct:F1}% coverage).");
                        }
                        catch { }
                    }
                    if (IsTrue(v, "load_to_map") &&
                        !string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                        await main.LoadRasterFile(res.OutputFilePath);
                }
            };
        }
    }
}
