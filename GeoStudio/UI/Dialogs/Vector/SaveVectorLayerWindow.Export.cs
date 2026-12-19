using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Services;

namespace GeoStudio.UI.Dialogs.Vector
{
    public partial class SaveVectorLayerWindow
    {
        private void BuildLayerOptionsUi(VectorExportFormat fmt)
        {
            PanelLayerOptions.Children.Clear();
            _layerOptionControls.Clear();

            if (fmt.LayerOptions.Count == 0)
            {
                PanelLayerOptions.Children.Add(new TextBlock
                {
                    Text = "No format-specific layer options.",
                    Foreground = System.Windows.Media.Brushes.SlateGray,
                    FontSize = 11.5,
                    FontStyle = FontStyles.Italic
                });
                return;
            }

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (int i = 0; i < fmt.LayerOptions.Count; i++)
            {
                var opt = fmt.LayerOptions[i];
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });

                var lbl = new TextBlock
                {
                    Text = opt.Key,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 11.5,
                    Foreground = System.Windows.Media.Brushes.Black,
                    ToolTip = string.IsNullOrWhiteSpace(opt.Description) ? opt.Key : opt.Description
                };
                Grid.SetRow(lbl, i);
                Grid.SetColumn(lbl, 0);
                grid.Children.Add(lbl);

                FrameworkElement input;
                if (opt.Choices is { Length: > 0 })
                {
                    input = new ComboBox
                    {
                        Height = 24,
                        FontSize = 11.5,
                        ItemsSource = opt.Choices,
                        SelectedItem = opt.Choices.Contains(opt.DefaultValue) ? opt.DefaultValue : opt.Choices[0],
                        ToolTip = opt.Description
                    };
                }
                else
                {
                    input = new TextBox
                    {
                        Height = 24,
                        FontSize = 11.5,
                        Padding = new Thickness(5, 2, 5, 2),
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Text = opt.DefaultValue,
                        ToolTip = opt.Description
                    };
                }

                Grid.SetRow(input, i);
                Grid.SetColumn(input, 1);
                grid.Children.Add(input);
                _layerOptionControls[opt.Key] = input;
            }

            PanelLayerOptions.Children.Add(grid);
        }

        private async void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            if (CmbFormat.SelectedItem is not VectorExportFormat fmt)
            {
                MessageBox.Show("Please select an output format.", "Save Vector Layer", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!fmt.IsAvailable)
            {
                MessageBox.Show($"The GDAL/OGR driver '{fmt.OgrDriverName}' for '{fmt.DisplayName}' is not available in this build.",
                    "Unsupported Format", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outPath = TxtFileName.Text.Trim();
            if (string.IsNullOrWhiteSpace(outPath))
            {
                MessageBox.Show("Please specify an output file name.", "Save Vector Layer", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool onlySelected = ChkOnlySelected.IsChecked == true;
            string? inlineJson = onlySelected
                ? _selectedFeaturesGeoJson
                : (_inlineLayerGeoJson ?? (File.Exists(_layer.FilePath) ? null : File.Exists(_layer.GeoJsonCachePath) ? null : _inlineLayerGeoJson));

            string sourcePath = !string.IsNullOrWhiteSpace(_layer.FilePath) && File.Exists(_layer.FilePath)
                ? _layer.FilePath
                : (_layer.GeoJsonCachePath ?? string.Empty);

            var layerOpts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in _layerOptionControls)
            {
                string val = kv.Value switch
                {
                    ComboBox cmb => cmb.SelectedItem?.ToString() ?? cmb.Text ?? string.Empty,
                    TextBox txt => txt.Text ?? string.Empty,
                    _ => string.Empty
                };
                if (!string.IsNullOrWhiteSpace(val)) layerOpts[kv.Key] = val;
            }

            double west = 0, south = 0, east = 0, north = 0;
            bool useExtent = ChkUseExtent.IsChecked == true;
            if (useExtent && (
                !double.TryParse(TxtExtentWest.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out west) ||
                !double.TryParse(TxtExtentSouth.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out south) ||
                !double.TryParse(TxtExtentEast.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out east) ||
                !double.TryParse(TxtExtentNorth.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out north)))
            {
                MessageBox.Show("Please enter valid numeric coordinates for Extent.", "Save Vector Layer", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var req = new VectorExportRequest
            {
                SourcePath = sourcePath,
                InlineGeoJson = inlineJson,
                OutputPath = outPath,
                Format = fmt,
                LayerName = TxtLayerName.Text.Trim(),
                SourceCrs = _layer.Crs,
                TargetCrs = ExtractCrsCode(CmbCrs.Text),
                Encoding = (CmbEncoding.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "UTF-8",
                SaveOnlySelected = onlySelected,
                PersistLayerMetadata = ChkPersistMetadata.IsChecked == true,
                GeometryType = (CmbGeometryType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Automatic",
                ForceMultiType = ChkForceMulti.IsChecked == true,
                IncludeZDimension = ChkIncludeZ.IsChecked == true,
                UseExtent = useExtent,
                ExtentWest = west,
                ExtentSouth = south,
                ExtentEast = east,
                ExtentNorth = north,
                Fields = _fields.ToList(),
                LayerOptions = layerOpts,
                CustomDatasourceOptions = TxtCustomDsco.Text.Trim(),
                CustomLayerOptions = TxtCustomLco.Text.Trim()
            };

            BtnOk.IsEnabled = false;
            BtnCancel.IsEnabled = false;
            TxtExportStatus.Text = "Exporting vector layer...";
            TxtExportStatus.Visibility = Visibility.Visible;

            var (success, message) = await VectorExportService.ExportVectorLayerAsync(req);

            BtnOk.IsEnabled = true;
            BtnCancel.IsEnabled = true;
            TxtExportStatus.Visibility = Visibility.Collapsed;

            if (!success)
            {
                MessageBox.Show(message, "Save Vector Layer", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ExportedFilePath = outPath;
            AddSavedFileToMap = ChkAddSavedToMap.IsChecked == true;
            DialogResult = true;
            Close();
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
            if (string.IsNullOrWhiteSpace(name)) return "exported_layer";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Trim();
        }
    }
}
