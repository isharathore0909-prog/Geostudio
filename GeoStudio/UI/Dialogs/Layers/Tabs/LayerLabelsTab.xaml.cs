using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using GeoStudio.Models;
using GeoStudio.UI.Dialogs.Vector;

namespace GeoStudio.UI.Dialogs.Layers.Tabs
{
    public partial class LayerLabelsTab : UserControl
    {
        private MainWindow? _main;
        private LayerItem? _layer;
        private bool _isInitializing;
        private readonly ObservableCollection<VectorLabelRuleEntry> _rules = new();

        public LayerLabelsTab()
        {
            InitializeComponent();
            GridLabelRules.ItemsSource = _rules;
            TextPanel.SettingsChanged += OnSubPanelChanged;
            EffectsPanel.SettingsChanged += OnSubPanelChanged;
        }

        private void OnSubPanelChanged(bool pushLive)
        {
            if (_isInitializing) return;
            UpdateSamplePreview();
            if (pushLive) PushLivePreview();
        }

        public void BindLayer(MainWindow? main, LayerItem layer)
        {
            _main = main;
            _layer = layer;
            _isInitializing = true;

            try
            {
                var cfg = layer.LabelConfig ??= new VectorLabelConfig();

                var fields = layer.AttributeFields?.Count > 0
                    ? layer.AttributeFields
                    : VectorClassificationHelper.DiscoverAttributes(layer.GeoJsonCachePath, layer.FilePath);
                layer.AttributeFields = fields;

                ComboLabelField.ItemsSource = fields;
                if (!string.IsNullOrEmpty(cfg.FieldName))
                    ComboLabelField.Text = cfg.FieldName;
                else if (fields.Count > 0)
                    ComboLabelField.SelectedIndex = 0;

                foreach (ComboBoxItem item in ComboLabelMode.Items)
                {
                    if (string.Equals(item.Tag?.ToString(), cfg.Mode, StringComparison.OrdinalIgnoreCase))
                    {
                        ComboLabelMode.SelectedItem = item;
                        break;
                    }
                }

                TextPanel.LoadFromConfig(cfg);
                EffectsPanel.LoadFromConfig(cfg);

                _rules.Clear();
                foreach (var r in cfg.Rules) _rules.Add(r.Clone());

                UpdateModePanels(cfg.Mode);
                LstLabelSubTabs.SelectedIndex = 0;
            }
            finally { _isInitializing = false; }

            UpdateSamplePreview();
        }

        private void UpdateModePanels(string mode)
        {
            bool isSingle = mode == "single";
            bool isRule = mode == "rule";
            bool isBlocking = mode == "blocking";
            bool isNone = !isSingle && !isRule && !isBlocking;

            RowValueField.Visibility = isSingle ? Visibility.Visible : Visibility.Collapsed;
            ExpanderTextSample.Visibility = isSingle ? Visibility.Visible : Visibility.Collapsed;
            PanelStylePresets.Visibility = isSingle ? Visibility.Visible : Visibility.Collapsed;

            PanelNoLabels.Visibility = isNone ? Visibility.Visible : Visibility.Collapsed;
            PanelSingleLabels.Visibility = isSingle ? Visibility.Visible : Visibility.Collapsed;
            PanelRuleBased.Visibility = isRule ? Visibility.Visible : Visibility.Collapsed;
            PanelBlocking.Visibility = isBlocking ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ComboLabelMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            string mode = (ComboLabelMode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "none";
            UpdateModePanels(mode);
            UpdateSamplePreview();
            PushLivePreview();
        }

        private void LstLabelSubTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LstLabelSubTabs.SelectedItem is not ListBoxItem item) return;
            string tag = item.Tag?.ToString() ?? "Text";
            bool isTextGroup = tag is "Text" or "Formatting" or "Buffer";
            TextPanel.Visibility = isTextGroup ? Visibility.Visible : Visibility.Collapsed;
            EffectsPanel.Visibility = isTextGroup ? Visibility.Collapsed : Visibility.Visible;
            if (isTextGroup) TextPanel.ShowSection(tag);
            else EffectsPanel.ShowSection(tag);
        }

        private void ComboLabelField_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitializing) { UpdateSamplePreview(); PushLivePreview(); }
        }

        private void ComboLabelField_LostFocus(object sender, RoutedEventArgs e)
        {
            if (!_isInitializing) { UpdateSamplePreview(); PushLivePreview(); }
        }

        private void UpdateSamplePreview()
        {
            if (TxtSamplePreview == null || PreviewBgBox == null) return;
            var cfg = new VectorLabelConfig();
            TextPanel.SaveToConfig(cfg);
            EffectsPanel.SaveToConfig(cfg);

            string sampleText = cfg.CaseTransform switch
            {
                "Uppercase" => "LOREM IPSUM",
                "Lowercase" => "lorem ipsum",
                "Title Case" => "Lorem Ipsum",
                _ => "Lorem Ipsum"
            };
            TxtSamplePreview.Text = sampleText;

            try { TxtSamplePreview.FontFamily = new FontFamily(cfg.FontFamily); } catch { }
            TxtSamplePreview.FontSize = Math.Clamp(cfg.FontSize * 1.333, 8, 36);
            TxtSamplePreview.FontWeight = cfg.IsBold ? FontWeights.Bold : FontWeights.Normal;
            TxtSamplePreview.FontStyle = cfg.IsItalic ? FontStyles.Italic : FontStyles.Normal;

            var decorations = new TextDecorationCollection();
            if (cfg.IsUnderline) decorations.Add(TextDecorations.Underline);
            if (cfg.IsStrikeout) decorations.Add(TextDecorations.Strikethrough);
            TxtSamplePreview.TextDecorations = decorations;
            TxtSamplePreview.Foreground = new SolidColorBrush(ParseColor(cfg.ColorHex, cfg.Opacity));

            if (cfg.BackgroundEnabled)
            {
                PreviewBgBox.Background = new SolidColorBrush(ParseColor(cfg.BackgroundFillColorHex, cfg.BackgroundOpacity));
                PreviewBgBox.BorderBrush = new SolidColorBrush(ParseColor(cfg.BackgroundStrokeColorHex, cfg.BackgroundOpacity));
                PreviewBgBox.BorderThickness = new Thickness(1);
                PreviewBgBox.CornerRadius = cfg.BackgroundShape == "Rounded" ? new CornerRadius(5) : new CornerRadius(0);
                PreviewBgBox.Padding = new Thickness(Math.Clamp(cfg.BackgroundPaddingX, 0, 20), Math.Clamp(cfg.BackgroundPaddingY, 0, 12),
                                                     Math.Clamp(cfg.BackgroundPaddingX, 0, 20), Math.Clamp(cfg.BackgroundPaddingY, 0, 12));
            }
            else
            {
                PreviewBgBox.Background = Brushes.Transparent;
                PreviewBgBox.BorderBrush = Brushes.Transparent;
                PreviewBgBox.BorderThickness = new Thickness(0);
                PreviewBgBox.Padding = new Thickness(0);
            }

            if (cfg.ShadowEnabled)
            {
                double dist = Math.Sqrt(cfg.ShadowOffsetX * cfg.ShadowOffsetX + cfg.ShadowOffsetY * cfg.ShadowOffsetY);
                TxtSamplePreview.Effect = new DropShadowEffect
                {
                    Color = ParseColor(cfg.ShadowColorHex, 1.0),
                    Opacity = cfg.ShadowOpacity,
                    BlurRadius = Math.Clamp(cfg.ShadowBlur, 0, 15),
                    ShadowDepth = Math.Clamp(dist, 0, 15),
                    Direction = Math.Atan2(-cfg.ShadowOffsetY, cfg.ShadowOffsetX) * 180.0 / Math.PI
                };
            }
            else if (cfg.BufferEnabled)
            {
                TxtSamplePreview.Effect = new DropShadowEffect
                {
                    Color = ParseColor(cfg.BufferColorHex, 1.0),
                    Opacity = cfg.BufferOpacity,
                    BlurRadius = Math.Clamp(cfg.BufferSize * 1.8, 1, 10),
                    ShadowDepth = 0
                };
            }
            else
            {
                TxtSamplePreview.Effect = null;
            }
        }

        private static Color ParseColor(string hex, double opacity)
        {
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(hex);
                c.A = (byte)Math.Clamp(opacity * 255.0, 0, 255);
                return c;
            }
            catch { return Color.FromArgb((byte)Math.Clamp(opacity * 255.0, 0, 255), 30, 41, 59); }
        }

        private void BtnAddLabelRule_Click(object sender, RoutedEventArgs e)
        {
            string? defaultField = !string.IsNullOrWhiteSpace(ComboLabelField.Text)
                ? ComboLabelField.Text
                : _layer?.AttributeFields?.FirstOrDefault();

            _rules.Add(new VectorLabelRuleEntry
            {
                IsVisible = true,
                Label = $"Rule {_rules.Count + 1}",
                Expression = "ELSE",
                FieldName = defaultField ?? string.Empty,
                ColorHex = "#1E293B",
                FontSize = 10.0
            });
        }

        private void BtnRemoveLabelRule_Click(object sender, RoutedEventArgs e)
        {
            if (GridLabelRules.SelectedItem is VectorLabelRuleEntry sel) _rules.Remove(sel);
        }

        private void GridLabelRules_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e) =>
            Dispatcher.BeginInvoke(new Action(PushLivePreview));

        private void BtnPresetDefault_Click(object sender, RoutedEventArgs e) => LoadDefaultPreset();
        public void LoadDefaultPreset() => ApplyPreset("#1E293B", false, false, 10.0, true, "#FFFFFF", 2.0, false, "#FFFFFF", "#CBD5E1");
        private void BtnPresetWater_Click(object sender, RoutedEventArgs e) => ApplyPreset("#0369A1", false, true, 10.0, true, "#F0F9FF", 2.5, false, "#FFFFFF", "#CBD5E1");
        private void BtnPresetRoads_Click(object sender, RoutedEventArgs e) => ApplyPreset("#78350F", true, false, 9.5, true, "#FEF3C7", 2.0, true, "#FEF9C3", "#D97706");
        private void BtnPresetCities_Click(object sender, RoutedEventArgs e) => ApplyPreset("#0F172A", true, false, 11.5, true, "#FFFFFF", 3.0, false, "#FFFFFF", "#CBD5E1");

        private void ApplyPreset(string textHex, bool bold, bool italic, double size, bool buf, string bufHex, double bufSize, bool bg, string bgFill, string bgStroke)
        {
            var cfg = new VectorLabelConfig();
            TextPanel.SaveToConfig(cfg);
            EffectsPanel.SaveToConfig(cfg);

            cfg.ColorHex = textHex;
            cfg.IsBold = bold;
            cfg.IsItalic = italic;
            cfg.FontStyle = (bold && italic) ? "Bold Italic" : bold ? "Bold" : italic ? "Italic" : "Regular";
            cfg.FontSize = size;
            cfg.BufferEnabled = buf;
            cfg.BufferColorHex = bufHex;
            cfg.BufferSize = bufSize;
            cfg.BackgroundEnabled = bg;
            cfg.BackgroundFillColorHex = bgFill;
            cfg.BackgroundStrokeColorHex = bgStroke;

            _isInitializing = true;
            TextPanel.LoadFromConfig(cfg);
            EffectsPanel.LoadFromConfig(cfg);
            _isInitializing = false;

            UpdateSamplePreview();
            PushLivePreview();
        }

        private void PushLivePreview()
        {
            if (_layer != null && _main != null && !_isInitializing) ApplyChanges(_layer, _main);
        }

        public void ApplyChanges(LayerItem layer, MainWindow? main)
        {
            if (layer == null || layer.Type != LayerType.Vector) return;
            var cfg = layer.LabelConfig ??= new VectorLabelConfig();

            cfg.Mode = (ComboLabelMode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "none";
            cfg.FieldName = ComboLabelField.Text?.Trim();
            TextPanel.SaveToConfig(cfg);
            EffectsPanel.SaveToConfig(cfg);
            cfg.Rules = _rules.Select(r => r.Clone()).ToList();

            PostLabelConfigToMap(main, layer);
        }

        public static void PostLabelConfigToMap(MainWindow? main, LayerItem layer)
        {
            if (main == null || layer == null || layer.Type != LayerType.Vector) return;
            var cfg = layer.LabelConfig ?? new VectorLabelConfig();
            main.PostMessageToMap(cfg.ToMapMessage(layer));
        }
    }
}
