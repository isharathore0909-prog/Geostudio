using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.Python;
using GeoStudio.Raster.Services;
using GeoStudio.UI.Components;

namespace GeoStudio.UI.Dialogs
{
    public partial class SpectralIndicesWindow : Window
    {
        private readonly MainWindow _main;
        private string _activeMode = "NDVI";
        private bool _isLoaded = false;

        public SpectralIndicesWindow(MainWindow main, string defaultMode = "NDVI")
        {
            InitializeComponent();
            _main = main;
            Owner = main;
            ShowInTaskbar = false;
            _main.ActiveSpectralIndicesWindow = this;
            Closed += (s, e) =>
            {
                if (_main.ActiveSpectralIndicesWindow == this) _main.ActiveSpectralIndicesWindow = null;
                if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
                _main.Activate();
            };

            _isLoaded = true;
            PopulateLayers();
            SetMode(defaultMode);
        }

        public void SetMode(string mode)
        {
            _activeMode = mode.ToUpperInvariant();
            if (ComboIndexMode == null) return;

            foreach (ComboBoxItem item in ComboIndexMode.Items)
            {
                if (item.Tag is string tag && tag.Equals(_activeMode, StringComparison.OrdinalIgnoreCase))
                {
                    ComboIndexMode.SelectedItem = item;
                    break;
                }
            }

            UpdateModeUI();
            UpdateDefaultOutputPath();
        }

        private void PopulateLayers()
        {
            if (_main == null) return;
            bool IsRaster(LayerItem l) => l.Type == LayerType.Raster || l.Type == LayerType.Elevation;

            PickerNir?.Populate(_main.Layers, IsRaster);
            PickerRed?.Populate(_main.Layers, IsRaster);
            PickerGreen?.Populate(_main.Layers, IsRaster);
            PickerBlue?.Populate(_main.Layers, IsRaster);
            PickerSwir1?.Populate(_main.Layers, IsRaster);
            PickerSwir2?.Populate(_main.Layers, IsRaster);

            UpdateDefaultOutputPath();
        }

        private string? GetPrimaryBandPath()
        {
            LayerPicker?[] pickers = { PickerNir, PickerRed, PickerGreen, PickerBlue, PickerSwir1, PickerSwir2 };
            foreach (var picker in pickers)
            {
                if (picker != null && picker.Visibility == Visibility.Visible && !string.IsNullOrEmpty(picker.SelectedPath))
                    return picker.SelectedPath;
            }
            return PickerNir?.SelectedPath;
        }

        private void UpdateDefaultOutputPath()
        {
            if (PickerOutput == null) return;
            PickerOutput.SetAutoPath(GetPrimaryBandPath(), $"_{_activeMode}.tif");
        }

        private void UpdateModeUI()
        {
            if (!_isLoaded || PickerNir == null) return;

            if (!SpectralIndexDefinitions.Modes.TryGetValue(_activeMode, out var info))
                info = SpectralIndexDefinitions.Modes["NDVI"];

            PickerNir.Visibility = info.NeedsNir ? Visibility.Visible : Visibility.Collapsed;
            PickerRed.Visibility = info.NeedsRed ? Visibility.Visible : Visibility.Collapsed;
            PickerGreen.Visibility = info.NeedsGreen ? Visibility.Visible : Visibility.Collapsed;
            PickerBlue.Visibility = info.NeedsBlue ? Visibility.Visible : Visibility.Collapsed;
            PickerSwir1.Visibility = info.NeedsSwir1 ? Visibility.Visible : Visibility.Collapsed;
            PickerSwir2.Visibility = info.NeedsSwir2 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BandPicker_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (!_isLoaded) return;
            UpdateDefaultOutputPath();
        }

        private void ComboIndexMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isLoaded) return;
            if (ComboIndexMode.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                _activeMode = tag;
                UpdateModeUI();
                UpdateDefaultOutputPath();
            }
        }

        private static bool RequireBand(LayerPicker? picker, string bandName, out string path)
        {
            path = picker?.SelectedPath ?? string.Empty;
            if (picker == null || picker.Visibility != Visibility.Visible)
                return true;

            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                MessageBox.Show($"Please select a valid {bandName} band file.", "Spectral Indices", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return true;
        }

        private async void BtnRunIndex_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireBand(PickerNir, "NIR", out string nirPath) ||
                !RequireBand(PickerRed, "Red", out string redPath) ||
                !RequireBand(PickerGreen, "Green", out string greenPath) ||
                !RequireBand(PickerBlue, "Blue", out string bluePath) ||
                !RequireBand(PickerSwir1, "SWIR1", out string swir1Path) ||
                !RequireBand(PickerSwir2, "SWIR2", out string swir2Path))
            {
                return;
            }

            string? primaryPath = GetPrimaryBandPath();
            if (string.IsNullOrEmpty(primaryPath) || !File.Exists(primaryPath))
            {
                MessageBox.Show("Please select at least one valid band file.", "Spectral Indices", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputPath = PickerOutput.PathText;
            if (string.IsNullOrEmpty(outputPath))
            {
                MessageBox.Show("Please specify a valid output GeoTIFF destination.", "Spectral Indices", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var bandMap = new
            {
                nir = 1,
                red = 1,
                green = 1,
                blue = 1,
                swir1 = 1,
                swir2 = 1,
                nir_file = PickerNir.Visibility == Visibility.Visible ? nirPath : null,
                red_file = PickerRed.Visibility == Visibility.Visible ? redPath : null,
                green_file = PickerGreen.Visibility == Visibility.Visible ? greenPath : null,
                blue_file = PickerBlue.Visibility == Visibility.Visible ? bluePath : null,
                swir1_file = PickerSwir1.Visibility == Visibility.Visible ? swir1Path : null,
                swir2_file = PickerSwir2.Visibility == Visibility.Visible ? swir2Path : null,
                r_composite = 1,
                g_composite = 1,
                b_composite = 1
            };
            string bandJson = JsonSerializer.Serialize(bandMap);

            ActionBar.IsBusy = true;
            ActionBar.Progress = 10;
            ActionBar.StatusText = $"Initializing {_activeMode} spectral calculation via Python GDAL...";

            try
            {
                var result = await PythonPipelineService.ExecuteTaskAsync(
                    task: "satellite",
                    inputFile: primaryPath,
                    outputFile: outputPath,
                    mode: _activeMode,
                    param1: _activeMode,
                    param2: bandJson,
                    onProgress: (pct, msg) =>
                    {
                        Dispatcher.Invoke(() =>
                        {
                            ActionBar.Progress = pct;
                            ActionBar.StatusText = msg;
                        });
                    });

                if (result.Success && !string.IsNullOrEmpty(result.OutputFilePath) && File.Exists(result.OutputFilePath))
                {
                    ActionBar.Progress = 100;
                    ActionBar.IsBusy = false;
                    ActionBar.StatusText = $"✓ {_activeMode} completed successfully! Added layer to map canvas.";
                    ActionBar.ActionText = "⚡ Recalculate";
                    ActionBar.CancelText = "Close";
                    await _main.LoadRasterFile(result.OutputFilePath);
                    Activate();
                }
                else
                {
                    ActionBar.IsBusy = false;
                    ActionBar.StatusText = $"Calculation failed: {result.ErrorMessage}";
                    MessageBox.Show($"Spectral index processing failed:\n{result.ErrorMessage}", "Spectral Index Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                ActionBar.IsBusy = false;
                ActionBar.StatusText = $"Error: {ex.Message}";
                MessageBox.Show($"Unexpected error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
