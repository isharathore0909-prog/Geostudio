using System.Collections.Generic;
using System.IO;
using GeoStudio.UI.Helpers;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Common
{
    public static partial class ToolSchemas
    {
        public static ToolSchema ThermalNoiseRemoval(MainWindow main, string? initialRasterPath = null)
        {
            const string ampLabel = "Amplitude — sqrt(max(0, DN^2 - noise)) (Recommended before SAR Calibrate)";
            const string intLabel = "Intensity (Power) — max(0, DN^2 - noise)";

            void AutoDetect(ToolFieldContext ctx)
            {
                string? match = FileDialogHelper.FindSentinel1SupportXml(ctx.GetValue("input"), "noise-");
                if (!string.IsNullOrEmpty(match)) ctx.SetValue("noise_xml", match);
            }

            return new()
            {
                Title = "SAR Thermal Noise Removal",
                TaskName = "thermal_noise_removal",
                ActionText = "🔇 Remove Thermal Noise",
                RunningStatus = "Removing Sentinel-1 thermal noise...",
                LoadOutputToMap = false,
                CloseOnSuccess = false,
                OnInit = AutoDetect,
                Fields = new List<ToolParamField>
                {
                    new()
                    {
                        Key = "input",
                        Label = "Input Sentinel-1 Raster:",
                        Type = ToolParamType.Layer,
                        Filter = RasterFilter,
                        LayerFilter = IsRasterOrElevation,
                        InitialLayerPath = initialRasterPath,
                        OnChanged = AutoDetect
                    },
                    new()
                    {
                        Key = "noise_xml",
                        Label = "Thermal Noise XML (auto-detected from .SAFE\\annotation\\calibration\\noise-*.xml):",
                        Type = ToolParamType.InputFile,
                        Required = false,
                        Filter = "Sentinel-1 Noise XML (noise-*.xml)|noise-*.xml;*.xml|All Files (*.*)|*.*",
                        DialogTitle = "Select Sentinel-1 Thermal Noise XML"
                    },
                    new()
                    {
                        Key = "unit",
                        Label = "Output Scale:",
                        Type = ToolParamType.Choice,
                        Choices = new[] { ampLabel, intLabel },
                        DefaultValue = ampLabel
                    },
                    new() { Key = "warp_gcps", Label = "Warp embedded GCPs to WGS84 (EPSG:4326) map coordinates", Type = ToolParamType.Bool, DefaultChecked = false },
                    new() { Key = "load_to_map", Label = "Add denoised raster to map canvas", Type = ToolParamType.Bool, DefaultChecked = false },
                    new()
                    {
                        Key = "output",
                        Label = "Output Denoised GeoTIFF Destination:",
                        Type = ToolParamType.OutputFile,
                        Filter = GeoTiffFilter,
                        SourceFieldKey = "input",
                        AutoOutputSuffix = "_denoised.tif"
                    }
                },
                BuildArgs = v =>
                {
                    string unit = v.GetValueOrDefault("unit") == intLabel ? "intensity" : "amplitude";
                    var optionsObj = new
                    {
                        noise_xml_path = string.IsNullOrWhiteSpace(v.GetValueOrDefault("noise_xml")) ? null : v.GetValueOrDefault("noise_xml"),
                        output_unit = unit,
                        warp_gcps = IsTrue(v, "warp_gcps"),
                        target_srs = "EPSG:4326"
                    };
                    return new ToolPipelineArgs(
                        Task: "thermal_noise_removal",
                        InputFile: v.GetValueOrDefault("input"),
                        OutputFile: v.GetValueOrDefault("output"),
                        Mode: unit,
                        Param2: ToolExecutionHelper.EncodeJsonParam(optionsObj));
                },
                OnSuccessAsync = async (res, v, ctx) =>
                {
                    if (IsTrue(v, "load_to_map") &&
                        !string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                    {
                        await main.LoadRasterFile(res.OutputFilePath);
                    }
                    ctx.SetStatus("Thermal noise removal complete!");
                }
            };
        }

        public static ToolSchema SarTerrainCorrection(MainWindow main, string? initialRasterPath = null)
        {
            const string demModeLabel = "DEM Range-Doppler Terrain Correction (Full Orthorectification)";
            const string ellModeLabel = "SAR Ellipsoid Geocoding (Range-Doppler, No DEM)";
            bool IsDem(Dictionary<string, string?> v) => v.GetValueOrDefault("mode_label") != ellModeLabel;
            bool IsEllipsoid(Dictionary<string, string?> v) => v.GetValueOrDefault("mode_label") == ellModeLabel;

            void UpdateAuto(ToolFieldContext ctx)
            {
                string? input = ctx.GetValue("input");
                if (!string.IsNullOrEmpty(input))
                {
                    if (string.IsNullOrWhiteSpace(ctx.GetValue("ann_xml")))
                    {
                        string? ann = FileDialogHelper.FindSentinel1SupportXml(input, "s1-");
                        if (!string.IsNullOrEmpty(ann)) ctx.SetValue("ann_xml", ann);
                    }
                    string suffix = ctx.GetValue("mode_label") == ellModeLabel ? "_rd_ellipsoid.tif" : "_rd_tc.tif";
                    ctx.SetOutputAutoPath("output", input, suffix);
                }
            }

            return new()
            {
                Title = "Range-Doppler SAR Terrain Correction",
                TaskName = "range_doppler_tc",
                ActionText = "🌐 Run Terrain Correction",
                RunningStatus = "Running Range-Doppler correction...",
                LoadOutputToMap = false,
                CloseOnSuccess = false,
                OnInit = UpdateAuto,
                Fields = new List<ToolParamField>
                {
                    new() { Key = "input", Label = "Input SAR Raster:", Type = ToolParamType.Layer, Filter = RasterFilter, LayerFilter = IsRasterOrElevation, InitialLayerPath = initialRasterPath, OnChanged = UpdateAuto },
                    new() { Key = "mode_label", Label = "Correction Mode:", Type = ToolParamType.Choice, Choices = new[] { demModeLabel, ellModeLabel }, DefaultValue = demModeLabel, OnChanged = UpdateAuto },
                    new() { Key = "ann_xml", Label = "Sentinel-1 Annotation XML (s1-*.xml):", Type = ToolParamType.InputFile, Required = false, Filter = XmlFilter },
                    new() { Key = "dem", Label = "Reference DEM (SRTM / Copernicus 30m):", Type = ToolParamType.Layer, Filter = RasterFilter, LayerFilter = IsRasterOrElevation, VisibleWhen = IsDem },
                    new() { Key = "const_height", Label = "Constant Ellipsoid Height:", Type = ToolParamType.Number, DefaultValue = "0.0", UnitSuffix = "m", VisibleWhen = IsEllipsoid },
                    new() { Key = "target_srs", Label = "Target Map Projection (CRS):", Type = ToolParamType.Choice, Choices = new[] { "EPSG:4326", "AUTO:UTM" }, DefaultValue = "EPSG:4326" },
                    new() { Key = "pixel_spacing", Label = "Pixel Spacing (0 = Auto):", Type = ToolParamType.Number, DefaultValue = "0", UnitSuffix = "m" },
                    new() { Key = "img_resample", Label = "SAR Image Resampling:", Type = ToolParamType.Choice, Choices = new[] { "bilinear", "nearest", "cubic" }, DefaultValue = "bilinear" },
                    new() { Key = "dem_resample", Label = "DEM Resampling:", Type = ToolParamType.Choice, Choices = new[] { "bilinear", "nearest", "cubic" }, DefaultValue = "bilinear", VisibleWhen = IsDem },
                    new() { Key = "use_cuda", Label = "Use CUDA GPU acceleration (if available)", Type = ToolParamType.Bool, DefaultChecked = false },
                    new() { Key = "export_lia", Label = "Export Local Incidence Angle (LIA) GeoTIFF", Type = ToolParamType.Bool, DefaultChecked = false, EnabledWhen = IsDem },
                    new() { Key = "export_shadow", Label = "Export Shadow/Layover Mask GeoTIFF", Type = ToolParamType.Bool, DefaultChecked = false, EnabledWhen = IsDem },
                    new() { Key = "load_to_map", Label = "Add corrected raster to map canvas", Type = ToolParamType.Bool, DefaultChecked = true },
                    new() { Key = "output", Label = "Output GeoTIFF:", Type = ToolParamType.OutputFile, Filter = GeoTiffFilter, SourceFieldKey = "input", AutoOutputSuffix = "_rd_tc.tif" }
                },
                BuildArgs = v =>
                {
                    string mode = v.GetValueOrDefault("mode_label") == ellModeLabel ? "ellipsoid" : "dem";
                    var optionsObj = new
                    {
                        mode,
                        dem_path = mode == "dem" ? (v.GetValueOrDefault("dem") ?? "") : "",
                        ann_xml_path = v.GetValueOrDefault("ann_xml") ?? "",
                        target_srs = v.GetValueOrDefault("target_srs") ?? "EPSG:4326",
                        pixel_spacing_m = ParseDouble(v, "pixel_spacing", 0.0),
                        const_height_m = ParseDouble(v, "const_height", 0.0),
                        img_resampling = v.GetValueOrDefault("img_resample") ?? "bilinear",
                        dem_resampling = v.GetValueOrDefault("dem_resample") ?? "bilinear",
                        use_cuda = IsTrue(v, "use_cuda"),
                        export_lia = IsTrue(v, "export_lia"),
                        export_shadow_layover = IsTrue(v, "export_shadow")
                    };
                    return new ToolPipelineArgs("range_doppler_tc", v.GetValueOrDefault("input"), v.GetValueOrDefault("output"), mode, null, ToolExecutionHelper.EncodeJsonParam(optionsObj));
                },
                OnSuccessAsync = async (res, v, ctx) =>
                {
                    if (IsTrue(v, "load_to_map") &&
                        !string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                        await main.LoadRasterFile(res.OutputFilePath);
                    ctx.SetStatus("Range-Doppler correction completed!");
                }
            };
        }

        public static ToolSchema SpeckleFilter(MainWindow main, string? initialRasterPath = null)
        {
            var methodMap = new Dictionary<string, string>
            {
                ["Enhanced Lee (Lopes et al. 1990)"] = "enhanced_lee",
                ["Enhanced Frost (Lopes et al. 1990)"] = "enhanced_frost",
                ["Kuan Adaptive (Shi & Fung 1994)"] = "kuan",
                ["Multiplicative Lee (Lee 1980)"] = "multiplicative_lee",
                ["Additive Lee (Lee 1980)"] = "additive_lee",
                ["Local Sigma (Eliason & McEwen 1990)"] = "local_sigma",
                ["Median Filter (Non-linear)"] = "median"
            };
            string MethodTag(Dictionary<string, string?> v) => methodMap.GetValueOrDefault(v.GetValueOrDefault("method_label") ?? string.Empty, "enhanced_lee");

            return new()
            {
                Title = "SAR Adaptive Speckle Filter",
                TaskName = "speckle_filter",
                ActionText = "✨ Apply Speckle Filter",
                RunningStatus = "Applying SAR speckle filter...",
                LoadOutputToMap = false,
                CloseOnSuccess = false,
                Fields = new List<ToolParamField>
                {
                    new() { Key = "input", Label = "Input SAR Raster:", Type = ToolParamType.Layer, Filter = RasterFilter, LayerFilter = IsRasterOrElevation, InitialLayerPath = initialRasterPath },
                    new() { Key = "method_label", Label = "Adaptive Filter Method:", Type = ToolParamType.Choice, Choices = new List<string>(methodMap.Keys), DefaultValue = "Enhanced Lee (Lopes et al. 1990)" },
                    new() { Key = "window_size", Label = "Window Size (px):", Type = ToolParamType.Choice, Choices = new[] { "3", "5", "7", "9" }, DefaultValue = "5" },
                    new() { Key = "homo_cutoff", Label = "Homogeneous Cutoff (Cu):", Type = ToolParamType.Number, DefaultValue = "0.523", VisibleWhen = v => MethodTag(v) is "enhanced_lee" or "enhanced_frost" },
                    new() { Key = "hetero_cutoff", Label = "Heterogeneous Cutoff (Cmax):", Type = ToolParamType.Number, DefaultValue = "1.73", VisibleWhen = v => MethodTag(v) is "enhanced_lee" or "enhanced_frost" },
                    new() { Key = "damping", Label = "Damping Factor (k):", Type = ToolParamType.Number, DefaultValue = "1.0", VisibleWhen = v => MethodTag(v) is "enhanced_lee" or "enhanced_frost" },
                    new() { Key = "looks", Label = "Effective Number of Looks (ENL):", Type = ToolParamType.Number, DefaultValue = "1.0", VisibleWhen = v => MethodTag(v) == "kuan" },
                    new() { Key = "noise_mean", Label = "Multiplicative Noise Mean:", Type = ToolParamType.Number, DefaultValue = "1.0", VisibleWhen = v => MethodTag(v) == "multiplicative_lee" },
                    new() { Key = "noise_std", Label = "Noise Std Dev:", Type = ToolParamType.Number, DefaultValue = "0.25", VisibleWhen = v => MethodTag(v) is "multiplicative_lee" or "additive_lee" },
                    new() { Key = "sigma_mult", Label = "Sigma Multiplier (k):", Type = ToolParamType.Number, DefaultValue = "1.0", VisibleWhen = v => MethodTag(v) == "local_sigma" },
                    new() { Key = "convert_db", Label = "Convert dB input to linear power before filtering", Type = ToolParamType.Bool, DefaultChecked = false },
                    new() { Key = "load_to_map", Label = "Add filtered raster to map canvas", Type = ToolParamType.Bool, DefaultChecked = true },
                    new() { Key = "output", Label = "Output GeoTIFF:", Type = ToolParamType.OutputFile, Filter = GeoTiffFilter, SourceFieldKey = "input", AutoOutputSuffix = "_speckle.tif" }
                },
                BuildArgs = v =>
                {
                    string method = MethodTag(v);
                    int winSize = int.TryParse(v.GetValueOrDefault("window_size"), out int w) ? w : 5;
                    var optionsObj = new
                    {
                        method,
                        window_size = winSize,
                        homogeneous_cutoff = ParseDouble(v, "homo_cutoff", 0.523),
                        heterogeneous_cutoff = ParseDouble(v, "hetero_cutoff", 1.73),
                        damping_factor = ParseDouble(v, "damping", 1.0),
                        looks = ParseDouble(v, "looks", 1.0),
                        noise_mean = ParseDouble(v, "noise_mean", 1.0),
                        noise_std = ParseDouble(v, "noise_std", 0.25),
                        noise_std_devs = ParseDouble(v, "sigma_mult", 1.0),
                        convert_db_to_linear = IsTrue(v, "convert_db")
                    };
                    return new ToolPipelineArgs("speckle_filter", v.GetValueOrDefault("input"), v.GetValueOrDefault("output"), method, null, ToolExecutionHelper.EncodeJsonParam(optionsObj));
                },
                OnSuccessAsync = async (res, v, ctx) =>
                {
                    if (IsTrue(v, "load_to_map") &&
                        !string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                        await main.LoadRasterFile(res.OutputFilePath);
                    ctx.SetStatus("Speckle filtering complete!");
                }
            };
        }
    }
}
