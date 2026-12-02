using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.Raster;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs
{
    public partial class RasterCompressionWindow : Window
    {
        private readonly MainWindow _main;
        private CancellationTokenSource? _cts;
        private readonly bool _ecwWriteSupported;
        private RasterInputSummary? _currentInputSummary;

        public RasterCompressionWindow(MainWindow main)
        {
            InitializeComponent();
            _main = main;
            Owner = main;
            ShowInTaskbar = false;

            Closing += (s, e) =>
            {
                if (_cts != null && !_cts.IsCancellationRequested)
                    _cts.Cancel();
                Owner = null;
            };

            Closed += (s, e) =>
            {
                _main.Dispatcher.BeginInvoke(new Action(() =>
                {
                    WindowHelper.RestoreAndFocusMainWindow(_main);
                }));
            };

            _ecwWriteSupported = RasterCompressionService.IsEcwWriteSupported();
            PopulateLayers();
            UpdateDriverNote();
            UpdateOutputPath();
        }

        private void PopulateLayers()
        {
            PickerRaster.Populate(_main.Layers, l => l.Type == LayerType.Raster || l.Type == LayerType.Elevation);
            RefreshInputSummary();
        }

        private RasterCompressionFormat GetSelectedFormat()
        {
            if (ComboFormat.SelectedItem is ComboBoxItem item &&
                Enum.TryParse<RasterCompressionFormat>(item.Tag?.ToString(), out var fmt))
            {
                return fmt;
            }
            return RasterCompressionFormat.Jp2Wavelet;
        }

        private void RefreshInputSummary()
        {
            string? path = PickerRaster.SelectedPath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                _currentInputSummary = null;
                return;
            }

            try
            {
                _currentInputSummary = RasterCompressionService.InspectInput(path);
            }
            catch
            {
                _currentInputSummary = null;
            }
        }

        private void UpdateDriverNote()
        {
            if (TxtDriverNote == null) return;

            var fmt = GetSelectedFormat();
            bool isWavelet = fmt is RasterCompressionFormat.Ecw or RasterCompressionFormat.Jp2Wavelet;
            bool isLossyOption = isWavelet || fmt is RasterCompressionFormat.GeoTiffJpeg or RasterCompressionFormat.GlobalMapperEcwScript;

            PanelRatio.Visibility = isLossyOption ? Visibility.Visible : Visibility.Collapsed;
            ChkLossless.Visibility = fmt == RasterCompressionFormat.Jp2Wavelet ? Visibility.Visible : Visibility.Collapsed;
            ChkBuildOverviews.IsEnabled = fmt is RasterCompressionFormat.GeoTiffDeflate
                or RasterCompressionFormat.GeoTiffLzw
                or RasterCompressionFormat.GeoTiffZstd
                or RasterCompressionFormat.GeoTiffJpeg;

            TxtDriverNote.Text = fmt switch
            {
                RasterCompressionFormat.Ecw => _ecwWriteSupported
                    ? "Native GDAL ECW write driver detected. Compresses directly to .ecw."
                    : "Note: Bundled GDAL does not include the proprietary ERDAS ECW write SDK; will automatically use open-standard JPEG2000 Wavelet (.jp2), or choose Global Mapper Script (.gms) for .ecw.",
                RasterCompressionFormat.Jp2Wavelet => "Uses GDAL JP2OpenJPEG wavelet compression (8-bit / 16-bit integer rasters).",
                RasterCompressionFormat.CloudOptimizedGeoTiff => "Creates a tiled Cloud-Optimized GeoTIFF (COG) with internal overviews and DEFLATE compression.",
                RasterCompressionFormat.GeoTiffDeflate => "Lossless tiled GeoTIFF with DEFLATE compression — works for all raster types including Float32 DEMs.",
                RasterCompressionFormat.GeoTiffZstd => "High-speed lossless tiled GeoTIFF with ZSTD compression — ideal for large imagery and DEMs.",
                RasterCompressionFormat.GeoTiffLzw => "Universal lossless tiled GeoTIFF with LZW compression.",
                RasterCompressionFormat.GeoTiffJpeg => "Lossy JPEG-in-TIFF compression for 8-bit RGB/grayscale imagery.",
                RasterCompressionFormat.GlobalMapperEcwScript => "Generates a Global Mapper (.gms) script & runner batch file to export native .ecw.",
                _ => string.Empty
            };
        }

        private void UpdateOutputPath()
        {
            if (PickerOutput == null || PickerRaster == null) return;

            var fmt = GetSelectedFormat();
            bool isFloatOrInt32 = _currentInputSummary != null &&
                (_currentInputSummary.BandDataType is OSGeo.GDAL.DataType.GDT_Float32
                    or OSGeo.GDAL.DataType.GDT_Float64
                    or OSGeo.GDAL.DataType.GDT_Int32
                    or OSGeo.GDAL.DataType.GDT_UInt32);

            string ext = fmt switch
            {
                RasterCompressionFormat.Ecw => _ecwWriteSupported ? ".ecw" : (isFloatOrInt32 ? ".tif" : ".jp2"),
                RasterCompressionFormat.Jp2Wavelet => ".jp2",
                RasterCompressionFormat.GlobalMapperEcwScript => ".gms",
                _ => ".tif"
            };

            string suffix = fmt switch
            {
                RasterCompressionFormat.CloudOptimizedGeoTiff => "_cog.tif",
                RasterCompressionFormat.GlobalMapperEcwScript => "_ecw_export.gms",
                _ => $"_compressed{ext}"
            };

            PickerOutput.DefaultExtension = ext;
            PickerOutput.FileFilter = fmt switch
            {
                RasterCompressionFormat.Ecw when _ecwWriteSupported => "Enhanced Compression Wavelet (*.ecw)|*.ecw|All Files (*.*)|*.*",
                RasterCompressionFormat.Ecw or RasterCompressionFormat.Jp2Wavelet => "JPEG2000 Wavelet (*.jp2)|*.jp2|All Files (*.*)|*.*",
                RasterCompressionFormat.GlobalMapperEcwScript => "Global Mapper Script (*.gms)|*.gms|All Files (*.*)|*.*",
                _ => "GeoTIFF (*.tif)|*.tif|All Files (*.*)|*.*"
            };

            PickerOutput.SetAutoPath(PickerRaster.SelectedPath, suffix);
        }

        private void PickerRaster_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RefreshInputSummary();
            UpdateOutputPath();
        }

        private void ComboFormat_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateDriverNote();
            UpdateOutputPath();
        }

        private void SliderRatio_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtRatioValue != null)
                TxtRatioValue.Text = $" {(int)SliderRatio.Value} : 1";
        }

        private void ChkLossless_Changed(object sender, RoutedEventArgs e)
        {
            if (SliderRatio != null)
                SliderRatio.IsEnabled = ChkLossless.IsChecked != true;
        }

        private async void BtnRunCompress_Click(object sender, RoutedEventArgs e)
        {
            string? inputPath = PickerRaster.SelectedPath;
            if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            {
                MessageBox.Show("Please select a valid input raster file.", "Raster Compressor", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputPath = PickerOutput.PathText;
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                MessageBox.Show("Please specify a valid output file path.", "Raster Compressor", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("Output path must be different from the input file path.", "Raster Compressor", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var format = GetSelectedFormat();
            var options = new RasterCompressionOptions
            {
                InputPath = inputPath,
                OutputPath = outputPath,
                Format = format,
                TargetRatio = (int)SliderRatio.Value,
                Lossless = ChkLossless.IsChecked == true,
                BuildOverviews = ChkBuildOverviews.IsChecked == true,
                GenerateWorldFile = ChkWorldFile.IsChecked == true,
                FallbackToJp2IfEcwUnavailable = true
            };

            _cts = new CancellationTokenSource();
            ActionBar.IsBusy = true;
            ActionBar.Progress = 0;
            ActionBar.CancelText = "Stop";
            ActionBar.StatusText = "Starting compression...";

            var progress = new Progress<(int pct, string msg)>(p =>
            {
                ActionBar.Progress = p.pct;
                ActionBar.StatusText = p.msg;
            });

            try
            {
                var result = await RasterCompressionService.CompressAsync(options, progress, _cts.Token);
                ActionBar.IsBusy = false;
                ActionBar.CancelText = "Close";

                if (result.Success)
                {
                    ActionBar.Progress = 100;
                    string ratioInfo = format != RasterCompressionFormat.GlobalMapperEcwScript && result.AchievedRatio > 0
                        ? $" ({FormatBytes(result.InputBytes)} → {FormatBytes(result.OutputBytes)}, {result.AchievedRatio:F1}:1)"
                        : string.Empty;
                    ActionBar.StatusText = $"✓ {result.Message}{ratioInfo}";
                    ActionBar.ActionText = "🗜 Compress Again";

                    if (ChkAddToMap.IsChecked == true &&
                        format != RasterCompressionFormat.GlobalMapperEcwScript &&
                        File.Exists(result.OutputPath))
                    {
                        await _main.LoadRasterFile(result.OutputPath);
                        Activate();
                    }
                    else if (format == RasterCompressionFormat.GlobalMapperEcwScript)
                    {
                        MessageBox.Show(
                            this,
                            $"Global Mapper ECW export script created:\n{result.OutputPath}\n\nRun the companion _run.bat file or open the .gms script in Global Mapper.",
                            "ECW Script Generated", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                else
                {
                    ActionBar.StatusText = $"Compression failed: {result.Message}";
                    MessageBox.Show(this, result.Message, "Raster Compression", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (OperationCanceledException)
            {
                ActionBar.IsBusy = false;
                ActionBar.CancelText = "Cancel";
                ActionBar.StatusText = "Compression cancelled.";
            }
            catch (Exception ex)
            {
                ActionBar.IsBusy = false;
                ActionBar.CancelText = "Cancel";
                ActionBar.StatusText = $"Error: {ex.Message}";
                MessageBox.Show($"Compression error:\n{ex.Message}", "Raster Compression Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _cts?.Dispose();
                _cts = null;
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_cts != null && !_cts.IsCancellationRequested)
            {
                _cts.Cancel();
                ActionBar.StatusText = "Cancelling...";
                return;
            }
            Close();
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
            if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
            if (bytes >= 1024L) return $"{bytes / 1024.0:F0} KB";
            return $"{bytes} B";
        }
    }
}
