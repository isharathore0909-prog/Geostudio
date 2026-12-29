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

            var mapFrame = Elements.FirstOrDefault(e => e.Kind == LayoutItemKind.MapFrame);
            Size? mapFrameSizeMm = mapFrame != null ? new Size(mapFrame.WidthMm, mapFrame.HeightMm) : null;

            FrameworkElement child = model.Kind switch
            {
                LayoutItemKind.Text => MapLayoutElementRenderer.BuildTextVisual(model, _mainWindow.Layers, _mapCenter, _mapResolution, _mapCrs, mapFrameSizeMm),
                LayoutItemKind.Legend => MapLayoutElementRenderer.BuildLegendVisual(model, _mainWindow.Layers),
                LayoutItemKind.ScaleBar => MapLayoutElementRenderer.BuildScaleBarVisual(model, _mapResolution),
                LayoutItemKind.NorthArrow => MapLayoutElementRenderer.BuildNorthArrowVisual(model),
                LayoutItemKind.Image => MapLayoutElementRenderer.BuildImageVisual(model),
                LayoutItemKind.Group => MapLayoutElementRenderer.BuildGroupVisual(model, _mainWindow.Layers, _mapCenter, _mapResolution, _mapCrs, mapFrameSizeMm),
                _ => new Border
                {
                    Background = MapLayoutElementRenderer.ParseBrush(model.BackgroundHex, Colors.Transparent),
                    BorderBrush = MapLayoutElementRenderer.ParseBrush(model.BorderHex, Colors.SlateGray),
                    BorderThickness = new Thickness(model.BorderThickness),
                    CornerRadius = new CornerRadius(model.CornerRadius)
                }
            };

            container.Children.Add(child);
            container.MouseLeftButtonDown += Element_MouseLeftButtonDown;
            container.ContextMenu = BuildElementContextMenu(model);
            container.ContextMenuOpening += (_, _) =>
            {
                if (!_selectedElements.Contains(model))
                    SelectElement(model);
                container.ContextMenu = BuildElementContextMenu(model);
            };
            return container;
        }

        private ContextMenu BuildElementContextMenu(LayoutElementModel model)
        {
            var menu = new ContextMenu();

            if (model.Kind == LayoutItemKind.Legend)
            {
                var miUngroupLegend = new MenuItem { Header = "Ungroup Legend (Convert to Graphics)" };
                miUngroupLegend.Click += (_, _) => UngroupLegendToGraphics(model);
                menu.Items.Add(miUngroupLegend);
                menu.Items.Add(new Separator());
            }
            else if (model.Kind == LayoutItemKind.Group)
            {
                var miUngroup = new MenuItem { Header = "Ungroup Elements" };
                miUngroup.Click += (_, _) => UngroupGroupElement(model);
                menu.Items.Add(miUngroup);
                menu.Items.Add(new Separator());
            }

            if (_selectedElements.Count >= 2 && _selectedElements.All(e => e.Kind != LayoutItemKind.MapFrame))
            {
                var miGroup = new MenuItem { Header = $"Group Selected ({_selectedElements.Count} items)" };
                miGroup.Click += (_, _) => BtnGroupSelected_Click(this, new RoutedEventArgs());
                menu.Items.Add(miGroup);
                menu.Items.Add(new Separator());
            }

            var miFwd = new MenuItem { Header = "Bring Forward" };
            miFwd.Click += (_, _) => MoveSelectedZ(1);
            menu.Items.Add(miFwd);

            var miBack = new MenuItem { Header = "Send Backward" };
            miBack.Click += (_, _) => MoveSelectedZ(-1);
            menu.Items.Add(miBack);

            if (model.Kind != LayoutItemKind.MapFrame)
            {
                menu.Items.Add(new Separator());
                var miDel = new MenuItem { Header = "Delete" };
                miDel.Click += (_, _) => BtnDeleteSelected_Click(this, new RoutedEventArgs());
                menu.Items.Add(miDel);
            }

            return menu;
        }

        private Grid BuildMapFrameVisual(LayoutElementModel model)
        {
            _mapFrameContainer = new Grid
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

            _mapInnerGrid = new Grid { ClipToBounds = true };

            if (_mapWebView == null)
            {
                _mapWebView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.White };
                _ = InitializeMapWebViewAsync(_mapWebView);
            }
            _mapWebView.Visibility = _isMapActivated ? Visibility.Visible : Visibility.Hidden;
            _mapInnerGrid.Children.Add(_mapWebView);

            if (_mapSnapshotImage == null)
            {
                _mapSnapshotImage = new System.Windows.Controls.Image { Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(_mapSnapshotImage, BitmapScalingMode.HighQuality);
            }
            if (_mapSnapshotImage.Parent is Panel oldImgParent)
            {
                oldImgParent.Children.Remove(_mapSnapshotImage);
            }
            _mapSnapshotImage.Visibility = _isMapActivated ? Visibility.Collapsed : Visibility.Visible;
            _mapInnerGrid.Children.Add(_mapSnapshotImage);

            _mapOverlayCatcher = new Border
            {
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll,
                Visibility = _isMapActivated ? Visibility.Collapsed : Visibility.Visible
            };
            _mapOverlayCatcher.MouseLeftButtonDown += MapOverlay_MouseLeftButtonDown;
            _mapInnerGrid.Children.Add(_mapOverlayCatcher);

            border.Child = _mapInnerGrid;
            _mapFrameContainer.Children.Add(border);

            _mapGridOverlay = MapLayoutElementRenderer.BuildMapGridOverlay(model, _mapCenter, _mapResolution);
            _mapGridOverlay.IsHitTestVisible = false;
            _mapFrameContainer.Children.Add(_mapGridOverlay);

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
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var root = doc.RootElement;
                if (!root.TryGetProperty("action", out var actionProp)) return;
                string action = actionProp.GetString() ?? "";

                if (action == "ready")
                {
                    _isMapWebViewReady = true;
                    ReplayMapLayersAndCamera();
                    RefreshDynamicElements();
                    _ = ScheduleMapSnapshotCaptureAsync(150);
                }
                else if (action == "layerBenchmark" || action == "layoutRenderComplete")
                {
                    if (!_isMapActivated) _ = ScheduleMapSnapshotCaptureAsync(40);
                }
                else if (action == "viewerCameraChanged")
                {
                    if (root.TryGetProperty("center", out var cEl) && cEl.ValueKind == JsonValueKind.Array && cEl.GetArrayLength() >= 2 &&
                        root.TryGetProperty("resolution", out var rEl))
                    {
                        _mapCenter = new[] { cEl[0].GetDouble(), cEl[1].GetDouble() };
                        _mapResolution = rEl.GetDouble();
                        RefreshDynamicElements();
                        if (!_isMapActivated) _ = ScheduleMapSnapshotCaptureAsync(400);
                    }
                }
            }
            catch { }
        }

        private void ReplayMapLayersOnly()
        {
            if (!_isMapWebViewReady || _mapWebView?.CoreWebView2 == null) return;

            var visibleIds = _mainWindow.Layers.Where(l => l.IsVisible).Select(l => l.Id).ToList();
            _mainWindow.ReplayLayersToTarget(
                json => _mapWebView.CoreWebView2.PostWebMessageAsJson(json),
                payload => _mapWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload)),
                visibleIds,
                respectMainVisibility: true);
        }

        private void ReplayMapLayersAndCamera()
        {
            if (!_isMapWebViewReady || _mapWebView?.CoreWebView2 == null) return;

            ReplayMapLayersOnly();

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
            UpdateScaleComboText(scaleDenom);

            foreach (var model in Elements)
            {
                if (model.Kind == LayoutItemKind.MapFrame)
                {
                    RefreshMapGridOverlay(model);
                }
                else if (model.Kind is LayoutItemKind.Text or LayoutItemKind.ScaleBar)
                {
                    RefreshElementVisual(model);
                }
            }

            if (_selectedElement?.Kind == LayoutItemKind.Legend)
            {
                PopulateLegendLayerControls(_selectedElement);
            }
        }

        private void RefreshMapGridOverlay(LayoutElementModel model)
        {
            if (_mapFrameContainer == null) return;
            if (_mapGridOverlay != null)
            {
                _mapFrameContainer.Children.Remove(_mapGridOverlay);
            }
            _mapGridOverlay = MapLayoutElementRenderer.BuildMapGridOverlay(model, _mapCenter, _mapResolution);
            _mapGridOverlay.IsHitTestVisible = false;
            _mapFrameContainer.Children.Add(_mapGridOverlay);
        }

        private async Task ScheduleMapSnapshotCaptureAsync(int delayMs = 150)
        {
            int version = ++_snapshotVersion;
            await Task.Delay(delayMs);
            if (version != _snapshotVersion || _isMapActivated) return;
            await CaptureMapSnapshotAsync();

            // Follow-up capture so async tile/raster renders at a new scale are not missed
            await Task.Delay(600);
            if (version != _snapshotVersion || _isMapActivated) return;
            await CaptureMapSnapshotAsync();
        }

        private async Task CaptureMapSnapshotAsync()
        {
            if (!_isMapWebViewReady || _mapWebView?.CoreWebView2 == null || _mapSnapshotImage == null) return;
            try
            {
                try
                {
                    string raw = await _mapWebView.CoreWebView2.ExecuteScriptAsync(
                        "window.captureHighResMapDataUrl ? window.captureHighResMapDataUrl(2.5) : null");
                    string? dataUrl = JsonSerializer.Deserialize<string?>(raw);
                    if (!string.IsNullOrEmpty(dataUrl) && dataUrl.StartsWith("data:image/png;base64,", StringComparison.Ordinal))
                    {
                        byte[] bytes = Convert.FromBase64String(dataUrl["data:image/png;base64,".Length..]);
                        using var msHigh = new MemoryStream(bytes);
                        var bmpHigh = new System.Windows.Media.Imaging.BitmapImage();
                        bmpHigh.BeginInit();
                        bmpHigh.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                        bmpHigh.StreamSource = msHigh;
                        bmpHigh.EndInit();
                        bmpHigh.Freeze();
                        _mapSnapshotImage.Source = bmpHigh;
                        return;
                    }
                }
                catch { }

                using var ms = new MemoryStream();
                await _mapWebView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                if (ms.Length == 0) return;
                ms.Position = 0;

                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                _mapSnapshotImage.Source = bmp;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MapLayoutWindow] Snapshot capture error: {ex.Message}");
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
