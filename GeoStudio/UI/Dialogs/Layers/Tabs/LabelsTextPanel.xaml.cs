using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Layers.Tabs
{
    public partial class LabelsTextPanel : UserControl
    {
        private bool _isInitializing;
        private string _textColorHex = "#1E293B";
        private string _bufferColorHex = "#FFFFFF";

        public event Action<bool>? SettingsChanged;

        public LabelsTextPanel()
        {
            InitializeComponent();
            ComboFontFamily.ItemsSource = Fonts.SystemFontFamilies
                .Select(f => f.Source)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n)
                .ToList();
        }

        public void ShowSection(string tag)
        {
            SubPanelText.Visibility = tag == "Text" ? Visibility.Visible : Visibility.Collapsed;
            SubPanelFormatting.Visibility = tag == "Formatting" ? Visibility.Visible : Visibility.Collapsed;
            SubPanelBuffer.Visibility = tag == "Buffer" ? Visibility.Visible : Visibility.Collapsed;
        }

        public void LoadFromConfig(VectorLabelConfig cfg)
        {
            _isInitializing = true;
            try
            {
                ComboFontFamily.SelectedItem = ComboFontFamily.ItemsSource.Cast<string>()
                    .FirstOrDefault(f => string.Equals(f, cfg.FontFamily, StringComparison.OrdinalIgnoreCase))
                    ?? ComboFontFamily.ItemsSource.Cast<string>().FirstOrDefault(f => f.Equals("Segoe UI", StringComparison.OrdinalIgnoreCase))
                    ?? ComboFontFamily.ItemsSource.Cast<string>().FirstOrDefault();

                SelectByTag(ComboFontStyle, cfg.FontStyle);
                TglBold.IsChecked = cfg.IsBold;
                TglItalic.IsChecked = cfg.IsItalic;
                TglUnderline.IsChecked = cfg.IsUnderline;
                TglStrikeout.IsChecked = cfg.IsStrikeout;

                TxtFontSize.Text = cfg.FontSize.ToString("0.##", CultureInfo.InvariantCulture);
                SelectByTag(ComboSizeUnit, cfg.SizeUnit);
                _textColorHex = string.IsNullOrWhiteSpace(cfg.ColorHex) ? "#1E293B" : cfg.ColorHex;
                SliderTextOpacity.Value = Math.Round(Math.Clamp(cfg.Opacity, 0, 1) * 100);
                TxtTextOpacity.Text = $"{SliderTextOpacity.Value:0}%";
                ChkAllowHtml.IsChecked = cfg.AllowHtml;

                SelectByTag(ComboCaseTransform, cfg.CaseTransform);
                SelectByTag(ComboAlignment, cfg.Alignment);
                TxtWrapOnChar.Text = cfg.WrapOnChar ?? string.Empty;
                TxtMaxLineLength.Text = cfg.MaxLineLength.ToString(CultureInfo.InvariantCulture);

                ChkBufferEnabled.IsChecked = cfg.BufferEnabled;
                TxtBufferSize.Text = cfg.BufferSize.ToString("0.##", CultureInfo.InvariantCulture);
                _bufferColorHex = string.IsNullOrWhiteSpace(cfg.BufferColorHex) ? "#FFFFFF" : cfg.BufferColorHex;
                SliderBufferOpacity.Value = Math.Round(Math.Clamp(cfg.BufferOpacity, 0, 1) * 100);
                TxtBufferOpacity.Text = $"{SliderBufferOpacity.Value:0}%";

                UpdateSwatches();
            }
            finally { _isInitializing = false; }
        }

        public void SaveToConfig(VectorLabelConfig cfg)
        {
            cfg.FontFamily = ComboFontFamily.SelectedItem as string ?? "Segoe UI";
            cfg.FontStyle = (ComboFontStyle.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Regular";
            cfg.IsBold = TglBold.IsChecked == true;
            cfg.IsItalic = TglItalic.IsChecked == true;
            cfg.IsUnderline = TglUnderline.IsChecked == true;
            cfg.IsStrikeout = TglStrikeout.IsChecked == true;
            cfg.FontSize = Math.Max(1.0, ParseDouble(TxtFontSize.Text, 10.0));
            cfg.SizeUnit = (ComboSizeUnit.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Points";
            cfg.ColorHex = _textColorHex;
            cfg.Opacity = Math.Clamp(SliderTextOpacity.Value / 100.0, 0.0, 1.0);
            cfg.AllowHtml = ChkAllowHtml.IsChecked == true;

            cfg.CaseTransform = (ComboCaseTransform.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "None";
            cfg.Alignment = (ComboAlignment.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Center";
            cfg.WrapOnChar = TxtWrapOnChar.Text ?? string.Empty;
            cfg.MaxLineLength = Math.Max(0, (int)ParseDouble(TxtMaxLineLength.Text, 0));

            cfg.BufferEnabled = ChkBufferEnabled.IsChecked == true;
            cfg.BufferSize = Math.Max(0.0, ParseDouble(TxtBufferSize.Text, 2.0));
            cfg.BufferColorHex = _bufferColorHex;
            cfg.BufferOpacity = Math.Clamp(SliderBufferOpacity.Value / 100.0, 0.0, 1.0);
        }

        private void ComboFontStyle_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            string style = (ComboFontStyle.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Regular";
            _isInitializing = true;
            TglBold.IsChecked = style.Contains("Bold", StringComparison.OrdinalIgnoreCase);
            TglItalic.IsChecked = style.Contains("Italic", StringComparison.OrdinalIgnoreCase);
            _isInitializing = false;
            SettingsChanged?.Invoke(true);
        }

        private void StyleToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            bool b = TglBold.IsChecked == true;
            bool i = TglItalic.IsChecked == true;
            _isInitializing = true;
            SelectByTag(ComboFontStyle, (b && i) ? "Bold Italic" : b ? "Bold" : i ? "Italic" : "Regular");
            _isInitializing = false;
            SettingsChanged?.Invoke(true);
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

        private void SliderTextOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtTextOpacity != null) TxtTextOpacity.Text = $"{SliderTextOpacity.Value:0}%";
            if (!_isInitializing) SettingsChanged?.Invoke(true);
        }

        private void SliderBufferOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtBufferOpacity != null) TxtBufferOpacity.Text = $"{SliderBufferOpacity.Value:0}%";
            if (!_isInitializing) SettingsChanged?.Invoke(true);
        }

        private void BtnTextColor_Click(object sender, RoutedEventArgs e)
        {
            string? c = ColorDialogHelper.PromptColorHex(_textColorHex, Window.GetWindow(this));
            if (!string.IsNullOrEmpty(c)) { _textColorHex = c; UpdateSwatches(); SettingsChanged?.Invoke(true); }
        }

        private void BtnBufferColor_Click(object sender, RoutedEventArgs e)
        {
            string? c = ColorDialogHelper.PromptColorHex(_bufferColorHex, Window.GetWindow(this));
            if (!string.IsNullOrEmpty(c)) { _bufferColorHex = c; UpdateSwatches(); SettingsChanged?.Invoke(true); }
        }

        private void UpdateSwatches()
        {
            try { SwatchTextColor.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_textColorHex)); } catch { }
            try { SwatchBufferColor.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_bufferColorHex)); } catch { }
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
