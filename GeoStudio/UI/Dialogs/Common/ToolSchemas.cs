using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using GeoStudio.Models;
using GeoStudio.Raster.Services;

namespace GeoStudio.UI.Dialogs.Common
{
    /// <summary>
    /// Built-in schema definitions for simple parameter dialogs that can be rendered
    /// by <see cref="GenericToolDialog"/> without dedicated XAML/code-behind files.
    /// </summary>
    public static partial class ToolSchemas
    {
        private const string RasterFilter = "GeoTIFF / Raster (*.tif;*.tiff;*.img;*.vrt)|*.tif;*.tiff;*.img;*.vrt|All Files (*.*)|*.*";
        private const string GeoTiffFilter = "GeoTIFF (*.tif)|*.tif|All Files (*.*)|*.*";
        private const string BandFilter = "GeoTIFF & BigTIFF (*.tif;*.tiff;*.jp2;*.vrt)|*.tif;*.tiff;*.jp2;*.vrt|All Files (*.*)|*.*";
        private const string VectorFilter = "Vector Files (*.geojson;*.json;*.shp;*.gpkg;*.kml)|*.geojson;*.json;*.shp;*.gpkg;*.kml|All Files (*.*)|*.*";
        private const string GeoJsonFilter = "GeoJSON (*.geojson;*.json)|*.geojson;*.json|All Files (*.*)|*.*";
        private const string XmlFilter = "XML Files (*.xml)|*.xml|All Files (*.*)|*.*";

        private static bool IsRasterOrElevation(LayerItem l) => l.Type == LayerType.Raster || l.Type == LayerType.Elevation;
        private static bool IsVector(LayerItem l) => l.Type == LayerType.Vector;

        private static bool IsTrue(Dictionary<string, string?> v, string key) =>
            string.Equals(v.GetValueOrDefault(key), "true", StringComparison.OrdinalIgnoreCase);

        private static double ParseDouble(Dictionary<string, string?> v, string key, double fallback) =>
            double.TryParse(v.GetValueOrDefault(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;

        public static ToolSchema BandMath() => new()
        {
            Title = "Raster Band Math Calculator",
            TaskName = "band_math",
            RunningStatus = "Running band math...",
            Fields = new List<ToolParamField>
            {
                new()
                {
                    Key = "input",
                    Label = "Input Raster Layer:",
                    Type = ToolParamType.Layer,
                    Filter = RasterFilter,
                    LayerFilter = IsRasterOrElevation
                },
                new()
                {
                    Key = "param1",
                    Label = "Formula (use B1, B2... or A, B... and numpy ops):",
                    Type = ToolParamType.Text,
                    DefaultValue = "(B4 - B3) / (B4 + B3)"
                },
                new()
                {
                    Key = "output",
                    Label = "Output GeoTIFF:",
                    Type = ToolParamType.OutputFile,
                    Filter = GeoTiffFilter,
                    SourceFieldKey = "input",
                    AutoOutputSuffix = "_bandmath.tif"
                }
            }
        };

        public static ToolSchema Pca() => new()
        {
            Title = "Raster Principal Component Analysis (PCA)",
            TaskName = "pca",
            RunningStatus = "Running PCA...",
            Fields = new List<ToolParamField>
            {
                new()
                {
                    Key = "input",
                    Label = "Input Raster Layer:",
                    Type = ToolParamType.Layer,
                    Filter = RasterFilter,
                    LayerFilter = IsRasterOrElevation
                },
                new()
                {
                    Key = "param1",
                    Label = "Number of Principal Components:",
                    Type = ToolParamType.Number,
                    DefaultValue = "3"
                },
                new()
                {
                    Key = "output",
                    Label = "Output GeoTIFF:",
                    Type = ToolParamType.OutputFile,
                    Filter = GeoTiffFilter,
                    SourceFieldKey = "input",
                    AutoOutputSuffix = "_PCA.tif"
                }
            }
        };

        public static ToolSchema SpectralIndex(MainWindow main, string mode = "NDVI")
        {
            string upper = mode.ToUpperInvariant();
            if (!SpectralIndexDefinitions.Modes.TryGetValue(upper, out var info))
                info = SpectralIndexDefinitions.Modes["NDVI"];

            var fields = new List<ToolParamField>();
            void AddBand(bool needed, string key, string label)
            {
                if (!needed) return;
                fields.Add(new()
                {
                    Key = key,
                    Label = label,
                    Type = ToolParamType.Layer,
                    Filter = BandFilter,
                    LayerFilter = IsRasterOrElevation
                });
            }

            AddBand(info.NeedsNir, "nir", "NIR Band (Near-Infrared):");
            AddBand(info.NeedsRed, "red", "Red Band:");
            AddBand(info.NeedsGreen, "green", "Green Band:");
            AddBand(info.NeedsBlue, "blue", "Blue Band:");
            AddBand(info.NeedsSwir1, "swir1", "SWIR1 Band (Shortwave Infrared 1):");
            AddBand(info.NeedsSwir2, "swir2", "SWIR2 Band (Shortwave Infrared 2):");

            string primaryKey = fields.Count > 0 ? fields[0].Key : "nir";
            fields.Add(new()
            {
                Key = "output",
                Label = "Output GeoTIFF Dataset:",
                Type = ToolParamType.OutputFile,
                Filter = GeoTiffFilter,
                SourceFieldKey = primaryKey,
                AutoOutputSuffix = $"_{upper}.tif",
                HelperText = "The output GeoTIFF will be computed with Deflate compression and displayed on the map canvas."
            });

            return new()
            {
                Title = info.Title,
                TaskName = "satellite",
                Mode = upper,
                Width = 640,
                ActionText = "⚡ Calculate & Add to Map",
                RunningStatus = $"Initializing {upper} spectral calculation...",
                LoadOutputToMap = false,
                CloseOnSuccess = false,
                Fields = fields,
                BuildArgs = v =>
                {
                    string? primaryPath = v.GetValueOrDefault(primaryKey);
                    var bandMap = new
                    {
                        nir = 1,
                        red = 1,
                        green = 1,
                        blue = 1,
                        swir1 = 1,
                        swir2 = 1,
                        nir_file = v.GetValueOrDefault("nir"),
                        red_file = v.GetValueOrDefault("red"),
                        green_file = v.GetValueOrDefault("green"),
                        blue_file = v.GetValueOrDefault("blue"),
                        swir1_file = v.GetValueOrDefault("swir1"),
                        swir2_file = v.GetValueOrDefault("swir2"),
                        r_composite = 1,
                        g_composite = 1,
                        b_composite = 1
                    };
                    return new ToolPipelineArgs(
                        Task: "satellite",
                        InputFile: primaryPath,
                        OutputFile: v.GetValueOrDefault("output"),
                        Mode: upper,
                        Param1: upper,
                        Param2: JsonSerializer.Serialize(bandMap));
                },
                OnSuccessAsync = async (res, _, ctx) =>
                {
                    if (!string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                    {
                        await main.LoadRasterFile(res.OutputFilePath);
                        ctx.SetStatus($"✓ {upper} completed and added to map canvas.");
                    }
                }
            };
        }

        public static ToolSchema LandsatLst(MainWindow main)
        {
            void AutoFillBands(ToolFieldContext ctx)
            {
                string? mtl = ctx.GetValue("mtl");
                if (string.IsNullOrEmpty(mtl) || !File.Exists(mtl)) return;
                string? dir = Path.GetDirectoryName(mtl);
                if (string.IsNullOrEmpty(dir)) return;

                if (string.IsNullOrWhiteSpace(ctx.GetValue("b10")))
                {
                    string? b10 = Directory.GetFiles(dir, "*_ST_B10.TIF", SearchOption.TopDirectoryOnly)
                        .Concat(Directory.GetFiles(dir, "*_B10.TIF", SearchOption.TopDirectoryOnly))
                        .FirstOrDefault();
                    if (!string.IsNullOrEmpty(b10)) ctx.SetValue("b10", b10);
                }
                if (string.IsNullOrWhiteSpace(ctx.GetValue("b11")))
                {
                    string? b11 = Directory.GetFiles(dir, "*_B11.TIF", SearchOption.TopDirectoryOnly).FirstOrDefault();
                    if (!string.IsNullOrEmpty(b11)) ctx.SetValue("b11", b11);
                }
            }

            return new()
            {
                Title = "Landsat Land Surface Temperature (Split-Window LST)",
                TaskName = "landsat_lst",
                ActionText = "🌡️ Calculate LST",
                RunningStatus = "Calculating Split-Window LST...",
                ShowReportPanel = true,
                InitialReportText = "Select a Landsat Collection 2 *_MTL.txt metadata file to auto-detect thermal bands and compute Split-Window LST.",
                LoadOutputToMap = false,
                CloseOnSuccess = false,
                Fields = new List<ToolParamField>
                {
                    new()
                    {
                        Key = "mtl",
                        Label = "Landsat Collection 2 MTL Metadata (*_MTL.txt):",
                        Type = ToolParamType.InputFile,
                        Filter = "Landsat MTL Files (*_MTL.txt)|*_MTL.txt|Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
                        OnChanged = AutoFillBands
                    },
                    new() { Key = "b10", Label = "Thermal Band 10 GeoTIFF (auto-detected):", Type = ToolParamType.InputFile, Required = false, Filter = RasterFilter },
                    new() { Key = "b11", Label = "Thermal Band 11 GeoTIFF (optional, auto-detected):", Type = ToolParamType.InputFile, Required = false, Filter = RasterFilter }
                },
                BuildArgs = v => new ToolPipelineArgs("landsat_lst", v.GetValueOrDefault("mtl"), null, null, v.GetValueOrDefault("b10"), v.GetValueOrDefault("b11")),
                OnSuccessAsync = async (res, _, ctx) =>
                {
                    string minStr = "N/A", maxStr = "N/A", meanStr = "N/A", pixStr = "N/A";
                    if (!string.IsNullOrEmpty(res.OutputData))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(res.OutputData);
                            var root = doc.RootElement;
                            if (root.TryGetProperty("min_lst", out var minP)) minStr = $"{minP.GetDouble():F2}";
                            if (root.TryGetProperty("max_lst", out var maxP)) maxStr = $"{maxP.GetDouble():F2}";
                            if (root.TryGetProperty("mean_lst", out var meanP)) meanStr = $"{meanP.GetDouble():F2}";
                            if (root.TryGetProperty("valid_pixels", out var pixP)) pixStr = $"{pixP.GetInt64():N0}";
                        }
                        catch { }
                    }

                    ctx.SetReport(
                        "✓ Split-Window Land Surface Temperature (LST) Generated Successfully!\n\n" +
                        $"• Output File: {Path.GetFileName(res.OutputFilePath)}\n" +
                        $"• Surface Temperature: {minStr} °C to {maxStr} °C (Scene Mean: {meanStr} °C)\n" +
                        $"• Calibrated Valid Pixels: {pixStr}");

                    if (!string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                    {
                        await main.LoadRasterFile(res.OutputFilePath);
                    }
                    ctx.SetStatus("Split-Window LST complete.");
                }
            };
        }
    }
}
