using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class FloodMappingWindow : Window
    {
        private readonly MainWindow? _main;

        public FloodMappingWindow() : this(Application.Current.MainWindow as MainWindow) { }

        public FloodMappingWindow(MainWindow? main)
        {
            InitializeComponent();
            _main = main;
            if (main != null)
            {
                Owner = main;
            }

            PopulateLayers();
        }

        private void PopulateLayers()
        {
            if (_main != null)
            {
                PickerSarPrimary.Populate(_main.Layers, l => l.Type == LayerType.Raster);
                PickerPreSar.Populate(_main.Layers, l => l.Type == LayerType.Raster);
                PickerVh.Populate(_main.Layers, l => l.Type == LayerType.Raster);
                PickerDem.Populate(_main.Layers, l => l.Type == LayerType.Elevation || l.Type == LayerType.Raster);

                if (!string.IsNullOrEmpty(_main.ActiveRasterFilePath))
                {
                    PickerSarPrimary.SelectedPath = _main.ActiveRasterFilePath;
                }
            }

            UpdateDefaultOutputPath();
        }

        private void UpdateDefaultOutputPath()
        {
            string? inputPath = PickerSarPrimary.SelectedPath;
            if (!string.IsNullOrEmpty(inputPath))
            {
                PickerOutput.SetAutoPath(inputPath, "_FloodMask.tif");
            }
        }

        private void PickerSarPrimary_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateDefaultOutputPath();
        }

        private void BtnBrowseModel_Click(object sender, RoutedEventArgs e)
        {
            FileDialogHelper.PromptOpenInto(
                TxtModelPath,
                "PyTorch Checkpoints (*.pth;*.pt;*.ts)|*.pth;*.pt;*.ts|All Files (*.*)|*.*",
                "Select PyTorch Flood Segmentation Model (.pth / .pt)");
        }

        private async void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            string? sarPath = PickerSarPrimary.SelectedPath;
            if (string.IsNullOrEmpty(sarPath) || !File.Exists(sarPath))
            {
                MessageBox.Show("Please select a valid Sentinel-1 SAR GeoTIFF.",
                                "Sentinel-1 Flood Mapping", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputPath = PickerOutput.PathText;
            if (string.IsNullOrEmpty(outputPath))
            {
                MessageBox.Show("Please specify an output Flood Mask GeoTIFF path.",
                                "Sentinel-1 Flood Mapping", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string modelPath = TxtModelPath.Text.Trim();
            if (string.IsNullOrEmpty(modelPath) || !File.Exists(modelPath))
            {
                MessageBox.Show("Please select a valid PyTorch model checkpoint (.pth / .pt).",
                                "Sentinel-1 Flood Mapping", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            int tileSize = 256;
            if (CmbTileSize.SelectedItem is ComboBoxItem cbi && int.TryParse(cbi.Content?.ToString(), out int parsedTile))
            {
                tileSize = parsedTile;
            }

            double probThreshold = double.TryParse(TxtThreshold.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double pt) ? pt : 0.5;
            double slopeMaskDeg = double.TryParse(TxtSlopeMask.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double sm) ? sm : 10.0;
            double minAreaM2 = double.TryParse(TxtMinArea.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double ma) ? ma : 1000.0;

            string speckleFilter = (CmbSpeckleFilter.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "median";

            var optionsObj = new
            {
                pre_sar_path = PickerPreSar.SelectedPath,
                vh_path = PickerVh.SelectedPath,
                dem_path = PickerDem.SelectedPath,
                model_path = string.IsNullOrEmpty(modelPath) ? null : modelPath,
                tile_size = tileSize,
                tile_overlap = 32,
                prob_threshold = probThreshold,
                slope_mask_deg = slopeMaskDeg,
                min_area_m2 = minAreaM2,
                speckle_filter = speckleFilter,
                apply_speckle_filter = speckleFilter != "none",
                apply_morph_cleanup = ChkMorph.IsChecked == true,
                export_probability = ChkExportProb.IsChecked == true,
                export_vector = ChkExportVector.IsChecked == true
            };
            string optionsParam = PipelineToolRunner.EncodeJsonParam(optionsObj);

            try
            {
                var result = await PipelineToolRunner.RunAsync(
                    ActionBar,
                    Dispatcher,
                    task: "flood_s1",
                    inputFile: sarPath,
                    outputFile: outputPath,
                    mode: "pytorch",
                    param2: optionsParam,
                    initialStatus: "Initializing Sentinel-1 SAR flood mapping...");

                if (result.Success)
                {
                    ActionBar.Progress = 100;
                    ActionBar.StatusText = "Flood mapping completed successfully!";
                    ActionBar.ActionText = "🌊 Re-run";
                    ActionBar.CancelText = "Close";

                    string? vectorPath = null;
                    using var doc = PipelineToolRunner.TryParseOutput(result.OutputData);
                    if (doc != null)
                    {
                        var root = doc.RootElement;
                        double areaHa = root.TryGetProperty("flood_area_ha", out var aElem) ? aElem.GetDouble() : 0;
                        double pct = root.TryGetProperty("flood_percent", out var pElem) ? pElem.GetDouble() : 0;
                        string method = root.TryGetProperty("method_used", out var mElem) ? mElem.GetString() ?? "" : "";
                        if (root.TryGetProperty("vector_file", out var vElem) && vElem.ValueKind == JsonValueKind.String)
                        {
                            vectorPath = vElem.GetString();
                        }
                        ActionBar.StatusText = $"Complete ({method}): {areaHa:N2} ha flooded ({pct:N2}%).";
                    }

                    if (ChkLoadToMap.IsChecked == true && _main != null)
                    {
                        if (File.Exists(outputPath))
                        {
                            await _main.LoadRasterFile(outputPath);
                        }
                        if (!string.IsNullOrEmpty(vectorPath) && File.Exists(vectorPath))
                        {
                            _main.LoadVectorFile(vectorPath);
                        }
                        Activate();
                    }
                }
                else
                {
                    ActionBar.StatusText = $"Flood mapping failed: {result.ErrorMessage}";
                    MessageBox.Show($"Sentinel-1 Flood Mapping failed:\n{result.ErrorMessage}",
                                    "Flood Mapping Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                ActionBar.IsBusy = false;
                ActionBar.StatusText = $"Execution error: {ex.Message}";
                MessageBox.Show($"Flood mapping error:\n{ex.Message}", "Flood Mapping Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
