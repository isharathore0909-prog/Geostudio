using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GeoStudio.UI.Dialogs.Layout
{
    public enum LayoutItemKind
    {
        MapFrame,
        Text,
        Legend,
        ScaleBar,
        NorthArrow,
        Rectangle,
        Line,
        Image
    }

    public enum MapGridStyle
    {
        None,
        Graticule,
        MetricGrid
    }

    public enum NorthArrowStyle
    {
        Classic,
        Modern,
        MinimalN
    }

    public enum ScaleBarStyle
    {
        Alternating,
        SingleLine,
        Double
    }

    public enum LegendPatchShape
    {
        Rounded,
        Rectangle,
        Circle
    }

    public sealed record PagePreset(string Name, double WidthMm, double HeightMm)
    {
        public static readonly IReadOnlyList<PagePreset> All = new[]
        {
            new PagePreset("A4", 210.0, 297.0),
            new PagePreset("A3", 297.0, 420.0),
            new PagePreset("Letter", 215.9, 279.4),
            new PagePreset("Legal", 215.9, 355.6),
            new PagePreset("Tabloid", 279.4, 431.8)
        };
    }

    public class LayoutElementModel : INotifyPropertyChanged
    {
        private string _name = "";
        private bool _isVisible = true;
        private bool _isLocked = false;
        private double _xMm;
        private double _yMm;
        private double _widthMm;
        private double _heightMm;
        private string _text = "";
        private double _fontSize = 12;
        private bool _isBold = false;
        private string _foregroundHex = "#0F172A";
        private string _backgroundHex = "#FFFFFF";
        private string _borderHex = "#334155";
        private double _borderThickness = 1.0;
        private MapGridStyle _gridStyle = MapGridStyle.None;
        private double _gridInterval = 0.05;
        private bool _showGridLabels = true;
        private bool _showGridLines = true;
        private NorthArrowStyle _northArrowStyle = NorthArrowStyle.Classic;
        private ScaleBarStyle _scaleBarStyle = ScaleBarStyle.Alternating;
        private string _scaleBarUnits = "km";
        private string _imagePath = "";
        private bool _syncLegendToMainMap = true;
        private bool _showLegendTitle = true;
        private int _legendColumns = 1;
        private LegendPatchShape _legendPatchShape = LegendPatchShape.Rounded;
        private bool _showElevationRamp = true;
        private bool _lockMapExtent = false;

        public string Id { get; } = Guid.NewGuid().ToString("N")[..8];
        public LayoutItemKind Kind { get; init; }

        public string Name { get => _name; set => SetField(ref _name, value); }
        public bool IsVisible { get => _isVisible; set => SetField(ref _isVisible, value); }
        public bool IsLocked { get => _isLocked; set => SetField(ref _isLocked, value); }

        public double XMm { get => _xMm; set => SetField(ref _xMm, Math.Round(value, 1)); }
        public double YMm { get => _yMm; set => SetField(ref _yMm, Math.Round(value, 1)); }
        public double WidthMm { get => _widthMm; set => SetField(ref _widthMm, Math.Max(5.0, Math.Round(value, 1))); }
        public double HeightMm { get => _heightMm; set => SetField(ref _heightMm, Math.Max(2.0, Math.Round(value, 1))); }

        public string Text { get => _text; set => SetField(ref _text, value); }
        public double FontSize { get => _fontSize; set => SetField(ref _fontSize, Math.Clamp(value, 6, 72)); }
        public bool IsBold { get => _isBold; set => SetField(ref _isBold, value); }
        public string ForegroundHex { get => _foregroundHex; set => SetField(ref _foregroundHex, value); }
        public string BackgroundHex { get => _backgroundHex; set => SetField(ref _backgroundHex, value); }
        public string BorderHex { get => _borderHex; set => SetField(ref _borderHex, value); }
        public double BorderThickness { get => _borderThickness; set => SetField(ref _borderThickness, Math.Clamp(value, 0, 10)); }

        public MapGridStyle GridStyle { get => _gridStyle; set => SetField(ref _gridStyle, value); }
        public double GridInterval { get => _gridInterval; set => SetField(ref _gridInterval, Math.Max(0.0001, value)); }
        public bool ShowGridLabels { get => _showGridLabels; set => SetField(ref _showGridLabels, value); }
        public bool ShowGridLines { get => _showGridLines; set => SetField(ref _showGridLines, value); }

        public NorthArrowStyle NorthArrowStyle { get => _northArrowStyle; set => SetField(ref _northArrowStyle, value); }
        public ScaleBarStyle ScaleBarStyle { get => _scaleBarStyle; set => SetField(ref _scaleBarStyle, value); }
        public string ScaleBarUnits { get => _scaleBarUnits; set => SetField(ref _scaleBarUnits, value); }
        public string ImagePath { get => _imagePath; set => SetField(ref _imagePath, value); }
        public bool SyncLegendToMainMap { get => _syncLegendToMainMap; set => SetField(ref _syncLegendToMainMap, value); }
        public bool ShowLegendTitle { get => _showLegendTitle; set => SetField(ref _showLegendTitle, value); }
        public int LegendColumns { get => _legendColumns; set => SetField(ref _legendColumns, Math.Clamp(value, 1, 3)); }
        public LegendPatchShape LegendPatchShape { get => _legendPatchShape; set => SetField(ref _legendPatchShape, value); }
        public bool ShowElevationRamp { get => _showElevationRamp; set => SetField(ref _showElevationRamp, value); }
        public HashSet<string> ExcludedLegendLayerIds { get; } = new();
        public Dictionary<string, string> LegendLabelOverrides { get; } = new();
        public bool LockMapExtent { get => _lockMapExtent; set => SetField(ref _lockMapExtent, value); }

        public string KindBadge => Kind switch
        {
            LayoutItemKind.MapFrame => "MAP",
            LayoutItemKind.Text => "TXT",
            LayoutItemKind.Legend => "LEG",
            LayoutItemKind.ScaleBar => "SCL",
            LayoutItemKind.NorthArrow => "N↑",
            LayoutItemKind.Rectangle => "BOX",
            LayoutItemKind.Line => "LIN",
            LayoutItemKind.Image => "IMG",
            _ => "ELM"
        };

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
