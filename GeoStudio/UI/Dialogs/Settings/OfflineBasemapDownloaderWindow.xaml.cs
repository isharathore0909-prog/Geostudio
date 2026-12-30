using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Services;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Settings
{
    public partial class OfflineBasemapDownloaderWindow : Window
    {
        private readonly Func<Task<double[]?>>? _getViewportExtent4326;
        private CancellationTokenSource? _cts;

        private sealed class SavedRegionItem
        {
            public string FolderPath { get; init; } = string.Empty;
            public string Display { get; init; } = string.Empty;
            public override string ToString() => Display;
        }

        public OfflineBasemapDownloaderWindow(Func<Task<double[]?>>? getViewportExtent4326 = null)
        {
            _getViewportExtent4326 = getViewportExtent4326;
            InitializeComponent();

            for (int z = 0; z <= 19; z++)
            {
                CmbMinZoom.Items.Add(z);
                CmbMaxZoom.Items.Add(z);
            }
            CmbMinZoom.SelectedItem = 8;
            CmbMaxZoom.SelectedItem = 13;

            TxtMinLat.Text = "26.0";
            TxtMaxLat.Text = "27.0";
            TxtMinLon.Text = "75.0";
            TxtMaxLon.Text = "76.0";

            CmbSourcePreset.SelectedIndex = 0;
            TxtOutputFolder.Text = GeoStudioSettingsService.Current.BasemapCacheDirectory;

            UpdateEstimate();
            RefreshSavedRegions();
        }

        private async void BtnUseViewport_Click(object sender, RoutedEventArgs e)
        {
            if (_getViewportExtent4326 == null)
            {
                MessageBox.Show("Map viewport extent provider is unavailable.", "Offline Basemap",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            double[]? ext = await _getViewportExtent4326();
            if (ext == null || ext.Length < 4)
            {
                MessageBox.Show("Could not read current map viewport extent.", "Offline Basemap",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // [minLon, minLat, maxLon, maxLat]
            TxtMinLon.Text = ext[0].ToString("F5", CultureInfo.InvariantCulture);
            TxtMinLat.Text = ext[1].ToString("F5", CultureInfo.InvariantCulture);
            TxtMaxLon.Text = ext[2].ToString("F5", CultureInfo.InvariantCulture);
            TxtMaxLat.Text = ext[3].ToString("F5", CultureInfo.InvariantCulture);
            UpdateEstimate();
        }

        private void CmbSourcePreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbSourcePreset.SelectedItem is ComboBoxItem cbi && cbi.Tag is string url && !string.IsNullOrEmpty(url))
            {
                TxtTileUrl.Text = url;
            }
        }

        private void BtnBrowseOutput_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFolderDialog
            {
                Title = "Select Offline Basemap Output Folder",
                InitialDirectory = Directory.Exists(TxtOutputFolder.Text)
                    ? TxtOutputFolder.Text
                    : GeoStudioSettingsService.Current.BasemapCacheDirectory
            };
            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            {
                TxtOutputFolder.Text = dlg.FolderName;
                RefreshSavedRegions();
            }
        }

        private void ExtentOrZoom_Changed(object sender, EventArgs e)
        {
            if (IsLoaded)
                UpdateEstimate();
        }

        private bool TryParseInputs(out double minLat, out double maxLat, out double minLon, out double maxLon, out int minZ, out int maxZ)
        {
            minLat = maxLat = minLon = maxLon = 0;
            minZ = maxZ = 0;

            if (!double.TryParse(TxtMinLat.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out minLat) ||
                !double.TryParse(TxtMaxLat.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out maxLat) ||
                !double.TryParse(TxtMinLon.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out minLon) ||
                !double.TryParse(TxtMaxLon.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out maxLon))
                return false;

            if (CmbMinZoom.SelectedItem is not int z1 || CmbMaxZoom.SelectedItem is not int z2)
                return false;

            minLat = Math.Clamp(minLat, -85.0511, 85.0511);
            maxLat = Math.Clamp(maxLat, -85.0511, 85.0511);
            if (minLat > maxLat) (minLat, maxLat) = (maxLat, minLat);
            if (minLon > maxLon) (minLon, maxLon) = (maxLon, minLon);

            minZ = Math.Min(z1, z2);
            maxZ = Math.Max(z1, z2);
            return true;
        }

        private void UpdateEstimate()
        {
            if (!TryParseInputs(out double minLat, out double maxLat, out double minLon, out double maxLon, out int minZ, out int maxZ))
            {
                TxtEstimate.Text = "Estimated Tiles: Invalid coordinates or zoom range";
                return;
            }

            long totalTiles = 0;
            for (int z = minZ; z <= maxZ; z++)
            {
                (int x0, int y1) = LatLonToTile(minLat, minLon, z);
                (int x1, int y0) = LatLonToTile(maxLat, maxLon, z);
                long dx = Math.Max(1, x1 - x0 + 1);
                long dy = Math.Max(1, y1 - y0 + 1);
                totalTiles += dx * dy;
            }

            double estMb = totalTiles * 22.0 / 1024.0; // ~22 KB average tile
            TxtEstimate.Text = $"Estimated Tiles: {totalTiles:N0} (~{estMb:F1} MB)";
        }

        private static (int x, int y) LatLonToTile(double lat, double lon, int zoom)
        {
            int n = 1 << zoom;
            int x = (int)Math.Floor((lon + 180.0) / 360.0 * n);
            double latRad = lat * Math.PI / 180.0;
            int y = (int)Math.Floor((1.0 - Math.Log(Math.Tan(latRad) + 1.0 / Math.Cos(latRad)) / Math.PI) / 2.0 * n);
            return (Math.Clamp(x, 0, n - 1), Math.Clamp(y, 0, n - 1));
        }

        private async void BtnStartDownload_Click(object sender, RoutedEventArgs e)
        {
            if (!TryParseInputs(out double minLat, out double maxLat, out double minLon, out double maxLon, out int minZ, out int maxZ))
            {
                MessageBox.Show("Please enter valid WGS84 bounding box coordinates and zoom levels.", "Invalid Input",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string urlTemplate = TxtTileUrl.Text.Trim();
            if (!urlTemplate.Contains("{z}") || !urlTemplate.Contains("{x}") || !urlTemplate.Contains("{y}"))
            {
                MessageBox.Show("Tile URL template must contain {z}, {x}, and {y}.", "Invalid URL",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var tiles = new List<(int z, int x, int y)>();
            for (int z = minZ; z <= maxZ; z++)
            {
                (int x0, int y1) = LatLonToTile(minLat, minLon, z);
                (int x1, int y0) = LatLonToTile(maxLat, maxLon, z);
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                        tiles.Add((z, x, y));
            }

            if (tiles.Count > 50000)
            {
                if (MessageBox.Show(
                        $"This selection will download {tiles.Count:N0} tiles. Continue?",
                        "Large Download Confirmation",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
            }

            string safeName = string.Join("_", (TxtRegionName.Text.Trim() is { Length: > 0 } rn ? rn : "region")
                .Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
            string regionDir = Path.Combine(TxtOutputFolder.Text.Trim(), safeName);
            Directory.CreateDirectory(regionDir);

            int threads = CmbThreads.SelectedItem is ComboBoxItem tItem && int.TryParse(tItem.Content?.ToString(), out int th) ? th : 2;

            _cts = new CancellationTokenSource();
            BtnStartDownload.IsEnabled = false;
            BtnCancelDownload.IsEnabled = true;
            ProgressDownload.Maximum = Math.Max(1, tiles.Count);
            ProgressDownload.Value = 0;

            int completed = 0;
            int failed = 0;
            long totalBytes = 0;

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("GeoStudio/1.0 (OfflineBasemapDownloader)");
            using var sem = new SemaphoreSlim(threads);

            try
            {
                var tasks = new List<Task>(tiles.Count);
                foreach (var (z, x, y) in tiles)
                {
                    if (_cts.Token.IsCancellationRequested) break;
                    await sem.WaitAsync(_cts.Token);
                    tasks.Add(Task.Run(async () =>
                    {
                        try
                        {
                            string tilePath = Path.Combine(regionDir, z.ToString(), x.ToString(), $"{y}.png");
                            if (!File.Exists(tilePath))
                            {
                                string url = urlTemplate
                                    .Replace("{z}", z.ToString())
                                    .Replace("{x}", x.ToString())
                                    .Replace("{y}", y.ToString());
                                byte[] bytes = await http.GetByteArrayAsync(url, _cts.Token);
                                Directory.CreateDirectory(Path.GetDirectoryName(tilePath)!);
                                await File.WriteAllBytesAsync(tilePath, bytes, _cts.Token);
                                Interlocked.Add(ref totalBytes, bytes.Length);
                            }
                        }
                        catch
                        {
                            Interlocked.Increment(ref failed);
                        }
                        finally
                        {
                            int done = Interlocked.Increment(ref completed);
                            sem.Release();
                            if (done % 10 == 0 || done == tiles.Count)
                            {
                                _ = Dispatcher.BeginInvoke(() =>
                                {
                                    ProgressDownload.Value = done;
                                    TxtStatus.Text = $"Downloaded {done:N0}/{tiles.Count:N0} tiles ({totalBytes / (1024.0 * 1024.0):F1} MB, {failed} failed)";
                                });
                            }
                        }
                    }, _cts.Token));
                }

                await Task.WhenAll(tasks);

                var manifest = new
                {
                    region = safeName,
                    minLat,
                    maxLat,
                    minLon,
                    maxLon,
                    minZoom = minZ,
                    maxZoom = maxZ,
                    tileUrl = urlTemplate,
                    downloadedTiles = completed - failed,
                    failedTiles = failed,
                    createdUtc = DateTime.UtcNow
                };
                await File.WriteAllTextAsync(
                    Path.Combine(regionDir, "region_manifest.json"),
                    JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

                TxtStatus.Text = $"Completed: {completed - failed:N0} tiles saved to {regionDir}";
            }
            catch (OperationCanceledException)
            {
                TxtStatus.Text = $"Cancelled after {completed:N0} tiles.";
            }
            finally
            {
                BtnStartDownload.IsEnabled = true;
                BtnCancelDownload.IsEnabled = false;
                _cts?.Dispose();
                _cts = null;
                RefreshSavedRegions();
            }
        }

        private void BtnCancelDownload_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
        }

        private void RefreshSavedRegions()
        {
            LstSavedRegions.Items.Clear();
            string root = TxtOutputFolder.Text.Trim();
            if (!Directory.Exists(root)) return;

            foreach (string dir in Directory.GetDirectories(root))
            {
                try
                {
                    var files = Directory.GetFiles(dir, "*.png", SearchOption.AllDirectories);
                    long bytes = 0;
                    foreach (string f in files)
                        bytes += new FileInfo(f).Length;

                    string name = Path.GetFileName(dir);
                    LstSavedRegions.Items.Add(new SavedRegionItem
                    {
                        FolderPath = dir,
                        Display = $"{name}  —  {files.Length:N0} tiles ({bytes / (1024.0 * 1024.0):F1} MB)"
                    });
                }
                catch
                {
                    // Skip unreadable region folders.
                }
            }
        }

        private void BtnDeleteRegion_Click(object sender, RoutedEventArgs e)
        {
            if (LstSavedRegions.SelectedItem is not SavedRegionItem item) return;
            if (MessageBox.Show($"Delete offline region '{item.Display}'?", "Delete Offline Region",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            try
            {
                if (Directory.Exists(item.FolderPath))
                    Directory.Delete(item.FolderPath, true);
                RefreshSavedRegions();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to delete region: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
    }
}
