using System.Collections.Generic;
using System.IO;
using GeoStudio.UI.Helpers;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Common
{
    public static partial class ToolSchemas
    {
        public static ToolSchema RadarCalibration(MainWindow main, string? initialRasterPath = null)
        {
            const string s1Label = "Sentinel-1 GRD (calibration-*.xml LUT + Thermal Noise)";
            const string genLabel = "Generic SAR (Linear <-> dB / DN Offset)";
            var calMap = new Dictionary<string, string>
            {
                ["Sigma0 (σ⁰) — Ground Range (Recommended for Flood Mapping)"] = "sigma0",
                ["Gamma0 (γ⁰) — Slant-Range Normal (Forest / Moderate Slopes)"] = "gamma0",
                ["Beta0 (β⁰) — Radar Brightness (Before Terrain Flattening)"] = "beta0"
            };
            var genMap = new Dictionary<string, string>
            {
                ["Linear -> Decibels (dB)"] = "linear_to_db",
                ["Decibels (dB) -> Linear"] = "db_to_linear",
                ["Raw DN -> dB (10*p*log10(DN) + CF)"] = "generic_dn"
            };

            bool IsS1(Dictionary<string, string?> v) => v.GetValueOrDefault("sensor") != genLabel;
            bool IsGen(Dictionary<string, string?> v) => v.GetValueOrDefault("sensor") == genLabel;

            void UpdateXmlAndOutput(ToolFieldContext ctx)
            {
                string? input = ctx.GetValue("input");
                if (!string.IsNullOrEmpty(input))
                {
                    if (string.IsNullOrWhiteSpace(ctx.GetValue("cal_xml")))
                    {
                        string? cal = FileDialogHelper.FindSentinel1SupportXml(input, "calibration-");
                        if (!string.IsNullOrEmpty(cal)) ctx.SetValue("cal_xml", cal);
                    }
                    if (string.IsNullOrWhiteSpace(ctx.GetValue("noise_xml")))
                    {
                        string? noise = FileDialogHelper.FindSentinel1SupportXml(input, "noise-");
                        if (!string.IsNullOrEmpty(noise)) ctx.SetValue("noise_xml", noise);
                    }
                    string calType = calMap.GetValueOrDefault(ctx.GetValue("cal_type") ?? string.Empty, "sigma0");
                    bool db = string.Equals(ctx.GetValue("output_db"), "true", System.StringComparison.OrdinalIgnoreCase);
                    string suffix = ctx.GetValue("sensor") == genLabel ? "_cal" : $"_{calType}{(db ? "_db" : "_linear")}";
                    ctx.SetOutputAutoPath("output", input, $"{suffix}.tif");
                }
            }

            return new()
            {
                Title = "SAR Radiometric Calibration (Sigma0 / dB)",
                TaskName = "radar_backscatter",
                ActionText = "📡 Calibrate SAR",
                RunningStatus = "Calibrating SAR backscatter...",
                LoadOutputToMap = false,
                CloseOnSuccess = false,
                OnInit = UpdateXmlAndOutput,
                Fields = new List<ToolParamField>
                {
                    new()
                    {
                        Key = "input",
                        Label = "Input SAR Raster:",
                        Type = ToolParamType.Layer,
                        Filter = RasterFilter,
                        LayerFilter = IsRasterOrElevation,
                        InitialLayerPath = initialRasterPath,
                        OnChanged = UpdateXmlAndOutput
                    },
                    new()
                    {
                        Key = "sensor",
                        Label = "Sensor / Calibration Mode:",
                        Type = ToolParamType.Choice,
                        Choices = new[] { s1Label, genLabel },
                        DefaultValue = s1Label,
                        OnChanged = UpdateXmlAndOutput
                    },
                    new()
                    {
                        Key = "cal_type",
                        Label = "Backscatter Coefficient:",
                        Type = ToolParamType.Choice,
                        Choices = new List<string>(calMap.Keys),
                        DefaultValue = "Sigma0 (σ⁰) — Ground Range (Recommended for Flood Mapping)",
                        VisibleWhen = IsS1,
                        OnChanged = UpdateXmlAndOutput
                    },
                    new() { Key = "thermal_noise", Label = "Apply Thermal Noise Removal (subtracts noise-*.xml Range + Azimuth LUTs)", Type = ToolParamType.Bool, DefaultChecked = true, VisibleWhen = IsS1 },
                    new() { Key = "cal_xml", Label = "Calibration XML (calibration-*.xml):", Type = ToolParamType.InputFile, Required = false, Filter = "Sentinel-1 Calibration XML (calibration-*.xml)|calibration-*.xml;*.xml|All Files (*.*)|*.*", VisibleWhen = IsS1 },
                    new() { Key = "noise_xml", Label = "Thermal Noise XML (optional noise-*.xml):", Type = ToolParamType.InputFile, Required = false, Filter = "Sentinel-1 Noise XML (noise-*.xml)|noise-*.xml;*.xml|All Files (*.*)|*.*", VisibleWhen = IsS1 },
                    new() { Key = "generic_mode", Label = "Conversion Mode:", Type = ToolParamType.Choice, Choices = new List<string>(genMap.Keys), DefaultValue = "Linear -> Decibels (dB)", VisibleWhen = IsGen },
                    new() { Key = "power_exp", Label = "Power Exp (p):", Type = ToolParamType.Number, DefaultValue = "2.0", VisibleWhen = IsGen },
                    new() { Key = "offset_db", Label = "Calibration Offset (CF dB):", Type = ToolParamType.Number, DefaultValue = "0.0", VisibleWhen = IsGen },
                    new() { Key = "output_db", Label = "Convert output to Decibels (dB)", Type = ToolParamType.Bool, DefaultChecked = true, VisibleWhen = IsS1, OnChanged = UpdateXmlAndOutput },
                    new() { Key = "warp_gcps", Label = "Warp embedded GCPs to WGS84 (EPSG:4326)", Type = ToolParamType.Bool, DefaultChecked = false, VisibleWhen = IsS1 },
                    new() { Key = "load_to_map", Label = "Add calibrated raster to map canvas", Type = ToolParamType.Bool, DefaultChecked = true },
                    new() { Key = "output", Label = "Output GeoTIFF:", Type = ToolParamType.OutputFile, Filter = GeoTiffFilter, SourceFieldKey = "input", AutoOutputSuffix = "_sigma0_db.tif" }
                },
                BuildArgs = v =>
                {
                    string sensor = v.GetValueOrDefault("sensor") == genLabel ? "generic" : "sentinel1";
                    string calType = calMap.GetValueOrDefault(v.GetValueOrDefault("cal_type") ?? string.Empty, "sigma0");
                    string genericMode = genMap.GetValueOrDefault(v.GetValueOrDefault("generic_mode") ?? string.Empty, "linear_to_db");

                    var optionsObj = new
                    {
                        sensor,
                        cal_type = calType,
                        remove_thermal_noise = IsTrue(v, "thermal_noise"),
                        cal_xml_path = string.IsNullOrWhiteSpace(v.GetValueOrDefault("cal_xml")) ? null : v.GetValueOrDefault("cal_xml"),
                        noise_xml_path = string.IsNullOrWhiteSpace(v.GetValueOrDefault("noise_xml")) ? null : v.GetValueOrDefault("noise_xml"),
                        output_db = IsTrue(v, "output_db"),
                        generic_mode = genericMode,
                        power_exp = ParseDouble(v, "power_exp", 2.0),
                        offset_db = ParseDouble(v, "offset_db", 0.0),
                        warp_gcps = sensor == "sentinel1" && IsTrue(v, "warp_gcps"),
                        target_srs = "EPSG:4326"
                    };
                    return new ToolPipelineArgs("radar_backscatter", v.GetValueOrDefault("input"), v.GetValueOrDefault("output"), sensor, null, ToolExecutionHelper.EncodeJsonParam(optionsObj));
                },
                OnSuccessAsync = async (res, v, ctx) =>
                {
                    if (IsTrue(v, "load_to_map") &&
                        !string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                        await main.LoadRasterFile(res.OutputFilePath);
                    ctx.SetStatus("SAR calibration complete!");
                }
            };
        }
    }
}
