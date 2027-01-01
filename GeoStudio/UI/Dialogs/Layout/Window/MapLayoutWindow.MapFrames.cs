using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using GeoStudio.Raster;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
        private Grid BuildMapFrameVisual(LayoutElementModel model)
        {
            if (!_mapFrames.TryGetValue(model.Id, out var state))
            {
                state = new MapFrameState
                {
                    ElementId = model.Id,
                    Center = _defaultMapCenter,
                    Resolution = _defaultMapResolution
                };
                _mapFrames[model.Id] = state;
            }

            bool isThisActivated = _activatedMapFrameId == model.Id;

            state.FrameContainer = new Grid
            {
                Tag = model,
                Visibility = model.IsVisible ? Visibility.Visible : Visibility.Collapsed,
                ClipToBounds = false
            };

            var border = new Border
            {
                BorderBrush = MapLayoutElementRenderer.ParseBrush(model.BorderHex, Color.FromRgb(30, 41, 59)),
                BorderThickness = new Thickness(model.BorderThickness),
                Background = Brushes.White
            };

            state.InnerGrid = new Grid { ClipToBounds = true };

            if (state.WebView == null)
            {
                state.WebView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.White };
                _ = InitializeMapWebViewAsync(state);
            }
            state.WebView.Visibility = isThisActivated ? Visibility.Visible : Visibility.Hidden;
            state.InnerGrid.Children.Add(state.WebView);

            if (state.SnapshotImage == null)
            {
                state.SnapshotImage = new System.Windows.Controls.Image { Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(state.SnapshotImage, BitmapScalingMode.HighQuality);
            }
            if (state.SnapshotImage.Parent is Panel oldImgParent)
            {
                oldImgParent.Children.Remove(state.SnapshotImage);
            }
            state.SnapshotImage.Visibility = isThisActivated ? Visibility.Collapsed : Visibility.Visible;
            state.InnerGrid.Children.Add(state.SnapshotImage);

            state.ExtentOverlay = new Canvas { IsHitTestVisible = false };
            state.InnerGrid.Children.Add(state.ExtentOverlay);

            state.OverlayCatcher = new Border
            {
                Tag = model,
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll,
                Visibility = isThisActivated ? Visibility.Collapsed : Visibility.Visible
            };
            state.OverlayCatcher.MouseLeftButtonDown += MapOverlay_MouseLeftButtonDown;
            state.InnerGrid.Children.Add(state.OverlayCatcher);

            border.Child = state.InnerGrid;
            state.FrameContainer.Children.Add(border);

            state.GridOverlay = MapLayoutElementRenderer.BuildMapGridOverlay(model, state.Center, state.Resolution);
            state.GridOverlay.IsHitTestVisible = false;
            state.FrameContainer.Children.Add(state.GridOverlay);

            RefreshExtentIndicator(model, state);
            return state.FrameContainer;
        }

        private async Task InitializeMapWebViewAsync(MapFrameState state)
        {
            var webView = state.WebView;
            if (webView == null) return;

            try
            {
                var env = _mainWindow.SharedWebViewEnvironment;
                if (env != null)
                {
                    var opts = env.CreateCoreWebView2ControllerOptions();
                    opts.DefaultBackgroundColor = System.Drawing.Color.White;
                    await webView.EnsureCoreWebView2Async(env, opts);
                }
                else
                {
                    await webView.EnsureCoreWebView2Async();
                }

                if (webView.CoreWebView2 == null) return;
                webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                webView.CoreWebView2.WebMessageReceived += MapWebView_WebMessageReceived;

                webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    ProjectPaths.Hosts.Cache,
                    GdalRasterService.GetCacheDirectory(),
                    CoreWebView2HostResourceAccessKind.Allow);

                if (!string.IsNullOrEmpty(_mainWindow.MapEngineDirectory) && Directory.Exists(_mainWindow.MapEngineDirectory))
                {
                    webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                        ProjectPaths.Hosts.MapEngine,
                        _mainWindow.MapEngineDirectory,
                        CoreWebView2HostResourceAccessKind.Allow);
                    webView.CoreWebView2.Navigate(ProjectPaths.Urls.MapEngineLayoutViewer);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MapLayoutWindow] WebView2 init error: {ex.Message}");
            }
        }

        private void MapWebView_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var core = sender as CoreWebView2;
                var state = _mapFrames.Values.FirstOrDefault(s => s.WebView?.CoreWebView2 == core);
                if (state == null) return;
                var model = Elements.FirstOrDefault(el => el.Id == state.ElementId);
                if (model == null) return;

                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var root = doc.RootElement;
                if (!root.TryGetProperty("action", out var actionProp)) return;
                string action = actionProp.GetString() ?? "";

                if (action == "ready")
                {
                    state.IsWebViewReady = true;
                    ReplayMapLayersAndCamera(model, state);
                    RefreshDynamicElements();
                    RefreshAllExtentIndicators();
                    _ = ScheduleMapSnapshotCaptureAsync(state, 150);
                }
                else if (action == "layerBenchmark" || action == "layoutRenderComplete")
                {
                    if (_activatedMapFrameId != state.ElementId) _ = ScheduleMapSnapshotCaptureAsync(state, 120);
                }
                else if (action == "viewerCameraChanged")
                {
                    if (root.TryGetProperty("center", out var cEl) && cEl.ValueKind == JsonValueKind.Array && cEl.GetArrayLength() >= 2 &&
                        root.TryGetProperty("resolution", out var rEl))
                    {
                        state.Center = new[] { cEl[0].GetDouble(), cEl[1].GetDouble() };
                        state.Resolution = rEl.GetDouble();
                        RefreshDynamicElements();
                        RefreshAllExtentIndicators();
                        if (_activatedMapFrameId != state.ElementId) _ = ScheduleMapSnapshotCaptureAsync(state, 400);
                    }
                }
            }
            catch { }
        }

        private void ReplayMapLayersOnly(LayoutElementModel model, MapFrameState state)
        {
            if (!state.IsWebViewReady || state.WebView?.CoreWebView2 == null) return;

            var visibleIds = model.SyncLayersFromMainMap
                ? _mainWindow.Layers.Where(l => l.IsVisible).Select(l => l.Id).ToList()
                : model.VisibleLayerIds.ToList();

            _mainWindow.ReplayLayersToTarget(
                json => state.WebView.CoreWebView2.PostWebMessageAsJson(json),
                payload => state.WebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload)),
                visibleIds,
                respectMainVisibility: model.SyncLayersFromMainMap);

            var visibleSet = visibleIds.ToHashSet();
            foreach (var layer in _mainWindow.Layers)
            {
                bool shouldBeVisible = model.SyncLayersFromMainMap
                    ? layer.IsVisible
                    : visibleSet.Contains(layer.Id);
                if (!shouldBeVisible)
                {
                    state.WebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
                    {
                        action = "toggleLayer",
                        id = layer.Id,
                        type = layer.Type.ToString(),
                        visible = false
                    }));
                    state.WebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
                    {
                        action = "removeLayer",
                        id = layer.Id,
                        type = layer.Type.ToString()
                    }));
                }
            }
        }

        private void ReplayMapLayersAndCamera(LayoutElementModel model, MapFrameState state)
        {
            if (!state.IsWebViewReady || state.WebView?.CoreWebView2 == null) return;

            ReplayMapLayersOnly(model, state);

            if (state.Center != null && state.Resolution.HasValue)
            {
                state.WebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
                {
                    action = "syncCamera",
                    center = state.Center,
                    resolution = state.Resolution.Value
                }));
            }
            else
            {
                _mainWindow.SyncInitialCameraToTarget(
                    payload => state.WebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload)));
            }
        }
    }
}
