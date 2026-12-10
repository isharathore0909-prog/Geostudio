using System.Collections.Generic;
using GeoStudio.Models;

namespace GeoStudio.UI.Dialogs.Common
{
    /// <summary>
    /// Built-in schema definitions for simple parameter dialogs that can be rendered
    /// by <see cref="GenericToolDialog"/> without dedicated XAML/code-behind files.
    /// </summary>
    public static class ToolSchemas
    {
        private const string RasterFilter = "GeoTIFF / Raster (*.tif;*.tiff;*.img;*.vrt)|*.tif;*.tiff;*.img;*.vrt|All Files (*.*)|*.*";
        private const string GeoTiffFilter = "GeoTIFF (*.tif)|*.tif|All Files (*.*)|*.*";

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
                    LayerFilter = l => l.Type == LayerType.Raster || l.Type == LayerType.Elevation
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
                    LayerFilter = l => l.Type == LayerType.Raster || l.Type == LayerType.Elevation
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
    }
}
