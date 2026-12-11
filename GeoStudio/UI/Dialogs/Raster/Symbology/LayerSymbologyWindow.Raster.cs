using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeoStudio.Models;
using GeoStudio.Raster;
using GeoStudio.Raster.Services;
using OSGeo.GDAL;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class LayerSymbologyWindow
    {
        private static void SelectComboByTag(ComboBox? combo, string tag)
        {
            if (combo == null) return;
            foreach (ComboBoxItem item in combo.Items)
            {
                if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedItem = item;
                    return;
                }
            }
        }

        private void InspectBandsAndPopulate()
        {
            try
            {
                GdalCacheManager.Initialize();
                using var ds = Gdal.Open(_layer.FilePath, Access.GA_ReadOnly);
                if (ds != null)
                {
                    _bandCount = ds.RasterCount;
                    for (int b = 1; b <= _bandCount; b++)
                    {
                        string bandLabel = $"Band {b}" + (b == 1 ? " (Red)" : (b == 2 ? " (Green)" : (b == 3 ? " (Blue)" : "")));
                        ComboRedBand.Items.Add(bandLabel);
                        ComboGreenBand.Items.Add(bandLabel);
                        ComboBlueBand.Items.Add(bandLabel);
                    }

                    var rCfg = _layer.RasterSymbology;
                    if (_bandCount >= 1) ComboRedBand.SelectedIndex = Math.Clamp((rCfg?.RedBand ?? 1) - 1, 0, _bandCount - 1);
                    if (_bandCount >= 2) ComboGreenBand.SelectedIndex = Math.Clamp((rCfg?.GreenBand ?? 2) - 1, 0, _bandCount - 1);
                    if (_bandCount >= 3) ComboBlueBand.SelectedIndex = Math.Clamp((rCfg?.BlueBand ?? 3) - 1, 0, _bandCount - 1);
                }
            }
            catch { }
        }

        private void LoadLayerInitialSymbology()
        {
            var rCfg = _layer.RasterSymbology ??= new RasterSymbologyConfig();
            bool hasSavedRaster = rCfg.Classes.Count > 0 || !string.IsNullOrEmpty(_layer.ShaderMode);

            if (rCfg.Classes.Count > 0)
            {
                foreach (var c in rCfg.Classes)
                    _classes.Add(new RasterClassItem { Value = c.Value, Label = c.Label, ColorHex = c.ColorHex, R = c.R, G = c.G, B = c.B, A = c.A, IsVisible = c.IsVisible });
            }
            else
            {
                var extracted = RasterSymbologyService.ExtractOrScanClasses(_layer.FilePath);
                foreach (var c in (extracted.Count > 0 ? extracted : RasterSymbologyService.GetLulc22Preset()))
                    _classes.Add(c);
            }

            TxtRedMin.Text = rCfg.RedMin.ToString("G", CultureInfo.InvariantCulture);
            TxtRedMax.Text = rCfg.RedMax.ToString("G", CultureInfo.InvariantCulture);
            TxtGreenMin.Text = rCfg.GreenMin.ToString("G", CultureInfo.InvariantCulture);
            TxtGreenMax.Text = rCfg.GreenMax.ToString("G", CultureInfo.InvariantCulture);
            TxtBlueMin.Text = rCfg.BlueMin.ToString("G", CultureInfo.InvariantCulture);
            TxtBlueMax.Text = rCfg.BlueMax.ToString("G", CultureInfo.InvariantCulture);

            SelectComboByTag(ComboPseudoRamp, rCfg.ColorRamp ?? _layer.Palette ?? "Viridis");
            ChkPseudoInvert.IsChecked = rCfg.InvertRamp;
            SelectComboByTag(ComboPseudoStretch, rCfg.StretchType ?? "minmax");
            double minE = rCfg.StretchMin ?? _layer.MinElevation;
            double maxE = rCfg.StretchMax ?? (_layer.MaxElevation > _layer.MinElevation ? _layer.MaxElevation : 1000);
            TxtPseudoMin.Text = minE.ToString("G", CultureInfo.InvariantCulture);
            TxtPseudoMax.Text = maxE.ToString("G", CultureInfo.InvariantCulture);
            TxtGrayMin.Text = minE.ToString("G", CultureInfo.InvariantCulture);
            TxtGrayMax.Text = maxE.ToString("G", CultureInfo.InvariantCulture);
            SelectComboByTag(ComboGrayGradient, rCfg.GrayGradient ?? "black_to_white");

            _singleColorHex = rCfg.SingleColorHex ?? "#3B82F6";
            if (BtnSingleColorPick != null)
            {
                BtnSingleColorPick.Content = _singleColorHex;
                try { BtnSingleColorPick.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_singleColorHex)); } catch { }
            }

            _contourColorHex = rCfg.ContourColorHex ?? "#334155";
            if (BtnContourColorPick != null)
            {
                BtnContourColorPick.Content = _contourColorHex;
                try { BtnContourColorPick.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_contourColorHex)); } catch { }
            }
            TxtAltitude.Text = rCfg.HillshadeAltitude.ToString("G", CultureInfo.InvariantCulture);
            TxtAzimuth.Text = rCfg.HillshadeAzimuth.ToString("G", CultureInfo.InvariantCulture);
            TxtZFactor.Text = rCfg.HillshadeZFactor.ToString("G", CultureInfo.InvariantCulture);
            TxtContourInterval.Text = rCfg.ContourInterval.ToString("G", CultureInfo.InvariantCulture);

            SliderBrightness.Value = rCfg.Brightness;
            SliderContrast.Value = rCfg.Contrast;
            SliderGamma.Value = rCfg.Gamma > 0 ? rCfg.Gamma : 1.0;
            SliderSaturation.Value = rCfg.Saturation;
            ChkInvertColors.IsChecked = rCfg.InvertColors;
            foreach (ComboBoxItem item in ComboBlendMode.Items)
                if (string.Equals(item.Content?.ToString(), rCfg.BlendMode, StringComparison.OrdinalIgnoreCase)) { ComboBlendMode.SelectedItem = item; break; }
            foreach (ComboBoxItem item in ComboGrayscale.Items)
                if (string.Equals(item.Content?.ToString(), rCfg.GrayscaleMode, StringComparison.OrdinalIgnoreCase)) { ComboGrayscale.SelectedItem = item; break; }

            bool isLulc = _layer.Name.Contains("LULC", StringComparison.OrdinalIgnoreCase) ||
                          _layer.Name.Contains("LandCover", StringComparison.OrdinalIgnoreCase) ||
                          _layer.Name.Contains("Refined", StringComparison.OrdinalIgnoreCase);

            string initialTag = (!string.IsNullOrEmpty(rCfg.RenderType) && hasSavedRaster && rCfg.RenderType != "paletted") ? rCfg.RenderType
                : (_layer.ShaderMode == "rgb" || (_bandCount >= 3 && _layer.ShaderMode != "paletted")) ? "multiband"
                : _layer.ShaderMode == "hillshade" ? "hillshade"
                : _layer.ShaderMode == "contours" ? "contours"
                : _layer.ShaderMode == "singlecolor" ? "singlecolor"
                : _layer.ShaderMode == "gray" ? "gray"
                : (_layer.ShaderMode == "paletted" || isLulc) ? "paletted"
                : (_layer.IsElevation || (_layer.ShaderMode != null && (_layer.ShaderMode.Contains("atlas") || _layer.ShaderMode.Contains("pseudocolor")))) ? "pseudocolor"
                : (_classes.Count > 0 ? "paletted" : "gray");

            SelectComboByTag(ComboRenderType, initialTag);
            ComboRenderType_SelectionChanged(ComboRenderType, null!);
        }

        private void ComboRenderType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PanelMultiband == null || PanelPaletted == null || PanelPseudocolor == null || PanelGray == null) return;
            string tag = (ComboRenderType.SelectedItem as ComboBoxItem)?.Tag as string ?? "paletted";
            PanelMultiband.Visibility = tag == "multiband" ? Visibility.Visible : Visibility.Collapsed;
            PanelPaletted.Visibility = tag == "paletted" ? Visibility.Visible : Visibility.Collapsed;
            PanelGray.Visibility = tag == "gray" ? Visibility.Visible : Visibility.Collapsed;
            PanelPseudocolor.Visibility = tag == "pseudocolor" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelSingleColor != null) PanelSingleColor.Visibility = tag == "singlecolor" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelHillshade != null) PanelHillshade.Visibility = tag == "hillshade" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelContours != null) PanelContours.Visibility = tag == "contours" ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BtnScanClasses_Click(object sender, RoutedEventArgs e)
        {
            var scanned = RasterSymbologyService.ExtractOrScanClasses(_layer.FilePath);
            _classes.Clear();
            foreach (var c in (scanned.Count > 0 ? scanned : RasterSymbologyService.GetLulc22Preset()))
                _classes.Add(c);

            if (ComboColorRamp?.SelectedItem is ComboBoxItem rampItem)
            {
                string tag = rampItem.Tag as string ?? "Viridis";
                if (tag != "lulc22" && tag != "dw9")
                    ApplyColorRamp(tag, ChkInvertRamp?.IsChecked == true);
            }
        }

        private void BtnMultibandAutoStretch_Click(object sender, RoutedEventArgs e)
        {
            var (rMin, rMax) = RasterSymbologyService.ComputeBandStats(_layer.FilePath, Math.Max(1, ComboRedBand.SelectedIndex + 1), "percent_clip");
            var (gMin, gMax) = RasterSymbologyService.ComputeBandStats(_layer.FilePath, Math.Max(1, ComboGreenBand.SelectedIndex + 1), "percent_clip");
            var (bMin, bMax) = RasterSymbologyService.ComputeBandStats(_layer.FilePath, Math.Max(1, ComboBlueBand.SelectedIndex + 1), "percent_clip");
            TxtRedMin.Text = Math.Round(rMin, 2).ToString(CultureInfo.InvariantCulture); TxtRedMax.Text = Math.Round(rMax, 2).ToString(CultureInfo.InvariantCulture);
            TxtGreenMin.Text = Math.Round(gMin, 2).ToString(CultureInfo.InvariantCulture); TxtGreenMax.Text = Math.Round(gMax, 2).ToString(CultureInfo.InvariantCulture);
            TxtBlueMin.Text = Math.Round(bMin, 2).ToString(CultureInfo.InvariantCulture); TxtBlueMax.Text = Math.Round(bMax, 2).ToString(CultureInfo.InvariantCulture);
        }

        private void BtnPseudoCompute_Click(object sender, RoutedEventArgs e)
        {
            string stretch = (ComboPseudoStretch.SelectedItem as ComboBoxItem)?.Tag as string ?? "minmax";
            var (min, max) = RasterSymbologyService.ComputeBandStats(_layer.FilePath, 1, stretch);
            TxtPseudoMin.Text = Math.Round(min, 3).ToString(CultureInfo.InvariantCulture);
            TxtPseudoMax.Text = Math.Round(max, 3).ToString(CultureInfo.InvariantCulture);
        }

        private void BtnGrayCompute_Click(object sender, RoutedEventArgs e)
        {
            var (min, max) = RasterSymbologyService.ComputeBandStats(_layer.FilePath, 1, "percent_clip");
            TxtGrayMin.Text = Math.Round(min, 3).ToString(CultureInfo.InvariantCulture);
            TxtGrayMax.Text = Math.Round(max, 3).ToString(CultureInfo.InvariantCulture);
        }

        private void BtnContourColor_Click(object sender, RoutedEventArgs e)
        {
            string? hex = GeoStudio.UI.Services.ColorDialogHelper.PromptColorHex(_contourColorHex, this);
            if (!string.IsNullOrEmpty(hex))
            {
                _contourColorHex = hex;
                BtnContourColorPick.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                BtnContourColorPick.Content = hex;
            }
        }

        private void ApplyRasterSymbology()
        {
            string mode = (ComboRenderType.SelectedItem as ComboBoxItem)?.Tag as string ?? "paletted";
            var rCfg = _layer.RasterSymbology ??= new RasterSymbologyConfig();
            rCfg.RenderType = mode;
            rCfg.BlendMode = (ComboBlendMode.SelectedItem as ComboBoxItem)?.Content as string ?? "Normal";
            rCfg.Brightness = SliderBrightness.Value;
            rCfg.Contrast = SliderContrast.Value;
            rCfg.Gamma = SliderGamma.Value;
            rCfg.Saturation = SliderSaturation.Value;
            rCfg.InvertColors = ChkInvertColors.IsChecked == true;
            rCfg.GrayscaleMode = (ComboGrayscale.SelectedItem as ComboBoxItem)?.Content as string ?? "Off";
            rCfg.ResampleIn = ((ComboResampleIn.SelectedItem as ComboBoxItem)?.Content as string ?? "Nearest Neighbour").ToLowerInvariant().Contains("nearest") ? "nearest" : "bilinear";

            if (mode == "paletted")
            {
                _layer.ShaderMode = "paletted";
                _layer.Palette = (ComboColorRamp.SelectedItem as ComboBoxItem)?.Tag as string ?? "LULC";
                _layer.IsElevation = false;
                rCfg.Classes = _classes.Select(c => new RasterClassEntry { Value = c.Value, Label = c.Label, ColorHex = c.ColorHex, R = c.R, G = c.G, B = c.B, A = c.A, IsVisible = c.IsVisible }).ToList();
                _layer.LulcClasses = new ObservableCollection<RasterClassItem>(_classes.Where(c => c.Value != 0 && c.A > 0 && c.IsVisible));
            }
            else if (mode == "pseudocolor")
            {
                string ramp = (ComboPseudoRamp.SelectedItem as ComboBoxItem)?.Tag as string ?? "Viridis";
                string stretch = (ComboPseudoStretch.SelectedItem as ComboBoxItem)?.Tag as string ?? "minmax";
                double.TryParse(TxtPseudoMin.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double pMin);
                double.TryParse(TxtPseudoMax.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double pMax);
                if (pMax <= pMin) { var s = RasterSymbologyService.ComputeBandStats(_layer.FilePath, 1, stretch); pMin = s.min; pMax = s.max; TxtPseudoMin.Text = Math.Round(pMin, 3).ToString(CultureInfo.InvariantCulture); TxtPseudoMax.Text = Math.Round(pMax, 3).ToString(CultureInfo.InvariantCulture); }
                rCfg.ColorRamp = ramp; rCfg.InvertRamp = ChkPseudoInvert.IsChecked == true; rCfg.StretchType = stretch; rCfg.StretchMin = pMin; rCfg.StretchMax = pMax;
                _layer.ShaderMode = "pseudocolor"; _layer.Palette = ramp; _layer.MinElevation = pMin; _layer.MaxElevation = pMax; _layer.LulcClasses = new();
            }
            else if (mode == "gray")
            {
                double.TryParse(TxtGrayMin.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double gMin);
                double.TryParse(TxtGrayMax.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double gMax);
                if (gMax <= gMin) { var s = RasterSymbologyService.ComputeBandStats(_layer.FilePath, 1, "minmax"); gMin = s.min; gMax = s.max; }
                rCfg.GrayGradient = (ComboGrayGradient.SelectedItem as ComboBoxItem)?.Tag as string ?? "black_to_white"; rCfg.StretchMin = gMin; rCfg.StretchMax = gMax;
                _layer.ShaderMode = "gray"; _layer.Palette = "GRAY"; _layer.LulcClasses = new();
            }
            else if (mode == "multiband")
            {
                rCfg.RedBand = Math.Max(1, ComboRedBand.SelectedIndex + 1); rCfg.GreenBand = Math.Max(1, ComboGreenBand.SelectedIndex + 1); rCfg.BlueBand = Math.Max(1, ComboBlueBand.SelectedIndex + 1);
                double.TryParse(TxtRedMin.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double rMin); double.TryParse(TxtRedMax.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double rMax);
                double.TryParse(TxtGreenMin.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double gMin); double.TryParse(TxtGreenMax.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double gMax);
                double.TryParse(TxtBlueMin.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double bMin); double.TryParse(TxtBlueMax.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double bMax);
                rCfg.RedMin = rMin; rCfg.RedMax = rMax > rMin ? rMax : rMin + 255; rCfg.GreenMin = gMin; rCfg.GreenMax = gMax > gMin ? gMax : gMin + 255; rCfg.BlueMin = bMin; rCfg.BlueMax = bMax > bMin ? bMax : bMin + 255;
                _layer.ShaderMode = "rgb"; _layer.Palette = null; _layer.IsElevation = false; _layer.LulcClasses = new();
            }
            else if (mode == "hillshade")
            {
                double.TryParse(TxtAltitude.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double alt); double.TryParse(TxtAzimuth.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double az); double.TryParse(TxtZFactor.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double zf);
                rCfg.HillshadeAltitude = Math.Clamp(alt > 0 ? alt : 45, 1, 89); rCfg.HillshadeAzimuth = ((az % 360) + 360) % 360; rCfg.HillshadeZFactor = zf > 0 ? zf : 1.0;
                _layer.ShaderMode = "hillshade"; _layer.Palette = "GRAY"; _layer.LulcClasses = new();
            }
            else if (mode == "contours")
            {
                double.TryParse(TxtContourInterval.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double interval);
                rCfg.ContourInterval = interval > 0 ? interval : 25.0; rCfg.ContourColorHex = _contourColorHex;
                _layer.ShaderMode = "contours"; _layer.Palette = null; _layer.LulcClasses = new();
            }
            else if (mode == "singlecolor")
            {
                rCfg.SingleColorHex = _singleColorHex;
                _layer.ShaderMode = "singlecolor"; _layer.Palette = _singleColorHex; _layer.LulcClasses = new();
            }

            RasterSymbologyService.ApplyRasterSymbologyConfig(_layer.FilePath, rCfg);
            ClearRasterCache();
            string blendMode = rCfg.BlendMode;
            string cssFilter = BuildCssFilterString();
            bool interpolate = rCfg.ResampleIn != "nearest";

            _ = System.Threading.Tasks.Task.Run(() =>
            {
                var meta = GdalOverviewGenerator.InspectAndGeneratePreview(_layer.FilePath, 2048, _layer.ShaderMode ?? "paletted", _layer.Palette ?? "LULC");
                Dispatcher.Invoke(() =>
                {
                    _main.PostMessageToMap(new
                    {
                        action = "updateRasterLayerStyle", id = _layer.Id, layerId = _layer.Id,
                        imageUrl = meta.PreviewUrl, imageUri = meta.PreviewUrl, shaderMode = _layer.ShaderMode,
                        palette = _layer.Palette, isElevation = _layer.IsElevation, minElev = _layer.MinElevation,
                        maxElev = _layer.MaxElevation, opacity = _layer.Opacity, blendMode, filter = cssFilter, interpolate
                    });
                });
            });
        }
    }
}
