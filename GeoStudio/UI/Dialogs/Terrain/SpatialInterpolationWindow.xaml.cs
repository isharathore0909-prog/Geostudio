using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.Python;
using OSGeo.OGR;

namespace GeoStudio.UI.Dialogs
{
    public partial class SpatialInterpolationWindow : Window
    {
        private static readonly HashSet<string> RasterExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".tif", ".tiff", ".dem", ".vrt", ".img", ".ecw", ".jp2"
        };

        private static readonly HashSet<string> TabularExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".csv", ".txt", ".xlsx", ".xls"
        };

        private readonly MainWindow _main;

        public SpatialInterpolationWindow(MainWindow main)
        {
            InitializeComponent();
            _main = main;
            Owner = main;
            ShowInTaskbar = false;

            PickerInput.Populate(_main.Layers, l => l.Type == LayerType.Vector);
            RefreshFieldsForSelectedInput();
            UpdateDefaultOutputPath();
        }

        private void PickerInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RefreshFieldsForSelectedInput();
            UpdateDefaultOutputPath();
        }

        private void UpdateDefaultOutputPath()
        {
            string? inputPath = PickerInput.SelectedPath;
            string methodTag = GetSelectedTag(ComboMethod, "ordinary_kriging");
            PickerOutput.SetAutoPath(inputPath, $"_{methodTag}.tif");
        }

        private void ComboMethod_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PanelKrigingParams == null || PanelIdwParams == null) return;

            string method = GetSelectedTag(ComboMethod, "ordinary_kriging");
            bool isKriging = method is "ordinary_kriging" or "universal_kriging" or "simple_kriging";
            PanelKrigingParams.Visibility = isKriging ? Visibility.Visible : Visibility.Collapsed;
            PanelIdwParams.Visibility = method == "idw" ? Visibility.Visible : Visibility.Collapsed;
            ChkOutputVariance.IsEnabled = isKriging;

            UpdateDefaultOutputPath();
        }

        private void ChkAutoVariogram_Changed(object sender, RoutedEventArgs e)
        {
            if (GridManualVariogram == null) return;
            GridManualVariogram.IsEnabled = ChkAutoVariogram.IsChecked != true;
        }

        private static string GetSelectedTag(ComboBox combo, string fallback)
        {
            return (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;
        }

        private async void RefreshFieldsForSelectedInput()
        {
            string? path = PickerInput.SelectedPath;
            ComboXField.Items.Clear();
            ComboYField.Items.Clear();
            ComboZField.Items.Clear();

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                PanelTabularFields.Visibility = Visibility.Collapsed;
                return;
            }

            string ext = Path.GetExtension(path);
            if (RasterExtensions.Contains(ext))
            {
                PanelTabularFields.Visibility = Visibility.Collapsed;
                MessageBox.Show(
                    "Raster / TIFF files are not supported as interpolation inputs.\nPlease select a CSV, Excel (XLSX), or Vector point dataset (SHP, GPKG, GeoJSON, GeoParquet).",
                    "Unsupported Input Format",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            bool isTabular = TabularExtensions.Contains(ext);
            PanelTabularFields.Visibility = isTabular ? Visibility.Visible : Visibility.Collapsed;

            var columns = await Task.Run(() => InspectColumns(path, ext));
            foreach (var col in columns)
            {
                ComboZField.Items.Add(col);
                if (isTabular)
                {
                    ComboXField.Items.Add(col);
                    ComboYField.Items.Add(col);
                }
            }

            if (isTabular)
            {
                SelectMatchingColumn(ComboXField, new[] { "longitude", "lon", "lng", "x", "easting", "coord_x" });
                SelectMatchingColumn(ComboYField, new[] { "latitude", "lat", "y", "northing", "coord_y" });
            }

            SelectZColumn(columns, new[] { ComboXField.SelectedItem as string, ComboYField.SelectedItem as string });
        }

        private static void SelectMatchingColumn(ComboBox combo, string[] candidates)
        {
            foreach (var candidate in candidates)
            {
                foreach (var item in combo.Items)
                {
                    if (item is string name && string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        combo.SelectedItem = item;
                        return;
                    }
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private void SelectZColumn(List<string> columns, string?[] exclude)
        {
            var zCandidates = new[] { "water_level", "value", "z", "elev", "elevation", "depth", "level", "rain", "rainfall", "temp" };
            foreach (var c in zCandidates)
            {
                var match = columns.FirstOrDefault(col => string.Equals(col, c, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    ComboZField.SelectedItem = match;
                    return;
                }
            }

            var firstNonCoord = columns.FirstOrDefault(col => !exclude.Contains(col, StringComparer.OrdinalIgnoreCase));
            if (firstNonCoord != null)
                ComboZField.SelectedItem = firstNonCoord;
            else if (ComboZField.Items.Count > 0)
                ComboZField.SelectedIndex = 0;
        }

        private static List<string> InspectColumns(string path, string ext)
        {
            var cols = new List<string>();
            try
            {
                if (ext.Equals(".csv", StringComparison.OrdinalIgnoreCase) || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase))
                {
                    using var reader = new StreamReader(path);
                    string? header = reader.ReadLine();
                    if (!string.IsNullOrWhiteSpace(header))
                    {
                        foreach (var raw in ParseCsvLine(header))
                        {
                            string clean = raw.Trim().Trim('\uFEFF');
                            if (!string.IsNullOrEmpty(clean)) cols.Add(clean);
                        }
                    }
                    return cols;
                }

                if (!ext.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".xls", StringComparison.OrdinalIgnoreCase))
                {
                    using var ds = Ogr.Open(path, 0);
                    if (ds != null && ds.GetLayerCount() > 0)
                    {
                        using var lyr = ds.GetLayerByIndex(0);
                        using var defn = lyr.GetLayerDefn();
                        for (int i = 0; i < defn.GetFieldCount(); i++)
                        {
                            using var fdef = defn.GetFieldDefn(i);
                            cols.Add(fdef.GetName());
                        }
                        if (cols.Count > 0) return cols;
                    }
                }

                // Fallback for Excel (.xlsx/.xls) or GeoParquet when OGR driver isn't available
                cols.AddRange(InspectColumnsViaPython(path, ext));
            }
            catch
            {
                // Keep UI responsive even if file inspection fails
            }
            return cols;
        }

        private static List<string> InspectColumnsViaPython(string path, string ext)
        {
            var cols = new List<string>();
            string pyExe = PythonPipelineService.ResolvePythonExecutable();
            string code = ext is ".xlsx" or ".xls"
                ? "import sys,json,pandas as pd; df=pd.read_excel(sys.argv[1],nrows=1); print(json.dumps(list(df.columns)))"
                : "import sys,json,geopandas as gpd; gdf=gpd.read_parquet(sys.argv[1]); print(json.dumps([c for c in gdf.columns if c!='geometry']))";

            var psi = new ProcessStartInfo
            {
                FileName = pyExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? "cmd.exe" : pyExe,
                Arguments = pyExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                    ? $"/c \"\"{pyExe}\" -c \"{code}\" \"{path}\"\""
                    : $"-c \"{code}\" \"{path}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return cols;
            string stdout = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(8000);
            if (proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                var line = stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                if (!string.IsNullOrEmpty(line))
                {
                    var parsed = JsonSerializer.Deserialize<List<string>>(line);
                    if (parsed != null) cols.AddRange(parsed);
                }
            }
            return cols;
        }

        private static IEnumerable<string> ParseCsvLine(string line)
        {
            var sb = new StringBuilder();
            bool inQuotes = false;
            foreach (char ch in line)
            {
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (ch == ',' && !inQuotes)
                {
                    yield return sb.ToString();
                    sb.Clear();
                }
                else
                {
                    sb.Append(ch);
                }
            }
            yield return sb.ToString();
        }

        private async void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            string? inputPath = PickerInput.SelectedPath;
            if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            {
                MessageBox.Show("Please select a valid CSV, Excel, or Vector point dataset.", "Spatial Interpolation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string ext = Path.GetExtension(inputPath);
            if (RasterExtensions.Contains(ext))
            {
                MessageBox.Show("TIFF / raster files are not accepted here. Select a CSV, Excel, or Vector point file.", "Spatial Interpolation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string zField = ComboZField.Text.Trim();
            if (string.IsNullOrEmpty(zField))
            {
                MessageBox.Show("Please select or enter the numeric Value (Z) attribute field.", "Spatial Interpolation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool isTabular = TabularExtensions.Contains(ext);
            string xField = ComboXField.Text.Trim();
            string yField = ComboYField.Text.Trim();
            if (isTabular && (string.IsNullOrEmpty(xField) || string.IsNullOrEmpty(yField)))
            {
                MessageBox.Show("Please select both X/Longitude and Y/Latitude columns for tabular input.", "Spatial Interpolation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputPath = PickerOutput.PathText;
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                MessageBox.Show("Please specify a valid output GeoTIFF file path.", "Spatial Interpolation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string method = GetSelectedTag(ComboMethod, "ordinary_kriging");
            string variogramModel = GetSelectedTag(ComboVariogramModel, "spherical");
            bool autoVar = ChkAutoVariogram.IsChecked == true;

            double.TryParse(TxtCellSize.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double cellSize);
            int.TryParse(method == "idw" ? TxtIdwNeighbors.Text.Trim() : TxtMaxNeighbors.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxNeighbors);
            if (maxNeighbors <= 0) maxNeighbors = 24;

            double.TryParse(TxtIdwPower.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double idwPower);
            if (idwPower <= 0) idwPower = 2.0;

            double.TryParse(TxtNugget.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double nugget);
            double.TryParse(TxtSill.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double sill);
            double.TryParse(TxtRange.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double vrange);

            var payload = new Dictionary<string, object?>
            {
                ["x_field"] = xField,
                ["y_field"] = yField,
                ["z_field"] = zField,
                ["input_crs"] = ComboInputCrs.Text.Trim(),
                ["variogram_model"] = variogramModel,
                ["auto_variogram"] = autoVar,
                ["nugget"] = nugget,
                ["sill"] = sill,
                ["range"] = vrange,
                ["max_neighbors"] = maxNeighbors,
                ["idw_power"] = idwPower,
                ["cell_size"] = cellSize,
                ["output_variance"] = ChkOutputVariance.IsChecked == true,
                ["output_contours"] = ChkOutputContours.IsChecked == true,
                ["output_cv_points"] = ChkOutputCvPoints.IsChecked == true
            };

            string json = JsonSerializer.Serialize(payload);
            string b64Param = "b64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

            ActionBar.IsBusy = true;
            ActionBar.Progress = 5;
            ActionBar.StatusText = $"Running {method.Replace('_', ' ')} interpolation...";

            try
            {
                var result = await PythonPipelineService.ExecuteTaskAsync(
                    task: "spatial_interpolation",
                    inputFile: inputPath,
                    outputFile: outputPath,
                    mode: method,
                    param1: b64Param,
                    onProgress: (pct, msg) =>
                    {
                        Dispatcher.Invoke(() =>
                        {
                            ActionBar.Progress = pct;
                            ActionBar.StatusText = msg;
                        });
                    });

                ActionBar.IsBusy = false;

                if (result.Success && !string.IsNullOrEmpty(result.OutputFilePath) && File.Exists(result.OutputFilePath))
                {
                    ActionBar.Progress = 100;
                    ActionBar.StatusText = $"✓ Interpolation complete: {Path.GetFileName(result.OutputFilePath)}";
                    ActionBar.ActionText = "📈 Re-run";
                    ActionBar.CancelText = "Close";

                    await _main.LoadRasterFile(result.OutputFilePath);

                    if (!string.IsNullOrEmpty(result.OutputData))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(result.OutputData);
                            if (doc.RootElement.TryGetProperty("contour_file", out var cf) &&
                                cf.ValueKind == JsonValueKind.String &&
                                File.Exists(cf.GetString()))
                            {
                                _main.LoadVectorFile(cf.GetString()!, customColor: "#0F766E", isContour: true, zoomTo: false);
                            }
                        }
                        catch { }
                    }

                    Activate();
                }
                else
                {
                    ActionBar.StatusText = $"Interpolation failed: {result.ErrorMessage}";
                    MessageBox.Show($"Spatial interpolation failed:\n{result.ErrorMessage}", "Interpolation Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                ActionBar.IsBusy = false;
                ActionBar.StatusText = $"Error: {ex.Message}";
                MessageBox.Show($"Unexpected error: {ex.Message}", "Interpolation Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
