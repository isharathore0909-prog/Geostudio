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
        private void RebuildPageCanvas()
        {
            if (_mapWebView != null && _mapWebView.Parent is Panel oldParent)
            {
                oldParent.Children.Remove(_mapWebView);
            }

            PageCanvas.Children.Clear();
            _elementContainers.Clear();

            foreach (var model in Elements)
            {
                var visual = BuildElementVisual(model);
                _elementContainers[model.Id] = visual;
                PageCanvas.Children.Add(visual);
                PositionVisual(visual, model);
            }

            UpdateSelectionOverlay();
        }

        private FrameworkElement BuildElementVisual(LayoutElementModel model)
        {
            if (model.Kind == LayoutItemKind.MapFrame)
            {
                var mapVisual = BuildMapFrameVisual(model);
                mapVisual.MouseLeftButtonDown += Element_MouseLeftButtonDown;
                return mapVisual;
            }

            var container = new Grid
            {
                Tag = model,
                Visibility = model.IsVisible ? Visibility.Visible : Visibility.Collapsed,
                Cursor = Cursors.SizeAll
            };

            FrameworkElement child = model.Kind switch
            {
                LayoutItemKind.Text => MapLayoutElementRenderer.BuildTextVisual(model, _mainWindow.Layers, _mapCenter, _mapResolution),
                LayoutItemKind.Legend => MapLayoutElementRenderer.BuildLegendVisual(model, _mainWindow.Layers),
                LayoutItemKind.ScaleBar => MapLayoutElementRenderer.BuildScaleBarVisual(model, _mapResolution),
                LayoutItemKind.NorthArrow => MapLayoutElementRenderer.BuildNorthArrowVisual(model),
                LayoutItemKind.Image => MapLayoutElementRenderer.BuildImageVisual(model),
                _ => new Border
                {
                    Background = MapLayoutElementRenderer.ParseBrush(model.BackgroundHex, Colors.Transparent),
                    BorderBrush = MapLayoutElementRenderer.ParseBrush(model.BorderHex, Colors.SlateGray),
                    BorderThickness = new Thickness(model.BorderThickness)
                }
            };

            container.Children.Add(child);
            container.MouseLeftButtonDown += Element_MouseLeftButtonDown;
            return container;
        }

        private Grid BuildMapFrameVisual(LayoutElementModel model)
        {
            _mapFrameContainer = new Grid
            {
                Tag = model,
                Visibility = model.IsVisible ? Visibility.Visible : Visibility.Collapsed,
                ClipToBounds = true
            };

            var border = new Border
            {
                BorderBrush = MapLayoutElementRenderer.ParseBrush(model.BorderHex, Color.FromRgb(30, 41, 59)),
                BorderThickness = new Thickness(model.BorderThickness),
                Background = Brushes.White
            };

            var innerGrid = new Grid { ClipToBounds = true };

            if (_mapWebView == null)
            {
                _mapWebView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.White };
                _ = InitializeMapWebViewAsync(_mapWebView);
            }
            innerGrid.Children.Add(_mapWebView);

            var gridOverlay = MapLayoutElementRenderer.BuildMapGridOverlay(model, _mapCenter, _mapResolution);
            gridOverlay.IsHitTestVisible = false;
            innerGrid.Children.Add(gridOverlay);

            _mapOverlayCatcher = new Border
            {
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll,
                Visibility = _isMapActivated ? Visibility.Collapsed : Visibility.Visible
            };
            _mapOverlayCatcher.MouseLeftButtonDown += MapOverlay_MouseLeftButtonDown;
            innerGrid.Children.Add(_mapOverlayCatcher);

            border.Child = innerGrid;
            _mapFrameContainer.Children.Add(border);
            return _mapFrameContainer;
        }

        private async Task InitializeMapWebViewAsync(WebView2 webView)
        {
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
                    "cache.geostudio.local",
                    GdalRasterService.GetCacheDirectory(),
                    CoreWebView2HostResourceAccessKind.Allow);

                if (!string.IsNullOrEmpty(_mainWindow.MapEngineDirectory) && Directory.Exists(_mainWindow.MapEngineDirectory))
                {
                    webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                        "geostudio.local",
                        _mainWindow.MapEngineDirectory,
                        CoreWebView2HostResourceAccessKind.Allow);
                    webView.CoreWebView2.Navigate("http://geostudio.local/index.html?viewerMode=1");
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
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var root = doc.RootElement;
                if (!root.TryGetProperty("action", out var actionProp)) return;
                string action = actionProp.GetString() ?? "";

                if (action == "ready")
                {
                    _isMapWebViewReady = true;
                    ReplayMapLayersAndCamera();
                    RefreshDynamicElements();
                }
                else if (action == "viewerCameraChanged")
                {
                    if (root.TryGetProperty("center", out var cEl) && cEl.ValueKind == JsonValueKind.Array && cEl.GetArrayLength() >= 2 &&
                        root.TryGetProperty("resolution", out var rEl))
                    {
                        _mapCenter = new[] { cEl[0].GetDouble(), cEl[1].GetDouble() };
                        _mapResolution = rEl.GetDouble();
                        RefreshDynamicElements();
                    }
                }
            }
            catch { }
        }

        private void ReplayMapLayersAndCamera()
        {
            if (!_isMapWebViewReady || _mapWebView?.CoreWebView2 == null) return;

            var visibleIds = _mainWindow.Layers.Where(l => l.IsVisible).Select(l => l.Id).ToList();
            _mainWindow.ReplayLayersToTarget(
                json => _mapWebView.CoreWebView2.PostWebMessageAsJson(json),
                payload => _mapWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload)),
                visibleIds,
                respectMainVisibility: true);

            if (_mapCenter != null && _mapResolution.HasValue)
            {
                _mapWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
                {
                    action = "syncCamera",
                    center = _mapCenter,
                    resolution = _mapResolution.Value
                }));
            }
            else
            {
                _mainWindow.SyncInitialCameraToTarget(
                    payload => _mapWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload)));
            }
        }

        private void RefreshDynamicElements()
        {
            double scaleDenom = MapLayoutElementRenderer.ComputeScaleDenominator(_mapResolution);
            TxtStatusScale.Text = scaleDenom > 0 ? $"Map Scale: 1:{scaleDenom:N0}" : "Map Scale: Auto";

            foreach (var model in Elements)
            {
                if (model.Kind is LayoutItemKind.Text or LayoutItemKind.ScaleBar or LayoutItemKind.MapFrame or LayoutItemKind.Legend)
                {
                    RefreshElementVisual(model);
                }
            }
        }

        private void RefreshElementVisual(LayoutElementModel model)
        {
            if (!_elementContainers.TryGetValue(model.Id, out var oldVisual)) return;
            int idx = PageCanvas.Children.IndexOf(oldVisual);
            if (idx < 0) return;

            if (model.Kind == LayoutItemKind.MapFrame && _mapWebView?.Parent is Panel p)
                p.Children.Remove(_mapWebView);

            PageCanvas.Children.RemoveAt(idx);
            var newVisual = BuildElementVisual(model);
            _elementContainers[model.Id] = newVisual;
            PageCanvas.Children.Insert(idx, newVisual);
            PositionVisual(newVisual, model);
        }

        private static void PositionVisual(FrameworkElement fe, LayoutElementModel model)
        {
            Canvas.SetLeft(fe, model.XMm * MmToPx);
            Canvas.SetTop(fe, model.YMm * MmToPx);
            fe.Width = model.WidthMm * MmToPx;
            fe.Height = model.HeightMm * MmToPx;
        }
    }
}
