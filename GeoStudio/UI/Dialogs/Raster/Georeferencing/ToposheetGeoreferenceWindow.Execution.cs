using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using GeoStudio.Python;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class ToposheetGeoreferenceWindow
    {
        private async void BtnOk_Click(object sender, RoutedEventArgs e) => await RunRectificationAsync(closeOnSuccess: true);

        private async void BtnApply_Click(object sender, RoutedEventArgs e) => await RunRectificationAsync(closeOnSuccess: false);

        private async Task RunRectificationAsync(bool closeOnSuccess)
        {
            if (string.IsNullOrEmpty(_imagePath) || !File.Exists(_imagePath))
            {
                MessageBox.Show("Please open an image to rectify first (File -> Open Image to Rectify).", "Input Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (GcpList.Count < 3)
            {
                MessageBox.Show("At least 3 Ground Control Points (GCPs) are required to rectify the image.", "GCPs Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Validate that GCPs are distinct and non-collinear so GDAL can solve the transform
            for (int i = 0; i < GcpList.Count; i++)
            {
                for (int j = i + 1; j < GcpList.Count; j++)
                {
                    if (Math.Abs(GcpList[i].PixelX - GcpList[j].PixelX) < 1.0 && Math.Abs(GcpList[i].PixelY - GcpList[j].PixelY) < 1.0)
                    {
                        MessageBox.Show(
                            $"{GcpList[i].Name} and {GcpList[j].Name} have the same Pixel coordinates ({GcpList[i].PixelX:F1}, {GcpList[i].PixelY:F1}).\n\n" +
                            "Delete or update the duplicate point so all GCPs are at distinct locations.",
                            "Invalid GCPs", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    if (Math.Abs(GcpList[i].GroundX - GcpList[j].GroundX) < 1e-7 && Math.Abs(GcpList[i].GroundY - GcpList[j].GroundY) < 1e-7)
                    {
                        MessageBox.Show(
                            $"{GcpList[i].Name} and {GcpList[j].Name} have identical map coordinates ({GcpList[i].GroundX:F6}, {GcpList[i].GroundY:F6}).\n\n" +
                            "Please enter distinct map coordinates for each point.",
                            "Invalid GCPs", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
            }

            bool hasNonCollinear = false;
            for (int i = 0; i < GcpList.Count && !hasNonCollinear; i++)
            {
                for (int j = i + 1; j < GcpList.Count && !hasNonCollinear; j++)
                {
                    for (int k = j + 1; k < GcpList.Count; k++)
                    {
                        double pxArea = Math.Abs((GcpList[j].PixelX - GcpList[i].PixelX) * (GcpList[k].PixelY - GcpList[i].PixelY)
                                               - (GcpList[j].PixelY - GcpList[i].PixelY) * (GcpList[k].PixelX - GcpList[i].PixelX));
                        double gxArea = Math.Abs((GcpList[j].GroundX - GcpList[i].GroundX) * (GcpList[k].GroundY - GcpList[i].GroundY)
                                               - (GcpList[j].GroundY - GcpList[i].GroundY) * (GcpList[k].GroundX - GcpList[i].GroundX));
                        if (pxArea > 1.0 && gxArea > 1e-10)
                        {
                            hasNonCollinear = true;
                            break;
                        }
                    }
                }
            }
            if (!hasNonCollinear)
            {
                MessageBox.Show(
                    "The Ground Control Points are collinear (all lie on a straight line in pixel or map space).\n\n" +
                    "Please spread at least 3 GCPs across different corners of the image.",
                    "Transform Not Solvable", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool isGeographicCrs = _selectedCrs == "EPSG:4326"
                || _selectedCrs.Contains("+proj=longlat", StringComparison.OrdinalIgnoreCase)
                || TxtProjection.Text.StartsWith("Geographic", StringComparison.OrdinalIgnoreCase);

            if (!isGeographicCrs && GcpList.All(g => Math.Abs(g.GroundX) <= 180 && Math.Abs(g.GroundY) <= 90))
            {
                var ans = MessageBox.Show(
                    $"Your GCP Projection is set to {_selectedCrs}, but all entered coordinates look like Geographic Latitude/Longitude degrees.\n\n" +
                    "Switch GCP Projection to Geographic (EPSG:4326) before rectifying?",
                    "Projection Mismatch", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (ans == MessageBoxResult.Cancel) return;
                if (ans == MessageBoxResult.Yes)
                {
                    _selectedCrs = "EPSG:4326";
                    TxtProjection.Text = "Geographic (Latitude/Longitude) / WGS84 / arc deg";
                }
            }

            string defaultDir = !string.IsNullOrEmpty(_outputPath)
                ? (Path.GetDirectoryName(_outputPath) ?? Path.GetDirectoryName(_imagePath) ?? string.Empty)
                : (Path.GetDirectoryName(_imagePath) ?? string.Empty);
            string defaultName = Path.GetFileNameWithoutExtension(_imagePath) + "_georef.tif";

            var saveDlg = new SaveFileDialog
            {
                Title = "Save Georeferenced Raster",
                InitialDirectory = defaultDir,
                FileName = defaultName,
                DefaultExt = ".tif",
                Filter = "GeoTIFF (*.tif;*.tiff)|*.tif;*.tiff|JPEG (*.jpg;*.jpeg)|*.jpg;*.jpeg|PNG (*.png)|*.png|WebP (*.webp)|*.webp|BMP (*.bmp)|*.bmp"
            };
            if (saveDlg.ShowDialog() != true) return;

            string outputPath = saveDlg.FileName;
            _outputPath = outputPath;

            var gcpsArray = GcpList.Select(g => new
            {
                name = g.Name,
                pixel_x = g.PixelX,
                pixel_y = g.PixelY,
                ground_x = g.GroundX,
                ground_y = g.GroundY
            }).ToArray();

            var optionsObj = new
            {
                gcps = gcpsArray,
                crs = _selectedCrs,
                transform_method = _selectedMethod,
                resample_alg = _selectedResample,
                boundary_file = (string?)null,
                crop_to_cutline = false,
                crop_to_neatline = MenuCropNeatline.IsChecked == true
            };

            ProgressRectify.Visibility = Visibility.Visible;
            ProgressRectify.Value = 5;
            TxtStatus.Text = "Rectifying image with GDAL...";

            try
            {
                var result = await PythonPipelineService.ExecuteTaskAsync(
                    task: "toposheet_georeference",
                    inputFile: _imagePath,
                    outputFile: outputPath,
                    param1: null,
                    param2: JsonSerializer.Serialize(optionsObj),
                    onProgress: (pct, msg) => Dispatcher.Invoke(() =>
                    {
                        ProgressRectify.Value = pct;
                        TxtStatus.Text = $"{msg} ({pct}%)";
                    })
                );

                ProgressRectify.Visibility = Visibility.Collapsed;

                string finalOutPath = !string.IsNullOrEmpty(result.OutputFilePath) ? result.OutputFilePath : outputPath;
                if (result.Success && File.Exists(finalOutPath))
                {
                    TxtStatus.Text = $"Rectification complete: {Path.GetFileName(finalOutPath)}";

                    if (MenuAddToMap.IsChecked == true && _main != null)
                    {
                        await _main.LoadRasterFile(finalOutPath);
                        _main.Activate();
                    }

                    if (closeOnSuccess)
                    {
                        Close();
                    }
                    else
                    {
                        MessageBox.Show(
                            $"Image rectified successfully!\n\n• Output: {finalOutPath}\n• CRS: {_selectedCrs}\n• GCPs: {GcpList.Count}",
                            "Image Rectifier", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                else
                {
                    string errMsg = !string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? result.ErrorMessage
                        : (!string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardError : "Unknown error (check output path).");
                    TxtStatus.Text = $"Rectification failed: {errMsg}";
                    MessageBox.Show($"Georeferencing failed:\n{errMsg}", "Image Rectifier Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                ProgressRectify.Visibility = Visibility.Collapsed;
                TxtStatus.Text = $"Error: {ex.Message}";
                MessageBox.Show($"Error: {ex.Message}", "Image Rectifier Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
