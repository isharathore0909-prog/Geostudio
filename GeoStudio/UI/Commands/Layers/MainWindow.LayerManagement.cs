using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.Raster;
using GeoStudio.PointCloud;

namespace GeoStudio
{
    public partial class MainWindow
    {
        private void UpdateLayerCount()
        {
            if (!_isInitialized || TxtLayerCount == null || TxtActiveLayer == null) return;
            TxtLayerCount.Text = Layers.Count.ToString();
            TxtActiveLayer.Text = Layers.Count > 0 ? $"Layer: {Layers[0].Name}" : "Layer: None";
        }

        internal void AddLayerToTop(LayerItem layer)
        {
            if (layer == null) return;
            Layers.Insert(0, layer);
            UpdateLayerCount();
            SyncMultiViewerLayerList();
        }

        internal void MoveLayer(LayerItem sourceLayer, LayerItem targetLayer)
        {
            if (sourceLayer == null || targetLayer == null || ReferenceEquals(sourceLayer, targetLayer)) return;

            int sourceIndex = Layers.IndexOf(sourceLayer);
            int targetIndex = Layers.IndexOf(targetLayer);
            if (sourceIndex < 0 || targetIndex < 0 || sourceIndex == targetIndex) return;

            Layers.Move(sourceIndex, targetIndex);

            if (LayersListControl?.ItemsSource is ObservableCollection<LayerItem> currentSource && currentSource != Layers)
            {
                int filteredSourceIdx = currentSource.IndexOf(sourceLayer);
                int filteredTargetIdx = currentSource.IndexOf(targetLayer);
                if (filteredSourceIdx >= 0 && filteredTargetIdx >= 0 && filteredSourceIdx != filteredTargetIdx)
                {
                    currentSource.Move(filteredSourceIdx, filteredTargetIdx);
                }
            }

            UpdateLayerCount();
            SyncLayerOrderToMap();
            SyncMultiViewerLayerList();
            TxtStatus.Text = $"Reordered layer '{sourceLayer.Name}'";
        }

        internal void SyncLayerOrderToMap()
        {
            var orderIds = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(Layers, l => l.Id));
            PostMessageToMap(new { action = "setLayerOrder", order = orderIds });
        }

        internal LayerItem? FindLayer(string id)
        {
            foreach (var item in Layers)
            {
                if (item.Id == id) return item;
            }
            return null;
        }

        internal void OpenLayerOptions(LayerItem? layer)
        {
            if (layer == null) return;
            var dlg = new UI.Dialogs.Layers.LayerOptionsWindow(this, layer);
            dlg.ShowDialog();
        }

        internal void RemoveLayer(LayerItem layer)
        {
            if (layer == null) return;
            string layerId = layer.Id;
            string layerName = layer.Name;
            var layerType = layer.Type;

            try
            {
                // 1. Remove from UI collections
                Layers.Remove(layer);

                if (LayersListControl?.ItemsSource is ObservableCollection<LayerItem> currentSource && currentSource != Layers)
                {
                    currentSource.Remove(layer);
                }

                // 2. Clear active raster if it matches the removed layer
                if (_activeRasterLayerId == layerId)
                {
                    _activeRasterLayerId = null;
                    _activeRasterFilePath = null;
                    _activeRasterShaderMode = null;
                    _activeRasterPalette = null;
                    _rasterCts?.Cancel();
                }

                // 3. Update UI layer counter
                UpdateLayerCount();
                SyncMultiViewerLayerList();

                // 4. ALWAYS inform MapEngine canvas to remove the layer and dismiss its widgets
                PostMessageToMap(new { action = "removeLayer", id = layerId, type = layerType.ToString() });

                // 5. Clean up caches safely
                if (layerType == LayerType.Raster)
                {
                    try { RasterTileService.Unregister(layerId); } catch { }
                }

                if (layerType == LayerType.Raster || Layers.Count == 0)
                {
                    _ = System.Threading.Tasks.Task.Run(() =>
                    {
                        try { GdalRasterService.ClearCache(); } catch { }
                    });
                }

                if (layerType == LayerType.PointCloud || Layers.Count == 0)
                {
                    try { DuckDbPointCloudService.Clear(); } catch { }
                }

                if (Layers.Count == 0)
                {
                    if (CardBenchmark != null) CardBenchmark.Visibility = Visibility.Collapsed;
                }

                TxtStatus.Text = $"Removed layer: {layerName}";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[RemoveLayer Error]: {ex.Message}");
                // Ensure canvas removes the layer even on unexpected failure
                try { PostMessageToMap(new { action = "removeLayer", id = layerId, type = layerType.ToString() }); } catch { }
                TxtStatus.Text = $"Removed layer: {layerName}";
            }
        }

        internal void ZoomToLayer(LayerItem layer)
        {
            if (layer == null) return;
            if (layer.BoundingBox != null)
            {
                PostMessageToMap(new { action = "zoomToExtent", bounds = layer.BoundingBox });
                TxtStatus.Text = $"Zoomed to layer: {layer.Name}";
            }
            else
            {
                PostMessageToMap(new { action = "zoomFull" });
            }
        }

        internal void LayerCheckBox_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.Tag is string layerId)
            {
                var layer = FindLayer(layerId);
                if (layer != null) layer.IsVisible = true;
                PostMessageToMap(new { action = "toggleLayer", id = layerId, visible = true, type = layer?.Type.ToString() });
            }
        }

        internal void LayerCheckBox_Unchecked(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.Tag is string layerId)
            {
                var layer = FindLayer(layerId);
                if (layer != null) layer.IsVisible = false;
                if (_activeRasterLayerId == layerId)
                {
                    _rasterCts?.Cancel();
                }
                PostMessageToMap(new { action = "toggleLayer", id = layerId, visible = false, type = layer?.Type.ToString() });
            }
        }

        internal void SetAllLayersVisibility(bool visible)
        {
            foreach (var layer in Layers)
            {
                if (layer.IsVisible == visible) continue;
                layer.IsVisible = visible;
                if (!visible && _activeRasterLayerId == layer.Id)
                {
                    _rasterCts?.Cancel();
                }
                PostMessageToMap(new { action = "toggleLayer", id = layer.Id, visible, type = layer.Type.ToString() });
            }
        }

        internal void LayerOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (sender is FrameworkElement fe)
            {
                var layer = fe.DataContext as LayerItem ?? (fe.Tag is string id ? FindLayer(id) : null);
                if (layer != null)
                {
                    layer.Opacity = e.NewValue;
                    PostMessageToMap(new { action = "setLayerOpacity", id = layer.Id, opacity = e.NewValue, type = layer.Type.ToString() });
                }
            }
        }

        internal void BtnRemoveLayer_Click(object sender, RoutedEventArgs e)
        {
            string? layerId = (sender as FrameworkElement)?.Tag as string;
            if (string.IsNullOrEmpty(layerId)) return;

            var layer = FindLayer(layerId);
            if (layer != null)
            {
                RemoveLayer(layer);
            }
        }

        internal void TxtSearchLayers_TextChanged(object sender, TextChangedEventArgs e)
        {
            string query = TxtSearchLayers.Text.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(query))
            {
                LayersListControl.ItemsSource = Layers;
                return;
            }

            var filtered = new ObservableCollection<LayerItem>();
            foreach (var item in Layers)
            {
                if (item.Name.ToLowerInvariant().Contains(query) || item.Details.ToLowerInvariant().Contains(query))
                {
                    filtered.Add(item);
                }
            }
            LayersListControl.ItemsSource = filtered;
        }

        internal void BtnZoomToLayer_Click(object sender, RoutedEventArgs e)
        {
            string? layerId = (sender as FrameworkElement)?.Tag as string;
            if (!string.IsNullOrEmpty(layerId))
            {
                var layer = FindLayer(layerId);
                if (layer != null)
                {
                    ZoomToLayer(layer);
                    return;
                }
            }
            PostMessageToMap(new { action = "zoomFull" });
        }

        internal void MenuToggleGpu_Click(object sender, RoutedEventArgs e)
        {
            string? layerId = (sender as FrameworkElement)?.Tag as string;
            if (string.IsNullOrEmpty(layerId)) return;
            var layer = FindLayer(layerId);
            if (layer != null)
            {
                layer.UseGpuAcceleration = !layer.UseGpuAcceleration;
                PostMessageToMap(new
                {
                    action = "toggleLayerGpu",
                    id = layer.Id,
                    useGpu = layer.UseGpuAcceleration
                });
                TxtStatus.Text = $"Layer '{layer.Name}' GPU Acceleration: {(layer.UseGpuAcceleration ? "Enabled" : "Disabled")}";
            }
        }

        internal void BtnSymbology_Click(object sender, RoutedEventArgs e)
        {
            string? layerId = (sender as FrameworkElement)?.Tag as string;
            LayerItem? layer = null;
            if (!string.IsNullOrEmpty(layerId))
            {
                layer = FindLayer(layerId);
            }
            else
            {
                layer = Layers.FirstOrDefault(l => l.IsVisible) ?? Layers.FirstOrDefault();
            }

            if (layer == null)
            {
                MessageBox.Show("Please select or load a layer to configure symbology.", "Layer Symbology", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new UI.Dialogs.Raster.LayerSymbologyWindow(this, layer);
            dlg.ShowDialog();
        }

        internal void OpenSetLayerCrsDialog(LayerItem? layer)
        {
            if (layer == null) return;
            var dlg = new UI.Dialogs.Layers.SetLayerCrsWindow(layer.Name, layer.Crs)
            {
                Owner = this
            };
            if (dlg.ShowDialog() == true)
            {
                SetLayerCrs(layer, dlg.SelectedCrs, dlg.SelectedCrsName, dlg.SelectedWkt);
            }
        }

        internal void SetLayerCrs(LayerItem layer, string crs, string? crsName = null, string? crsWkt = null)
        {
            if (layer == null) return;

            string normalized = string.IsNullOrWhiteSpace(crs)
                ? string.Empty
                : GeoStudio.Services.CrsService.NormalizeAuthorityId(crs);

            string resolvedName = !string.IsNullOrWhiteSpace(crsName)
                ? crsName
                : (string.IsNullOrEmpty(normalized) ? "Unknown CRS" : GeoStudio.Services.CrsService.ResolveCrsName(normalized));

            layer.Crs = string.IsNullOrEmpty(normalized) ? "Unknown" : normalized;
            layer.CrsName = resolvedName;
            layer.CrsWkt = crsWkt;

            if (!string.IsNullOrEmpty(normalized))
            {
                GeoStudio.Services.CrsService.AddRecentCrs(normalized, resolvedName);
            }

            MarkProjectDirty();
            TxtStatus.Text = $"Layer '{layer.Name}' CRS set to {layer.CrsDisplay}";
        }

        internal void SetProjectCrsFromLayer(LayerItem? layer)
        {
            if (layer == null) return;
            string crs = string.IsNullOrWhiteSpace(layer.Crs) ? "EPSG:4326" : layer.Crs;
            SetProjectCrs(crs, layer.CrsName);
        }

        internal void OpenSetProjectCrsDialog()
        {
            string current = TxtCrs?.Text?.Replace("CRS:", "").Trim() ?? "EPSG:4326";
            var dlg = new UI.Dialogs.Layers.SetLayerCrsWindow(null, current, isProjectCrs: true)
            {
                Owner = this
            };
            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.SelectedCrs))
            {
                SetProjectCrs(dlg.SelectedCrs, dlg.SelectedCrsName);
            }
        }

        internal void SetProjectCrs(string crs, string? crsName = null)
        {
            string normalized = GeoStudio.Services.CrsService.NormalizeAuthorityId(crs);
            if (TxtCrs != null)
            {
                TxtCrs.Text = $"CRS: {normalized}";
            }
            GeoStudio.Services.CrsService.AddRecentCrs(normalized, crsName);
            MarkProjectDirty();
            TxtStatus.Text = string.IsNullOrWhiteSpace(crsName)
                ? $"Project CRS set to {normalized}"
                : $"Project CRS set to {normalized} ({crsName})";
        }
    }
}
