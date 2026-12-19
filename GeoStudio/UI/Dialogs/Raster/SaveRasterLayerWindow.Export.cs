using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Services;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class SaveRasterLayerWindow
    {
        private void ChkCreateOptions_Changed(object sender, RoutedEventArgs e)
        {
            if (PanelCreateOptions != null)
                PanelCreateOptions.IsEnabled = ChkCreateOptions.IsChecked == true;
        }

        private void CmbProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbProfile.SelectedItem is not ComboBoxItem item) return;
            string profile = item.Content?.ToString() ?? "Default";
            _createOptions.Clear();
            foreach (var opt in RasterExportFormats.GetProfileOptions(profile))
            {
                _createOptions.Add(opt);
            }
        }

        private void BtnAddCreateOption_Click(object sender, RoutedEventArgs e)
        {
            _createOptions.Add(new RasterCreateOptionItem { Name = "COMPRESS", Value = "LZW" });
        }

        private void BtnRemoveCreateOption_Click(object sender, RoutedEventArgs e)
        {
            if (GridCreateOptions.SelectedItem is RasterCreateOptionItem item)
                _createOptions.Remove(item);
        }

        private void ChkPyramids_Changed(object sender, RoutedEventArgs e)
        {
            if (PanelPyramids != null)
                PanelPyramids.IsEnabled = ChkPyramids.IsChecked == true;
        }

        private void ChkNoData_Changed(object sender, RoutedEventArgs e)
        {
            if (PanelNoData != null)
                PanelNoData.IsEnabled = ChkNoData.IsChecked == true;
        }

        private void BtnAddNoData_Click(object sender, RoutedEventArgs e)
        {
            _noDataRanges.Add(new RasterNoDataRange { From = "-9999", To = "-9999" });
        }

        private void BtnRemoveNoData_Click(object sender, RoutedEventArgs e)
        {
            if (GridNoData.SelectedItem is RasterNoDataRange item)
                _noDataRanges.Remove(item);
        }

        private async void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            var fmt = CmbFormat.SelectedItem as RasterExportFormat;
            bool createVrt = ChkCreateVrt.IsChecked == true;
            if (!createVrt && (fmt == null || !fmt.IsAvailable))
            {
                MessageBox.Show("Please select an available output raster format.", "Save Raster Layer",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outPath = TxtFileName.Text.Trim();
            if (string.IsNullOrWhiteSpace(outPath))
            {
                MessageBox.Show("Please specify an output file name.", "Save Raster Layer",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            double.TryParse(TxtExtentWest.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double west);
            double.TryParse(TxtExtentSouth.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double south);
            double.TryParse(TxtExtentEast.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double east);
            double.TryParse(TxtExtentNorth.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double north);

            double.TryParse(TxtResX.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double resX);
            double.TryParse(TxtResY.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double resY);
            int.TryParse(TxtCols.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cols);
            int.TryParse(TxtRows.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rows);

            bool extentChanged = _meta.HasGeoTransform && (
                Math.Abs(west - _meta.West) > 1e-6 ||
                Math.Abs(south - _meta.South) > 1e-6 ||
                Math.Abs(east - _meta.East) > 1e-6 ||
                Math.Abs(north - _meta.North) > 1e-6);

            var req = new RasterExportRequest
            {
                SourcePath = _layer.FilePath,
                OutputPath = outPath,
                Format = fmt ?? new RasterExportFormat { GdalDriverName = "GTiff", Extension = ".tif" },
                CreateVrt = createVrt,
                RenderedImageMode = RadRenderedImage.IsChecked == true,
                LayerName = TxtLayerName.Text.Trim(),
                SourceCrs = _meta.SourceCrs,
                TargetCrs = ExtractCrsCode(CmbCrs.Text),
                UseExtent = extentChanged,
                West = west,
                South = south,
                East = east,
                North = north,
                UsePixelSize = RadPixelSize.IsChecked == true,
                ResolutionX = resX,
                ResolutionY = resY,
                Columns = cols,
                Rows = rows,
                UseCreateOptions = ChkCreateOptions.IsChecked == true,
                CreateOptions = _createOptions.ToList(),
                BuildPyramids = ChkPyramids.IsChecked == true,
                OverviewFormat = (CmbOverviewFormat.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "External (GeoTiff .ovr)",
                OverviewResampling = (CmbOverviewResampling.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Average",
                PyramidLevels = CollectPyramidLevels(),
                UseNoData = ChkNoData.IsChecked == true,
                NoDataRanges = _noDataRanges.ToList()
            };

            BtnOk.IsEnabled = false;
            BtnCancel.IsEnabled = false;
            TxtExportStatus.Text = "Exporting raster layer...";
            TxtExportStatus.Visibility = Visibility.Visible;

            var (success, message) = await RasterExportService.ExportRasterLayerAsync(req);

            BtnOk.IsEnabled = true;
            BtnCancel.IsEnabled = true;
            TxtExportStatus.Visibility = Visibility.Collapsed;

            if (!success)
            {
                MessageBox.Show(message, "Save Raster Layer", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ExportedFilePath = outPath;
            AddSavedFileToMap = ChkAddSavedToMap.IsChecked == true;
            DialogResult = true;
            Close();
        }

        private List<int> CollectPyramidLevels()
        {
            var levels = new List<int>();
            if (ChkCustomLevels.IsChecked == true && !string.IsNullOrWhiteSpace(TxtCustomLevels.Text))
            {
                foreach (var p in TxtCustomLevels.Text.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(p.Trim(), out int lvl) && lvl > 1) levels.Add(lvl);
                }
                return levels.Distinct().OrderBy(x => x).ToList();
            }

            if (ChkLvl2.IsChecked == true) levels.Add(2);
            if (ChkLvl4.IsChecked == true) levels.Add(4);
            if (ChkLvl8.IsChecked == true) levels.Add(8);
            if (ChkLvl16.IsChecked == true) levels.Add(16);
            if (ChkLvl32.IsChecked == true) levels.Add(32);
            if (ChkLvl64.IsChecked == true) levels.Add(64);
            return levels;
        }

        private static string ExtractCrsCode(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "EPSG:4326";
            int idx = text.IndexOf(" - ", StringComparison.Ordinal);
            string raw = idx > 0 ? text[..idx].Trim() : text.Trim();
            return CrsService.NormalizeAuthorityId(raw);
        }

        private static string SanitizeLayerName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "exported_raster";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Trim();
        }
    }
}
