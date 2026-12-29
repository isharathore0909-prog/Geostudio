using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GeoStudio.Models
{
    public enum LayerType
    {
        Vector,
        Raster,
        PointCloud,
        Basemap,
        Elevation
    }

    public class LayerItem : INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString();
        private string _name = string.Empty;
        private LayerType _type = LayerType.Vector;
        private bool _isVisible = true;
        private double _opacity = 1.0;
        private string _colorHex = "#10B981";
        private string? _fillColorHex = null;
        private double _strokeWidth = 1.6;
        private double _fillOpacity = 0.28;
        private string _dashPattern = "solid";
        private double _pointRadius = 6.0;
        private string _details = string.Empty;
        private string _filePath = string.Empty;
        private long _fileSizeBytes = 0;
        private int _featureCount = 0;
        private double[]? _boundingBox;
        private string _loadTimeText = string.Empty;
        private string _canvasRenderTimeText = string.Empty;
        private string _totalDurationText = string.Empty;
        private bool _hasLoadTime = false;
        private string? _shaderMode;
        private string? _palette;
        private bool _isElevation = false;
        private double _minElevation = 0;
        private double _maxElevation = 0;
        private bool _useGpuAcceleration = true;
        private System.Collections.Generic.List<string> _attributeFields = new();
        private string _vectorRenderType = "single";
        private string _geometryType = string.Empty;
        private string? _geoJsonCachePath;
        private System.Collections.ObjectModel.ObservableCollection<GeoStudio.PointCloud.LidarClassItemViewModel> _lidarClasses = new();
        private bool _isLidarTreeExpanded = false;
        private bool _isClassificationActive = false;
        private System.Collections.ObjectModel.ObservableCollection<GeoStudio.Raster.Services.RasterClassItem> _lulcClasses = new();
        private bool _isLulcTreeExpanded = true;
        private VectorSymbologyConfig _vectorSymbology = new();
        private VectorLabelConfig _labelConfig = new();
        private RasterSymbologyConfig _rasterSymbology = new();
        private string _crs = "EPSG:4326";
        private string _crsName = "WGS 84";
        private string? _crsWkt;

        public System.Collections.ObjectModel.ObservableCollection<GeoStudio.PointCloud.LidarClassItemViewModel> LidarClasses
        {
            get => _lidarClasses;
            set
            {
                _lidarClasses = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasLidarClasses));
                OnPropertyChanged(nameof(IsLidarClassificationVisible));
            }
        }

        public bool HasLidarClasses => Type == LayerType.PointCloud && _lidarClasses != null && _lidarClasses.Count > 0;

        public bool IsClassificationActive
        {
            get => _isClassificationActive;
            set
            {
                if (_isClassificationActive != value)
                {
                    _isClassificationActive = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsLidarClassificationVisible));
                }
            }
        }

        public bool IsLidarClassificationVisible => IsClassificationActive && _isLidarTreeExpanded;

        public bool IsLidarTreeExpanded
        {
            get => _isLidarTreeExpanded;
            set
            {
                if (_isLidarTreeExpanded != value)
                {
                    _isLidarTreeExpanded = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsLidarClassificationVisible));
                }
            }
        }

        public System.Collections.ObjectModel.ObservableCollection<GeoStudio.Raster.Services.RasterClassItem> LulcClasses
        {
            get => _lulcClasses;
            set
            {
                _lulcClasses = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasLulcClasses));
                OnPropertyChanged(nameof(IsLulcLegendVisible));
            }
        }

        public bool HasLulcClasses => _lulcClasses != null && _lulcClasses.Count > 0;

        public bool IsLulcTreeExpanded
        {
            get => _isLulcTreeExpanded;
            set
            {
                if (_isLulcTreeExpanded != value)
                {
                    _isLulcTreeExpanded = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsLulcLegendVisible));
                }
            }
        }

        public bool IsLulcLegendVisible => HasLulcClasses && _isLulcTreeExpanded;

        public bool UseGpuAcceleration
        {
            get => _useGpuAcceleration;
            set { _useGpuAcceleration = value; OnPropertyChanged(); }
        }

        public string VectorRenderType
        {
            get => _vectorRenderType;
            set { _vectorRenderType = value; OnPropertyChanged(); }
        }

        public string GeometryType
        {
            get => _geometryType;
            set { _geometryType = value; OnPropertyChanged(); }
        }

        public string? GeoJsonCachePath
        {
            get => _geoJsonCachePath;
            set { _geoJsonCachePath = value; OnPropertyChanged(); }
        }

        public System.Collections.Generic.List<string> AttributeFields
        {
            get => _attributeFields;
            set { _attributeFields = value; OnPropertyChanged(); }
        }

        public string? ShaderMode
        {
            get => _shaderMode;
            set { _shaderMode = value; OnPropertyChanged(); }
        }

        public string? Palette
        {
            get => _palette;
            set { _palette = value; OnPropertyChanged(); }
        }

        public double MinElevation
        {
            get => _minElevation;
            set { _minElevation = value; OnPropertyChanged(); }
        }

        public double MaxElevation
        {
            get => _maxElevation;
            set { _maxElevation = value; OnPropertyChanged(); }
        }

        public bool IsElevation
        {
            get => _isElevation;
            set { _isElevation = value; OnPropertyChanged(); }
        }

        public VectorSymbologyConfig VectorSymbology
        {
            get => _vectorSymbology;
            set { _vectorSymbology = value ?? new(); OnPropertyChanged(); }
        }

        public VectorLabelConfig LabelConfig
        {
            get => _labelConfig;
            set { _labelConfig = value ?? new(); OnPropertyChanged(); }
        }

        public RasterSymbologyConfig RasterSymbology
        {
            get => _rasterSymbology;
            set { _rasterSymbology = value ?? new(); OnPropertyChanged(); }
        }

        public string Crs
        {
            get => string.IsNullOrWhiteSpace(_crs) ? "EPSG:4326" : _crs;
            set
            {
                string norm = string.IsNullOrWhiteSpace(value) ? "EPSG:4326" : value.Trim();
                if (_crs != norm)
                {
                    _crs = norm;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CrsDisplay));
                }
            }
        }

        public string CrsName
        {
            get => _crsName;
            set
            {
                string next = value ?? string.Empty;
                if (_crsName != next)
                {
                    _crsName = next;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CrsDisplay));
                }
            }
        }

        public string? CrsWkt
        {
            get => _crsWkt;
            set { _crsWkt = value; OnPropertyChanged(); }
        }

        public string CrsDisplay => string.IsNullOrWhiteSpace(_crsName) ? Crs : $"{Crs} - {_crsName}";

        public double[]? BoundingBox
        {
            get => _boundingBox;
            set { _boundingBox = value; OnPropertyChanged(); }
        }

        public string LoadTimeText
        {
            get => _loadTimeText;
            set { _loadTimeText = value; HasLoadTime = !string.IsNullOrEmpty(value); OnPropertyChanged(); }
        }

        public string CanvasRenderTimeText
        {
            get => _canvasRenderTimeText;
            set { _canvasRenderTimeText = value; OnPropertyChanged(); }
        }

        public string TotalDurationText
        {
            get => _totalDurationText;
            set { _totalDurationText = value; OnPropertyChanged(); }
        }

        public bool HasLoadTime
        {
            get => _hasLoadTime;
            set { _hasLoadTime = value; OnPropertyChanged(); }
        }

        public string Id
        {
            get => _id;
            set { _id = value; OnPropertyChanged(); }
        }

        public string Name
        {
            get => _name;
            set { _name = value; OnPropertyChanged(); }
        }

        public LayerType Type
        {
            get => _type;
            set { _type = value; OnPropertyChanged(); }
        }

        public bool IsVisible
        {
            get => _isVisible;
            set { _isVisible = value; OnPropertyChanged(); }
        }

        public double Opacity
        {
            get => _opacity;
            set { _opacity = value; OnPropertyChanged(); }
        }

        public string ColorHex
        {
            get => _colorHex;
            set { _colorHex = value; OnPropertyChanged(); OnPropertyChanged(nameof(ColorBrush)); }
        }

        public System.Windows.Media.SolidColorBrush ColorBrush
        {
            get
            {
                try
                {
                    var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(_colorHex);
                    return new System.Windows.Media.SolidColorBrush(color);
                }
                catch
                {
                    return System.Windows.Media.Brushes.Gray;
                }
            }
        }

        public string FillColorHex
        {
            get => string.IsNullOrEmpty(_fillColorHex) || _fillColorHex.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase) ? _colorHex : _fillColorHex;
            set { _fillColorHex = value; OnPropertyChanged(); }
        }

        public double StrokeWidth
        {
            get => _strokeWidth <= 0 ? 2.0 : _strokeWidth;
            set { _strokeWidth = value; OnPropertyChanged(); }
        }

        public double FillOpacity
        {
            get => _fillOpacity;
            set { _fillOpacity = value; OnPropertyChanged(); }
        }

        public string DashPattern
        {
            get => _dashPattern ?? "solid";
            set { _dashPattern = value; OnPropertyChanged(); }
        }

        public double PointRadius
        {
            get => _pointRadius <= 0 ? 6.0 : _pointRadius;
            set { _pointRadius = value; OnPropertyChanged(); }
        }

        public string Details
        {
            get => _details;
            set { _details = value; OnPropertyChanged(); }
        }

        public string FilePath
        {
            get => _filePath;
            set { _filePath = value; OnPropertyChanged(); }
        }

        public long FileSizeBytes
        {
            get => _fileSizeBytes;
            set { _fileSizeBytes = value; OnPropertyChanged(); }
        }

        public int FeatureCount
        {
            get => _featureCount;
            set { _featureCount = value; OnPropertyChanged(); }
        }

        public string DisplaySize
        {
            get
            {
                if (_fileSizeBytes <= 0) return string.Empty;
                if (_fileSizeBytes >= 1024L * 1024 * 1024 * 1024)
                    return $"{_fileSizeBytes / (1024.0 * 1024 * 1024 * 1024):F2} TB";
                if (_fileSizeBytes >= 1024L * 1024 * 1024)
                    return $"{_fileSizeBytes / (1024.0 * 1024 * 1024):F2} GB";
                if (_fileSizeBytes >= 1024 * 1024)
                    return $"{_fileSizeBytes / (1024.0 * 1024):F1} MB";
                return $"{_fileSizeBytes / 1024.0:F1} KB";
            }
        }

        private bool _isDragging = false;

        public bool IsDragging
        {
            get => _isDragging;
            set
            {
                if (_isDragging != value)
                {
                    _isDragging = value;
                    OnPropertyChanged();
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }
}
