using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeoStudio.Models;
using GeoStudio.UI.Helpers;

namespace GeoStudio.UI.Dialogs
{
    public partial class ClipRasterWindow : Window
    {
        private readonly MainWindow _main;
        private string? _manualMaskPath;

        public ClipRasterWindow(MainWindow main)
        {
            InitializeComponent();
            _main = main;
            Owner = main;
            ShowInTaskbar = false;
            _main.ActiveClipRasterWindow = this;
            Closed += (s, e) =>
            {
                _main.ActiveClipRasterWindow = null;
                _main.PostMessageToMap(new { action = "clearClipMask" });
                if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
                _main.Activate();
            };

            PopulateLayers();
        }

        private void PopulateLayers()
        {
            PickerRaster.Populate(_main.Layers, l => l.Type == LayerType.Raster || l.Type == LayerType.Elevation);
            PickerMask.Populate(_main.Layers, l => l.Type == LayerType.Vector);
            UpdateDefaultOutputPath();
        }

        private void UpdateDefaultOutputPath()
        {
            PickerOutput.SetAutoPath(PickerRaster.SelectedPath, "_clipped.tif");
        }

        private void PickerRaster_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateDefaultOutputPath();
        }

        private void PickerMask_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _manualMaskPath = null;
            PickerMask.ClearBadge();
        }

        private void BtnDrawPolygon_Click(object sender, RoutedEventArgs e)
        {
            _main.PostMessageToMap(new { action = "setTool", tool = "draw_clip_polygon" });
            ActionBar.StatusText = "✏️ Drawing mode: Click vertices on the map canvas; double-click to complete.";
            PickerMask.ExtraButtonControl.Background = new SolidColorBrush(Color.FromRgb(254, 226, 226));
        }

        public void SetDrawnMask(string filePath, string label)
        {
            _manualMaskPath = filePath;
            PickerMask.AddCustomItem($"[Canvas] {label}", filePath, select: true);
            PickerMask.SetBadge($"✓ {label}");
            PickerMask.ExtraButtonControl.ClearValue(BackgroundProperty);
            ActionBar.StatusText = $"✓ Captured manual boundary: {label}";
        }

        private async void BtnRunClip_Click(object sender, RoutedEventArgs e)
        {
            string? rasterPath = PickerRaster.SelectedPath;
            if (string.IsNullOrEmpty(rasterPath) || !File.Exists(rasterPath))
            {
                MessageBox.Show("Please select a valid input raster dataset.", "Clip Raster", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string? maskPath = !string.IsNullOrEmpty(_manualMaskPath) ? _manualMaskPath : PickerMask.SelectedPath;
            if (string.IsNullOrEmpty(maskPath) || (!File.Exists(maskPath) && !maskPath.Contains(',')))
            {
                MessageBox.Show("Please select a clipping mask, draw one on the canvas, or use the current map extent.", "Clip Raster", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputPath = PickerOutput.PathText;
            if (string.IsNullOrEmpty(outputPath))
            {
                MessageBox.Show("Please specify a valid output file path.", "Clip Raster", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                await ToolExecutionHelper.RunPipelineAsync(
                    owner: this,
                    main: _main,
                    actionBar: ActionBar,
                    task: "clip_raster",
                    inputFile: rasterPath,
                    outputFile: outputPath,
                    param1: maskPath,
                    runningStatus: "Running GDAL raster clip by mask...",
                    loadOutputToMap: false,
                    closeOnSuccess: false,
                    onSuccessAsync: async result =>
                    {
                        if (!string.IsNullOrEmpty(result.OutputFilePath) && File.Exists(result.OutputFilePath))
                        {
                            ActionBar.StatusText = "✓ Clip complete! Added clipped raster to map canvas.";
                            ActionBar.ActionText = "⚡ Re-clip";
                            ActionBar.CancelText = "Close";
                            await _main.LoadRasterFile(result.OutputFilePath);
                            Activate();
                        }
                    });
            }
            catch (Exception ex)
            {
                ActionBar.IsBusy = false;
                ActionBar.StatusText = $"Error: {ex.Message}";
                MessageBox.Show($"Unexpected error: {ex.Message}", "Clip Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
