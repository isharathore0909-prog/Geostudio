using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using GeoStudio.Models;
using GeoStudio.Raster;
using GeoStudio.PointCloud;

namespace GeoStudio
{
    public partial class MainWindow
    {
        private void CoreWebView2_WebMessageReceived(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var root = doc.RootElement;
                if (!root.TryGetProperty("action", out var actionProp)) return;

                string action = actionProp.GetString() ?? "";

                if (action == "ready")
                {
                    _isMapReady = true;
                    if (ProjectBackstage?.Visibility != Visibility.Visible)
                    {
                        MapWebView.Visibility = Visibility.Visible;
                    }
                    MapLoadingOverlay.Visibility = Visibility.Collapsed;
                    TxtStatus.Text = "Map Engine Ready (GPU WebGL Accelerated)";
                }
                else if (action == "filesDropped")
                {
                    var paths = e.AdditionalObjects?
                        .OfType<Microsoft.Web.WebView2.Core.CoreWebView2File>()
                        .Select(f => f.Path)
                        .Where(p => !string.IsNullOrEmpty(p))
                        .ToArray();

                    if (paths != null && paths.Length > 0)
                    {
                        _ = Dispatcher.InvokeAsync(() => OpenDroppedFilesAsync(paths));
                    }
                }
                else if (action == "openLidarExportDialog")
                {
                    List<byte>? classes = null;
                    if (root.TryGetProperty("selectedClasses", out var sc) && sc.ValueKind == JsonValueKind.Array)
                    {
                        classes = sc.EnumerateArray().Select(el => (byte)el.GetInt32()).ToList();
                    }
                    OpenLidarFilterDialog(classes);
                }
                else if (action == "lidarClassesChanged")
                {
                    if (ActiveLidarClassFilterWindow != null && ActiveLidarClassFilterWindow.IsLoaded)
                    {
                        if (root.TryGetProperty("classes", out var clsArr) && clsArr.ValueKind == JsonValueKind.Array)
                        {
                            var list = clsArr.EnumerateArray().Select(el => (byte)el.GetInt32()).ToList();
                            ActiveLidarClassFilterWindow.SyncFromMap(list);
                        }
                    }
                }
                else if (action == "pointerMove")
                {
                    string lon = root.GetProperty("lon").GetString() ?? "0.0";
                    string lat = root.GetProperty("lat").GetString() ?? "0.0";
                    int elev = root.GetProperty("elev").GetInt32();
                    string scale = root.GetProperty("scale").GetString() ?? "1:1";

                    TxtCoords.Text = $"X: {lon}   Y: {lat}";
                    TxtElevation.Text = $"Elev: {elev} m";
                    TxtScale.Text = $"Scale: 1:{scale}";
                }
                else if (action == "digitizedFeature")
                {
                    string featType = root.GetProperty("type").GetString() ?? "Feature";
                    int count = root.GetProperty("count").GetInt32();

                    TxtStatus.Text = $"Digitized {featType} (Total features: {count})";

                    var activeVector = FindLayer("vector_active");
                    if (activeVector == null)
                    {
                        activeVector = new LayerItem
                        {
                            Id = "vector_active",
                            Name = "Digitized Vectors",
                            Type = LayerType.Vector,
                            IsVisible = true,
                            Opacity = 1.0,
                            FeatureCount = count,
                            Details = $"Digitized Layer | {count} features",
                            ColorHex = "#2563EB"
                        };
                        AddLayerToTop(activeVector);
                        SyncLayerOrderToMap();
                    }
                    else
                    {
                        activeVector.FeatureCount = count;
                        activeVector.Details = $"Digitized Layer | {count} features";
                    }
                }
                else if (action == "profileLineDrawn")
                {
                    try
                    {
                        var p1 = root.GetProperty("p1");
                        var p2 = root.GetProperty("p2");
                        double lon1 = p1.GetProperty("lon").GetDouble();
                        double lat1 = p1.GetProperty("lat").GetDouble();
                        double lon2 = p2.GetProperty("lon").GetDouble();
                        double lat2 = p2.GetProperty("lat").GetDouble();

                        var activeRaster = (_activeRasterLayerId != null ? FindLayer(_activeRasterLayerId) : null);
                        if (activeRaster == null || string.IsNullOrEmpty(activeRaster.FilePath) || !File.Exists(activeRaster.FilePath))
                        {
                            activeRaster = Layers.LastOrDefault(l => (l.Type == LayerType.Raster || l.Type == LayerType.Elevation) && l.IsElevation && !string.IsNullOrEmpty(l.FilePath) && File.Exists(l.FilePath))
                                        ?? Layers.LastOrDefault(l => (l.Type == LayerType.Raster || l.Type == LayerType.Elevation) && !string.IsNullOrEmpty(l.FilePath) && File.Exists(l.FilePath));
                        }

                        if (activeRaster != null && !string.IsNullOrEmpty(activeRaster.FilePath) && File.Exists(activeRaster.FilePath))
                        {
                            var (distances, elevations) = GdalRasterService.SampleProfileLine(activeRaster.FilePath, lon1, lat1, lon2, lat2);
                            if (distances.Length > 0 && elevations.Length > 0)
                            {
                                if (_activeProfileWindow != null && _activeProfileWindow.IsLoaded)
                                {
                                    _activeProfileWindow.UpdateData(activeRaster.Name, distances, elevations);
                                    if (_activeProfileWindow.WindowState == WindowState.Minimized)
                                        _activeProfileWindow.WindowState = WindowState.Normal;
                                    _activeProfileWindow.Activate();
                                    TxtStatus.Text = $"Updated elevation profile: {elevations.Length} points along {activeRaster.Name}.";
                                }
                                else
                                {
                                    _activeProfileWindow = new UI.ElevationProfileWindow(activeRaster.Name, distances, elevations);
                                    _activeProfileWindow.Owner = this;
                                    _activeProfileWindow.Closed += (s, ev) =>
                                    {
                                        _activeProfileWindow = null;
                                        PostMessageToMap(new { action = "clearProfileLine" });
                                    };
                                    _activeProfileWindow.Show();
                                    TxtStatus.Text = $"Extracted {elevations.Length} profile points along {activeRaster.Name}.";
                                }
                            }
                            else
                            {
                                TxtStatus.Text = "No valid elevation data found along the drawn profile transect.";
                            }
                        }
                        else
                        {
                            TxtStatus.Text = "Please load a DEM / Elevation raster layer to extract profile transects.";
                        }
                    }
                    catch (Exception ex)
                    {
                        TxtStatus.Text = $"Profile extraction error: {ex.Message}";
                    }
                }
                else if (action == "clipMaskDrawn")
                {
                    try
                    {
                        string geojson = root.GetProperty("geojson").GetString() ?? "";
                        bool isBox = root.TryGetProperty("isBox", out var ib) && ib.GetBoolean();

                        string cacheDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cache");
                        Directory.CreateDirectory(cacheDir);
                        string maskPath = Path.Combine(cacheDir, "drawn_clip_mask.geojson");
                        File.WriteAllText(maskPath, geojson);

                        if (ActiveClipRasterWindow != null && ActiveClipRasterWindow.IsLoaded)
                        {
                            ActiveClipRasterWindow.SetDrawnMask(maskPath, "Drawn Custom Polygon (on Canvas)");
                            ActiveClipRasterWindow.Activate();
                        }

                        if (ActiveClipVectorWindow != null && ActiveClipVectorWindow.IsLoaded)
                        {
                            ActiveClipVectorWindow.SetDrawnMask(maskPath, "Drawn Custom Polygon (on Canvas)");
                            ActiveClipVectorWindow.Activate();
                        }
                    }
                    catch (Exception ex)
                    {
                        TxtStatus.Text = $"Clip mask capture error: {ex.Message}";
                    }
                }
                else if (action == "requestRasterWindow")
                {
                    string filePath = root.TryGetProperty("filePath", out var fp) ? fp.GetString() ?? "" : "";
                    if (string.IsNullOrEmpty(filePath)) filePath = _activeRasterFilePath ?? "";
                    if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                    {
                        var bounds = root.GetProperty("bounds");
                        double minLon = bounds[0].GetDouble();
                        double minLat = bounds[1].GetDouble();
                        double maxLon = bounds[2].GetDouble();
                        double maxLat = bounds[3].GetDouble();

                        int screenW = root.TryGetProperty("screenW", out var sw) ? sw.GetInt32() : 1920;
                        int screenH = root.TryGetProperty("screenH", out var sh) ? sh.GetInt32() : 1080;
                        string layerId = root.TryGetProperty("layerId", out var lid) ? lid.GetString() ?? "" : (_activeRasterLayerId ?? "");
                        string reqShader = root.TryGetProperty("shaderMode", out var sm) ? sm.GetString() ?? "" : "";
                        string reqPalette = root.TryGetProperty("palette", out var pal) ? pal.GetString() ?? "" : "";

                        var layer = Layers.FirstOrDefault(l => l.Id == layerId || l.FilePath == filePath);
                        if (layer != null && !layer.IsVisible)
                        {
                            return;
                        }

                        string effectiveShader = !string.IsNullOrEmpty(reqShader) 
                            ? reqShader 
                            : (layer?.ShaderMode ?? _activeRasterShaderMode ?? "");
                        string effectivePalette = !string.IsNullOrEmpty(reqPalette) 
                            ? reqPalette 
                            : (layer?.Palette ?? _activeRasterPalette ?? "GLOBAL_MAPPER_ATLAS");

                        _rasterCts?.Cancel();
                        _rasterCts = new System.Threading.CancellationTokenSource();
                        var token = _rasterCts.Token;

                        _ = System.Threading.Tasks.Task.Run(() =>
                        {
                            if (token.IsCancellationRequested) return;
                            var win = GdalRasterService.RenderWindow(filePath, minLon, minLat, maxLon, maxLat, screenW, screenH, effectiveShader, effectivePalette);
                            if (!win.Success || token.IsCancellationRequested) return;

                            Dispatcher.InvokeAsync(() =>
                            {
                                if (token.IsCancellationRequested) return;
                                if (layer != null && !layer.IsVisible) return;
                                PostMessageToMap(new
                                {
                                    action = "updateRasterWindow",
                                    layerId = layerId,
                                    imageUrl = win.ImageUrl,
                                    bounds = win.Extent,
                                    opacity = layer?.Opacity ?? 1.0
                                });
                            });
                        }, token);
                    }
                }
                else if (action == "queryPointCloudViewport")
                {
                    if (DuckDbPointCloudService.HasData)
                    {
                        var bounds = root.GetProperty("bounds");
                        double minLon = bounds[0].GetDouble();
                        double minLat = bounds[1].GetDouble();
                        double maxLon = bounds[2].GetDouble();
                        double maxLat = bounds[3].GetDouble();

                        byte? clsFilter = null;
                        if (root.TryGetProperty("classification", out var cp) && cp.GetInt32() >= 0)
                            clsFilter = (byte)cp.GetInt32();

                        _ = System.Threading.Tasks.Task.Run(() =>
                        {
                            var batch = DuckDbPointCloudService.QueryViewportBatch(minLon, maxLon, minLat, maxLat, 500000, clsFilter);
                            if (batch != null && batch.count > 0)
                            {
                                int unassigned = 0;
                                int checkMax = Math.Min(batch.count, 2000);
                                if (batch.c != null)
                                {
                                    for (int i = 0; i < checkMax; i++)
                                    {
                                        if (batch.c[i] <= 1) unassigned++;
                                    }
                                }

                                // If dataset was SMRF classified or batch contains unassigned points (> 35% unassigned), run SMRF so trees remain green vegetation and ground remains brown
                                if (_lidarClassifiedWithSmrf || batch.c == null || unassigned > (checkMax * 0.35))
                                {
                                    batch.c = PointCloudClassifier.ClassifySMRF(batch.x, batch.y, batch.z, batch.c);
                                }

                                if (_activeLidarClassificationState == "veg")
                                {
                                    batch.c = PointCloudClassifier.ClassifyVegetation(batch.x, batch.y, batch.z, batch.c);
                                }
                                else if (_activeLidarClassificationState == "buildings")
                                {
                                    batch.c = PointCloudClassifier.ClassifyBuildings(batch.x, batch.y, batch.z, batch.c);
                                }

                                Dispatcher.InvokeAsync(() =>
                                {
                                    _activePointCloudBatch = batch;
                                    PostMessageToMap(new
                                    {
                                        action = "updatePointCloud",
                                        batch = batch
                                    });
                                });
                            }
                        });
                    }
                }
                else if (action == "gpuInfo")
                {
                    string renderer = root.TryGetProperty("gpuRenderer", out var gr) ? gr.GetString() ?? "" : "";
                    if (!string.IsNullOrEmpty(renderer))
                    {
                        _activeGpuRenderer = renderer;
                        if (TxtGpuFps != null)
                        {
                            TxtGpuFps.ToolTip = $"GPU: {_activeGpuRenderer}";
                        }
                    }
                }
                else if (action == "viewportTelemetry" || action == "layerBenchmark")
                {
                    HandleTelemetryMessage(root, action);
                }
                else if (action == "featureIdentified")
                {
                    bool hasFeature = root.TryGetProperty("hasFeature", out var hf) && hf.GetBoolean();
                    string lon = root.TryGetProperty("lon", out var ln) ? ln.GetString() ?? "" : "";
                    string lat = root.TryGetProperty("lat", out var lt) ? lt.GetString() ?? "" : "";
                    int elev = root.TryGetProperty("elev", out var el) ? el.GetInt32() : 0;
                    string layerName = root.TryGetProperty("layerName", out var ly) ? ly.GetString() ?? "Vector Feature" : "Vector Feature";

                    if (hasFeature)
                    {
                        TxtStatus.Text = $"🏷️ Identified [{layerName}]: Clicked at ({lat}°, {lon}°), Elevation: {elev}m";
                    }
                    else
                    {
                        TxtStatus.Text = $"Surface inspected: Lat {lat}°, Lon {lon}°, Elevation: {elev}m";
                    }
                }
                else if (action == "vectorAttributesLoaded")
                {
                    string lId = root.TryGetProperty("layerId", out var li) ? li.GetString() ?? "" : "";
                    if (!string.IsNullOrEmpty(lId) && root.TryGetProperty("fields", out var flds) && flds.ValueKind == JsonValueKind.Array)
                    {
                        var target = System.Linq.Enumerable.FirstOrDefault(Layers, l => l.Id == lId);
                        if (target != null)
                        {
                            var fList = new System.Collections.Generic.List<string>();
                            foreach (var f in flds.EnumerateArray())
                            {
                                string? fn = f.GetString();
                                if (!string.IsNullOrEmpty(fn)) fList.Add(fn);
                            }
                            target.AttributeFields = fList;
                        }
                    }
                }
                else if (action == "originPointPicked")
                {
                    string lonStr = root.TryGetProperty("lon", out var ln) ? ln.GetString() ?? "" : "";
                    string latStr = root.TryGetProperty("lat", out var lt) ? lt.GetString() ?? "" : "";
                    if (double.TryParse(lonStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lon) &&
                        double.TryParse(latStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lat))
                    {
                        ActiveRoutingWindow?.SetOriginCoordinate(lon, lat);
                        TxtStatus.Text = $"📍 Origin point captured: {lat:F5}°, {lon:F5}°";
                    }
                }
                else if (action == "locateCoord")
                {
                    string lon = root.TryGetProperty("lon", out var ln) ? ln.GetString() ?? "" : "";
                    string lat = root.TryGetProperty("lat", out var lt) ? lt.GetString() ?? "" : "";
                    int elev = root.TryGetProperty("elev", out var el) ? el.GetInt32() : 0;
                    try { Clipboard.SetText($"{lat}, {lon}"); } catch { }
                    TxtStatus.Text = $"Captured & copied to clipboard: Lat {lat}°, Lon {lon}° (Elev: {elev}m)";
                }
                else if (action == "featuresSelected")
                {
                    int count = root.TryGetProperty("count", out var c) ? c.GetInt32() : 0;
                    TxtStatus.Text = count > 0 ? $"{count} feature(s) currently selected" : "Selection cleared";
                }
                else if (action == "selectByAttributeResult")
                {
                    int count = root.TryGetProperty("count", out var c) ? c.GetInt32() : 0;
                    string key = root.TryGetProperty("key", out var k) ? k.GetString() ?? "" : "";
                    string val = root.TryGetProperty("value", out var v) ? v.GetString() ?? "" : "";
                    TxtStatus.Text = $"{count} feature(s) matched attribute query ({key} = '{val}')";
                }
                else if (action == "statusMessage")
                {
                    string msg = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                    if (!string.IsNullOrEmpty(msg)) TxtStatus.Text = msg;
                }
            }
            catch { }
        }
    }
}
