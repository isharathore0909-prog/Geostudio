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
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    Margin = new Thickness(4, 8, 4, 8)
                });
                return;
            }

            foreach (var layer in _mainWindow.Layers)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var cb = new CheckBox
                {
                    Content = layer.Name,
                    Tag = layer.Id,
                    IsChecked = _selectedLayerIds.Contains(layer.Id),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = layer.Name
                };
                cb.Checked += LayerCheckBox_Changed;
                cb.Unchecked += LayerCheckBox_Changed;
                Grid.SetColumn(cb, 0);

                var badge = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = layer.Type.ToString(),
                        FontSize = 9.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85))
                    }
                };
                Grid.SetColumn(badge, 1);

                row.Children.Add(cb);
                row.Children.Add(badge);
                LayerCheckboxList.Children.Add(row);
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
                BtnSyncView.Background = new SolidColorBrush(Color.FromRgb(224, 242, 254));
                BtnSyncView.BorderBrush = new SolidColorBrush(Color.FromRgb(2, 132, 199));
                BtnSyncView.Foreground = new SolidColorBrush(Color.FromRgb(3, 105, 161));
            }
            else
            {
                BtnSyncView.Content = "🔓 Unlinked";
                BtnSyncView.Background = new SolidColorBrush(Color.FromRgb(255, 255, 255));
                BtnSyncView.BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225));
                BtnSyncView.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            }
        }

        private void ApplySelectedLayers()
        {
            int count = _selectedLayerIds.Count;
            TxtLayerCountBadge.Text = count == 0 ? "Empty" : (count == 1 ? "1 layer" : $"{count} layers");
            EmptyOverlay.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (_isViewerReady)
            {
                _mainWindow.ReplayLayersIntoViewer(this, _selectedLayerIds);
            }
        }
    }
}
