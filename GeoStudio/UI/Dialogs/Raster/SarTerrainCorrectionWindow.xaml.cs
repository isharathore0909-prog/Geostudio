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
    public partial class SarTerrainCorrectionWindow : Window
    {
        private readonly MainWindow? _main;

        public SarTerrainCorrectionWindow() : this(Application.Current.MainWindow as MainWindow) { }

        public SarTerrainCorrectionWindow(MainWindow? main)
        {
            InitializeComponent();
            _main = main;
            if (main != null)
            {
                Owner = main;
            }

            PopulateLayers();
            UpdateModePanels();
        }

        private string SelectedModeTag =>
            (CmbMode?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "dem";

        private void PopulateLayers()
        {
            if (_main != null)
            {
                PickerInput.Populate(_main.Layers, l => l.Type == LayerType.Raster || l.Type == LayerType.Elevation);
                PickerDem.Populate(_main.Layers, l => l.Type == LayerType.Elevation || l.Type == LayerType.Raster);
                if (!string.IsNullOrEmpty(_main.ActiveRasterFilePath))
                {
                    PickerInput.SelectedPath = _main.ActiveRasterFilePath;
                }
            }
            AutoDetectAnnotationXml();
            UpdateDefaultOutputPath();
        }

        private void AutoDetectAnnotationXml()
        {
            if (TxtAnnXml == null) return;
            string? inputPath = PickerInput?.SelectedPath;
            if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath)) return;

            try
            {
                string? parent = Path.GetDirectoryName(Path.GetFullPath(inputPath));
                string? safeDir = parent != null ? Path.GetDirectoryName(parent) : null;
                string[] candidateDirs = new[]
                {
                    safeDir != null ? Path.Combine(safeDir, "annotation") : "",
                    parent != null ? Path.Combine(parent, "annotation") : ""
                };

                string? annDir = candidateDirs.FirstOrDefault(d => !string.IsNullOrEmpty(d) && Directory.Exists(d));
                if (annDir == null) return;

                var files = Directory.GetFiles(annDir, "s1*.xml").OrderBy(f => f).ToArray();
                if (files.Length == 0)
                {
                    files = Directory.GetFiles(annDir, "*.xml").OrderBy(f => f).ToArray();
                }
                if (files.Length == 0) return;

                string stem = Path.GetFileNameWithoutExtension(inputPath).ToLowerInvariant();
                string? pol = new[] { "-vv-", "-vh-", "-hh-", "-hv-" }.FirstOrDefault(stem.Contains);
                string? match = pol != null
                    ? files.FirstOrDefault(f => Path.GetFileName(f).ToLowerInvariant().Contains(pol))
                    : null;

                TxtAnnXml.Text = match ?? files[0];
            }
            catch { }
        }

        private void UpdateDefaultOutputPath()
        {
            string? inputPath = PickerInput?.SelectedPath;
            if (string.IsNullOrEmpty(inputPath) || PickerOutput == null) return;
            string suffix = SelectedModeTag == "dem" ? "_TC" : "_EC";
            PickerOutput.SetAutoPath(inputPath, $"{suffix}.tif");
        }

        private void UpdateModePanels()
        {
            if (PanelDem == null || PanelEllipsoid == null) return;
            bool isDem = SelectedModeTag == "dem";
            PanelDem.Visibility = isDem ? Visibility.Visible : Visibility.Collapsed;
            PanelEllipsoid.Visibility = isDem ? Visibility.Collapsed : Visibility.Visible;
            if (PanelDemResample != null)
            {
                PanelDemResample.Visibility = isDem ? Visibility.Visible : Visibility.Collapsed;
            }
            if (ChkExportLia != null)
            {
                ChkExportLia.IsEnabled = isDem;
                if (!isDem) ChkExportLia.IsChecked = false;
            }
            if (ChkExportShadowLayover != null)
            {
                ChkExportShadowLayover.IsEnabled = isDem;
                if (!isDem) ChkExportShadowLayover.IsChecked = false;
            }
        }

        private void PickerInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AutoDetectAnnotationXml();
            UpdateDefaultOutputPath();
        }

        private void CmbMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateModePanels();
            UpdateDefaultOutputPath();
        }

        private void BtnBrowseAnnXml_Click(object sender, RoutedEventArgs e)
        {
            FileDialogHelper.PromptOpenInto(
                TxtAnnXml,
                "Sentinel-1 Annotation XML (*.xml)|*.xml|All Files (*.*)|*.*",
                "Select Sentinel-1 annotation/s1-*.xml");
        }

        private async void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            string? inputPath = PickerInput.SelectedPath;
            if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath))
            {
                MessageBox.Show("Please select a valid input SAR raster.",
                                "Range-Doppler Correction", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string mode = SelectedModeTag;
            string? demPath = PickerDem.SelectedPath;
            if (mode == "dem" && (string.IsNullOrEmpty(demPath) || !File.Exists(demPath)))
            {
                MessageBox.Show("Please select a valid Reference DEM GeoTIFF for Terrain Correction mode.",
                                "Range-Doppler Correction", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputPath = PickerOutput.PathText;
            if (string.IsNullOrEmpty(outputPath))
            {
                MessageBox.Show("Please specify an output GeoTIFF path.",
                                "Range-Doppler Correction", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            double pixelSpacingM = double.TryParse(TxtPixelSpacing.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double ps) ? ps : 0.0;
            double constHeightM = double.TryParse(TxtConstHeight.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double ch) ? ch : 0.0;

            string targetSrs = (CmbTargetSrs.SelectedItem as ComboBoxItem)?.Tag?.ToString()
                               ?? CmbTargetSrs.Text?.Trim()
                               ?? "EPSG:4326";
            if (targetSrs.Contains(' '))
            {
                targetSrs = targetSrs.Split(' ')[0];
            }

            string imgResample = (CmbImgResample.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "bilinear";
            string demResample = (CmbDemResample.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "bilinear";

            var optionsObj = new
            {
                mode,
                dem_path = mode == "dem" ? demPath : "",
                ann_xml_path = TxtAnnXml.Text.Trim(),
                target_srs = targetSrs,
                pixel_spacing_m = pixelSpacingM,
                const_height_m = constHeightM,
                img_resampling = imgResample,
                dem_resampling = demResample,
                use_cuda = ChkUseCuda.IsChecked == true,
                export_lia = ChkExportLia.IsChecked == true,
                export_shadow_layover = ChkExportShadowLayover.IsChecked == true
            };
            string optionsParam = PipelineToolRunner.EncodeJsonParam(optionsObj);

            try
            {
                var result = await PipelineToolRunner.RunAsync(
                    ActionBar,
                    Dispatcher,
                    task: "range_doppler_tc",
                    inputFile: inputPath,
                    outputFile: outputPath,
                    mode: mode,
                    param2: optionsParam,
                    initialStatus: mode == "dem"
                        ? "Running DEM Range-Doppler Terrain Correction..."
                        : "Running Range-Doppler Ellipsoid Geocoding...");

                if (result.Success)
                {
                    ActionBar.Progress = 100;
                    ActionBar.StatusText = "Range-Doppler correction completed!";
                    ActionBar.ActionText = "🛰 Re-run";
                    ActionBar.CancelText = "Close";

                    if (ChkLoadToMap.IsChecked == true && _main != null && File.Exists(outputPath))
                    {
                        await _main.LoadRasterFile(outputPath);
                    }

                    MessageBox.Show($"Range-Doppler correction complete!\nSaved to: {outputPath}",
                                    "Range-Doppler Correction", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    ActionBar.StatusText = "Range-Doppler correction failed.";
                    MessageBox.Show($"Range-Doppler correction failed:\n{result.ErrorMessage}",
                                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                ActionBar.StatusText = $"Error: {ex.Message}";
                MessageBox.Show($"Error running Range-Doppler correction:\n{ex.Message}",
                                "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
