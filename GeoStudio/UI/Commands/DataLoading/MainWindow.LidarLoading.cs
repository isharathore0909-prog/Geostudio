using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using GeoStudio.DuckDB;
using GeoStudio.Models;
using GeoStudio.PointCloud;

namespace GeoStudio
{
    public partial class MainWindow
    {
        private System.Threading.CancellationTokenSource? _lazRefineCts;

        internal async void BtnAddLidar_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Open ASPRS LiDAR Point Cloud",
                Filter = "Point Clouds (*.las;*.laz)|*.las;*.laz|All Files (*.*)|*.*"
            };

            if (dlg.ShowDialog() == true)
            {
                await LoadLidarFile(dlg.FileName);
            }
        }

        public async System.Threading.Tasks.Task LoadLidarFile(string filePath, string? existingLayerId = null)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;
            _lazRefineCts?.Cancel();
            _lazRefineCts = new System.Threading.CancellationTokenSource();
            var refineCt = _lazRefineCts.Token;
            try
            {
                DuckDbPointCloudService.Clear();
                var sw = Stopwatch.StartNew();
                if (CardBenchmark != null) CardBenchmark.Visibility = Visibility.Visible;
                if (TxtBenchmarkFileName != null) TxtBenchmarkFileName.Text = Path.GetFileName(filePath);
                if (TxtBenchmarkTotalTime != null) TxtBenchmarkTotalTime.Text = "Loading...";
                if (TxtBenchmarkBreakdown != null) TxtBenchmarkBreakdown.Text = "Reading point cloud...";
                if (ProgressBarFileLoad != null) ProgressBarFileLoad.Visibility = Visibility.Visible;
                if (TxtBenchmarkStatusIcon != null) TxtBenchmarkStatusIcon.Text = "⏳";
                if (TxtBenchmarkStatus != null) TxtBenchmarkStatus.Text = "Sampling points for instant display...";

                TxtStatus.Text = "Loading point cloud...";

                bool isLaz = string.Equals(Path.GetExtension(filePath), ".laz", StringComparison.OrdinalIgnoreCase);
                string actualPath = (isLaz && LasZipReader.IsAvailable)
                    ? filePath
                    : await System.Threading.Tasks.Task.Run(() =>
                        LasPointCloudService.EnsureUncompressedLas(filePath, (pct, msg) =>
                        {
                            Dispatcher.InvokeAsync(() =>
                            {
                                if (ProgressBarFileLoad != null) ProgressBarFileLoad.Value = pct;
                                if (TxtBenchmarkBreakdown != null) TxtBenchmarkBreakdown.Text = $"{msg}: {pct}%";
                            });
                        }));

                var header = LasPointCloudService.InspectLasHeader(actualPath);
                var crs = new LasCrsInfo(header.CrsWkt, header.EpsgCode, header.IsProjected);

                var sampleResult = await System.Threading.Tasks.Task.Run(() =>
                    LasSampleReader.Read(actualPath, crs, targetPoints: 800_000, progress: (pct, msg) =>
                    {
                        Dispatcher.InvokeAsync(() =>
                        {
                            if (ProgressBarFileLoad != null) ProgressBarFileLoad.Value = pct;
                            if (TxtBenchmarkBreakdown != null) TxtBenchmarkBreakdown.Text = $"{msg}: {pct}%";
                        });
                    }));

                long readMs = sw.ElapsedMilliseconds;

                var layer = new LayerItem
                {
                    Id = !string.IsNullOrEmpty(existingLayerId) ? existingLayerId : Guid.NewGuid().ToString(),
                    Name = Path.GetFileName(filePath),
                    Type = LayerType.PointCloud,
                    FilePath = actualPath,
                    FileSizeBytes = header.FileSizeBytes,
                    FeatureCount = (int)sampleResult.TotalPoints,
                    Details = $"LiDAR | {sampleResult.TotalPoints:N0} Points | Elev: {sampleResult.MinZ:F1}m-{sampleResult.MaxZ:F1}m{(sampleResult.HasRgb ? " | RGB True Color" : "")}",
                    BoundingBox = sampleResult.Bounds,
                    ColorHex = "#8B5CF6",
                    Crs = header.EpsgCode > 0 ? $"EPSG:{header.EpsgCode}" : "EPSG:4326",
                    CrsName = header.EpsgCode > 0 ? GeoStudio.Services.CrsService.ResolveCrsName($"EPSG:{header.EpsgCode}") : "WGS 84",
                    CrsWkt = header.CrsWkt
                };

                try
                {
                    var classCounts = LasPointCloudService.ScanClassificationCounts(actualPath, sampleResult.Batch.c);
                    long totalPtsForPct = classCounts.Values.Sum();
                    if (totalPtsForPct == 0) totalPtsForPct = (long)sampleResult.TotalPoints;

                    foreach (var kvp in classCounts.OrderBy(k => k.Key))
                    {
                        byte clsId = kvp.Key;
                        long count = kvp.Value;
                        double pct = totalPtsForPct > 0 ? (count * 100.0 / totalPtsForPct) : 0.0;
                        var meta = LasPointCloudService.GetClassMeta(clsId);

                        layer.LidarClasses.Add(new GeoStudio.PointCloud.LidarClassItemViewModel
                        {
                            ClassId = clsId,
                            Name = meta.Name,
                            ColorHex = meta.ColorHex,
                            PointCount = count,
                            Percentage = pct,
                            IsSelected = true
                        });
                    }
                }
                catch { }

                AddLayerToTop(layer);
                _activePointCloudBatch = sampleResult.Batch;
                _lidarClassifiedWithSmrf = sampleResult.Batch.c != null && System.Linq.Enumerable.Any(sampleResult.Batch.c, c => c >= 3 && c <= 5);
                _activeLidarClassificationState = null;

                PostMessageToMap(new
                {
                    action = "loadPointCloud",
                    id = layer.Id,
                    name = layer.Name,
                    batch = sampleResult.Batch,
                    bounds = sampleResult.Bounds,
                    minZ = sampleResult.MinZ,
                    maxZ = sampleResult.MaxZ,
                    pointSize = 1.5,
                    colorMode = sampleResult.HasRgb ? "rgb_elev" : "elevation",
                    center = new { x = (sampleResult.Bounds[0] + sampleResult.Bounds[2]) / 2, y = (sampleResult.Bounds[1] + sampleResult.Bounds[3]) / 2 },
                    fileLoadMs = readMs,
                    fileHasRgb = sampleResult.HasRgb,
                    totalPoints = sampleResult.TotalPoints
                });
                SyncLayerOrderToMap();

                if (ProgressBarFileLoad != null) ProgressBarFileLoad.Visibility = Visibility.Collapsed;
                if (TxtBenchmarkTotalTime != null) TxtBenchmarkTotalTime.Text = $"{readMs} ms";
                if (TxtBenchmarkBreakdown != null) TxtBenchmarkBreakdown.Text = $"Sampled {sampleResult.Batch.count:N0} pts ({sampleResult.TotalPoints:N0} total) in {readMs} ms";
                if (TxtBenchmarkStatusIcon != null) TxtBenchmarkStatusIcon.Text = "⚡";
                if (TxtBenchmarkStatus != null) TxtBenchmarkStatus.Text = "Live GPU Point Cloud Active";
                TxtStatus.Text = $"Loaded {Path.GetFileName(filePath)}: {sampleResult.TotalPoints:N0} points in {readMs} ms ({(sampleResult.HasRgb ? "RGB True Color" : "Elevation")})";
                if (ComboLidarColorBy != null)
                {
                    ComboLidarColorBy.SelectedIndex = sampleResult.HasRgb ? 0 : 1;
                }

                if (isLaz && LasZipReader.IsAvailable && sampleResult.TotalPoints > 1_600_000)
                {
                    if (TxtBenchmarkStatus != null) TxtBenchmarkStatus.Text = "Live Preview Active (Refining Full Cloud...)";
                    _ = System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            var swRefine = Stopwatch.StartNew();
                            var refined = LasSampleReader.ReadLazUniformFull(
                                actualPath, crs, targetPoints: 800_000,
                                progress: (pct, msg) =>
                                {
                                    if (refineCt.IsCancellationRequested) return;
                                    Dispatcher.InvokeAsync(() =>
                                    {
                                        if (refineCt.IsCancellationRequested) return;
                                        if (TxtBenchmarkStatus != null) TxtBenchmarkStatus.Text = msg;
                                    });
                                },
                                ct: refineCt);
                            if (refineCt.IsCancellationRequested) return;

                            Dispatcher.InvokeAsync(() =>
                            {
                                if (refineCt.IsCancellationRequested) return;
                                _activePointCloudBatch = refined.Batch;
                                _lidarClassifiedWithSmrf = refined.Batch.c != null && System.Linq.Enumerable.Any(refined.Batch.c, c => c >= 3 && c <= 5);
                                PostMessageToMap(new
                                {
                                    action = "loadPointCloud",
                                    id = layer.Id,
                                    name = layer.Name,
                                    batch = refined.Batch,
                                    minZ = refined.MinZ,
                                    maxZ = refined.MaxZ,
                                    pointSize = 1.5,
                                    colorMode = refined.HasRgb ? "rgb_elev" : "elevation",
                                    fileLoadMs = swRefine.ElapsedMilliseconds,
                                    fileHasRgb = refined.HasRgb,
                                    totalPoints = refined.TotalPoints
                                });
                                if (TxtBenchmarkBreakdown != null) TxtBenchmarkBreakdown.Text = $"Uniformly sampled {refined.Batch.count:N0} pts ({refined.TotalPoints:N0} total)";
                                if (TxtBenchmarkStatus != null) TxtBenchmarkStatus.Text = "Live GPU Point Cloud Active";
                                TxtStatus.Text = $"Loaded {Path.GetFileName(filePath)}: {refined.Batch.count:N0} uniform points ({refined.TotalPoints:N0} total) in {swRefine.ElapsedMilliseconds} ms";
                            });
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception ex)
                        {
                            Dispatcher.InvokeAsync(() =>
                            {
                                if (TxtBenchmarkStatus != null) TxtBenchmarkStatus.Text = "Live Preview Active (Refinement failed)";
                                TxtStatus.Text = $"Point cloud refinement note: {ex.Message}";
                            });
                        }
                    }, refineCt);
                }
                else if (!isLaz)
                {
                    _ = System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            DuckDbPointCloudService.IngestLasFile(actualPath, null, maxPointsToIngest: 1_000_000);
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"DuckDB background ingest note: {ex.Message}");
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                if (ProgressBarFileLoad != null) ProgressBarFileLoad.Visibility = Visibility.Collapsed;
                if (TxtBenchmarkStatusIcon != null) TxtBenchmarkStatusIcon.Text = "⚠️";
                if (TxtBenchmarkStatus != null) TxtBenchmarkStatus.Text = "Failed to load point cloud";
                TxtStatus.Text = $"Point cloud error: {ex.Message}";
                MessageBox.Show($"Could not inspect LAS file: {ex.Message}", "LiDAR Reader", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
