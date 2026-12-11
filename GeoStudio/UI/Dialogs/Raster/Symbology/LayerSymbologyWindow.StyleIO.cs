using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.Raster;
using GeoStudio.Raster.Services;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class LayerSymbologyWindow
    {
        private string _snapColorHex = "#10B981";
        private string? _snapFillColorHex;
        private double _snapStrokeWidth;
        private double _snapFillOpacity;
        private string _snapDashPattern = "solid";
        private double _snapPointRadius;
        private double _snapOpacity;
        private string _snapVectorRenderType = "single";
        private string? _snapShaderMode;
        private string? _snapPalette;
        private bool _snapIsElevation;
        private VectorSymbologyConfig _snapVectorCfg = new();
        private RasterSymbologyConfig _snapRasterCfg = new();
        private List<RasterClassItem> _snapLulcClasses = new();

        private void CaptureSnapshot(LayerItem layer)
        {
            _snapColorHex = layer.ColorHex;
            _snapFillColorHex = layer.FillColorHex;
            _snapStrokeWidth = layer.StrokeWidth;
            _snapFillOpacity = layer.FillOpacity;
            _snapDashPattern = layer.DashPattern;
            _snapPointRadius = layer.PointRadius;
            _snapOpacity = layer.Opacity;
            _snapVectorRenderType = layer.VectorRenderType;
            _snapShaderMode = layer.ShaderMode;
            _snapPalette = layer.Palette;
            _snapIsElevation = layer.IsElevation;
            _snapVectorCfg = (layer.VectorSymbology ?? new VectorSymbologyConfig()).Clone();
            _snapRasterCfg = (layer.RasterSymbology ?? new RasterSymbologyConfig()).Clone();
            _snapLulcClasses = layer.LulcClasses?.Select(c => new RasterClassItem
            {
                Value = c.Value, Label = c.Label, ColorHex = c.ColorHex,
                R = c.R, G = c.G, B = c.B, A = c.A, IsVisible = c.IsVisible
            }).ToList() ?? new List<RasterClassItem>();
        }

        private void ClearRasterCache()
        {
            try
            {
                string cacheDir = GdalCacheManager.GetCacheDirectory();
                string safeName = Path.GetFileNameWithoutExtension(_layer.FilePath);
                foreach (var f in Directory.GetFiles(cacheDir, $"*{safeName}*"))
                    try { File.Delete(f); } catch { }
            }
            catch { }
        }

        private void BtnStyleMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.ContextMenu != null)
            {
                btn.ContextMenu.PlacementTarget = btn;
                btn.ContextMenu.IsOpen = true;
            }
        }

        private void MenuSaveStyle_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "GeoStudio Style (*.geostyle.json)|*.geostyle.json|JSON (*.json)|*.json",
                FileName = $"{_layer.Name}.geostyle.json"
            };
            if (dlg.ShowDialog() != true) return;
            object payload = _layer.Type == LayerType.Vector
                ? new { type = "Vector", colorHex = _layer.ColorHex, fillColorHex = _layer.FillColorHex, strokeWidth = _layer.StrokeWidth, fillOpacity = _layer.FillOpacity, dashPattern = _layer.DashPattern, pointRadius = _layer.PointRadius, renderType = _layer.VectorRenderType, vectorConfig = _layer.VectorSymbology }
                : new { type = "Raster", shaderMode = _layer.ShaderMode, palette = _layer.Palette, rasterConfig = _layer.RasterSymbology };
            File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        }

        private void MenuLoadStyle_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "GeoStudio Style (*.geostyle.json;*.json)|*.geostyle.json;*.json" };
            if (dlg.ShowDialog() != true) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(dlg.FileName));
                var root = doc.RootElement;
                if (_layer.Type == LayerType.Vector && root.TryGetProperty("vectorConfig", out var vcEl))
                {
                    if (root.TryGetProperty("colorHex", out var ch)) _layer.ColorHex = ch.GetString() ?? _layer.ColorHex;
                    if (root.TryGetProperty("fillColorHex", out var fch)) _layer.FillColorHex = fch.GetString() ?? _layer.ColorHex;
                    if (root.TryGetProperty("strokeWidth", out var sw)) _layer.StrokeWidth = sw.GetDouble();
                    if (root.TryGetProperty("fillOpacity", out var fo)) _layer.FillOpacity = fo.GetDouble();
                    if (root.TryGetProperty("dashPattern", out var dp)) _layer.DashPattern = dp.GetString() ?? "solid";
                    if (root.TryGetProperty("pointRadius", out var pr)) _layer.PointRadius = pr.GetDouble();
                    if (root.TryGetProperty("renderType", out var rt)) _layer.VectorRenderType = rt.GetString() ?? "single";
                    _layer.VectorSymbology = JsonSerializer.Deserialize<VectorSymbologyConfig>(vcEl.GetRawText()) ?? new();
                    VectorPanel.Initialize(_main, _layer);
                }
                else if (_layer.Type != LayerType.Vector && root.TryGetProperty("rasterConfig", out var rcEl))
                {
                    if (root.TryGetProperty("shaderMode", out var sm)) _layer.ShaderMode = sm.GetString();
                    if (root.TryGetProperty("palette", out var pal)) _layer.Palette = pal.GetString();
                    _layer.RasterSymbology = JsonSerializer.Deserialize<RasterSymbologyConfig>(rcEl.GetRawText()) ?? new();
                    _classes.Clear();
                    LoadLayerInitialSymbology();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to load style: {ex.Message}", "Style", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void RestoreSnapshotAndClose()
        {
            _layer.ColorHex = _snapColorHex;
            _layer.FillColorHex = _snapFillColorHex ?? _snapColorHex;
            _layer.StrokeWidth = _snapStrokeWidth;
            _layer.FillOpacity = _snapFillOpacity;
            _layer.DashPattern = _snapDashPattern;
            _layer.PointRadius = _snapPointRadius;
            _layer.Opacity = _snapOpacity;
            _layer.VectorRenderType = _snapVectorRenderType;
            _layer.ShaderMode = _snapShaderMode;
            _layer.Palette = _snapPalette;
            _layer.IsElevation = _snapIsElevation;
            _layer.VectorSymbology = _snapVectorCfg.Clone();
            _layer.RasterSymbology = _snapRasterCfg.Clone();
            _layer.LulcClasses = new ObservableCollection<RasterClassItem>(_snapLulcClasses);

            if (_layer.Type == LayerType.Vector)
            {
                VectorPanel.Initialize(_main, _layer);
                VectorPanel.ApplySymbology();
            }
            else
            {
                RasterSymbologyService.ApplyRasterSymbologyConfig(_layer.FilePath, _layer.RasterSymbology);
                ClearRasterCache();
                _ = System.Threading.Tasks.Task.Run(() =>
                {
                    var meta = GdalOverviewGenerator.InspectAndGeneratePreview(_layer.FilePath, 2048, _layer.ShaderMode ?? "paletted", _layer.Palette ?? "LULC");
                    Dispatcher.Invoke(() =>
                    {
                        _main.PostMessageToMap(new
                        {
                            action = "updateRasterLayerStyle", id = _layer.Id, layerId = _layer.Id,
                            imageUrl = meta.PreviewUrl, imageUri = meta.PreviewUrl, shaderMode = _layer.ShaderMode,
                            palette = _layer.Palette, isElevation = _layer.IsElevation, opacity = _layer.Opacity,
                            blendMode = _layer.RasterSymbology.BlendMode, filter = ""
                        });
                    });
                });
            }
            Close();
        }
    }
}
