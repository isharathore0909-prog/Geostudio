using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class ThermalNoiseWindow : Window
    {
        private readonly MainWindow? _main;

        public ThermalNoiseWindow() : this(Application.Current.MainWindow as MainWindow) { }

        public ThermalNoiseWindow(MainWindow? main)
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
                PickerInput.Populate(_main.Layers, l => l.Type == LayerType.Raster || l.Type == LayerType.Elevation);
                if (!string.IsNullOrEmpty(_main.ActiveRasterFilePath))
                {
                    PickerInput.SelectedPath = _main.ActiveRasterFilePath;
                }
            }
            AutoDetectNoiseXml();
            UpdateDefaultOutputPath();
        }

        private void AutoDetectNoiseXml()
        {
            if (TxtNoiseXml == null) return;
            string? inputPath = PickerInput?.SelectedPath;
            if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath)) return;

            try
            {
                string? measDir = Path.GetDirectoryName(Path.GetFullPath(inputPath));
                string? safeDir = measDir != null ? Path.GetDirectoryName(measDir) : null;
                if (safeDir == null) return;

                string calDir = Path.Combine(safeDir, "annotation", "calibration");
                if (!Directory.Exists(calDir)) return;

                string stem = Path.GetFileNameWithoutExtension(inputPath).ToLowerInvariant();
                string? pol = new[] { "-vv-", "-vh-", "-hh-", "-hv-" }.FirstOrDefault(stem.Contains);

                var files = Directory.GetFiles(calDir, "noise-*.xml").OrderBy(f => f).ToArray();
                if (files.Length == 0) return;

                string? match = pol != null
                    ? files.FirstOrDefault(f => Path.GetFileName(f).ToLowerInvariant().Contains(pol)) ?? files[0]
                    : files[0];

                TxtNoiseXml.Text = match;
            }
            catch { }
        }

        private void UpdateDefaultOutputPath()
        {
            string? inputPath = PickerInput?.SelectedPath;
            if (!string.IsNullOrEmpty(inputPath) && PickerOutput != null)
            {
                PickerOutput.SetAutoPath(inputPath, "_denoised.tif");
            }
        }

        private void PickerInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AutoDetectNoiseXml();
            UpdateDefaultOutputPath();
        }

        private void BtnBrowseNoiseXml_Click(object sender, RoutedEventArgs e)
        {
            FileDialogHelper.PromptOpenInto(
                TxtNoiseXml,
                "Sentinel-1 Noise XML (noise-*.xml)|noise-*.xml;*.xml|All Files (*.*)|*.*",
                "Select Sentinel-1 Thermal Noise XML");
        }

        private async void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            string? inputPath = PickerInput.SelectedPath;
            if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath))
            {
                MessageBox.Show("Please select a valid Sentinel-1 raster.", "Thermal Noise Removal", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputPath = PickerOutput.PathText;
            if (string.IsNullOrEmpty(outputPath))
            {
                MessageBox.Show("Please specify an output GeoTIFF path.", "Thermal Noise Removal", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputUnit = (CmbOutputUnit.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "amplitude";

            var optionsObj = new
            {
                noise_xml_path = string.IsNullOrWhiteSpace(TxtNoiseXml.Text) ? null : TxtNoiseXml.Text.Trim(),
                output_unit = outputUnit,
                warp_gcps = ChkWarpGcps.IsChecked == true,
                target_srs = "EPSG:4326"
            };

            string optionsParam = PipelineToolRunner.EncodeJsonParam(optionsObj);

            try
            {
                var result = await PipelineToolRunner.RunAsync(
                    ActionBar,
                    Dispatcher,
                    task: "thermal_noise_removal",
                    inputFile: inputPath,
                    outputFile: outputPath,
                    mode: outputUnit,
                    param2: optionsParam,
                    initialStatus: "Removing Sentinel-1 thermal noise...");

                if (result.Success)
                {
                    ActionBar.Progress = 100;
                    ActionBar.StatusText = "Thermal noise removal complete!";
                    ActionBar.ActionText = "🔇 Re-run";
                    ActionBar.CancelText = "Close";

                    if (ChkLoadToMap.IsChecked == true && _main != null && File.Exists(outputPath))
                    {
                        await _main.LoadRasterFile(outputPath);
                        Activate();
                    }
                }
                else
                {
                    ActionBar.StatusText = $"Thermal noise removal failed: {result.ErrorMessage}";
                    MessageBox.Show($"Thermal Noise Removal failed:\n{result.ErrorMessage}", "Thermal Noise Removal Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                ActionBar.IsBusy = false;
                ActionBar.StatusText = $"Execution error: {ex.Message}";
                MessageBox.Show($"Thermal Noise Removal error:\n{ex.Message}", "Thermal Noise Removal Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
