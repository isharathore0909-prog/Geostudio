using System.Collections.Generic;

namespace GeoStudio.Services
{
    public class VectorExportFormat
    {
        public string DisplayName { get; set; } = string.Empty;
        public string OgrDriverName { get; set; } = string.Empty;
        public string Extension { get; set; } = string.Empty;
        public bool SupportsLayerName { get; set; }
        public bool SupportsEncoding { get; set; } = true;
        public List<KeyValuePair<string, string>> ForcedDatasourceOptions { get; set; } = new();
        public List<KeyValuePair<string, string>> ForcedLayerOptions { get; set; } = new();
        public List<VectorLayerOptionDef> LayerOptions { get; set; } = new();
        public bool IsAvailable { get; set; } = true;

        public override string ToString() => IsAvailable ? DisplayName : $"{DisplayName} (Driver unavailable)";
    }

    public class VectorLayerOptionDef
    {
        public string Key { get; set; } = string.Empty;
        public string DefaultValue { get; set; } = string.Empty;
        public string[]? Choices { get; set; }
        public string Description { get; set; } = string.Empty;
    }

    public class ExportFieldOption
    {
        public bool IsSelected { get; set; } = true;
        public string SourceName { get; set; } = string.Empty;
        public string ExportName { get; set; } = string.Empty;
        public string FieldType { get; set; } = "String";
    }

    public class VectorExportRequest
    {
        public string SourcePath { get; set; } = string.Empty;
        public string? InlineGeoJson { get; set; }
        public string OutputPath { get; set; } = string.Empty;
        public VectorExportFormat Format { get; set; } = new();
        public string LayerName { get; set; } = string.Empty;
        public string? SourceCrs { get; set; }
        public string? TargetCrs { get; set; }
        public string Encoding { get; set; } = "UTF-8";
        public bool SaveOnlySelected { get; set; }
        public bool PersistLayerMetadata { get; set; } = true;
        public string GeometryType { get; set; } = "Automatic";
        public bool ForceMultiType { get; set; }
        public bool IncludeZDimension { get; set; }
        public bool UseExtent { get; set; }
        public double ExtentWest { get; set; }
        public double ExtentSouth { get; set; }
        public double ExtentEast { get; set; }
        public double ExtentNorth { get; set; }
        public List<ExportFieldOption> Fields { get; set; } = new();
        public Dictionary<string, string> LayerOptions { get; set; } = new();
        public string CustomDatasourceOptions { get; set; } = string.Empty;
        public string CustomLayerOptions { get; set; } = string.Empty;
    }
}
