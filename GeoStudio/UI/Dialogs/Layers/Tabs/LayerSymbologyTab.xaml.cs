using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using GeoStudio.Models;
using GeoStudio.Raster.Services;

namespace GeoStudio.UI.Dialogs.Layers.Tabs
{
    public partial class LayerSymbologyTab : UserControl
    {
        private MainWindow? _main;
        private LayerItem? _layer;
        private readonly ObservableCollection<RasterClassItem> _classes = new();

        public LayerSymbologyTab()
        {
            InitializeComponent();
            GridClasses.ItemsSource = _classes;
        }

        public void BindLayer(MainWindow main, LayerItem layer)
        {
            _main = main;
            _layer = layer;

            if (_layer.Type == LayerType.Vector)
            {
                ExpanderRasterSymbology.Visibility = Visibility.Collapsed;
                ExpanderVectorSymbology.Visibility = Visibility.Visible;
                InitVectorControls();
            }
            else
            {
                ExpanderRasterSymbology.Visibility = Visibility.Visible;
                ExpanderVectorSymbology.Visibility = Visibility.Collapsed;
                InitRasterControls();
            }
        }

        private void InitRasterControls()
        {
            if (_layer == null) return;
            _isTabInitializing = true;
            _hasSymbologyChanges = false;
            try
            {
                _classes.Clear();
                if (_layer.RasterSymbology?.Classes.Count > 0)
                {
                    foreach (var c in _layer.RasterSymbology.Classes)
                        _classes.Add(new RasterClassItem { Value = c.Value, Label = c.Label, ColorHex = c.ColorHex, R = c.R, G = c.G, B = c.B, A = c.A, IsVisible = c.IsVisible });
                }
                else
                {
                    var extracted = RasterSymbologyService.ExtractOrScanClasses(_layer.FilePath);
                    foreach (var item in (extracted.Count > 0 ? extracted : RasterSymbologyService.GetLulc22Preset()))
                        _classes.Add(item);
                }

                string rMode = _layer.RasterSymbology?.RenderType ?? (_layer.IsElevation ? "pseudocolor" : "paletted");
                if (ComboRenderType != null)
                {
                    foreach (ComboBoxItem item in ComboRenderType.Items)
                    {
                        if (string.Equals(item.Tag?.ToString(), rMode, StringComparison.OrdinalIgnoreCase))
                        {
                            ComboRenderType.SelectedItem = item;
                            break;
                        }
                    }
                }
            }
            finally
            {
                _isTabInitializing = false;
            }
        }

        private string _tabFillHex = "#10B981";
        private string _tabStrokeHex = "#10B981";
        private bool _isTabInitializing = false;
        private bool _hasSymbologyChanges = false;

        private void InitVectorControls()
        {
            if (_layer == null) return;
            _isTabInitializing = true;
            _hasSymbologyChanges = false;
            try
            {
                _tabStrokeHex = !string.IsNullOrEmpty(_layer.ColorHex) ? _layer.ColorHex : "#10B981";
                _tabFillHex = !string.IsNullOrEmpty(_layer.FillColorHex) && !_layer.FillColorHex.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase)
                    ? _layer.FillColorHex
                    : _tabStrokeHex;

                if (SliderTabStrokeWidth != null)
                    SliderTabStrokeWidth.Value = _layer.StrokeWidth >= 0 ? _layer.StrokeWidth : 1.6;
                if (SliderTabFillOpacity != null)
                    SliderTabFillOpacity.Value = Math.Round(Math.Clamp(_layer.FillOpacity, 0.0, 1.0) * 100);

                string dash = _layer.DashPattern ?? "solid";
                if (ComboTabDashStyle != null)
                {
                    foreach (ComboBoxItem item in ComboTabDashStyle.Items)
                    {
                        if (string.Equals(item.Tag?.ToString(), dash, StringComparison.OrdinalIgnoreCase))
                        {
                            ComboTabDashStyle.SelectedItem = item;
                            break;
                        }
                    }
                }

                string mode = !string.IsNullOrEmpty(_layer.VectorRenderType) ? _layer.VectorRenderType : "single";
                if (ComboTabVectorRenderType != null)
                {
                    foreach (ComboBoxItem item in ComboTabVectorRenderType.Items)
                    {
                        if (string.Equals(item.Tag?.ToString(), mode, StringComparison.OrdinalIgnoreCase))
                        {
                            ComboTabVectorRenderType.SelectedItem = item;
                            break;
                        }
                    }
                }
            }
            finally
            {
                _isTabInitializing = false;
            }
            UpdateColorBars();
        }

        private void UpdateColorBars()
        {
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(_tabFillHex);
                if (SwatchTabFill != null) SwatchTabFill.Background = new SolidColorBrush(c);
                if (TxtTabFillHex != null) TxtTabFillHex.Text = _tabFillHex.ToUpperInvariant();
            }
            catch { }

            try
            {
                var c = (Color)ColorConverter.ConvertFromString(_tabStrokeHex);
                if (SwatchTabStroke != null) SwatchTabStroke.Background = new SolidColorBrush(c);
                if (TxtTabStrokeHex != null) TxtTabStrokeHex.Text = _tabStrokeHex.ToUpperInvariant();
            }
            catch { }
        }

        private void BtnTabPickFill_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string? chosen = GeoStudio.UI.Services.ColorDialogHelper.PromptColorHex(_tabFillHex, Window.GetWindow(this));
                if (!string.IsNullOrEmpty(chosen))
                {
                    _tabFillHex = chosen;
                    UpdateColorBars();
                    ApplyLiveVectorStyle();
                }
            }
            catch { }
        }

        private void BtnTabPickStroke_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string? chosen = GeoStudio.UI.Services.ColorDialogHelper.PromptColorHex(_tabStrokeHex, Window.GetWindow(this));
                if (!string.IsNullOrEmpty(chosen))
                {
                    _tabStrokeHex = chosen;
                    UpdateColorBars();
                    ApplyLiveVectorStyle();
                }
            }
            catch { }
        }

        private void SliderTab_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isTabInitializing) return;
            ApplyLiveVectorStyle();
        }

        private void ComboTabDashStyle_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isTabInitializing) return;
            ApplyLiveVectorStyle();
        }

        private void ComboTabVectorRenderType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isTabInitializing || _layer == null) return;
            string mode = (ComboTabVectorRenderType?.SelectedItem as ComboBoxItem)?.Tag as string ?? "single";
            _layer.VectorRenderType = mode;
            ApplyLiveVectorStyle();
        }

        private void ApplyLiveVectorStyle()
        {
            if (_layer == null || _layer.Type != LayerType.Vector || _main == null) return;
            _hasSymbologyChanges = true;
            double strokeWidth = SliderTabStrokeWidth != null ? SliderTabStrokeWidth.Value : 1.6;
            double fillOpacity = SliderTabFillOpacity != null ? SliderTabFillOpacity.Value / 100.0 : 0.28;
            string dashTag = (ComboTabDashStyle?.SelectedItem as ComboBoxItem)?.Tag as string ?? "solid";
            string mode = (ComboTabVectorRenderType?.SelectedItem as ComboBoxItem)?.Tag as string ?? (_layer.VectorRenderType ?? "single");

            _layer.ColorHex = _tabStrokeHex;
            _layer.FillColorHex = _tabFillHex;
            _layer.StrokeWidth = strokeWidth;
            _layer.FillOpacity = fillOpacity;
            _layer.DashPattern = dashTag;
            _layer.VectorRenderType = mode;

            var cfg = _layer.VectorSymbology ??= new VectorSymbologyConfig();
            _main.PostMessageToMap(new
            {
                action = "updateVectorLayerStyle",
                id = _layer.Id,
                mode = mode,
                attributeField = mode == "categorized" ? cfg.CategorizedField : (mode == "graduated" ? cfg.GraduatedField : null),
                categories = cfg.Categories.Select(c => new { value = c.Value, color = c.ColorHex, visible = c.IsVisible }).ToArray(),
                ranges = cfg.GraduatedRanges.Select(g => new { min = g.Min, max = g.Max, color = g.ColorHex, visible = g.IsVisible }).ToArray(),
                rules = cfg.Rules.Select(r => new { label = r.Label, expression = r.Expression, color = r.ColorHex, visible = r.IsVisible }).ToArray(),
                maskColor = cfg.InvertedMaskColor,
                maskOpacity = cfg.InvertedMaskOpacity,
                heightField = cfg.HeightField25D,
                angle = cfg.Angle25D,
                roofColor = cfg.RoofColor25D,
                wallColor = cfg.WallColor25D,
                color = _tabStrokeHex,
                strokeColor = _tabStrokeHex,
                fillColor = _tabFillHex,
                strokeWidth = strokeWidth,
                fillOpacity = fillOpacity,
                dashPattern = dashTag,
                markerShape = cfg.MarkerShape,
                pointRadius = _layer.PointRadius,
                blendMode = cfg.BlendMode,
                opacity = _layer.Opacity
            });
        }

        public void ApplyChanges(LayerItem layer, MainWindow? main)
        {
            if (!_hasSymbologyChanges) return;
            if (layer.Type == LayerType.Vector)
            {
                ApplyLiveVectorStyle();
            }
            else
            {
                ApplyLiveRasterStyle();
            }
        }

        public void LoadDefaultPreset()
        {
            _hasSymbologyChanges = true;
            _classes.Clear();
            var preset = RasterSymbologyService.GetLulc22Preset();
            if (preset != null)
            {
                foreach (var item in preset) _classes.Add(item);
            }
        }

        private void ComboRenderType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isTabInitializing || _layer == null) return;
            ApplyLiveRasterStyle();
        }

        private void ComboColorRamp_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isTabInitializing) return;
            if (ComboColorRamp?.SelectedItem is ComboBoxItem item)
            {
                string tag = item.Tag?.ToString() ?? "Viridis";
                if (tag == "dw9" || tag == "lulc22")
                {
                    _classes.Clear();
                    var classes = tag == "dw9" ? RasterSymbologyService.GetDynamicWorldPreset() : RasterSymbologyService.GetLulc22Preset();
                    if (classes != null)
                        foreach (var c in classes) _classes.Add(c);
                }
                else
                {
                    int n = _classes.Count;
                    for (int i = 0; i < n; i++)
                    {
                        if (_classes[i].Value == 0) continue;
                        double t = n > 1 ? (double)i / (n - 1) : 0.5;
                        var (r, g, b) = RasterSymbologyService.InterpolateRamp(tag, t);
                        _classes[i].R = r; _classes[i].G = g; _classes[i].B = b; _classes[i].A = 255;
                        _classes[i].ColorHex = $"#{r:X2}{g:X2}{b:X2}";
                    }
                    var snap = new System.Collections.Generic.List<RasterClassItem>(_classes);
                    _classes.Clear();
                    foreach (var c in snap) _classes.Add(c);
                }
                ApplyLiveRasterStyle();
            }
        }

        private void BtnClassify_Click(object sender, RoutedEventArgs e)
        {
            if (_layer == null) return;
            var scanned = RasterSymbologyService.ExtractOrScanClasses(_layer.FilePath);
            _classes.Clear();
            foreach (var c in (scanned.Count > 0 ? scanned : RasterSymbologyService.GetLulc22Preset()))
                _classes.Add(c);
            ApplyLiveRasterStyle();
        }

        private void ApplyLiveRasterStyle()
        {
            if (_layer == null || _main == null || _layer.Type == LayerType.Vector) return;
            _hasSymbologyChanges = true;
            string mode = (ComboRenderType?.SelectedItem as ComboBoxItem)?.Tag as string ?? "paletted";
            string ramp = (ComboColorRamp?.SelectedItem as ComboBoxItem)?.Tag as string ?? "Viridis";

            var rCfg = _layer.RasterSymbology ??= new RasterSymbologyConfig();
            rCfg.RenderType = mode;
            rCfg.ColorRamp = ramp;
            if (mode == "paletted")
            {
                rCfg.Classes = _classes.Select(c => new RasterClassEntry
                {
                    Value = c.Value, Label = c.Label, ColorHex = c.ColorHex,
                    R = c.R, G = c.G, B = c.B, A = c.A, IsVisible = c.IsVisible
                }).ToList();
                _layer.ShaderMode = "paletted";
                _layer.Palette = ramp;
                _layer.LulcClasses = new ObservableCollection<RasterClassItem>(_classes.Where(c => c.Value != 0 && c.A > 0 && c.IsVisible));
            }
            else if (mode == "pseudocolor")
            {
                var stats = RasterSymbologyService.ComputeBandStats(_layer.FilePath, 1, "minmax");
                rCfg.StretchMin = stats.min;
                rCfg.StretchMax = stats.max;
                _layer.ShaderMode = "pseudocolor";
                _layer.Palette = ramp;
                _layer.MinElevation = stats.min;
                _layer.MaxElevation = stats.max;
            }
            else
            {
                _layer.ShaderMode = mode == "multiband" ? "rgb" : mode;
                _layer.Palette = ramp;
            }

            RasterSymbologyService.ApplyRasterSymbologyConfig(_layer.FilePath, rCfg);
            try
            {
                string cacheDir = GeoStudio.Raster.GdalCacheManager.GetCacheDirectory();
                string safeName = System.IO.Path.GetFileNameWithoutExtension(_layer.FilePath);
                foreach (var f in System.IO.Directory.GetFiles(cacheDir, $"*{safeName}*"))
                    try { System.IO.File.Delete(f); } catch { }
            }
            catch { }

            _ = System.Threading.Tasks.Task.Run(() =>
            {
                var meta = GeoStudio.Raster.GdalOverviewGenerator.InspectAndGeneratePreview(
                    _layer.FilePath, 2048, _layer.ShaderMode ?? "paletted", _layer.Palette ?? "LULC");
                Dispatcher.Invoke(() =>
                {
                    _main.PostMessageToMap(new
                    {
                        action = "updateRasterLayerStyle",
                        id = _layer.Id,
                        layerId = _layer.Id,
                        imageUrl = meta.PreviewUrl,
                        imageUri = meta.PreviewUrl,
                        shaderMode = _layer.ShaderMode,
                        palette = _layer.Palette,
                        isElevation = _layer.IsElevation,
                        minElev = _layer.MinElevation,
                        maxElev = _layer.MaxElevation,
                        opacity = _layer.Opacity
                    });
                });
            });
        }

        private void BtnOpenFullSymbology_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_main != null && _layer != null)
                {
                    var dlg = new Raster.LayerSymbologyWindow(_main, _layer);
                    dlg.Owner = Window.GetWindow(this) ?? _main;
                    dlg.ShowDialog();
                    if (_layer.Type == LayerType.Vector)
                    {
                        InitVectorControls();
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[OpenFullSymbology Error]: {ex}");
                MessageBox.Show($"Could not open Symbology Studio: {ex.Message}", "Symbology", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}

