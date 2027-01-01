using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeoStudio.Models;
using GeoStudio.Raster.Services;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Vector
{
    public class QgisStylePreset
    {
        public string Name { get; set; } = "";
        public Brush BackgroundBrush { get; set; } = Brushes.DodgerBlue;
        public Brush BorderBrush { get; set; } = Brushes.Navy;
        public Thickness BorderThickness { get; set; } = new(1);
        public string FillHex { get; set; } = "#3B82F6";
        public string StrokeHex { get; set; } = "#1D4ED8";
        public double StrokeWidth { get; set; } = 1.5;
        public double Opacity { get; set; } = 100;
        public bool NoFill { get; set; }
        public string DashPattern { get; set; } = "solid";
        public string MarkerShape { get; set; } = "circle";
        public double PointSize { get; set; } = 6.0;
    }

    public class VectorCategoryItem : INotifyPropertyChanged
    {
        public bool IsVisible { get; set; } = true;
        private string _colorHex = "#10B981";
        public string ColorHex { get => _colorHex; set { _colorHex = value; PropertyChanged?.Invoke(this, new(nameof(ColorHex))); } }
        public string Value { get; set; } = "";
        public string Label { get; set; } = "";
        public int FeatureCount { get; set; }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public class VectorGraduatedItem : INotifyPropertyChanged
    {
        public bool IsVisible { get; set; } = true;
        private string _colorHex = "#3B82F6";
        public string ColorHex { get => _colorHex; set { _colorHex = value; PropertyChanged?.Invoke(this, new(nameof(ColorHex))); } }
        public double Min { get; set; }
        public double Max { get; set; }
        public string ValueRange => $"{Min:F2} - {Max:F2}";
        public string Label { get; set; } = "";
        public int FeatureCount { get; set; }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public class VectorRuleItem : INotifyPropertyChanged
    {
        public bool IsVisible { get; set; } = true;
        private string _colorHex = "#F59E0B";
        public string ColorHex { get => _colorHex; set { _colorHex = value; PropertyChanged?.Invoke(this, new(nameof(ColorHex))); } }
        public string Label { get; set; } = "";
        public string Expression { get; set; } = "";
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public partial class VectorSymbologyPanel : UserControl
    {
        private static readonly Random _rng = new();
        private MainWindow? _main;
        private LayerItem? _layer;
        private bool _isUpdating;
        private string _currentFillHex = "#10B981";
        private string _currentStrokeHex = "#10B981";
        private string _invertedMaskColor = "#1E293B";
        private string _25dRoofColor = "#3B82F6";
        private string _25dWallColor = "#1E3A8A";
        private string _geometryType = string.Empty; // "Point", "Line", "Polygon", or ""

        private readonly ObservableCollection<VectorCategoryItem> _vectorCategories = new();
        private readonly ObservableCollection<VectorGraduatedItem> _vectorGraduated = new();
        private readonly ObservableCollection<VectorRuleItem> _vectorRules = new();
        private readonly ObservableCollection<QgisStylePreset> _stylePresets = new();

        public VectorSymbologyPanel()
        {
            InitializeComponent();
        }

        public void Initialize(MainWindow main, LayerItem layer)
        {
            _main = main;
            _layer = layer;
            _isUpdating = true;
            try
            {
                var cfg = layer.VectorSymbology ??= new VectorSymbologyConfig();
                if (string.IsNullOrEmpty(layer.GeometryType))
                    layer.GeometryType = VectorClassificationHelper.DetectGeometryType(layer.GeoJsonCachePath, layer.FilePath);
                _geometryType = layer.GeometryType;

                _currentStrokeHex = !string.IsNullOrEmpty(layer.ColorHex) ? layer.ColorHex : "#10B981";
                _currentFillHex = !string.IsNullOrEmpty(layer.FillColorHex) && !layer.FillColorHex.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase)
                    ? layer.FillColorHex : _currentStrokeHex;
                _invertedMaskColor = cfg.InvertedMaskColor ?? "#1E293B";
                _25dRoofColor = cfg.RoofColor25D ?? "#3B82F6";
                _25dWallColor = cfg.WallColor25D ?? "#1E3A8A";

                SliderVectorStrokeWidth.Value = layer.StrokeWidth >= 0 ? layer.StrokeWidth : 1.6;
                double initFillPct = Math.Round((layer.FillOpacity >= 0 ? layer.FillOpacity : 0.28) * 100);
                SliderVectorFillOpacity.Value = initFillPct > 0 ? initFillPct : 28;
                ChkNoFill.IsChecked = layer.FillOpacity <= 0.001;
                SliderVectorLayerOpacity.Value = Math.Round(layer.Opacity * 100);
                SliderVectorPointSize.Value = layer.PointRadius > 0 ? layer.PointRadius : 6.0;
                Slider25DAngle.Value = cfg.Angle25D > 0 ? cfg.Angle25D : 70.0;

                BtnInvertedMaskColor.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_invertedMaskColor));
                Btn25DRoofColor.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_25dRoofColor));
                Btn25DWallColor.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_25dWallColor));

                SelectByTag(ComboVectorDashStyle, layer.DashPattern ?? "solid");
                SelectByTag(ComboVectorMarkerShape, cfg.MarkerShape ?? "circle");
                SelectByTag(ComboCategorizedRamp, cfg.CategorizedRamp ?? "Viridis");
                SelectByTag(ComboGraduatedRamp, cfg.GraduatedRamp ?? "Viridis");
                SelectByTag(ComboGraduatedMethod, cfg.GraduatedMethod ?? "equal_interval");
                if (cfg.GraduatedClassCount > 1) TxtGraduatedClassesCount.Text = cfg.GraduatedClassCount.ToString();

                foreach (ComboBoxItem item in ComboVectorLayerBlend.Items)
                    if (string.Equals(item.Content?.ToString(), cfg.BlendMode, StringComparison.OrdinalIgnoreCase)) { ComboVectorLayerBlend.SelectedItem = item; break; }

                ConfigureGeometryUI();

                _stylePresets.Clear();
                foreach (var p in GetPresetsForGeometry(_geometryType)) _stylePresets.Add(p);
                ItemsProjectStyles.ItemsSource = _stylePresets;

                _vectorCategories.Clear();
                foreach (var c in cfg.Categories) _vectorCategories.Add(new() { IsVisible = c.IsVisible, ColorHex = c.ColorHex, Value = c.Value, Label = c.Label, FeatureCount = c.FeatureCount });
                _vectorGraduated.Clear();
                foreach (var g in cfg.GraduatedRanges) _vectorGraduated.Add(new() { IsVisible = g.IsVisible, ColorHex = g.ColorHex, Min = g.Min, Max = g.Max, Label = g.Label, FeatureCount = g.FeatureCount });
                _vectorRules.Clear();
                foreach (var r in cfg.Rules) _vectorRules.Add(new() { IsVisible = r.IsVisible, ColorHex = r.ColorHex, Label = r.Label, Expression = r.Expression });

                GridVectorCategories.ItemsSource = _vectorCategories;
                GridVectorGraduated.ItemsSource = _vectorGraduated;
                GridVectorRules.ItemsSource = _vectorRules;

                var fields = layer.AttributeFields?.Count > 0 ? layer.AttributeFields : VectorClassificationHelper.DiscoverAttributes(layer.GeoJsonCachePath, layer.FilePath);
                layer.AttributeFields = fields;
                foreach (var combo in new[] { ComboCategorizedField, ComboGraduatedField, Combo25DHeightField })
                {
                    combo.ItemsSource = fields;
                    if (fields.Count > 0) combo.SelectedIndex = 0;
                }
                if (!string.IsNullOrEmpty(cfg.CategorizedField) && fields.Contains(cfg.CategorizedField)) ComboCategorizedField.SelectedItem = cfg.CategorizedField;
                if (!string.IsNullOrEmpty(cfg.GraduatedField) && fields.Contains(cfg.GraduatedField)) ComboGraduatedField.SelectedItem = cfg.GraduatedField;
                if (!string.IsNullOrEmpty(cfg.HeightField25D) && fields.Contains(cfg.HeightField25D)) Combo25DHeightField.SelectedItem = cfg.HeightField25D;

                string mode = !string.IsNullOrEmpty(layer.VectorRenderType) ? layer.VectorRenderType : "single";
                if ((_geometryType == "Point" || _geometryType == "Line") && (mode == "merged" || mode == "inverted" || mode == "2.5d"))
                    mode = "single";
                SelectByTag(ComboVectorRenderType, mode);
                UpdateRenderPanels(mode);
            }
            finally { _isUpdating = false; }
            UpdateVectorPreview();
        }

        private void ConfigureGeometryUI()
        {
            bool isPoint = _geometryType == "Point";
            bool isLine = _geometryType == "Line";
            bool isPolygon = _geometryType == "Polygon";
            bool isUnknown = string.IsNullOrEmpty(_geometryType);

            var polyOnlyVis = (isPoint || isLine) ? Visibility.Collapsed : Visibility.Visible;
            ItemMergedFeatures.Visibility = polyOnlyVis;
            ItemInvertedPolygons.Visibility = polyOnlyVis;
            Item25D.Visibility = polyOnlyVis;

            // Preview visibility
            PreviewPolygon.Visibility = (isPolygon || isUnknown) ? Visibility.Visible : Visibility.Collapsed;
            PreviewPolygonOutline.Visibility = (isPolygon || isUnknown) ? Visibility.Visible : Visibility.Collapsed;
            PreviewPolyline.Visibility = isLine ? Visibility.Visible : Visibility.Collapsed;
            PreviewPoint.Visibility = (isPoint || isUnknown) ? Visibility.Visible : Visibility.Collapsed;

            // Parameter rows visibility
            RowFillColor.Visibility = isLine ? Visibility.Collapsed : Visibility.Visible;
            RowFillOpacity.Visibility = (isPolygon || isUnknown) ? Visibility.Visible : Visibility.Collapsed;
            RowDashUnit.Visibility = isPoint ? Visibility.Collapsed : Visibility.Visible;
            RowMarker.Visibility = (isPoint || isUnknown) ? Visibility.Visible : Visibility.Collapsed;

            if (isPoint)
            {
                LblFillColor.Text = "Color";
                LblStrokeColor.Text = "Outline";
                LblStrokeWidth.Text = "Out. Width";
                ChkNoFill.Content = "No Fill (Hollow)";
                ChkNoFill.Visibility = Visibility.Visible;
                TxtSymbolTitle.Text = "Point Symbol (Simple Marker)";
                TxtSymbolSubtitle.Text = "Simple Marker Symbol Layer";
            }
            else if (isLine)
            {
                LblStrokeColor.Text = "Line Color";
                LblStrokeWidth.Text = "Width";
                ChkNoFill.Visibility = Visibility.Collapsed;
                TxtSymbolTitle.Text = "Line Symbol (Simple Line)";
                TxtSymbolSubtitle.Text = "Simple Line Symbol Layer";
            }
            else if (isPolygon)
            {
                LblFillColor.Text = "Fill Color";
                LblStrokeColor.Text = "Outline";
                LblStrokeWidth.Text = "Width";
                ChkNoFill.Content = "No Fill (Boundary Only)";
                ChkNoFill.Visibility = Visibility.Visible;
                TxtSymbolTitle.Text = "Polygon Symbol (Simple Fill)";
                TxtSymbolSubtitle.Text = "Simple Fill Symbol Layer";
            }
            else
            {
                LblFillColor.Text = "Fill Color";
                LblStrokeColor.Text = "Stroke";
                LblStrokeWidth.Text = "Width";
                ChkNoFill.Content = "No Fill (Boundary Only)";
                ChkNoFill.Visibility = Visibility.Visible;
                TxtSymbolTitle.Text = "Feature Geometry (Fill & Stroke)";
                TxtSymbolSubtitle.Text = "Simple Solid Layer";
            }

            SyncNoFillState();
        }

        private void SyncNoFillState()
        {
            bool noFill = ChkNoFill.IsChecked == true && _geometryType != "Line";
            BtnWideFillColor.IsEnabled = !noFill;
            BtnWideFillColor.Opacity = noFill ? 0.5 : 1.0;
            SliderVectorFillOpacity.IsEnabled = !noFill;
            TxtVectorFillOpacity.IsEnabled = !noFill;
        }

        private void ChkNoFill_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating) return;
            SyncNoFillState();
            UpdateVectorPreview();
        }

        private static void SelectByTag(ComboBox combo, string tag)
        {
            foreach (ComboBoxItem item in combo.Items)
                if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase)) { combo.SelectedItem = item; return; }
        }

        private void ComboVectorRenderType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdating || _layer == null) return;
            string tag = (ComboVectorRenderType.SelectedItem as ComboBoxItem)?.Tag as string ?? "single";
            UpdateRenderPanels(tag);
            UpdateVectorPreview();
        }

        private void UpdateRenderPanels(string mode)
        {
            UIElement[] panels = { PanelVectorSingleSymbol, PanelVectorCategorized, PanelVectorGraduated, PanelVectorRuleBased, PanelVectorNoSymbols, PanelVectorInverted, PanelVector25D, PanelVectorMerged };
            string[] modes = { "single", "categorized", "graduated", "rule", "nosymbol", "inverted", "2.5d", "merged" };
            for (int i = 0; i < panels.Length; i++) panels[i].Visibility = modes[i] == mode ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BtnCategorizedClassify_Click(object sender, RoutedEventArgs e)
        {
            string? field = ComboCategorizedField.SelectedItem as string;
            if (_layer == null) return;
            if (string.IsNullOrEmpty(field))
            {
                MessageBox.Show("Please select an attribute field to classify.", "Classify", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            VectorClassificationHelper.ReadFeatures(_layer.GeoJsonCachePath, _layer.FilePath, f =>
            {
                if (f.TryGetProperty("properties", out var props) && props.TryGetProperty(field, out var val))
                {
                    string s = (val.ValueKind == JsonValueKind.String ? val.GetString() ?? "" : val.ToString()).Trim();
                    if (!string.IsNullOrWhiteSpace(s)) counts[s] = counts.TryGetValue(s, out int c) ? c + 1 : 1;
                }
            }, 10000);

            var list = counts.OrderBy(kv => kv.Key).Take(100).ToList();
            if (list.Count == 0) list = new() { new("Category A", 0), new("Category B", 0), new("Category C", 0) };
            var colors = GenerateRamp((ComboCategorizedRamp.SelectedItem as ComboBoxItem)?.Tag as string ?? "Viridis", list.Count);
            _vectorCategories.Clear();
            for (int i = 0; i < list.Count; i++)
                _vectorCategories.Add(new() { Value = list[i].Key, Label = list[i].Key, ColorHex = colors[i % colors.Count], FeatureCount = list[i].Value });
        }

        private void BtnGraduatedClassify_Click(object sender, RoutedEventArgs e)
        {
            string? field = ComboGraduatedField.SelectedItem as string;
            if (_layer == null) return;
            if (string.IsNullOrEmpty(field))
            {
                MessageBox.Show("Please select a numeric attribute field to classify.", "Classify", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            int k = int.TryParse(TxtGraduatedClassesCount.Text, out int n) && n > 1 ? Math.Min(n, 32) : 5;
            string method = (ComboGraduatedMethod.SelectedItem as ComboBoxItem)?.Tag as string ?? "equal_interval";
            var nums = new List<double>();
            VectorClassificationHelper.ReadFeatures(_layer.GeoJsonCachePath, _layer.FilePath, f =>
            {
                if (f.TryGetProperty("properties", out var props) && props.TryGetProperty(field, out var val))
                {
                    if (val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out double d) && !double.IsNaN(d)) nums.Add(d);
                    else if (double.TryParse(val.ToString(), out double parsed) && !double.IsNaN(parsed)) nums.Add(parsed);
                }
            }, 20000);

            if (nums.Count == 0)
            {
                MessageBox.Show($"Field '{field}' has no numeric values to classify.", "Graduated Classify", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            nums.Sort();
            double min = nums.Count > 0 ? nums[0] : 0;
            double max = nums.Count > 0 ? nums[^1] : 100;
            if (Math.Abs(max - min) < 1e-9) max = min + 10;

            var breaks = VectorClassificationHelper.ComputeBreaks(nums, min, max, k, method);
            var colors = GenerateRamp((ComboGraduatedRamp.SelectedItem as ComboBoxItem)?.Tag as string ?? "Viridis", breaks.Count);
            _vectorGraduated.Clear();
            for (int i = 0; i < breaks.Count; i++)
            {
                bool isLast = i == breaks.Count - 1;
                int count = nums.Count(v => v >= breaks[i].Lo && (isLast ? v <= breaks[i].Hi : v < breaks[i].Hi));
                double rMin = Math.Round(breaks[i].Lo, 2), rMax = Math.Round(breaks[i].Hi, 2);
                _vectorGraduated.Add(new() { Min = rMin, Max = rMax, Label = $"{rMin:F2} - {rMax:F2}", ColorHex = colors[i % colors.Count], FeatureCount = count });
            }
        }

        private List<string> GenerateRamp(string ramp, int count)
        {
            if (count <= 0) count = 5;
            if (string.Equals(ramp, "random", StringComparison.OrdinalIgnoreCase))
                return Enumerable.Range(0, count).Select(_ => $"#{_rng.Next(30, 220):X2}{_rng.Next(30, 220):X2}{_rng.Next(30, 220):X2}").ToList();
            var colors = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                var (r, g, b) = RasterSymbologyService.InterpolateRamp(ramp, count > 1 ? (double)i / (count - 1) : 0.5);
                colors.Add($"#{r:X2}{g:X2}{b:X2}");
            }
            return colors;
        }

        private void BtnCategorizedAdd_Click(object sender, RoutedEventArgs e) { _vectorCategories.Add(new() { Value = $"Value {_vectorCategories.Count + 1}", Label = $"Class {_vectorCategories.Count + 1}", ColorHex = "#10B981" }); }
        private void BtnCategorizedDelete_Click(object sender, RoutedEventArgs e) { if (GridVectorCategories.SelectedItem is VectorCategoryItem s) _vectorCategories.Remove(s); }
        private void BtnCategorizedDeleteAll_Click(object sender, RoutedEventArgs e) { _vectorCategories.Clear(); }
        private void BtnCategoryColor_Click(object sender, RoutedEventArgs e) { if (sender is FrameworkElement fe && fe.DataContext is VectorCategoryItem i && PromptColor(i.ColorHex) is string c) i.ColorHex = c; }
        private void BtnGraduatedAdd_Click(object sender, RoutedEventArgs e) { double last = _vectorGraduated.Count > 0 ? _vectorGraduated.Last().Max : 0; _vectorGraduated.Add(new() { Min = last, Max = last + 50, Label = $"{last:F2} - {(last + 50):F2}", ColorHex = "#3B82F6" }); }
        private void BtnGraduatedDelete_Click(object sender, RoutedEventArgs e) { if (GridVectorGraduated.SelectedItem is VectorGraduatedItem s) _vectorGraduated.Remove(s); }
        private void BtnGraduatedColor_Click(object sender, RoutedEventArgs e) { if (sender is FrameworkElement fe && fe.DataContext is VectorGraduatedItem i && PromptColor(i.ColorHex) is string c) i.ColorHex = c; }
        private void BtnRuleAdd_Click(object sender, RoutedEventArgs e) { _vectorRules.Add(new() { Label = $"Rule {_vectorRules.Count + 1}", Expression = "ELSE", ColorHex = "#10B981" }); }
        private void BtnRuleDelete_Click(object sender, RoutedEventArgs e) { if (GridVectorRules.SelectedItem is VectorRuleItem s) _vectorRules.Remove(s); }
        private void BtnRuleColor_Click(object sender, RoutedEventArgs e) { if (sender is FrameworkElement fe && fe.DataContext is VectorRuleItem i && PromptColor(i.ColorHex) is string c) i.ColorHex = c; }
        private void BtnInvertedColor_Click(object sender, RoutedEventArgs e) { if (PromptColor(_invertedMaskColor) is string c) { _invertedMaskColor = c; BtnInvertedMaskColor.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); } }
        private void Btn25DRoof_Click(object sender, RoutedEventArgs e) { if (PromptColor(_25dRoofColor) is string c) { _25dRoofColor = c; Btn25DRoofColor.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); } }
        private void Btn25DWall_Click(object sender, RoutedEventArgs e) { if (PromptColor(_25dWallColor) is string c) { _25dWallColor = c; Btn25DWallColor.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); } }
        private string? PromptColor(string current) => ColorDialogHelper.PromptColorHex(current, Window.GetWindow(this));

        private static List<QgisStylePreset> GetPresetsForGeometry(string geomType)
        {
            if (geomType == "Point")
            {
                return new()
                {
                    new() { Name = "red pin", FillHex = "#EF4444", StrokeHex = "#FFFFFF", StrokeWidth = 1.5, Opacity = 100, MarkerShape = "circle", PointSize = 8, BackgroundBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68)), BorderBrush = Brushes.White, BorderThickness = new(2) },
                    new() { Name = "blue dot", FillHex = "#3B82F6", StrokeHex = "#FFFFFF", StrokeWidth = 1.5, Opacity = 100, MarkerShape = "circle", PointSize = 6, BackgroundBrush = new SolidColorBrush(Color.FromRgb(59, 130, 246)), BorderBrush = Brushes.White, BorderThickness = new(1.5) },
                    new() { Name = "green sq", FillHex = "#10B981", StrokeHex = "#065F46", StrokeWidth = 1.2, Opacity = 100, MarkerShape = "square", PointSize = 7, BackgroundBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129)), BorderBrush = new SolidColorBrush(Color.FromRgb(6, 95, 70)), BorderThickness = new(1.5) },
                    new() { Name = "hollow ring", FillHex = "#FFFFFF", StrokeHex = "#DC2626", StrokeWidth = 2.0, Opacity = 0, NoFill = true, MarkerShape = "circle", PointSize = 8, BackgroundBrush = Brushes.Transparent, BorderBrush = Brushes.Crimson, BorderThickness = new(2.5) },
                    new() { Name = "gold star", FillHex = "#F59E0B", StrokeHex = "#78350F", StrokeWidth = 1.2, Opacity = 100, MarkerShape = "star", PointSize = 9, BackgroundBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11)), BorderBrush = new SolidColorBrush(Color.FromRgb(120, 53, 15)), BorderThickness = new(1.2) },
                    new() { Name = "black cross", FillHex = "#0F172A", StrokeHex = "#FFFFFF", StrokeWidth = 1.0, Opacity = 100, MarkerShape = "cross", PointSize = 8, BackgroundBrush = new SolidColorBrush(Color.FromRgb(15, 23, 42)), BorderBrush = Brushes.White, BorderThickness = new(1) }
                };
            }
            if (geomType == "Line")
            {
                return new()
                {
                    new() { Name = "highway red", FillHex = "#DC2626", StrokeHex = "#DC2626", StrokeWidth = 2.4, DashPattern = "solid", BackgroundBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38)), BorderBrush = new SolidColorBrush(Color.FromRgb(153, 27, 27)), BorderThickness = new(1) },
                    new() { Name = "river blue", FillHex = "#0284C7", StrokeHex = "#0284C7", StrokeWidth = 1.8, DashPattern = "solid", BackgroundBrush = new SolidColorBrush(Color.FromRgb(2, 132, 199)), BorderBrush = new SolidColorBrush(Color.FromRgb(3, 105, 161)), BorderThickness = new(1) },
                    new() { Name = "contour", FillHex = "#92400E", StrokeHex = "#92400E", StrokeWidth = 1.2, DashPattern = "solid", BackgroundBrush = new SolidColorBrush(Color.FromRgb(146, 64, 14)), BorderBrush = new SolidColorBrush(Color.FromRgb(120, 53, 15)), BorderThickness = new(1) },
                    new() { Name = "trail dash", FillHex = "#475569", StrokeHex = "#475569", StrokeWidth = 1.6, DashPattern = "dashed", BackgroundBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105)), BorderBrush = Brushes.SlateGray, BorderThickness = new(1) },
                    new() { Name = "admin line", FillHex = "#0F172A", StrokeHex = "#0F172A", StrokeWidth = 2.0, DashPattern = "dashdot", BackgroundBrush = new SolidColorBrush(Color.FromRgb(15, 23, 42)), BorderBrush = Brushes.Black, BorderThickness = new(1) },
                    new() { Name = "road gold", FillHex = "#EAB308", StrokeHex = "#EAB308", StrokeWidth = 2.0, DashPattern = "solid", BackgroundBrush = new SolidColorBrush(Color.FromRgb(234, 179, 8)), BorderBrush = new SolidColorBrush(Color.FromRgb(161, 98, 7)), BorderThickness = new(1) }
                };
            }
            return new()
            {
                new() { Name = "boundary blk", FillHex = "#FFFFFF", StrokeHex = "#1E293B", StrokeWidth = 1.8, Opacity = 0, NoFill = true, BackgroundBrush = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)), BorderThickness = new(2) },
                new() { Name = "outline red", FillHex = "#FFFFFF", StrokeHex = "#DC2626", StrokeWidth = 2.0, Opacity = 0, NoFill = true, BackgroundBrush = Brushes.White, BorderBrush = Brushes.Crimson, BorderThickness = new(2) },
                new() { Name = "outline blue", FillHex = "#FFFFFF", StrokeHex = "#2563EB", StrokeWidth = 1.8, Opacity = 0, NoFill = true, BackgroundBrush = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(37, 99, 235)), BorderThickness = new(2) },
                new() { Name = "topography", FillHex = "#EA580C", StrokeHex = "#9A3412", StrokeWidth = 1.8, Opacity = 40, BackgroundBrush = new SolidColorBrush(Color.FromRgb(234, 88, 12)) },
                new() { Name = "water blue", FillHex = "#38BDF8", StrokeHex = "#0284C7", StrokeWidth = 1.5, Opacity = 45, BackgroundBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)) },
                new() { Name = "forest green", FillHex = "#22C55E", StrokeHex = "#15803D", StrokeWidth = 1.5, Opacity = 35, BackgroundBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94)) },
                new() { Name = "slate gray", FillHex = "#CBD5E1", StrokeHex = "#334155", StrokeWidth = 1.5, Opacity = 40, BackgroundBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184)) }
            };
        }

        private void BtnPresetStyle_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is QgisStylePreset p)
            {
                _isUpdating = true;
                try
                {
                    _currentFillHex = p.FillHex;
                    _currentStrokeHex = p.StrokeHex;
                    SliderVectorStrokeWidth.Value = p.StrokeWidth;
                    ChkNoFill.IsChecked = p.NoFill || p.Opacity <= 0;
                    if (!p.NoFill && p.Opacity > 0) SliderVectorFillOpacity.Value = p.Opacity;
                    if (!string.IsNullOrEmpty(p.DashPattern)) SelectByTag(ComboVectorDashStyle, p.DashPattern);
                    if (!string.IsNullOrEmpty(p.MarkerShape)) SelectByTag(ComboVectorMarkerShape, p.MarkerShape);
                    if (p.PointSize > 0) SliderVectorPointSize.Value = p.PointSize;
                    SyncNoFillState();
                }
                finally { _isUpdating = false; }
                UpdateVectorPreview();
            }
        }

        private void BtnPickFillColor_Click(object sender, RoutedEventArgs e) { if (PromptColor(_currentFillHex) is string c) { _currentFillHex = c; UpdateVectorPreview(); } }
        private void BtnPickStrokeColor_Click(object sender, RoutedEventArgs e) { if (PromptColor(_currentStrokeHex) is string c) { _currentStrokeHex = c; UpdateVectorPreview(); } }
        private void BtnSaveSymbol_Click(object sender, RoutedEventArgs e)
        {
            bool noFill = ChkNoFill.IsChecked == true;
            _stylePresets.Add(new QgisStylePreset
            {
                Name = $"custom {_stylePresets.Count + 1}",
                FillHex = _currentFillHex,
                StrokeHex = _currentStrokeHex,
                StrokeWidth = SliderVectorStrokeWidth.Value,
                Opacity = noFill ? 0 : SliderVectorFillOpacity.Value,
                NoFill = noFill,
                DashPattern = (ComboVectorDashStyle.SelectedItem as ComboBoxItem)?.Tag as string ?? "solid",
                MarkerShape = (ComboVectorMarkerShape.SelectedItem as ComboBoxItem)?.Tag as string ?? "circle",
                PointSize = SliderVectorPointSize.Value,
                BackgroundBrush = noFill ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString(_currentFillHex)),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_currentStrokeHex)),
                BorderThickness = new Thickness(1.5)
            });
        }

        private void VectorParam_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (!_isUpdating) UpdateVectorPreview(); }
        private void ComboVectorDashStyle_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_isUpdating) UpdateVectorPreview(); }
        private void ComboVectorMarkerShape_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_isUpdating) UpdateVectorPreview(); }
        private void Combo25DHeightField_SelectionChanged(object sender, SelectionChangedEventArgs e) { }
        private void ComboVectorLayerBlend_SelectionChanged(object sender, SelectionChangedEventArgs e) { }

        private void UpdateVectorPreview()
        {
            try
            {
                var sc = (Color)ColorConverter.ConvertFromString(_currentStrokeHex);
                var fc = (Color)ColorConverter.ConvertFromString(_currentFillHex);
                bool noFill = ChkNoFill.IsChecked == true && _geometryType != "Line";

                SwatchWideFill.Background = noFill ? Brushes.Transparent : new SolidColorBrush(fc);
                TxtWideFillHex.Text = noFill ? "No Color" : _currentFillHex.ToUpperInvariant();
                SwatchWideStroke.Background = new SolidColorBrush(sc);
                TxtWideStrokeHex.Text = _currentStrokeHex.ToUpperInvariant();

                var treeFill = (_geometryType == "Line") ? new SolidColorBrush(sc) : (noFill ? (Brush)Brushes.Transparent : new SolidColorBrush(fc));
                BorderTreeFillIcon.Background = treeFill; BorderTreeFillIcon.BorderBrush = new SolidColorBrush(sc);
                BorderTreeSubFillIcon.Background = treeFill; BorderTreeSubFillIcon.BorderBrush = new SolidColorBrush(sc);

                if (_geometryType == "Polygon")
                {
                    TxtSymbolTitle.Text = noFill ? "Polygon Symbol (Boundary Only)" : "Polygon Symbol (Simple Fill)";
                    TxtSymbolSubtitle.Text = noFill ? "Hollow Outline Layer" : "Simple Fill Symbol Layer";
                }

                double sw = SliderVectorStrokeWidth.Value;
                string dash = (ComboVectorDashStyle.SelectedItem as ComboBoxItem)?.Tag as string ?? "solid";
                DoubleCollection? dashArr = dash switch
                {
                    "dashed" => new DoubleCollection { 4, 2 },
                    "dotted" => new DoubleCollection { 1, 2 },
                    "dashdot" => new DoubleCollection { 4, 2, 1, 2 },
                    _ => null
                };

                PreviewPolygon.Fill = noFill
                    ? Brushes.Transparent
                    : new SolidColorBrush(Color.FromArgb((byte)(SliderVectorFillOpacity.Value / 100.0 * 255), fc.R, fc.G, fc.B));
                PreviewPolygonOutline.Stroke = sw > 0 ? new SolidColorBrush(sc) : Brushes.Transparent;
                PreviewPolygonOutline.StrokeThickness = Math.Min(4.5, sw);
                PreviewPolygonOutline.StrokeDashArray = dashArr;

                PreviewPolyline.Stroke = sw > 0 ? new SolidColorBrush(sc) : Brushes.Transparent;
                PreviewPolyline.StrokeThickness = Math.Min(5.0, Math.Max(0.8, sw));
                PreviewPolyline.StrokeDashArray = dashArr;

                string shape = (ComboVectorMarkerShape.SelectedItem as ComboBoxItem)?.Tag as string ?? "circle";
                double pt = Math.Clamp(SliderVectorPointSize.Value * 1.6, 8.0, 34.0);
                PreviewPoint.Data = BuildMarkerGeometry(shape, pt);
                PreviewPoint.Fill = noFill ? Brushes.Transparent : new SolidColorBrush(fc);
                PreviewPoint.Stroke = sw > 0 ? new SolidColorBrush(sc) : Brushes.Transparent;
                PreviewPoint.StrokeThickness = Math.Min(3.0, sw);
            }
            catch { }
        }

        private static Geometry BuildMarkerGeometry(string shape, double size)
        {
            double r = size * 0.5;
            switch (shape.ToLowerInvariant())
            {
                case "square":
                    return new RectangleGeometry(new Rect(0, 0, size, size));
                case "diamond":
                    return Geometry.Parse($"M {r},0 L {size},{r} L {r},{size} L 0,{r} Z");
                case "triangle":
                    return Geometry.Parse($"M {r},0 L {size},{size} L 0,{size} Z");
                case "cross":
                    double t = Math.Max(2.0, size * 0.28), a = (size - t) * 0.5, b = (size + t) * 0.5;
                    return Geometry.Parse($"M {a},0 L {b},0 L {b},{a} L {size},{a} L {size},{b} L {b},{b} L {b},{size} L {a},{size} L {a},{b} L 0,{b} L 0,{a} L {a},{a} Z");
                case "star":
                    var pts = new PointCollection();
                    for (int i = 0; i < 10; i++)
                    {
                        double rad = (i % 2 == 0) ? r : r * 0.44;
                        double ang = -Math.PI / 2 + i * Math.PI / 5;
                        pts.Add(new Point(r + rad * Math.Cos(ang), r + rad * Math.Sin(ang)));
                    }
                    var fig = new PathFigure(pts[0], pts.Skip(1).Select(p => new LineSegment(p, true)), true);
                    return new PathGeometry(new[] { fig });
                default:
                    return new EllipseGeometry(new Point(r, r), r, r);
            }
        }

        public void ApplySymbology()
        {
            if (_layer == null || _main == null) return;
            string mode = (ComboVectorRenderType.SelectedItem as ComboBoxItem)?.Tag as string ?? "single";
            bool isMultiClassMode = mode is "categorized" or "graduated" or "rule";
            bool noFill = !isMultiClassMode && ChkNoFill.IsChecked == true && _geometryType != "Line";
            double sw = SliderVectorStrokeWidth.Value;
            double fo = isMultiClassMode ? 1.0 : (noFill ? 0.0 : (SliderVectorFillOpacity.Value / 100.0));
            double lo = SliderVectorLayerOpacity.Value / 100.0, pr = SliderVectorPointSize.Value;
            string dash = (ComboVectorDashStyle.SelectedItem as ComboBoxItem)?.Tag as string ?? "solid";
            string shape = (ComboVectorMarkerShape.SelectedItem as ComboBoxItem)?.Tag as string ?? "circle";
            string blend = (ComboVectorLayerBlend.SelectedItem as ComboBoxItem)?.Content as string ?? "Normal";

            _layer.ColorHex = _currentStrokeHex; _layer.FillColorHex = _currentFillHex; _layer.StrokeWidth = sw;
            _layer.FillOpacity = fo; _layer.DashPattern = dash; _layer.PointRadius = pr; _layer.Opacity = lo; _layer.VectorRenderType = mode;

            string? catField = ComboCategorizedField.SelectedItem as string, gradField = ComboGraduatedField.SelectedItem as string, h25d = Combo25DHeightField.SelectedItem as string;
            double a25d = Slider25DAngle.Value;
            var cfg = _layer.VectorSymbology ??= new VectorSymbologyConfig();
            cfg.MarkerShape = shape; cfg.BlendMode = blend; cfg.CategorizedField = catField;
            cfg.CategorizedRamp = (ComboCategorizedRamp.SelectedItem as ComboBoxItem)?.Tag as string ?? "Viridis";
            cfg.Categories = _vectorCategories.Select(c => new VectorCategoryEntry { IsVisible = c.IsVisible, ColorHex = c.ColorHex, Value = c.Value, Label = c.Label, FeatureCount = c.FeatureCount }).ToList();
            cfg.GraduatedField = gradField; cfg.GraduatedRamp = (ComboGraduatedRamp.SelectedItem as ComboBoxItem)?.Tag as string ?? "Viridis";
            cfg.GraduatedMethod = (ComboGraduatedMethod.SelectedItem as ComboBoxItem)?.Tag as string ?? "equal_interval";
            cfg.GraduatedClassCount = int.TryParse(TxtGraduatedClassesCount.Text, out int cc) && cc > 1 ? cc : 5;
            cfg.GraduatedRanges = _vectorGraduated.Select(g => new VectorGraduatedEntry { IsVisible = g.IsVisible, ColorHex = g.ColorHex, Min = g.Min, Max = g.Max, Label = g.Label, FeatureCount = g.FeatureCount }).ToList();
            cfg.Rules = _vectorRules.Select(r => new VectorRuleEntry { IsVisible = r.IsVisible, ColorHex = r.ColorHex, Label = r.Label, Expression = r.Expression }).ToList();
            cfg.InvertedMaskColor = _invertedMaskColor; cfg.HeightField25D = h25d; cfg.Angle25D = a25d; cfg.RoofColor25D = _25dRoofColor; cfg.WallColor25D = _25dWallColor;

            _layer.LulcClasses = mode switch
            {
                "categorized" when _vectorCategories.Count > 0 => new(_vectorCategories.Select((c, i) => new RasterClassItem { Value = i, Label = c.Label, ColorHex = c.ColorHex, IsVisible = c.IsVisible })),
                "graduated" when _vectorGraduated.Count > 0 => new(_vectorGraduated.Select((g, i) => new RasterClassItem { Value = i, Label = g.Label, ColorHex = g.ColorHex, IsVisible = g.IsVisible })),
                "rule" when _vectorRules.Count > 0 => new(_vectorRules.Select((r, i) => new RasterClassItem { Value = i, Label = r.Label, ColorHex = r.ColorHex, IsVisible = r.IsVisible })),
                _ => new()
            };

            _main.PostMessageToMap(new
            {
                action = "updateVectorLayerStyle", id = _layer.Id, mode,
                attributeField = mode == "categorized" ? catField : (mode == "graduated" ? gradField : null),
                categories = _vectorCategories.Select(c => new { value = c.Value, color = c.ColorHex, visible = c.IsVisible }).ToArray(),
                ranges = _vectorGraduated.Select(g => new { min = g.Min, max = g.Max, color = g.ColorHex, visible = g.IsVisible }).ToArray(),
                rules = _vectorRules.Select(r => new { label = r.Label, expression = r.Expression, color = r.ColorHex, visible = r.IsVisible }).ToArray(),
                maskColor = _invertedMaskColor, maskOpacity = cfg.InvertedMaskOpacity, heightField = h25d, angle = a25d,
                roofColor = _25dRoofColor, wallColor = _25dWallColor, color = _currentStrokeHex, strokeColor = _currentStrokeHex,
                fillColor = _currentFillHex, noFill, strokeWidth = sw, fillOpacity = fo, dashPattern = dash, markerShape = shape,
                pointRadius = pr, blendMode = blend, opacity = lo
            });
        }
    }
}
