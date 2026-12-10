using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.UI.Helpers;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class RasterMathPcaWindow : Window
    {
        private readonly MainWindow _main;
        private string _mode;

        public RasterMathPcaWindow(MainWindow main, string mode = "band_math")
        {
            InitializeComponent();
            _main = main;
            Owner = main;
            _mode = mode;

            PickerInput.Populate(_main.Layers, l => l.Type == LayerType.Raster || l.Type == LayerType.Elevation);
            UpdateUI();
        }

        private void PickerInput_SelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateDefaultOutput();

        private void UpdateUI()
        {
            if (PanelFormula == null || PanelPca == null) return;
            bool isMath = _mode == "band_math";
            PanelFormula.Visibility = isMath ? Visibility.Visible : Visibility.Collapsed;
            PanelPca.Visibility = isMath ? Visibility.Collapsed : Visibility.Visible;
            Title = isMath ? "Raster Band Math Calculator" : "Raster Principal Component Analysis (PCA)";
            UpdateDefaultOutput();
        }

        private void UpdateDefaultOutput()
        {
            if (PickerOutput == null || PickerInput == null) return;
            string suffix = _mode == "band_math" ? "_bandmath.tif" : "_PCA.tif";
            PickerOutput.SetAutoPath(PickerInput.SelectedPath, suffix);
        }

        private async void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            string? inPath = PickerInput.SelectedPath;
            if (string.IsNullOrEmpty(inPath) || !File.Exists(inPath))
            {
                MessageBox.Show("Please select a valid input raster.", "Raster Tool", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outPath = PickerOutput.PathText;
            if (string.IsNullOrEmpty(outPath))
            {
                MessageBox.Show("Please specify an output GeoTIFF path.", "Raster Tool", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string param1 = _mode == "band_math" ? TxtFormula.Text.Trim() : TxtComponents.Text.Trim();
            if (string.IsNullOrEmpty(param1))
            {
                MessageBox.Show(_mode == "band_math" ? "Please enter a band math formula." : "Please enter component count.", "Raster Tool", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await ToolExecutionHelper.RunPipelineAsync(
                owner: this,
                main: _main,
                actionBar: ActionBar,
                task: _mode,
                inputFile: inPath,
                outputFile: outPath,
                param1: param1,
                runningStatus: $"Running {_mode}...");
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
