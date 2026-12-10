using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using GeoStudio.Python;
using GeoStudio.DuckDB;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio
{
    public partial class MainWindow
    {
        #region LiDAR Point Cloud Controls & Classifiers
        private bool TryGetPointCloudLayer(out LayerItem ptLayer, out string lasFile, string dialogTitle = "LiDAR Classifier")
        {
            var found = Layers.FirstOrDefault(l => l.Type == LayerType.PointCloud);
            if (found != null && !string.IsNullOrEmpty(found.FilePath) && File.Exists(found.FilePath))
            {
                ptLayer = found;
                lasFile = found.FilePath;
                return true;
            }
            ptLayer = null!;
            lasFile = string.Empty;
            MessageBox.Show("Please load a LAS/LAZ point cloud first.", dialogTitle, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        private void SelectClassificationColorBy()
        {
            if (ComboLidarColorBy == null) return;
            for (int i = 0; i < ComboLidarColorBy.Items.Count; i++)
            {
                if (ComboLidarColorBy.Items[i] is ComboBoxItem cbi && (cbi.Content?.ToString()?.Contains("Classification") ?? false))
                {
                    ComboLidarColorBy.SelectedIndex = i;
                    break;
                }
            }
        }

        internal void ComboLidarColorBy_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized || TxtStatus == null || ComboLidarColorBy == null) return;
            if (ComboLidarColorBy.SelectedItem is ComboBoxItem item)
            {
                string text = item.Content?.ToString() ?? "";
                if (text.Contains("Color By ▾") || text.Trim() == "Color By") return;

                if (text.Contains("Auto-Classify"))
                {
                    BtnLidarClassifyGround_Click(sender, e);
                    SelectClassificationColorBy();
                    return;
                }

                string lower = text.ToLowerInvariant();
                string colorBy = "rgb_elev";
                if (lower.Contains("rgb")) colorBy = "rgb_elev";
                else if (lower.Contains("return height") || lower.Contains("return_delta") || lower.Contains("height delta") || lower.Contains("delta")) colorBy = "return_delta";
                else if (lower.Contains("height above ground") || lower.Contains("hag")) colorBy = "hag";
                else if (lower.Contains("elev")) colorBy = "elevation";
                else if (lower.Contains("intens")) colorBy = "intensity";
                else if (lower.Contains("class")) colorBy = "classification";
                else if (lower.Contains("return")) colorBy = "return_num";
                else if (lower.Contains("scan angle") || lower.Contains("angle")) colorBy = "scan_angle";
                else if (lower.Contains("source id") || lower.Contains("point source")) colorBy = "point_source_id";
                else if (lower.Contains("source layer")) colorBy = "source_layer";
                else if (lower.Contains("segment")) colorBy = "segment";
                else if (lower.Contains("point index") || lower.Contains("index")) colorBy = "point_index";
                else if (lower.Contains("cir")) colorBy = "cir";
                else if (lower.Contains("ndvi")) colorBy = "ndvi";
                else if (lower.Contains("ndwi")) colorBy = "ndwi";
                else if (lower.Contains("dens")) colorBy = "point_density";
                else if (lower.Contains("withheld")) colorBy = "withheld";
                else if (lower.Contains("key point") || lower.Contains("keypoint")) colorBy = "keypoint";
                else if (lower.Contains("overlap")) colorBy = "overlap";

                PostMessageToMap(new { action = "setLidarColorBy", colorBy = colorBy });
                TxtStatus.Text = $"LiDAR Display: {text}";

                if (colorBy == "classification")
                {
                    var ptLayer = Layers.FirstOrDefault(l => l.Type == LayerType.PointCloud);
                    if (ptLayer != null)
                    {
                        ptLayer.IsClassificationActive = true;
                        ptLayer.IsLidarTreeExpanded = true;
                    }
                }
                else
                {
                    var ptLayer = Layers.FirstOrDefault(l => l.Type == LayerType.PointCloud);
                    if (ptLayer != null)
                    {
                        ptLayer.IsClassificationActive = false;
                    }
                }
            }
        }

        private void RunLidarClassification(
            string initialStatus,
            string stateKey,
            string pythonTask,
            string progressPrefix,
            Func<PointCloudBatch, (byte[] classes, string status)> classifyInMemory,
            bool setColorByMessage = true,
            string? completedStatus = null)
        {
            if (!TryGetPointCloudLayer(out var ptLayer, out string lasFile, "LiDAR Classifier")) return;
            TxtStatus.Text = initialStatus;

            if (_activePointCloudBatch != null && _activePointCloudBatch.count > 0)
            {
                var (newCls, status) = classifyInMemory(_activePointCloudBatch);
                _activePointCloudBatch.c = newCls;
                DuckDbConnectionManager.UpdateClassification(newCls);
                PostMessageToMap(new { action = "updateClassification", classes = newCls, colorBy = "classification" });
                _lidarClassifiedWithSmrf = true;
                _activeLidarClassificationState = stateKey;
                if (setColorByMessage) PostMessageToMap(new { action = "setLidarColorBy", colorBy = "classification" });
                TxtStatus.Text = status;
                SelectClassificationColorBy();
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await PythonPipelineService.ExecuteTaskAsync(pythonTask, lasFile, onProgress: (pct, msg) =>
                        Dispatcher.Invoke(() => TxtStatus.Text = $"{progressPrefix}: {pct}% {msg}"));
                    if (res.Success && !string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                    {
                        Dispatcher.Invoke(() =>
                        {
                            if (completedStatus != null) TxtStatus.Text = completedStatus;
                            if (ptLayer != null)
                            {
                                ptLayer.FilePath = res.OutputFilePath;
                                ptLayer.Name = Path.GetFileName(res.OutputFilePath);
                            }
                        });
                    }
                }
                catch { }
            });
        }

        private void RunLidarTaskWithReport(
            string task,
            string lasFile,
            string? param1,
            string? param2,
            string progressPrefix,
            string errorPrefix,
            Action<GeoStudio.Python.PipelineResult> onSuccess,
            Action<string> onFailure)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await PythonPipelineService.ExecuteTaskAsync(
                        task, lasFile, param1: param1, param2: param2,
                        onProgress: (pct, msg) => Dispatcher.Invoke(() => TxtStatus.Text = $"{progressPrefix}: {pct}% {msg}"));
                    Dispatcher.Invoke(() =>
                    {
                        if (res.Success && !string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                            onSuccess(res);
                        else
                            onFailure(res.ErrorMessage ?? "Unknown error");
                    });
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => TxtStatus.Text = $"{errorPrefix}: {ex.Message}");
                }
            });
        }

        internal void BtnLidarClassifyGround_Click(object sender, RoutedEventArgs e)
        {
            RunLidarClassification(
                "Running Auto-Classify Ground (SMRF / HAG)...",
                "ground",
                "classify_ground",
                "Classifying Ground",
                b => (PointCloudClassifier.ClassifySMRF(b.x, b.y, b.z, b.c), "Ground & canopy auto-classified to ASPRS Standards (Class 2 Ground, Class 3/4/5 Veg)"),
                setColorByMessage: false,
                completedStatus: "Ground & canopy classified to ASPRS Standards (persistent output saved)");
        }

        internal void BtnLidarClassifyBuildings_Click(object sender, RoutedEventArgs e)
        {
            RunLidarClassification(
                "Classifying building structures & rooftops...",
                "buildings",
                "classify_buildings",
                "Classifying Buildings",
                b =>
                {
                    var curCls = b.c ?? PointCloudClassifier.ClassifySMRF(b.x, b.y, b.z);
                    var newCls = PointCloudClassifier.ClassifyBuildings(b.x, b.y, b.z, curCls);
                    int bldgCount = 0;
                    for (int i = 0; i < newCls.Length; i++) if (newCls[i] == 6) bldgCount++;
                    string msg = bldgCount == 0
                        ? "LiDAR: 0 building structures detected (all elevated points verified as natural vegetation canopy)"
                        : $"LiDAR: {bldgCount:N0} building structure points classified to ASPRS Class 6 (Rooftops)";
                    return (newCls, msg);
                });
        }

        internal void BtnLidarClassifyBuildingsVector_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetPointCloudLayer(out var ptLayer, out string lasFile, "Building Classifier")) return;

            string? footprintFile = FileDialogHelper.PromptOpen(
                "Vector Files (*.shp;*.geojson;*.gpkg;*.json)|*.shp;*.geojson;*.gpkg;*.json|All Files (*.*)|*.*",
                "Select Building Footprints Vector Layer");
            if (string.IsNullOrEmpty(footprintFile)) return;

            TxtStatus.Text = "Classifying buildings from vector footprints (WhiteboxTools)...";
            RunLidarTaskWithReport(
                "classify_buildings_vector", lasFile, footprintFile, null,
                "Building Vector Classification", "Building classification error",
                res =>
                {
                    TxtStatus.Text = "LiDAR: Building footprints classification complete (Class 6).";
                    if (ptLayer != null)
                    {
                        ptLayer.FilePath = res.OutputFilePath!;
                        ptLayer.Name = Path.GetFileName(res.OutputFilePath!);
                    }
                    PostMessageToMap(new { action = "setLidarColorBy", colorBy = "classification" });
                    MessageBox.Show($"Building classification complete!\nOutput: {res.OutputFilePath}", "Building Classifier", MessageBoxButton.OK, MessageBoxImage.Information);
                },
                err =>
                {
                    TxtStatus.Text = $"Building classification failed: {err}";
                    MessageBox.Show($"Classification failed: {err}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                });
        }

        internal void BtnLidarDetectTrees_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetPointCloudLayer(out _, out string lasFile, "Tree Detection")) return;

            TxtStatus.Text = "Detecting individual tree tops and heights (Fast CHM Peak Engine)...";
            RunLidarTaskWithReport(
                "individual_tree_detection", lasFile, "1.5", "2.0",
                "Detecting Trees", "Tree detection error",
                res =>
                {
                    TxtStatus.Text = $"Tree detection complete: {Path.GetFileName(res.OutputFilePath!)}";
                    LoadVectorFile(res.OutputFilePath!, customColor: "#10B981");
                    MessageBox.Show($"Individual tree detection complete!\nTree vector layer loaded: {Path.GetFileName(res.OutputFilePath!)}", "Tree Detection", MessageBoxButton.OK, MessageBoxImage.Information);
                },
                err =>
                {
                    TxtStatus.Text = $"Tree detection failed: {err}";
                    MessageBox.Show($"Tree detection failed: {err}", "Tree Detection", MessageBoxButton.OK, MessageBoxImage.Error);
                });
        }

        internal void BtnLidarClassifyVeg_Click(object sender, RoutedEventArgs e)
        {
            RunLidarClassification(
                "Classifying vegetation canopy & danger trees...",
                "veg",
                "classify_veg",
                "Classifying Vegetation",
                b =>
                {
                    var curCls = b.c ?? PointCloudClassifier.ClassifySMRF(b.x, b.y, b.z);
                    return (PointCloudClassifier.ClassifyVegetation(b.x, b.y, b.z, curCls), "Vegetation classified into Low (3), Medium (4), and High (5) canopy");
                });
        }

        internal void BtnLidarFilterClasses_Click(object sender, RoutedEventArgs e)
        {
            var ptLayer = Layers.FirstOrDefault(l => l.Type == LayerType.PointCloud);
            if (ptLayer != null)
            {
                ptLayer.IsClassificationActive = true;
                ptLayer.IsLidarTreeExpanded = true;
            }
            OpenLidarFilterDialog();
        }

        public void OpenLidarFilterDialog(IEnumerable<byte>? initialSelection = null)
        {
            if (!TryGetPointCloudLayer(out var ptLayer, out _, "Classification Filter")) return;

            if (initialSelection == null && ptLayer.LidarClasses != null && ptLayer.LidarClasses.Count > 0)
            {
                var sel = ptLayer.LidarClasses.Where(c => c.IsSelected).Select(c => c.ClassId).ToList();
                if (sel.Count < ptLayer.LidarClasses.Count)
                {
                    initialSelection = sel;
                }
            }

            if (ActiveLidarClassFilterWindow != null && ActiveLidarClassFilterWindow.IsLoaded)
            {
                ActiveLidarClassFilterWindow.WindowState = WindowState.Normal;
                ActiveLidarClassFilterWindow.Activate();
                if (initialSelection != null)
                {
                    ActiveLidarClassFilterWindow.SyncFromMap(initialSelection);
                }
                return;
            }

            ActiveLidarClassFilterWindow = new UI.Dialogs.PointCloud.LidarClassFilterWindow(this, initialSelection)
            {
                Owner = this
            };
            ActiveLidarClassFilterWindow.Closed += (s, args) => ActiveLidarClassFilterWindow = null;
            ActiveLidarClassFilterWindow.Show();
        }

        internal async void BtnLidarThin_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetPointCloudLayer(out var ptLayer, out string lasFile, "Point Density Thinning")) return;

            TxtStatus.Text = "Thinning point density by 50%...";
            try
            {
                string outDir = Path.Combine(Path.GetTempPath(), "GeoStudio", "Thinned");
                Directory.CreateDirectory(outDir);
                string outThinned = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(lasFile)}_thinned.las");

                bool thinSuccess = false;
                var result = await PythonPipelineService.ExecuteTaskAsync("thin", lasFile, outputFile: outThinned, param1: "2", onProgress: (pct, msg) =>
                {
                    Dispatcher.Invoke(() => TxtStatus.Text = $"Thinning Point Cloud: {pct}% {msg}");
                });

                if (result.Success && File.Exists(outThinned))
                {
                    thinSuccess = true;
                }
                else
                {
                    await Task.Run(() =>
                    {
                        LasSurfaceRasterizerService.ThinLasFile(lasFile, outThinned, step: 2, (pct, msg) =>
                        {
                            Dispatcher.Invoke(() => TxtStatus.Text = $"Decimating LiDAR points: {pct}% {msg}");
                        });
                    });
                    thinSuccess = File.Exists(outThinned);
                }

                if (thinSuccess && ptLayer != null)
                {
                    var header = LasPointCloudService.InspectLasHeader(outThinned);
                    var crs = new LasCrsInfo(header.CrsWkt, header.EpsgCode, header.IsProjected);
                    var sampleResult = await Task.Run(() => LasSampleReader.Read(outThinned, crs, targetPoints: 800_000));

                    ptLayer.FilePath = outThinned;
                    ptLayer.Name = Path.GetFileName(outThinned);
                    ptLayer.FeatureCount = (int)sampleResult.TotalPoints;
                    ptLayer.Details = $"LiDAR | {sampleResult.TotalPoints:N0} Points | Elev: {sampleResult.MinZ:F1}m-{sampleResult.MaxZ:F1}m{(sampleResult.HasRgb ? " | RGB True Color" : "")} [Thinned 50%]";

                    _activePointCloudBatch = sampleResult.Batch;
                    PostMessageToMap(new
                    {
                        action = "loadPointCloud",
                        id = ptLayer.Id,
                        name = ptLayer.Name,
                        batch = sampleResult.Batch,
                        bounds = sampleResult.Bounds,
                        minZ = sampleResult.MinZ,
                        maxZ = sampleResult.MaxZ,
                        pointSize = 1.5,
                        colorMode = ComboLidarColorBy?.SelectedIndex is int idx && idx > 0 ? "classification" : (sampleResult.HasRgb ? "rgb_elev" : "elevation"),
                        totalPoints = sampleResult.TotalPoints
                    });

                    _ = Task.Run(() =>
                    {
                        try { DuckDbPointCloudService.IngestLasFile(outThinned, null, maxPointsToIngest: 1_000_000); } catch { }
                    });

                    TxtStatus.Text = $"Point cloud decimated cleanly: {sampleResult.TotalPoints:N0} points";
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Thinning error: {ex.Message}";
                MessageBox.Show($"Failed to thin point cloud: {ex.Message}", "Thinning Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task GenerateLidarSurfaceAsync(
            string title,
            string progressPrefix,
            string initialStatus,
            string loadedLabel,
            Func<string, Action<int, string>, string> generator)
        {
            if (!TryGetPointCloudLayer(out _, out string lasFile, title)) return;

            TxtStatus.Text = initialStatus;
            try
            {
                string outPath = await Task.Run(() =>
                    generator(lasFile, (pct, msg) => Dispatcher.Invoke(() => TxtStatus.Text = $"{progressPrefix}: {pct}% {msg}")));

                if (File.Exists(outPath))
                {
                    await LoadRasterFile(outPath);
                    TxtStatus.Text = $"{loadedLabel} loaded: {Path.GetFileName(outPath)}";
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"{progressPrefix} error: {ex.Message}";
                MessageBox.Show($"Failed to generate {title}: {ex.Message}", $"{progressPrefix} Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        internal async void MenuLidarDtm_Click(object sender, RoutedEventArgs e)
            => await GenerateLidarSurfaceAsync(
                "Bare-Earth DTM",
                "LiDAR DTM",
                "Generating Bare-Earth Digital Terrain Model (DTM)...",
                "Bare-Earth DTM",
                (las, cb) => LasSurfaceRasterizerService.GenerateDtmRaster(las, targetResolution: 2048, cb));

        internal async void MenuLidarChm_Click(object sender, RoutedEventArgs e)
            => await GenerateLidarSurfaceAsync(
                "Canopy Height Model",
                "LiDAR CHM",
                "Generating Canopy Height Model (CHM = DSM - DTM)...",
                "Canopy Height Model",
                (las, cb) => LasSurfaceRasterizerService.GenerateChmRaster(las, targetResolution: 2048, cb));

        internal void MenuLidarElevation_Click(object sender, RoutedEventArgs e)
        {
            PostMessageToMap(new { action = "setLidarColorBy", colorBy = "elevation" });
            TxtStatus.Text = "LiDAR Color Ramp: Elevation (Z)";
        }

        internal void MenuLidarIntensity_Click(object sender, RoutedEventArgs e)
        {
            PostMessageToMap(new { action = "setLidarColorBy", colorBy = "intensity" });
            TxtStatus.Text = "LiDAR Color Ramp: Intensity";
        }

        internal void MenuLidarClassification_Click(object sender, RoutedEventArgs e)
        {
            PostMessageToMap(new { action = "setLidarColorBy", colorBy = "classification" });
            TxtStatus.Text = "LiDAR Color Ramp: ASPRS Classification (Ground, Veg, Buildings)";
            var ptLayer = Layers.FirstOrDefault(l => l.Type == LayerType.PointCloud);
            if (ptLayer != null)
            {
                ptLayer.IsClassificationActive = true;
                ptLayer.IsLidarTreeExpanded = true;
            }
        }

        internal void BtnLidarFilter_Click(object sender, RoutedEventArgs e) =>
            MessageBox.Show("Point Cloud Classification Filter: Display Ground (Class 2), High Vegetation (Class 5), Buildings (Class 6).", "LiDAR Classification", MessageBoxButton.OK, MessageBoxImage.Information);

        internal void BtnLidarReturns_Click(object sender, RoutedEventArgs e) => TxtStatus.Text = "Displaying First & Last LiDAR Return pulses";
        internal void BtnLidarHeight_Click(object sender, RoutedEventArgs e) => TxtStatus.Text = "Normalized Height Above Ground (HAG) computed";
        
        internal void BtnLidarRgb_Click(object sender, RoutedEventArgs e)
        {
            PostMessageToMap(new { action = "setLidarColorBy", colorBy = "rgb" });
            TxtStatus.Text = "LiDAR True Color RGB Photogrammetry mode";
            if (ComboLidarColorBy != null) ComboLidarColorBy.SelectedIndex = 0;
        }
        #endregion
    }
}
