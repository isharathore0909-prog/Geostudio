using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class RadarCalibrationWindow : Window
    {
        private readonly MainWindow? _main;

        public RadarCalibrationWindow() : this(Application.Current.MainWindow as MainWindow) { }

        public RadarCalibrationWindow(MainWindow? main)
        {
            InitializeComponent();
            _main = main;
            if (main != null)
            {
                Owner = main;
            }

            PopulateLayers();
            UpdateSensorPanels();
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
            AutoDetectSupportXmls();
            UpdateDefaultOutputPath();
        }

        private string SelectedSensorTag =>
            (CmbSensor?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "sentinel1";

        private string SelectedCalTypeTag =>
            (CmbCalType?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "sigma0";

        private void AutoDetectSupportXmls()
        {
            if (TxtCalXml == null || TxtNoiseXml == null) return;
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

                string? FindXml(string prefix)
                {
                    var files = Directory.GetFiles(calDir, $"{prefix}*.xml").OrderBy(f => f).ToArray();
                    if (files.Length == 0) return null;
                    if (pol != null)
                    {
                        var match = files.FirstOrDefault(f => Path.GetFileName(f).ToLowerInvariant().Contains(pol));
                        if (match != null) return match;
                    }
                    return files[0];
                }

                TxtCalXml.Text = FindXml("calibration-") ?? "";
                TxtNoiseXml.Text = FindXml("noise-") ?? "";
            }
            catch { }
        }

        private void UpdateDefaultOutputPath()
        {
            string? inputPath = PickerInput?.SelectedPath;
            if (string.IsNullOrEmpty(inputPath) || PickerOutput == null) return;

            string sensor = SelectedSensorTag;
            string suffix = sensor == "sentinel1" ? $"_{SelectedCalTypeTag}" : $"_{sensor}";
            if (ChkOutputDb?.IsChecked == true && sensor != "generic")
            {
                suffix += "_dB";
            }
            PickerOutput.SetAutoPath(inputPath, $"{suffix}.tif");
        }

        private void PickerInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AutoDetectSupportXmls();
            UpdateDefaultOutputPath();
        }

        private void CmbSensor_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateSensorPanels();
            UpdateDefaultOutputPath();
        }

        private void CmbCalType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateDefaultOutputPath();
        }

        private void ChkOutputDb_Changed(object sender, RoutedEventArgs e)
        {
            UpdateDefaultOutputPath();
        }

        private void UpdateSensorPanels()
        {
            if (PanelSentinel1 == null) return;
            string sensor = SelectedSensorTag;
            PanelSentinel1.Visibility = sensor == "sentinel1" ? Visibility.Visible : Visibility.Collapsed;
            PanelGeneric.Visibility = sensor == "generic" ? Visibility.Visible : Visibility.Collapsed;
            ChkOutputDb.Visibility = sensor == "generic" ? Visibility.Collapsed : Visibility.Visible;
            ChkWarpGcps.Visibility = sensor == "sentinel1" ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BtnBrowseCalXml_Click(object sender, RoutedEventArgs e)
        {
            FileDialogHelper.PromptOpenInto(
                TxtCalXml,
                "Sentinel-1 Calibration XML (calibration-*.xml)|calibration-*.xml;*.xml|All Files (*.*)|*.*",
                "Select Sentinel-1 Calibration XML");
        }

        private void BtnBrowseNoiseXml_Click(object sender, RoutedEventArgs e)
        {
            FileDialogHelper.PromptOpenInto(
                TxtNoiseXml,
                "Sentinel-1 Noise XML (noise-*.xml)|noise-*.xml;*.xml|All Files (*.*)|*.*",
                "Select Sentinel-1 Thermal Noise XML");
        }

        private static double ParseDouble(TextBox tb, double fallback) =>
            double.TryParse(tb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private async void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            string? inputPath = PickerInput.SelectedPath;
            if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath))
            {
                MessageBox.Show("Please select a valid input SAR raster.", "SAR Calibration", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputPath = PickerOutput.PathText;
            if (string.IsNullOrEmpty(outputPath))
            {
                MessageBox.Show("Please specify an output GeoTIFF path.", "SAR Calibration", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string sensor = SelectedSensorTag;
            string calType = SelectedCalTypeTag;
            string genericMode = (CmbGenericMode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "linear_to_db";

            var optionsObj = new
            {
                sensor,
                cal_type = calType,
                remove_thermal_noise = ChkThermalNoise.IsChecked == true,
                cal_xml_path = string.IsNullOrWhiteSpace(TxtCalXml.Text) ? null : TxtCalXml.Text.Trim(),
                noise_xml_path = string.IsNullOrWhiteSpace(TxtNoiseXml.Text) ? null : TxtNoiseXml.Text.Trim(),
                output_db = ChkOutputDb.IsChecked == true,
                generic_mode = genericMode,
                power_exp = ParseDouble(TxtPowerExp, 2.0),
                offset_db = ParseDouble(TxtOffsetDb, 0.0),
                warp_gcps = sensor == "sentinel1" && ChkWarpGcps.IsChecked == true,
                target_srs = "EPSG:4326"
            };

            string optionsParam = PipelineToolRunner.EncodeJsonParam(optionsObj);

            try
            {
                var result = await PipelineToolRunner.RunAsync(
                    ActionBar,
                    Dispatcher,
                    task: "radar_backscatter",
                    inputFile: inputPath,
                    outputFile: outputPath,
                    mode: sensor,
                    param2: optionsParam,
                    initialStatus: $"Calibrating {sensor} ({calType})...");

                if (result.Success)
                {
                    ActionBar.Progress = 100;
                    ActionBar.StatusText = $"SAR calibration ({sensor} / {calType}) complete!";
                    ActionBar.ActionText = "📡 Re-run";
                    ActionBar.CancelText = "Close";

                    if (ChkLoadToMap.IsChecked == true && _main != null && File.Exists(outputPath))
                    {
                        await _main.LoadRasterFile(outputPath);
                        Activate();
                    }
                }
                else
                {
                    ActionBar.StatusText = $"Calibration failed: {result.ErrorMessage}";
                    MessageBox.Show($"SAR Calibration failed:\n{result.ErrorMessage}", "SAR Calibration Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                ActionBar.IsBusy = false;
                ActionBar.StatusText = $"Execution error: {ex.Message}";
                MessageBox.Show($"SAR Calibration error:\n{ex.Message}", "SAR Calibration Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
