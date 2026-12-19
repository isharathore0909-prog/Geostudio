using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using GeoStudio.Models;
using GeoStudio.Services;
using Microsoft.Win32;

namespace GeoStudio
{
    public partial class MainWindow
    {
        internal async Task<bool> HasSelectedFeaturesAsync(LayerItem? layer)
        {
            if (layer == null || layer.Type != LayerType.Vector || MapWebView?.CoreWebView2 == null)
                return false;

            try
            {
                string escapedId = JsonSerializer.Serialize(layer.Id);
                string res = await MapWebView.CoreWebView2.ExecuteScriptAsync(
                    $"window.geoStudioGetSelectionCount ? window.geoStudioGetSelectionCount({escapedId}) : 0");
                return int.TryParse(res, out int count) && count > 0;
            }
            catch
            {
                return false;
            }
        }

        internal async void OpenSaveVectorLayerDialog(LayerItem? layer, bool saveOnlySelected)
        {
            if (layer == null || layer.Type != LayerType.Vector) return;

            string? selectedGeoJson = null;
            string? inlineLayerGeoJson = null;
            double[]? mapExtent = null;

            if (MapWebView?.CoreWebView2 != null)
            {
                try
                {
                    string escapedId = JsonSerializer.Serialize(layer.Id);
                    string selRaw = await MapWebView.CoreWebView2.ExecuteScriptAsync(
                        $"window.geoStudioGetSelectedGeoJson ? window.geoStudioGetSelectedGeoJson({escapedId}) : ''");
                    selectedGeoJson = JsonSerializer.Deserialize<string>(selRaw);

                    if (string.IsNullOrWhiteSpace(layer.FilePath) || !File.Exists(layer.FilePath))
                    {
                        string layerRaw = await MapWebView.CoreWebView2.ExecuteScriptAsync(
                            $"window.geoStudioGetLayerGeoJson ? window.geoStudioGetLayerGeoJson({escapedId}) : ''");
                        inlineLayerGeoJson = JsonSerializer.Deserialize<string>(layerRaw);
                    }

                    string extRaw = await MapWebView.CoreWebView2.ExecuteScriptAsync(
                        "window.geoStudioGetMapExtent4326 ? window.geoStudioGetMapExtent4326() : null");
                    if (!string.IsNullOrWhiteSpace(extRaw) && extRaw != "null")
                    {
                        mapExtent = JsonSerializer.Deserialize<double[]>(extRaw);
                    }
                }
                catch { }
            }

            if (saveOnlySelected && string.IsNullOrWhiteSpace(selectedGeoJson))
            {
                MessageBox.Show("No features are currently selected in this layer.", "Save Selected Features As",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string projectCrs = TxtCrs?.Text?.Replace("CRS:", "").Trim() ?? "EPSG:4326";
            var dlg = new UI.Dialogs.Vector.SaveVectorLayerWindow(
                layer,
                projectCrs,
                saveOnlySelectedDefault: saveOnlySelected,
                selectedFeaturesGeoJson: selectedGeoJson,
                inlineLayerGeoJson: inlineLayerGeoJson,
                getMapExtent4326: () => mapExtent)
            {
                Owner = this
            };

            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.ExportedFilePath))
            {
                TxtStatus.Text = $"Exported vector layer to {Path.GetFileName(dlg.ExportedFilePath)}";
                if (dlg.AddSavedFileToMap && File.Exists(dlg.ExportedFilePath))
                {
                    LoadVectorFile(dlg.ExportedFilePath);
                }
            }
        }

        internal async void OpenSaveRasterLayerDialog(LayerItem? layer)
        {
            if (layer == null || (layer.Type != LayerType.Raster && layer.Type != LayerType.Elevation)) return;

            double[]? mapExtent = null;
            if (MapWebView?.CoreWebView2 != null)
            {
                try
                {
                    string extRaw = await MapWebView.CoreWebView2.ExecuteScriptAsync(
                        "window.geoStudioGetMapExtent4326 ? window.geoStudioGetMapExtent4326() : null");
                    if (!string.IsNullOrWhiteSpace(extRaw) && extRaw != "null")
                    {
                        mapExtent = JsonSerializer.Deserialize<double[]>(extRaw);
                    }
                }
                catch { }
            }

            string projectCrs = TxtCrs?.Text?.Replace("CRS:", "").Trim() ?? "EPSG:4326";
            var dlg = new UI.Dialogs.Raster.SaveRasterLayerWindow(
                layer,
                projectCrs,
                getMapExtent4326: () => mapExtent)
            {
                Owner = this
            };

            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.ExportedFilePath))
            {
                TxtStatus.Text = $"Exported raster layer to {Path.GetFileName(dlg.ExportedFilePath)}";
                if (dlg.AddSavedFileToMap && File.Exists(dlg.ExportedFilePath))
                {
                    await LoadRasterFile(dlg.ExportedFilePath);
                }
            }
        }

        internal void SaveLayerDefinitionFile(LayerItem? layer)
        {
            if (layer == null) return;

            var dlg = new SaveFileDialog
            {
                Title = "Save as Layer Definition File",
                Filter = "GeoStudio Layer Definition (*.geolyr)|*.geolyr|JSON File (*.json)|*.json",
                DefaultExt = ".geolyr",
                AddExtension = true,
                FileName = $"{layer.Name}.geolyr"
            };

            if (dlg.ShowDialog(this) != true) return;

            try
            {
                var snapshot = ProjectService.CreateSnapshot(null, DateTime.UtcNow, _currentExtent, new[] { layer });
                var json = JsonSerializer.Serialize(snapshot.Layers[0], new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(dlg.FileName, json);
                TxtStatus.Text = $"Saved layer definition to {Path.GetFileName(dlg.FileName)}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to save layer definition file:\n{ex.Message}", "Save Layer Definition",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
