using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Layers.Tabs
{
    public partial class LabelsEffectsPanel : UserControl
    {
        private bool _isInitializing;
        private string _bgFillColorHex = "#FFFFFF";
        private string _bgStrokeColorHex = "#CBD5E1";
        private string _shadowColorHex = "#000000";
        private string _calloutColorHex = "#475569";

        public event Action<bool>? SettingsChanged;

        public LabelsEffectsPanel()
        {
            InitializeComponent();
        }

        public void ShowSection(string tag)
        {
            SubPanelBackground.Visibility = tag == "Background" ? Visibility.Visible : Visibility.Collapsed;
            SubPanelShadow.Visibility = tag == "Shadow" ? Visibility.Visible : Visibility.Collapsed;
            SubPanelCallouts.Visibility = tag == "Callouts" ? Visibility.Visible : Visibility.Collapsed;
            SubPanelPlacement.Visibility = tag == "Placement" ? Visibility.Visible : Visibility.Collapsed;
            SubPanelRendering.Visibility = tag == "Rendering" ? Visibility.Visible : Visibility.Collapsed;
        }

        public void LoadFromConfig(VectorLabelConfig cfg)
        {
            _isInitializing = true;
            try
            {
                ChkBackgroundEnabled.IsChecked = cfg.BackgroundEnabled;
                SelectByTag(ComboBgShape, cfg.BackgroundShape);
                _bgFillColorHex = string.IsNullOrWhiteSpace(cfg.BackgroundFillColorHex) ? "#FFFFFF" : cfg.BackgroundFillColorHex;
                _bgStrokeColorHex = string.IsNullOrWhiteSpace(cfg.BackgroundStrokeColorHex) ? "#CBD5E1" : cfg.BackgroundStrokeColorHex;
                TxtBgPadX.Text = cfg.BackgroundPaddingX.ToString("0.##", CultureInfo.InvariantCulture);
                TxtBgPadY.Text = cfg.BackgroundPaddingY.ToString("0.##", CultureInfo.InvariantCulture);
                SliderBgOpacity.Value = Math.Round(Math.Clamp(cfg.BackgroundOpacity, 0, 1) * 100);
                TxtBgOpacity.Text = $"{SliderBgOpacity.Value:0}%";

                ChkShadowEnabled.IsChecked = cfg.ShadowEnabled;
                TxtShadowOffsetX.Text = cfg.ShadowOffsetX.ToString("0.##", CultureInfo.InvariantCulture);
                TxtShadowOffsetY.Text = cfg.ShadowOffsetY.ToString("0.##", CultureInfo.InvariantCulture);
                TxtShadowBlur.Text = cfg.ShadowBlur.ToString("0.##", CultureInfo.InvariantCulture);
                _shadowColorHex = string.IsNullOrWhiteSpace(cfg.ShadowColorHex) ? "#000000" : cfg.ShadowColorHex;
                SliderShadowOpacity.Value = Math.Round(Math.Clamp(cfg.ShadowOpacity, 0, 1) * 100);
                TxtShadowOpacity.Text = $"{SliderShadowOpacity.Value:0}%";

                ChkCalloutEnabled.IsChecked = cfg.CalloutEnabled;
                _calloutColorHex = string.IsNullOrWhiteSpace(cfg.CalloutColorHex) ? "#475569" : cfg.CalloutColorHex;
                TxtCalloutWidth.Text = cfg.CalloutWidth.ToString("0.##", CultureInfo.InvariantCulture);

                SelectByTag(ComboPlacementMode, cfg.PlacementMode);
                TxtOffsetX.Text = cfg.OffsetX.ToString("0.##", CultureInfo.InvariantCulture);
                TxtOffsetY.Text = cfg.OffsetY.ToString("0.##", CultureInfo.InvariantCulture);
                TxtRotationDeg.Text = cfg.RotationDeg.ToString("0.##", CultureInfo.InvariantCulture);
                TxtRepeatDist.Text = cfg.RepeatDistancePx.ToString("0.##", CultureInfo.InvariantCulture);
                ChkAllowOverlap.IsChecked = cfg.AllowOverlap;

                ChkScaleVisibility.IsChecked = cfg.ScaleVisibilityEnabled;
                TxtMinScale.Text = cfg.MinScaleDenominator.ToString("0", CultureInfo.InvariantCulture);
                TxtMaxScale.Text = cfg.MaxScaleDenominator.ToString("0", CultureInfo.InvariantCulture);
                TxtMinFeatureSize.Text = cfg.MinFeatureSizePx.ToString("0.##", CultureInfo.InvariantCulture);
                ChkLabelAllParts.IsChecked = cfg.LabelAllParts;

                UpdateSwatches();
            }
            finally { _isInitializing = false; }
        }

        public void SaveToConfig(VectorLabelConfig cfg)
        {
            cfg.BackgroundEnabled = ChkBackgroundEnabled.IsChecked == true;
            cfg.BackgroundShape = (ComboBgShape.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Rectangle";
            cfg.BackgroundFillColorHex = _bgFillColorHex;
            cfg.BackgroundStrokeColorHex = _bgStrokeColorHex;
            cfg.BackgroundPaddingX = Math.Max(0.0, ParseDouble(TxtBgPadX.Text, 4.0));
            cfg.BackgroundPaddingY = Math.Max(0.0, ParseDouble(TxtBgPadY.Text, 2.0));
            cfg.BackgroundOpacity = Math.Clamp(SliderBgOpacity.Value / 100.0, 0.0, 1.0);

            cfg.ShadowEnabled = ChkShadowEnabled.IsChecked == true;
            cfg.ShadowOffsetX = ParseDouble(TxtShadowOffsetX.Text, 1.5);
            cfg.ShadowOffsetY = ParseDouble(TxtShadowOffsetY.Text, 1.5);
            cfg.ShadowBlur = Math.Max(0.0, ParseDouble(TxtShadowBlur.Text, 2.5));
            cfg.ShadowColorHex = _shadowColorHex;
            cfg.ShadowOpacity = Math.Clamp(SliderShadowOpacity.Value / 100.0, 0.0, 1.0);

            cfg.CalloutEnabled = ChkCalloutEnabled.IsChecked == true;
            cfg.CalloutColorHex = _calloutColorHex;
            cfg.CalloutWidth = Math.Max(0.5, ParseDouble(TxtCalloutWidth.Text, 1.0));

            cfg.PlacementMode = (ComboPlacementMode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Auto";
            cfg.OffsetX = ParseDouble(TxtOffsetX.Text, 0.0);
            cfg.OffsetY = ParseDouble(TxtOffsetY.Text, 0.0);
            cfg.RotationDeg = ParseDouble(TxtRotationDeg.Text, 0.0);
            cfg.RepeatDistancePx = Math.Max(10.0, ParseDouble(TxtRepeatDist.Text, 250.0));
            cfg.AllowOverlap = ChkAllowOverlap.IsChecked == true;

            cfg.ScaleVisibilityEnabled = ChkScaleVisibility.IsChecked == true;
            cfg.MinScaleDenominator = Math.Max(1.0, ParseDouble(TxtMinScale.Text, 1000000.0));
            cfg.MaxScaleDenominator = Math.Max(1.0, ParseDouble(TxtMaxScale.Text, 1.0));
            cfg.MinFeatureSizePx = Math.Max(0.0, ParseDouble(TxtMinFeatureSize.Text, 0.0));
            cfg.LabelAllParts = ChkLabelAllParts.IsChecked == true;
        }

        private void Setting_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitializing) SettingsChanged?.Invoke(true);
        }

        private void Setting_Checked(object sender, RoutedEventArgs e)
        {
            if (!_isInitializing) SettingsChanged?.Invoke(true);
        }

        private void Setting_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isInitializing) SettingsChanged?.Invoke(false);
        }

        private void SliderBgOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtBgOpacity != null) TxtBgOpacity.Text = $"{SliderBgOpacity.Value:0}%";
            if (!_isInitializing) SettingsChanged?.Invoke(true);
        }

        private void SliderShadowOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtShadowOpacity != null) TxtShadowOpacity.Text = $"{SliderShadowOpacity.Value:0}%";
            if (!_isInitializing) SettingsChanged?.Invoke(true);
        }

        private void BtnBgFillColor_Click(object sender, RoutedEventArgs e)
        {
            string? c = ColorDialogHelper.PromptColorHex(_bgFillColorHex, Window.GetWindow(this));
            if (!string.IsNullOrEmpty(c)) { _bgFillColorHex = c; UpdateSwatches(); SettingsChanged?.Invoke(true); }
        }

        private void BtnBgStrokeColor_Click(object sender, RoutedEventArgs e)
        {
            string? c = ColorDialogHelper.PromptColorHex(_bgStrokeColorHex, Window.GetWindow(this));
            if (!string.IsNullOrEmpty(c)) { _bgStrokeColorHex = c; UpdateSwatches(); SettingsChanged?.Invoke(true); }
        }

        private void BtnShadowColor_Click(object sender, RoutedEventArgs e)
        {
            string? c = ColorDialogHelper.PromptColorHex(_shadowColorHex, Window.GetWindow(this));
            if (!string.IsNullOrEmpty(c)) { _shadowColorHex = c; UpdateSwatches(); SettingsChanged?.Invoke(true); }
        }

        private void BtnCalloutColor_Click(object sender, RoutedEventArgs e)
        {
            string? c = ColorDialogHelper.PromptColorHex(_calloutColorHex, Window.GetWindow(this));
            if (!string.IsNullOrEmpty(c)) { _calloutColorHex = c; UpdateSwatches(); SettingsChanged?.Invoke(true); }
        }

        private void UpdateSwatches()
        {
            SetSwatch(SwatchBgFillColor, _bgFillColorHex);
            SetSwatch(SwatchBgStrokeColor, _bgStrokeColorHex);
            SetSwatch(SwatchShadowColor, _shadowColorHex);
            SetSwatch(SwatchCalloutColor, _calloutColorHex);
        }

        private static void SetSwatch(Border? swatch, string hex)
        {
            if (swatch == null) return;
            try { swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); } catch { }
        }

        private static void SelectByTag(ComboBox combo, string? tag)
        {
            if (combo == null || string.IsNullOrEmpty(tag)) return;
            foreach (ComboBoxItem item in combo.Items)
            {
                if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedItem = item;
                    return;
                }
            }
        }

        private static double ParseDouble(string? text, double fallback) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v :
            double.TryParse(text, out v) ? v : fallback;
    }
}
