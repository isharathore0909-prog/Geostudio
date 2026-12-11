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
                _currentStrokeHex = !string.IsNullOrEmpty(layer.ColorHex) ? layer.ColorHex : "#10B981";
                _currentFillHex = !string.IsNullOrEmpty(layer.FillColorHex) && !layer.FillColorHex.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase)
                    ? layer.FillColorHex : _currentStrokeHex;
                _invertedMaskColor = cfg.InvertedMaskColor ?? "#1E293B";
                _25dRoofColor = cfg.RoofColor25D ?? "#3B82F6";
                _25dWallColor = cfg.WallColor25D ?? "#1E3A8A";

                SliderVectorStrokeWidth.Value = layer.StrokeWidth > 0 ? layer.StrokeWidth : 1.6;
                SliderVectorFillOpacity.Value = Math.Round((layer.FillOpacity >= 0 ? layer.FillOpacity : 0.28) * 100);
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

                _stylePresets.Clear();
                foreach (var p in GetDefaultPresets()) _stylePresets.Add(p);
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
                SelectByTag(ComboVectorRenderType, mode);
                UpdateRenderPanels(mode);
            }
            finally { _isUpdating = false; }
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

        private static List<QgisStylePreset> GetDefaultPresets() => new()
        {
            new() { Name = "topography", FillHex = "#EA580C", StrokeHex = "#9A3412", StrokeWidth = 1.8, Opacity = 40, BackgroundBrush = new SolidColorBrush(Color.FromRgb(234, 88, 12)) },
            new() { Name = "water blue", FillHex = "#38BDF8", StrokeHex = "#0284C7", StrokeWidth = 1.5, Opacity = 45, BackgroundBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)) },
            new() { Name = "forest green", FillHex = "#22C55E", StrokeHex = "#15803D", StrokeWidth = 1.5, Opacity = 35, BackgroundBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94)) },
            new() { Name = "outline red", FillHex = "#FFFFFF", StrokeHex = "#DC2626", StrokeWidth = 2.0, Opacity = 0, BackgroundBrush = Brushes.White, BorderBrush = Brushes.Crimson, BorderThickness = new(2) },
            new() { Name = "plasma purple", FillHex = "#A855F7", StrokeHex = "#6B21A8", StrokeWidth = 1.5, Opacity = 35, BackgroundBrush = new SolidColorBrush(Color.FromRgb(147, 51, 234)) },
            new() { Name = "slate gray", FillHex = "#CBD5E1", StrokeHex = "#334155", StrokeWidth = 1.5, Opacity = 40, BackgroundBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184)) }
        };

        private void BtnPresetStyle_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is QgisStylePreset p)
            {
                _currentFillHex = p.FillHex; _currentStrokeHex = p.StrokeHex;
                SliderVectorStrokeWidth.Value = p.StrokeWidth;
                SliderVectorFillOpacity.Value = p.Opacity;
                UpdateVectorPreview();
            }
        }

        private void BtnPickFillColor_Click(object sender, RoutedEventArgs e) { if (PromptColor(_currentFillHex) is string c) { _currentFillHex = c; UpdateVectorPreview(); } }
        private void BtnPickStrokeColor_Click(object sender, RoutedEventArgs e) { if (PromptColor(_currentStrokeHex) is string c) { _currentStrokeHex = c; UpdateVectorPreview(); } }
        private void BtnSaveSymbol_Click(object sender, RoutedEventArgs e)
        {
            _stylePresets.Add(new QgisStylePreset
            {
                Name = $"custom {_stylePresets.Count + 1}", FillHex = _currentFillHex, StrokeHex = _currentStrokeHex,
                StrokeWidth = SliderVectorStrokeWidth.Value, Opacity = SliderVectorFillOpacity.Value,
                BackgroundBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_currentFillHex)),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_currentStrokeHex)), BorderThickness = new Thickness(1.5)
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
                SwatchWideFill.Background = new SolidColorBrush(fc); TxtWideFillHex.Text = _currentFillHex.ToUpperInvariant();
                SwatchWideStroke.Background = new SolidColorBrush(sc); TxtWideStrokeHex.Text = _currentStrokeHex.ToUpperInvariant();
                BorderTreeFillIcon.Background = new SolidColorBrush(fc); BorderTreeFillIcon.BorderBrush = new SolidColorBrush(sc);
                BorderTreeSubFillIcon.Background = new SolidColorBrush(fc); BorderTreeSubFillIcon.BorderBrush = new SolidColorBrush(sc);
                PreviewPolygon.Fill = new SolidColorBrush(Color.FromArgb((byte)(SliderVectorFillOpacity.Value / 100.0 * 255), fc.R, fc.G, fc.B));
                PreviewPolyline.Stroke = new SolidColorBrush(sc);
                PreviewPolyline.StrokeThickness = Math.Min(4.0, SliderVectorStrokeWidth.Value);
                string dash = (ComboVectorDashStyle.SelectedItem as ComboBoxItem)?.Tag as string ?? "solid";
                PreviewPolyline.StrokeDashArray = dash switch { "dashed" => new DoubleCollection { 4, 2 }, "dotted" => new DoubleCollection { 1, 2 }, "dashdot" => new DoubleCollection { 4, 2, 1, 2 }, _ => null };
                PreviewPoint.Fill = new SolidColorBrush(fc); PreviewPoint.Stroke = new SolidColorBrush(sc);
                double pt = Math.Clamp(SliderVectorPointSize.Value, 4.0, 20.0);
                PreviewPoint.Width = pt; PreviewPoint.Height = pt;
            }
            catch { }
        }

        public void ApplySymbology()
        {
            if (_layer == null || _main == null) return;
            double sw = SliderVectorStrokeWidth.Value, fo = SliderVectorFillOpacity.Value / 100.0, lo = SliderVectorLayerOpacity.Value / 100.0, pr = SliderVectorPointSize.Value;
            string dash = (ComboVectorDashStyle.SelectedItem as ComboBoxItem)?.Tag as string ?? "solid";
            string shape = (ComboVectorMarkerShape.SelectedItem as ComboBoxItem)?.Tag as string ?? "circle";
            string mode = (ComboVectorRenderType.SelectedItem as ComboBoxItem)?.Tag as string ?? "single";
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
                fillColor = _currentFillHex, strokeWidth = sw, fillOpacity = fo, dashPattern = dash, markerShape = shape,
                pointRadius = pr, blendMode = blend, opacity = lo
            });
        }
    }
}
