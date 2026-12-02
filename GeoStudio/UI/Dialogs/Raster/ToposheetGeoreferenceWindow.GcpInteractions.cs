using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using GeoStudio.Python;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class ToposheetGeoreferenceWindow
    {
        private static string DdToDms(double val, bool isLat)
        {
            string dir = isLat ? (val >= 0 ? "N" : "S") : (val >= 0 ? "E" : "W");
            double absVal = Math.Abs(val);
            int deg = (int)absVal;
            double rem = (absVal - deg) * 60.0;
            int min = (int)rem;
            return $"{deg:00}° {min:02}' {Math.Round((rem - min) * 60.0, 2):05.2f}\" {dir}";
        }

        private static double ParseDmsOrDd(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return 0.0;
            string s = input.Trim();
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double dd)) return dd;

            bool isNeg = s.IndexOf('S', StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf('W', StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (char c in new[] { '°', 'd', 'D', '\'', 'm', 'M', '"', 's', 'S', 'N', 'E', 'W' }) s = s.Replace(c, ' ');
            var parts = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length == 1 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double p0))
                return isNeg ? -p0 : p0;
            if (parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double m))
                return isNeg ? -(d + m / 60.0) : (d + m / 60.0);
            if (parts.Length >= 3 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double deg) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double min) && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec))
                return isNeg ? -(deg + min / 60.0 + sec / 3600.0) : (deg + min / 60.0 + sec / 3600.0);

            return 0.0;
        }

        private void BtnAddPoint_Click(object sender, RoutedEventArgs e)
        {
            double.TryParse(TxtPixelX.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double px);
            double.TryParse(TxtPixelY.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double py);
            double gx = ParseDmsOrDd(TxtGroundX.Text);
            double gy = ParseDmsOrDd(TxtGroundY.Text);

            var dupPixel = GcpList.FirstOrDefault(g => Math.Abs(g.PixelX - px) < 2.0 && Math.Abs(g.PixelY - py) < 2.0);
            if (dupPixel != null)
            {
                MessageBox.Show(
                    $"A GCP ({dupPixel.Name}) already exists at Pixel ({px:F1}, {py:F1}).\n\n" +
                    "Please click a different location in Zoomed View before adding a new point, or click 'Update Selected Point' to edit the existing point.",
                    "Duplicate Pixel Coordinate", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var dupGround = GcpList.FirstOrDefault(g => Math.Abs(g.GroundX - gx) < 1e-7 && Math.Abs(g.GroundY - gy) < 1e-7);
            if (dupGround != null)
            {
                MessageBox.Show(
                    $"A GCP ({dupGround.Name}) already uses the same map coordinates ({gx:F6}, {gy:F6}).\n\n" +
                    "Please enter unique coordinates for each control point.",
                    "Duplicate Map Coordinate", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string name = $"Point {GcpList.Count + 1}";
            var item = new GcpPointItem
            {
                Name = name,
                PixelX = px,
                PixelY = py,
                ProjectedX = gx,
                ProjectedY = gy,
                GroundX = gx,
                GroundY = gy,
                DmsLon = DdToDms(gx, false),
                DmsLat = DdToDms(gy, true),
                Error = "n/a"
            };
            GcpList.Add(item);
            GridGcps.SelectedItem = item;
            RenderZoomedView();
            TxtStatus.Text = $"Added {name}: Pixel ({px:F1}, {py:F1}) -> ({gx:F6}, {gy:F6}). Total GCPs: {GcpList.Count}";
        }

        private void BtnUpdatePoint_Click(object sender, RoutedEventArgs e)
        {
            if (GridGcps.SelectedItem is not GcpPointItem item)
            {
                MessageBox.Show("Select a GCP row in the table first to update it.", "Update GCP", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            double.TryParse(TxtPixelX.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double px);
            double.TryParse(TxtPixelY.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double py);
            double gx = ParseDmsOrDd(TxtGroundX.Text);
            double gy = ParseDmsOrDd(TxtGroundY.Text);

            item.PixelX = px;
            item.PixelY = py;
            item.ProjectedX = gx;
            item.ProjectedY = gy;
            item.GroundX = gx;
            item.GroundY = gy;
            item.DmsLon = DdToDms(gx, false);
            item.DmsLat = DdToDms(gy, true);

            RecomputeGcpErrors();
            RenderZoomedView();
            RenderEntireOverlay();
            TxtStatus.Text = $"Updated {item.Name}: Pixel ({px:F1}, {py:F1}) -> ({gx:F6}, {gy:F6}).";
        }

        private void GridGcps_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GridGcps.SelectedItem is GcpPointItem item)
            {
                TxtPixelX.Text = item.PixelX.ToString("F1", CultureInfo.InvariantCulture);
                TxtPixelY.Text = item.PixelY.ToString("F1", CultureInfo.InvariantCulture);
                TxtGroundX.Text = item.GroundX.ToString("F6", CultureInfo.InvariantCulture);
                TxtGroundY.Text = item.GroundY.ToString("F6", CultureInfo.InvariantCulture);
            }
        }

        private void GridGcps_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (GridGcps.SelectedItem is GcpPointItem item)
            {
                _focusPx = item.PixelX;
                _focusPy = item.PixelY;
                RenderZoomedView();
                RenderEntireOverlay();
                TxtStatus.Text = $"Centered on {item.Name} at Pixel ({item.PixelX:F1}, {item.PixelY:F1}).";
            }
        }

        private void BtnDeleteGcp_Click(object sender, RoutedEventArgs e)
        {
            if (GridGcps.SelectedItem is GcpPointItem item)
            {
                GcpList.Remove(item);
                RenderZoomedView();
                TxtStatus.Text = $"Removed {item.Name}. Remaining GCPs: {GcpList.Count}";
            }
        }

        private void BtnShiftAll_Click(object sender, RoutedEventArgs e)
        {
            if (GcpList.Count == 0) return;

            var dlg = new Window
            {
                Title = "Shift All GCPs",
                Width = 320, Height = 190,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this, ResizeMode = ResizeMode.NoResize,
                Background = new SolidColorBrush(Color.FromRgb(240, 240, 240))
            };
            var grid = new Grid { Margin = new Thickness(14) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lblDx = new TextBlock { Text = "Shift X / Lon (+=East):", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 8) };
            var txtDx = new TextBox { Height = 24, Text = "0", Margin = new Thickness(0, 0, 0, 8) };
            var lblDy = new TextBlock { Text = "Shift Y / Lat (+=North):", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 12) };
            var txtDy = new TextBox { Height = 24, Text = "0", Margin = new Thickness(0, 0, 0, 12) };
            Grid.SetRow(lblDx, 0); Grid.SetColumn(lblDx, 0);
            Grid.SetRow(txtDx, 0); Grid.SetColumn(txtDx, 1);
            Grid.SetRow(lblDy, 1); Grid.SetColumn(lblDy, 0);
            Grid.SetRow(txtDy, 1); Grid.SetColumn(txtDy, 1);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "OK", Width = 70, Height = 26, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Cancel", Width = 70, Height = 26, IsCancel = true };
            ok.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
            btns.Children.Add(ok); btns.Children.Add(cancel);
            Grid.SetRow(btns, 2); Grid.SetColumnSpan(btns, 2);

            grid.Children.Add(lblDx); grid.Children.Add(txtDx);
            grid.Children.Add(lblDy); grid.Children.Add(txtDy);
            grid.Children.Add(btns);
            dlg.Content = grid;

            if (dlg.ShowDialog() == true)
            {
                double.TryParse(txtDx.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double dx);
                double.TryParse(txtDy.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double dy);
                foreach (var g in GcpList)
                {
                    g.GroundX += dx;
                    g.GroundY += dy;
                    g.ProjectedX += dx;
                    g.ProjectedY += dy;
                    g.DmsLon = DdToDms(g.GroundX, false);
                    g.DmsLat = DdToDms(g.GroundY, true);
                }
                RecomputeGcpErrors();
                TxtStatus.Text = $"Shifted {GcpList.Count} GCPs by ({dx}, {dy}).";
            }
        }

        private void RecomputeGcpErrors()
        {
            int n = GcpList.Count;
            if (n < 3)
            {
                foreach (var g in GcpList) g.Error = "n/a";
                return;
            }
            if (n == 3)
            {
                foreach (var g in GcpList) g.Error = "0.00 px";
                return;
            }

            // Fit affine: px = a0 + a1*gx + a2*gy, py = b0 + b1*gx + b2*gy via 3x3 normal equations
            double[,] ata = new double[3, 3];
            double[] atbx = new double[3];
            double[] atby = new double[3];

            foreach (var g in GcpList)
            {
                double[] row = { 1.0, g.GroundX, g.GroundY };
                for (int i = 0; i < 3; i++)
                {
                    atbx[i] += row[i] * g.PixelX;
                    atby[i] += row[i] * g.PixelY;
                    for (int j = 0; j < 3; j++)
                        ata[i, j] += row[i] * row[j];
                }
            }

            if (Solve3x3(ata, atbx, out double[] cx) && Solve3x3((double[,])ata.Clone(), atby, out double[] cy))
            {
                foreach (var g in GcpList)
                {
                    double predX = cx[0] + cx[1] * g.GroundX + cx[2] * g.GroundY;
                    double predY = cy[0] + cy[1] * g.GroundX + cy[2] * g.GroundY;
                    double err = Math.Sqrt(Math.Pow(predX - g.PixelX, 2) + Math.Pow(predY - g.PixelY, 2));
                    g.Error = $"{err:F2} px";
                }
            }
        }

        private static bool Solve3x3(double[,] a, double[] b, out double[] x)
        {
            x = new double[3];
            double[,] m = (double[,])a.Clone();
            double[] rhs = (double[])b.Clone();

            for (int col = 0; col < 3; col++)
            {
                int pivot = col;
                for (int row = col + 1; row < 3; row++)
                    if (Math.Abs(m[row, col]) > Math.Abs(m[pivot, col])) pivot = row;
                if (Math.Abs(m[pivot, col]) < 1e-12) return false;

                for (int k = col; k < 3; k++) (m[col, k], m[pivot, k]) = (m[pivot, k], m[col, k]);
                (rhs[col], rhs[pivot]) = (rhs[pivot], rhs[col]);

                double div = m[col, col];
                for (int k = col; k < 3; k++) m[col, k] /= div;
                rhs[col] /= div;

                for (int row = 0; row < 3; row++)
                {
                    if (row == col) continue;
                    double factor = m[row, col];
                    for (int k = col; k < 3; k++) m[row, k] -= factor * m[col, k];
                    rhs[row] -= factor * rhs[col];
                }
            }
            x = rhs;
            return true;
        }

        private async void MenuSoiCalculator_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Window
            {
                Title = "SOI Toposheet Grid Calculator",
                Width = 420, Height = 190,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this, ResizeMode = ResizeMode.NoResize,
                Background = new SolidColorBrush(Color.FromRgb(240, 240, 240))
            };
            var sp = new StackPanel { Margin = new Thickness(14) };
            sp.Children.Add(new TextBlock { Text = "Enter Survey of India (SOI) Sheet No. (e.g. 45D/10):", Margin = new Thickness(0, 0, 0, 6) });
            var txtSheet = new TextBox { Height = 26, Text = "45D/10", Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(txtSheet);
            var chk16 = new CheckBox { Content = "Populate 16 internal 5' grid ticks (otherwise 4 corners)", IsChecked = false, Margin = new Thickness(0, 0, 0, 12) };
            sp.Children.Add(chk16);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "Calculate & Apply", Width = 120, Height = 26, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Cancel", Width = 75, Height = 26, IsCancel = true };
            ok.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
            btns.Children.Add(ok); btns.Children.Add(cancel);
            sp.Children.Add(btns);
            dlg.Content = sp;

            if (dlg.ShowDialog() != true) return;
            string sheetCode = txtSheet.Text.Trim();
            if (string.IsNullOrEmpty(sheetCode)) return;

            try
            {
                TxtStatus.Text = $"Calculating SOI grid for {sheetCode}...";
                var result = await PythonPipelineService.ExecuteTaskAsync(task: "soi_calc", param1: sheetCode);
                if (!result.Success || string.IsNullOrEmpty(result.OutputData))
                {
                    MessageBox.Show($"Could not compute SOI bounds:\n{result.ErrorMessage}", "SOI Calculator", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                using var doc = JsonDocument.Parse(result.OutputData);
                _lastCalculatedBounds = doc.RootElement.Clone();
                var root = _lastCalculatedBounds.Value;

                double w = _imgWidth > 0 ? _imgWidth : 5000;
                double h = _imgHeight > 0 ? _imgHeight : 5000;
                double xMargin = Math.Round(w * 0.05), yMargin = Math.Round(h * 0.05);

                GcpList.Clear();
                if (chk16.IsChecked == true && root.TryGetProperty("grid_ticks", out var ticks) && ticks.GetArrayLength() > 0)
                {
                    double innerW = w - 2 * xMargin, innerH = h - 2 * yMargin;
                    for (int i = 0; i < ticks.GetArrayLength(); i++)
                    {
                        var t = ticks[i];
                        double px = Math.Round(xMargin + (i / 4) * (innerW / 3.0));
                        double py = Math.Round(yMargin + (3 - (i % 4)) * (innerH / 3.0));
                        double lon = t.GetProperty("lon").GetDouble();
                        double lat = t.GetProperty("lat").GetDouble();
                        GcpList.Add(new GcpPointItem
                        {
                            Name = t.GetProperty("name").GetString() ?? $"GCP_{i + 1}",
                            PixelX = px, PixelY = py,
                            ProjectedX = lon, ProjectedY = lat,
                            GroundX = lon, GroundY = lat,
                            DmsLon = t.GetProperty("dms_lon").GetString() ?? "",
                            DmsLat = t.GetProperty("dms_lat").GetString() ?? ""
                        });
                    }
                }
                else
                {
                    double minLon = root.GetProperty("min_lon").GetDouble();
                    double maxLon = root.GetProperty("max_lon").GetDouble();
                    double minLat = root.GetProperty("min_lat").GetDouble();
                    double maxLat = root.GetProperty("max_lat").GetDouble();

                    GcpList.Add(new GcpPointItem { Name = "Corner_NW", PixelX = xMargin, PixelY = yMargin, ProjectedX = minLon, ProjectedY = maxLat, GroundX = minLon, GroundY = maxLat, DmsLon = DdToDms(minLon, false), DmsLat = DdToDms(maxLat, true) });
                    GcpList.Add(new GcpPointItem { Name = "Corner_NE", PixelX = w - xMargin, PixelY = yMargin, ProjectedX = maxLon, ProjectedY = maxLat, GroundX = maxLon, GroundY = maxLat, DmsLon = DdToDms(maxLon, false), DmsLat = DdToDms(maxLat, true) });
                    GcpList.Add(new GcpPointItem { Name = "Corner_SE", PixelX = w - xMargin, PixelY = h - yMargin, ProjectedX = maxLon, ProjectedY = minLat, GroundX = maxLon, GroundY = minLat, DmsLon = DdToDms(maxLon, false), DmsLat = DdToDms(minLat, true) });
                    GcpList.Add(new GcpPointItem { Name = "Corner_SW", PixelX = xMargin, PixelY = h - yMargin, ProjectedX = minLon, ProjectedY = minLat, GroundX = minLon, GroundY = minLat, DmsLon = DdToDms(minLon, false), DmsLat = DdToDms(minLat, true) });
                }

                RenderZoomedView();
                TxtStatus.Text = $"Populated {GcpList.Count} GCPs for SOI Sheet {sheetCode}.";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error: {ex.Message}", "SOI Calculator", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnLoadGcpCsv_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Title = "Load GCP CSV", Filter = "CSV Points (*.csv;*.points)|*.csv;*.points|All Files (*.*)|*.*" };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    GcpList.Clear();
                    foreach (var line in File.ReadAllLines(dlg.FileName))
                    {
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#") || line.StartsWith("Name")) continue;
                        var parts = line.Split(new[] { ',', '\t', ';' });
                        if (parts.Length >= 5)
                        {
                            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double px);
                            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double py);
                            double lon = ParseDmsOrDd(parts[3]), lat = ParseDmsOrDd(parts[4]);
                            GcpList.Add(new GcpPointItem
                            {
                                Name = parts[0].Trim(), PixelX = px, PixelY = py,
                                ProjectedX = lon, ProjectedY = lat,
                                GroundX = lon, GroundY = lat,
                                DmsLon = DdToDms(lon, false), DmsLat = DdToDms(lat, true)
                            });
                        }
                    }
                    RenderZoomedView();
                    TxtStatus.Text = $"Loaded {GcpList.Count} GCPs from {Path.GetFileName(dlg.FileName)}.";
                }
                catch (Exception ex) { MessageBox.Show($"Load Error: {ex.Message}"); }
            }
        }

        private void BtnSaveGcpCsv_Click(object sender, RoutedEventArgs e)
        {
            if (GcpList.Count == 0) return;
            var dlg = new SaveFileDialog { Title = "Save GCP CSV", Filter = "CSV (*.csv)|*.csv", FileName = "toposheet_gcps.csv" };
            if (dlg.ShowDialog() == true)
            {
                var sb = new StringBuilder().AppendLine("Name,PixelX,PixelY,GroundX,GroundY,DmsLon,DmsLat");
                foreach (var g in GcpList) sb.AppendLine($"{g.Name},{g.PixelX},{g.PixelY},{g.GroundX:F6},{g.GroundY:F6},\"{g.DmsLon}\",\"{g.DmsLat}\"");
                File.WriteAllText(dlg.FileName, sb.ToString());
                TxtStatus.Text = $"Saved {GcpList.Count} GCPs to {Path.GetFileName(dlg.FileName)}.";
            }
        }
    }
}
