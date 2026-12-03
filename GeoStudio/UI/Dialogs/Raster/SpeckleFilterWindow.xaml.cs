using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class SpeckleFilterWindow : Window
    {
        private readonly MainWindow? _main;

        public SpeckleFilterWindow() : this(Application.Current.MainWindow as MainWindow) { }

        public SpeckleFilterWindow(MainWindow? main)
        {
            InitializeComponent();
            _main = main;
            if (main != null)
            {
                Owner = main;
            }

            PopulateLayers();
            UpdateMethodPanels();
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
            UpdateDefaultOutputPath();
        }

        private string SelectedMethodTag =>
            (CmbMethod?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "enhanced_lee";

        private void UpdateDefaultOutputPath()
        {
            string? inputPath = PickerInput?.SelectedPath;
            if (!string.IsNullOrEmpty(inputPath) && PickerOutput != null)
            {
                PickerOutput.SetAutoPath(inputPath, $"_{SelectedMethodTag}.tif");
            }
        }

        private void PickerInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateDefaultOutputPath();
        }

        private void CmbMethod_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateMethodPanels();
            UpdateDefaultOutputPath();
        }

        private void UpdateMethodPanels()
        {
            if (PanelEnhanced == null) return;

            string method = SelectedMethodTag;
            PanelEnhanced.Visibility = (method == "enhanced_lee" || method == "enhanced_frost") ? Visibility.Visible : Visibility.Collapsed;
            PanelKuan.Visibility = method == "kuan" ? Visibility.Visible : Visibility.Collapsed;
            PanelMultLee.Visibility = method == "multiplicative_lee" ? Visibility.Visible : Visibility.Collapsed;
            PanelAddLee.Visibility = method == "additive_lee" ? Visibility.Visible : Visibility.Collapsed;
            PanelLocalSigma.Visibility = method == "local_sigma" ? Visibility.Visible : Visibility.Collapsed;

            bool isMultiplicativeSar = method is "enhanced_lee" or "enhanced_frost" or "kuan" or "multiplicative_lee";
            ChkConvertDb.IsChecked = isMultiplicativeSar;

            TxtMethodDesc.Text = method switch
            {
                "enhanced_lee" => "Lopes et al. (1990): Classifies pixels as homogeneous (mean), heterogeneous (weighted average), or point target (preserved).",
                "enhanced_frost" => "Lopes et al. (1990): Uses an exponentially decaying distance kernel for heterogeneous areas while preserving point targets.",
                "kuan" => "Kuan / Shi & Fung (1994): MMSE adaptive filter using the effective number of looks (ENL) to preserve edges in radar imagery.",
                "multiplicative_lee" => "Lee (1980): Sigma-based adaptive filter modeled for multiplicative speckle noise.",
                "additive_lee" => "Lee (1980): Sigma-based adaptive filter modeled for additive sensor or thermal noise.",
                "local_sigma" => "Eliason & McEwen (1990): Averages only window pixels within k standard deviations of the local mean, preserving fine detail.",
                "median" => "Non-linear square median filter for quick impulse/speckle removal.",
                _ => ""
            };
        }

        private static double ParseDouble(TextBox tb, double fallback) =>
            double.TryParse(tb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private async void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            string? inputPath = PickerInput.SelectedPath;
            if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath))
            {
                MessageBox.Show("Please select a valid input raster.", "Speckle Filter", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputPath = PickerOutput.PathText;
            if (string.IsNullOrEmpty(outputPath))
            {
                MessageBox.Show("Please specify an output GeoTIFF path.", "Speckle Filter", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string method = SelectedMethodTag;
            int windowSize = 5;
            if (CmbWindowSize.SelectedItem is ComboBoxItem wbi && int.TryParse(wbi.Tag?.ToString(), out int parsedWin))
            {
                windowSize = parsedWin;
            }

            double noiseStd = method == "additive_lee"
                ? ParseDouble(TxtAddNoiseStd, 0.25)
                : ParseDouble(TxtMultNoiseStd, 0.25);

            var optionsObj = new
            {
                method,
                window_size = windowSize,
                homogeneous_cutoff = ParseDouble(TxtHomoCutoff, 0.523),
                heterogeneous_cutoff = ParseDouble(TxtHeteroCutoff, 1.73),
                damping_factor = ParseDouble(TxtDamping, 1.0),
                looks = ParseDouble(TxtLooks, 1.0),
                noise_mean = ParseDouble(TxtNoiseMean, 1.0),
                noise_std = noiseStd,
                noise_std_devs = ParseDouble(TxtSigmaMult, 1.0),
                convert_db_to_linear = ChkConvertDb.IsChecked == true,
            };

            string optionsParam = PipelineToolRunner.EncodeJsonParam(optionsObj);

            try
            {
                var result = await PipelineToolRunner.RunAsync(
                    ActionBar,
                    Dispatcher,
                    task: "speckle_filter",
                    inputFile: inputPath,
                    outputFile: outputPath,
                    mode: method,
                    param2: optionsParam,
                    initialStatus: $"Running {method} ({windowSize}x{windowSize})...");

                if (result.Success)
                {
                    ActionBar.Progress = 100;
                    ActionBar.StatusText = $"Speckle filtering ({method}, {windowSize}x{windowSize}) complete!";
                    ActionBar.ActionText = "✨ Re-run";
                    ActionBar.CancelText = "Close";

                    if (ChkLoadToMap.IsChecked == true && _main != null && File.Exists(outputPath))
                    {
                        await _main.LoadRasterFile(outputPath);
                        Activate();
                    }
                }
                else
                {
                    ActionBar.StatusText = $"Filtering failed: {result.ErrorMessage}";
                    MessageBox.Show($"Speckle Filter failed:\n{result.ErrorMessage}", "Speckle Filter Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                ActionBar.IsBusy = false;
                ActionBar.StatusText = $"Execution error: {ex.Message}";
                MessageBox.Show($"Speckle Filter error:\n{ex.Message}", "Speckle Filter Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
