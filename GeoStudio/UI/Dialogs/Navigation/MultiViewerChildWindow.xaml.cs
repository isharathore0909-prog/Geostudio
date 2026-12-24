using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using GeoStudio.Models;

namespace GeoStudio.UI.Dialogs.Navigation
{
    public partial class MultiViewerChildWindow : Window
    {
        private readonly MainWindow _mainWindow;
        private readonly int _viewerNumber;
        private readonly HashSet<string> _selectedLayerIds = new();
        private bool _isViewerReady = false;

        public bool IsViewSynced => BtnSyncView.IsChecked == true;
        public IReadOnlyCollection<string> SelectedLayerIds => _selectedLayerIds;

        public MultiViewerChildWindow(MainWindow mainWindow, int viewerNumber, bool syncEnabled)
        {
            InitializeComponent();
            _mainWindow = mainWindow;
            _viewerNumber = viewerNumber;
            Title = $"GeoStudio — Viewer {viewerNumber}";
            TxtViewerTitle.Text = $"Viewer {viewerNumber}";
            BtnSyncView.IsChecked = syncEnabled;
            UpdateSyncButtonVisual();
            Loaded += MultiViewerChildWindow_Loaded;
        }

        private async void MultiViewerChildWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var env = _mainWindow.SharedWebViewEnvironment;
                if (env != null)
                {
                    var controllerOptions = env.CreateCoreWebView2ControllerOptions();
                    controllerOptions.DefaultBackgroundColor = System.Drawing.Color.White;
                    await ViewerWebView.EnsureCoreWebView2Async(env, controllerOptions);
                }
                else
                {
                    await ViewerWebView.EnsureCoreWebView2Async();
                }

                if (ViewerWebView.CoreWebView2 == null) return;

                ViewerWebView.DefaultBackgroundColor = System.Drawing.Color.White;
                ViewerWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                ViewerWebView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;

                string rasterCacheDir = GeoStudio.Raster.GdalRasterService.GetCacheDirectory();
                ViewerWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "cache.geostudio.local",
                    rasterCacheDir,
                    CoreWebView2HostResourceAccessKind.Allow);

                string? mapEngineDir = _mainWindow.MapEngineDirectory;
                if (!string.IsNullOrEmpty(mapEngineDir) && Directory.Exists(mapEngineDir))
                {
                    ViewerWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                        "geostudio.local",
                        mapEngineDir,
                        CoreWebView2HostResourceAccessKind.Allow);

                    ViewerWebView.CoreWebView2.Navigate("http://geostudio.local/index.html?viewerMode=1");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MultiViewerChildWindow] Init error: {ex.Message}");
            }
        }

        private void CoreWebView2_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var root = doc.RootElement;
                if (!root.TryGetProperty("action", out var actionProp)) return;
                string action = actionProp.GetString() ?? "";

                if (action == "ready")
                {
                    _isViewerReady = true;
                    _mainWindow.SyncInitialCameraToViewer(this);
                    ApplySelectedLayers();
                }
                else if (action == "viewerCameraChanged" && IsViewSynced)
                {
                    if (root.TryGetProperty("center", out var cEl) && cEl.ValueKind == JsonValueKind.Array && cEl.GetArrayLength() >= 2 &&
                        root.TryGetProperty("resolution", out var rEl))
                    {
                        double cx = cEl[0].GetDouble();
                        double cy = cEl[1].GetDouble();
                        double res = rEl.GetDouble();
                        _mainWindow.BroadcastViewerCamera(this, cx, cy, res);
                    }
                }
                else if (action == "viewerPointerMove")
                {
                    if (root.TryGetProperty("coordinate", out var coordEl) && coordEl.ValueKind == JsonValueKind.Array && coordEl.GetArrayLength() >= 2)
                    {
                        double x = coordEl[0].GetDouble();
                        double y = coordEl[1].GetDouble();
                        _mainWindow.BroadcastViewerCrosshair(this, x, y);
                    }
                }
                else if (action == "viewerPointerLeave")
                {
                    _mainWindow.BroadcastViewerCrosshairLeave(this);
                }
            }
            catch { }
        }

        public void PostJson(string json)
        {
            if (!_isViewerReady || ViewerWebView.CoreWebView2 == null) return;
            ViewerWebView.CoreWebView2.PostWebMessageAsJson(json);
        }

        public void PostMessage(object payload)
        {
            if (!_isViewerReady || ViewerWebView.CoreWebView2 == null) return;
            ViewerWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload));
        }

        public void RefreshLayerChecklist()
        {
            // Prune any layers that were removed from MainWindow
            var currentIds = new HashSet<string>(_mainWindow.Layers.Select(l => l.Id));
            _selectedLayerIds.RemoveWhere(id => !currentIds.Contains(id));

            if (LayerSelectPopup.IsOpen)
            {
                PopulateLayerChecklist();
            }
            ApplySelectedLayers();
        }

        private void BtnLayers_Click(object sender, RoutedEventArgs e)
        {
            if (!LayerSelectPopup.IsOpen)
            {
                PopulateLayerChecklist();
            }
            LayerSelectPopup.IsOpen = !LayerSelectPopup.IsOpen;
        }

        private void PopulateLayerChecklist()
        {
            LayerCheckboxList.Children.Clear();
            if (_mainWindow.Layers.Count == 0)
            {
                LayerCheckboxList.Children.Add(new TextBlock
                {
                    Text = "No layers loaded in main workspace.",
                    FontSize = 11.5,
                    Foreground = (Brush)FindResource("TextHintBrush"),
                    Margin = new Thickness(4, 8, 4, 8)
                });
                return;
            }

            foreach (var layer in _mainWindow.Layers)
            {
                var cb = new CheckBox
                {
                    Content = layer.Name,
                    Tag = layer.Id,
                    IsChecked = _selectedLayerIds.Contains(layer.Id),
                    FontSize = 12,
                    Margin = new Thickness(0, 2, 0, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = layer.Name
                };
                cb.Checked += LayerCheckBox_Changed;
                cb.Unchecked += LayerCheckBox_Changed;
                LayerCheckboxList.Children.Add(cb);
            }
        }

        private void LayerCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.Tag is string id)
            {
                if (cb.IsChecked == true) _selectedLayerIds.Add(id);
                else _selectedLayerIds.Remove(id);
                ApplySelectedLayers();
            }
        }

        private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var layer in _mainWindow.Layers)
                _selectedLayerIds.Add(layer.Id);
            PopulateLayerChecklist();
            ApplySelectedLayers();
        }

        private void BtnClearAll_Click(object sender, RoutedEventArgs e)
        {
            _selectedLayerIds.Clear();
            PopulateLayerChecklist();
            ApplySelectedLayers();
        }

        private void BtnSyncView_Click(object sender, RoutedEventArgs e)
        {
            UpdateSyncButtonVisual();
            if (IsViewSynced)
            {
                _mainWindow.SyncInitialCameraToViewer(this);
            }
        }

        private void UpdateSyncButtonVisual()
        {
            if (IsViewSynced)
            {
                BtnSyncView.Content = "🔗 Synced";
                BtnSyncView.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
                BtnSyncView.SetResourceReference(BorderBrushProperty, "AccentBrush");
                BtnSyncView.SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
            }
            else
            {
                BtnSyncView.Content = "🔓 Unlinked";
                BtnSyncView.SetResourceReference(BackgroundProperty, "ButtonBgBrush");
                BtnSyncView.SetResourceReference(BorderBrushProperty, "BorderDefaultBrush");
                BtnSyncView.SetResourceReference(ForegroundProperty, "TextMutedBrush");
            }
        }

        private void ApplySelectedLayers()
        {
            int count = _selectedLayerIds.Count;
            EmptyOverlay.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (_isViewerReady)
            {
                _mainWindow.ReplayLayersIntoViewer(this, _selectedLayerIds);
            }
        }
    }
}
