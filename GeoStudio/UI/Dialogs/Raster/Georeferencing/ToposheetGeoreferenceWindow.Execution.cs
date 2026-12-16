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

            string ext = Path.GetExtension(_imagePath);
            if (string.IsNullOrEmpty(ext)) ext = ".tif";
            string outputPath = _outputPath ?? Path.Combine(
                Path.GetDirectoryName(_imagePath) ?? string.Empty,
                Path.GetFileNameWithoutExtension(_imagePath) + $"_georef{ext}");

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
                crop_to_neatline = MenuCropNeatline.IsChecked == true,
                generate_gms = MenuGenerateGms.IsChecked == true,
                run_global_mapper = false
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

        private void BtnExportGmsOnly_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_imagePath) || GcpList.Count < 3)
            {
                MessageBox.Show("Please load an image and provide at least 3 GCPs.", "Global Mapper Export", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string ext = Path.GetExtension(_imagePath);
            if (string.IsNullOrEmpty(ext)) ext = ".tif";
            string outputPath = _outputPath ?? Path.Combine(
                Path.GetDirectoryName(_imagePath) ?? string.Empty,
                Path.GetFileNameWithoutExtension(_imagePath) + $"_georef{ext}");

            var dlg = new SaveFileDialog
            {
                Title = "Export Global Mapper Script (.gms)",
                Filter = "Global Mapper Script (*.gms)|*.gms",
                FileName = Path.GetFileNameWithoutExtension(outputPath) + "_global_mapper.gms"
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    var gms = new StringBuilder()
                        .AppendLine("GLOBAL_MAPPER_SCRIPT VERSION=\"1.00\"")
                        .AppendLine("UNLOAD_ALL\n");

                    if (_selectedCrs.Contains("4326") || _selectedCrs.Contains("WGS84"))
                    {
                        gms.AppendLine("DEFINE_PROJ PROJ_NAME=\"GEO_WGS84\"\nPROJECTION GEOGRAPHIC\nDATUM WGS84\nZUNITS METERS\nEND_DEFINE_PROJ");
                        gms.AppendLine("LOAD_PROJECTION PROJ_NAME=\"GEO_WGS84\"\n");
                    }
                    else
                    {
                        gms.AppendLine($"LOAD_PROJECTION EPSG=\"{_selectedCrs}\"\n");
                    }

                    gms.AppendLine($"IMPORT FILENAME=\"{_imagePath}\" \\")
                       .AppendLine("    RECTIFY=\"AFFINE\" \\");
                    for (int i = 0; i < GcpList.Count; i++)
                    {
                        var p = GcpList[i];
                        string cont = i < GcpList.Count - 1 ? " \\" : "";
                        gms.AppendLine($"    GCP=\"{p.Name}, {p.PixelX:F0}, {p.PixelY:F0}, {p.GroundX:F6}, {p.GroundY:F6}\"{cont}");
                    }
                    gms.AppendLine();

                    gms.AppendLine($"EXPORT_RASTER FILENAME=\"{outputPath}\" \\")
                       .AppendLine("    TYPE=\"GEOTIFF\" \\")
                       .AppendLine("    COMPRESSION=\"DEFLATE\" \\")
                       .AppendLine("    GEN_WORLD_FILE=YES \\")
                       .AppendLine("    GEN_PRJ_FILE=YES \\")
                       .AppendLine("    INC_OVERVIEW_LAYERS=YES\n");

                    File.WriteAllText(dlg.FileName, gms.ToString());
                    TxtStatus.Text = $"Global Mapper script saved: {Path.GetFileName(dlg.FileName)}";
                    MessageBox.Show($"Global Mapper Script exported:\n{dlg.FileName}", "Exported", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Export error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }
}
