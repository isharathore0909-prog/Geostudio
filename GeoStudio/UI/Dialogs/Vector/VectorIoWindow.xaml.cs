using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.Python;

namespace GeoStudio.UI.Dialogs.Vector
{
    public partial class VectorIoWindow : Window
    {
        private readonly MainWindow _main;
        private string _mode;

        public VectorIoWindow(MainWindow main, string mode = "export")
        {
            InitializeComponent();
            _main = main;
            Owner = main;
            _mode = mode;

            PickerPrimary.Populate(_main.Layers, l => l.Type == LayerType.Vector);
            PickerSecondary.Populate(_main.Layers, l => l.Type == LayerType.Vector);
            UpdateUI();
        }

        private void PickerPrimary_SelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateDefaultOutput();

        private void UpdateUI()
        {
            if (PanelSecondary == null || PanelCrs == null || PanelCsv == null) return;
            PanelSecondary.Visibility = _mode == "merge" ? Visibility.Visible : Visibility.Collapsed;
            PanelCrs.Visibility = (_mode == "export" || _mode == "reproject") ? Visibility.Visible : Visibility.Collapsed;
            PanelCsv.Visibility = _mode == "csv_import" ? Visibility.Visible : Visibility.Collapsed;

            Title = _mode switch
            {
                "csv_import" => "Import CSV XY Points",
                "reproject" => "Reproject Vector Layer",
                "merge" => "Merge Vector Layers",
                _ => "Export / Convert Vector Layer"
            };
            UpdateDefaultOutput();
        }

        private void UpdateDefaultOutput()
        {
            if (PickerOutput == null || PickerPrimary == null) return;
            PickerOutput.SetAutoPath(PickerPrimary.SelectedPath, $"_{_mode}.geojson");
        }

        private async void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            string? inPath = PickerPrimary.SelectedPath;
            if (string.IsNullOrEmpty(inPath) || !File.Exists(inPath))
            {
                MessageBox.Show("Please select a valid input file.", "Vector I/O", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outPath = PickerOutput.PathText;
            if (string.IsNullOrEmpty(outPath))
            {
                MessageBox.Show("Please specify an output file path.", "Vector I/O", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string? param1 = _mode switch
            {
                "csv_import" => JsonSerializer.Serialize(new
                {
                    x_col = TxtXCol.Text.Trim(),
                    y_col = TxtYCol.Text.Trim(),
                    crs = TxtCsvCrs.Text.Trim()
                }),
                "merge" => PickerSecondary.SelectedPath,
                _ => TxtTargetCrs.Text.Trim()
            };

            if (_mode == "merge" && (string.IsNullOrEmpty(param1) || !File.Exists(param1)))
            {
                MessageBox.Show("Please select a valid second vector layer to merge.", "Vector I/O", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ActionBar.IsBusy = true;
            ActionBar.Progress = 15;
            ActionBar.StatusText = $"Running {_mode}...";

            var result = await PythonPipelineService.ExecuteTaskAsync(
                task: "vector_io",
                inputFile: inPath,
                outputFile: outPath,
                mode: _mode,
                param1: param1,
                onProgress: (pct, msg) => Dispatcher.Invoke(() =>
                {
                    ActionBar.Progress = pct;
                    ActionBar.StatusText = msg;
                }));

            if (result.Success && !string.IsNullOrEmpty(result.OutputFilePath) && File.Exists(result.OutputFilePath))
            {
                if (result.OutputFilePath.EndsWith(".geojson", StringComparison.OrdinalIgnoreCase) ||
                    result.OutputFilePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    _main.LoadVectorFile(result.OutputFilePath, customColor: "#0EA5E9");
                }
                else
                {
                    MessageBox.Show($"Exported successfully:\n{result.OutputFilePath}", "Vector I/O", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                Close();
            }
            else
            {
                ActionBar.IsBusy = false;
                ActionBar.StatusText = $"Failed: {result.ErrorMessage}";
                MessageBox.Show($"Operation failed:\n{result.ErrorMessage}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
