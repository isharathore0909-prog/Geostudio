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
        Image,
        Group
    }

    public enum MapGridStyle
    {
        None,
        Graticule,
        MetricGrid
    }

    public enum GridLabelPosition
    {
        Outside,
        Inside
    }

    public enum GridLabelOrientation
    {
        Horizontal,
        VerticalLeftRight,
        VerticalTopBottom,
        Vertical
    }

    public enum LayoutLanguage
    {
        English,
        Hindi
    }

    public enum NorthArrowStyle
    {
        Classic,
        Modern,
        MinimalN,
        ThinLine,
        DoubleArrow,
        Triangle,
        CompassRose4,
        CompassRose8,
        CircleCompass,
        CrosshairCompass,
        NauticalRose,
        SunburstCompass,
        BannerNorth,
        Ornamental,
        TrueMagnetic,
        GridNorth,
        HollowCircle,
        BoldPointer
    }

    public enum ScaleBarStyle
    {
        Alternating,
        SingleLine,
        Double,
        Hollow,
        SteppedLine,
        TickedLine,
        SingleBar,
        SubdividedBar,
        GraduatedBar,
        GraduatedLine,
        EndpointLine,
        RulerScale,
        DoubleLine,
        Hatching,
        Gradient,
        Multicolor,
        Circular,
        Vertical
    }

    public enum ScaleBarLabelFrequency
    {
        AllDivisions,
        EndsAndMidpoint,
        EndsOnly
    }

    public enum ScaleBarLabelPosition
    {
        Below,
        Above
    }

    public enum ScaleBarUnitPosition
    {
        AfterLastLabel,
        BelowCenter,
        AboveCenter
    }

    public enum LegendPatchShape
    {
        Rounded,
        Rectangle,
        Circle,
        Line
    }

    public enum LegendTitleAlignment
    {
        Left,
        Center,
        Right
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
        private string _fontFamilyName = "Segoe UI";
        private LayoutLanguage _language = LayoutLanguage.English;
        private double _fontSize = 12;
        private bool _isBold = false;
        private bool _isItalic = false;
        private string _foregroundHex = "#0F172A";
        private string _backgroundHex = "#FFFFFF";
        private string _borderHex = "#334155";
        private double _borderThickness = 1.0;
        private MapGridStyle _gridStyle = MapGridStyle.None;
        private double _gridInterval = 0.05;
        private double _gridFontSize = 8.5;
        private bool _showGridLabels = true;
        private bool _showGridLines = true;
        private GridLabelPosition _gridLabelPosition = GridLabelPosition.Outside;
        private GridLabelOrientation _gridLabelOrientation = GridLabelOrientation.VerticalLeftRight;
        private bool _gridLabelTop = true;
        private bool _gridLabelBottom = true;
        private bool _gridLabelLeft = true;
        private bool _gridLabelRight = true;
        private NorthArrowStyle _northArrowStyle = NorthArrowStyle.Classic;
        private ScaleBarStyle _scaleBarStyle = ScaleBarStyle.Alternating;
        private string _scaleBarUnits = "km";
        private int _scaleBarDivisions = 4;
        private int _scaleBarSubdivisions = 2;
        private bool _scaleBarSubdivisionsBeforeZero = false;
        private ScaleBarLabelFrequency _scaleBarLabelFrequency = ScaleBarLabelFrequency.AllDivisions;
        private ScaleBarLabelPosition _scaleBarLabelPosition = ScaleBarLabelPosition.Below;
        private ScaleBarUnitPosition _scaleBarUnitPosition = ScaleBarUnitPosition.AfterLastLabel;
        private double _scaleBarBarHeight = 6.0;
        private bool _showScaleBarRatio = false;
        private string _imagePath = "";
        private bool _syncLegendToMainMap = true;
        private bool _showLegendTitle = true;
        private LegendTitleAlignment _legendTitleAlignment = LegendTitleAlignment.Left;
        private int _legendColumns = 1;
        private bool _legendAutoFitColumns = true;
        private LegendPatchShape _legendPatchShape = LegendPatchShape.Rounded;
        private double _legendPatchWidth = 14.0;
        private double _legendPatchHeight = 10.0;
        private double _legendColumnGap = 10.0;
        private double _legendItemGap = 3.0;
        private double _legendPadding = 6.0;
        private bool _showElevationRamp = true;
        private bool _groupLegendByLayer = true;
        private bool _showLayerHeadings = true;
        private bool _showSymbologyClasses = true;
        private bool _wrapLegendLabels = true;
        private double _cornerRadius = 0.0;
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
        public string FontFamilyName { get => _fontFamilyName; set => SetField(ref _fontFamilyName, string.IsNullOrWhiteSpace(value) ? "Segoe UI" : value); }
        public LayoutLanguage Language { get => _language; set => SetField(ref _language, value); }
        public double FontSize { get => _fontSize; set => SetField(ref _fontSize, Math.Clamp(value, 6, 72)); }
        public bool IsBold { get => _isBold; set => SetField(ref _isBold, value); }
        public bool IsItalic { get => _isItalic; set => SetField(ref _isItalic, value); }
        public string ForegroundHex { get => _foregroundHex; set => SetField(ref _foregroundHex, value); }
        public string BackgroundHex { get => _backgroundHex; set => SetField(ref _backgroundHex, value); }
        public string BorderHex { get => _borderHex; set => SetField(ref _borderHex, value); }
        public double BorderThickness { get => _borderThickness; set => SetField(ref _borderThickness, Math.Clamp(value, 0, 10)); }

        public MapGridStyle GridStyle { get => _gridStyle; set => SetField(ref _gridStyle, value); }
        public double GridInterval { get => _gridInterval; set => SetField(ref _gridInterval, Math.Max(0.0001, value)); }
        public double GridFontSize { get => _gridFontSize; set => SetField(ref _gridFontSize, Math.Clamp(value, 5, 36)); }
        public bool ShowGridLabels { get => _showGridLabels; set => SetField(ref _showGridLabels, value); }
        public bool ShowGridLines { get => _showGridLines; set => SetField(ref _showGridLines, value); }
        public GridLabelPosition GridLabelPosition { get => _gridLabelPosition; set => SetField(ref _gridLabelPosition, value); }
        public GridLabelOrientation GridLabelOrientation { get => _gridLabelOrientation; set => SetField(ref _gridLabelOrientation, value); }
        public bool GridLabelTop { get => _gridLabelTop; set => SetField(ref _gridLabelTop, value); }
        public bool GridLabelBottom { get => _gridLabelBottom; set => SetField(ref _gridLabelBottom, value); }
        public bool GridLabelLeft { get => _gridLabelLeft; set => SetField(ref _gridLabelLeft, value); }
        public bool GridLabelRight { get => _gridLabelRight; set => SetField(ref _gridLabelRight, value); }

        public NorthArrowStyle NorthArrowStyle { get => _northArrowStyle; set => SetField(ref _northArrowStyle, value); }
        public ScaleBarStyle ScaleBarStyle { get => _scaleBarStyle; set => SetField(ref _scaleBarStyle, value); }
        public string ScaleBarUnits { get => _scaleBarUnits; set => SetField(ref _scaleBarUnits, value); }
        public int ScaleBarDivisions { get => _scaleBarDivisions; set => SetField(ref _scaleBarDivisions, Math.Clamp(value, 1, 10)); }
        public int ScaleBarSubdivisions { get => _scaleBarSubdivisions; set => SetField(ref _scaleBarSubdivisions, Math.Clamp(value, 0, 10)); }
        public bool ScaleBarSubdivisionsBeforeZero { get => _scaleBarSubdivisionsBeforeZero; set => SetField(ref _scaleBarSubdivisionsBeforeZero, value); }
        public ScaleBarLabelFrequency ScaleBarLabelFrequency { get => _scaleBarLabelFrequency; set => SetField(ref _scaleBarLabelFrequency, value); }
        public ScaleBarLabelPosition ScaleBarLabelPosition { get => _scaleBarLabelPosition; set => SetField(ref _scaleBarLabelPosition, value); }
        public ScaleBarUnitPosition ScaleBarUnitPosition { get => _scaleBarUnitPosition; set => SetField(ref _scaleBarUnitPosition, value); }
        public double ScaleBarBarHeight { get => _scaleBarBarHeight; set => SetField(ref _scaleBarBarHeight, Math.Clamp(value, 2.0, 18.0)); }
        public bool ShowScaleBarRatio { get => _showScaleBarRatio; set => SetField(ref _showScaleBarRatio, value); }
        public string ImagePath { get => _imagePath; set => SetField(ref _imagePath, value); }
        public bool SyncLegendToMainMap { get => _syncLegendToMainMap; set => SetField(ref _syncLegendToMainMap, value); }
        public bool ShowLegendTitle { get => _showLegendTitle; set => SetField(ref _showLegendTitle, value); }
        public LegendTitleAlignment LegendTitleAlignment { get => _legendTitleAlignment; set => SetField(ref _legendTitleAlignment, value); }
        public int LegendColumns { get => _legendColumns; set => SetField(ref _legendColumns, Math.Clamp(value, 1, 8)); }
        public bool LegendAutoFitColumns { get => _legendAutoFitColumns; set => SetField(ref _legendAutoFitColumns, value); }
        public LegendPatchShape LegendPatchShape { get => _legendPatchShape; set => SetField(ref _legendPatchShape, value); }
        public double LegendPatchWidth { get => _legendPatchWidth; set => SetField(ref _legendPatchWidth, Math.Clamp(value, 6.0, 36.0)); }
        public double LegendPatchHeight { get => _legendPatchHeight; set => SetField(ref _legendPatchHeight, Math.Clamp(value, 4.0, 24.0)); }
        public double LegendColumnGap { get => _legendColumnGap; set => SetField(ref _legendColumnGap, Math.Clamp(value, 2.0, 40.0)); }
        public double LegendItemGap { get => _legendItemGap; set => SetField(ref _legendItemGap, Math.Clamp(value, 0.0, 20.0)); }
        public double LegendPadding { get => _legendPadding; set => SetField(ref _legendPadding, Math.Clamp(value, 0.0, 24.0)); }
        public bool ShowElevationRamp { get => _showElevationRamp; set => SetField(ref _showElevationRamp, value); }
        public bool GroupLegendByLayer { get => _groupLegendByLayer; set => SetField(ref _groupLegendByLayer, value); }
        public bool ShowLayerHeadings { get => _showLayerHeadings; set => SetField(ref _showLayerHeadings, value); }
        public bool ShowSymbologyClasses { get => _showSymbologyClasses; set => SetField(ref _showSymbologyClasses, value); }
        public bool WrapLegendLabels { get => _wrapLegendLabels; set => SetField(ref _wrapLegendLabels, value); }
        public double CornerRadius { get => _cornerRadius; set => SetField(ref _cornerRadius, Math.Clamp(value, 0.0, 20.0)); }
        public HashSet<string> ExcludedLegendLayerIds { get; } = new();
        public Dictionary<string, string> LegendLabelOverrides { get; } = new();
        public List<string> LegendLayerOrder { get; } = new();
        public List<LayoutElementModel> ChildElements { get; } = new();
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
            LayoutItemKind.Group => "GRP",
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
