using System.Collections.Generic;

namespace GeoStudio.Services
{
    public class RasterExportFormat
    {
        public string DisplayName { get; set; } = string.Empty;
        public string GdalDriverName { get; set; } = string.Empty;
        public string Extension { get; set; } = string.Empty;
        public bool SupportsLayerName { get; set; }
        public bool IsAvailable { get; set; } = true;

        public override string ToString() => IsAvailable ? DisplayName : $"{DisplayName} (Driver unavailable)";
    }

    public class RasterCreateOptionItem
    {
        public string Name { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
    }

    public class RasterNoDataRange
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
    }

    public class RasterSourceMetadata
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public double PixelSizeX { get; set; }
        public double PixelSizeY { get; set; }
        public double West { get; set; }
        public double South { get; set; }
        public double East { get; set; }
        public double North { get; set; }
        public string SourceCrs { get; set; } = "EPSG:4326";
        public double? NoDataValue { get; set; }
        public bool HasGeoTransform { get; set; }
    }

    public class RasterExportRequest
    {
        public string SourcePath { get; set; } = string.Empty;
        public string OutputPath { get; set; } = string.Empty;
        public RasterExportFormat Format { get; set; } = new();
        public bool CreateVrt { get; set; }
        public bool RenderedImageMode { get; set; }
        public string LayerName { get; set; } = string.Empty;
        public string SourceCrs { get; set; } = "EPSG:4326";
        public string TargetCrs { get; set; } = "EPSG:4326";
        public bool UseExtent { get; set; }
        public double West { get; set; }
        public double South { get; set; }
        public double East { get; set; }
        public double North { get; set; }
        public bool UsePixelSize { get; set; } = true;
        public double ResolutionX { get; set; }
        public double ResolutionY { get; set; }
        public int Columns { get; set; }
        public int Rows { get; set; }
        public bool UseCreateOptions { get; set; }
        public List<RasterCreateOptionItem> CreateOptions { get; set; } = new();
        public bool BuildPyramids { get; set; }
        public string OverviewFormat { get; set; } = "External (GeoTiff .ovr)";
        public string OverviewResampling { get; set; } = "Average";
        public List<int> PyramidLevels { get; set; } = new();
        public bool UseNoData { get; set; }
        public List<RasterNoDataRange> NoDataRanges { get; set; } = new();
    }
}
