using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Python;
using GeoStudio.DuckDB;
using GeoStudio.Raster;
using GeoStudio.Models;
using GeoStudio.UI;
using GeoStudio.UI.Dialogs;

namespace GeoStudio
{
    public partial class MainWindow
    {
        #region Terrain & Elevation Shader Handlers

        private async void ApplyActiveShader(string shaderMode, string? paletteName = null)
        {
            var activeLayer = Layers.LastOrDefault(l => l.Type == LayerType.Raster);
            if (activeLayer == null || string.IsNullOrEmpty(activeLayer.FilePath) || !File.Exists(activeLayer.FilePath))
            {
                TxtStatus.Text = "Please load a DEM / Elevation raster layer first.";
                return;
            }

            if (string.IsNullOrEmpty(paletteName))
            {
                string atlasText = (ComboAtlas.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Atlas";
                if (atlasText.Contains("Terrain")) paletteName = "TERRAIN";
                else if (atlasText.Contains("Magma")) paletteName = "MAGMA";
                else if (atlasText.Contains("Viridis")) paletteName = "VIRIDIS";
                else paletteName = "GLOBAL_MAPPER_ATLAS";
            }

            string filePath = activeLayer.FilePath;
            _activeRasterFilePath = filePath;
            _activeRasterLayerId = activeLayer.Id;
            _activeRasterShaderMode = shaderMode;
            _activeRasterPalette = paletteName;
            activeLayer.ShaderMode = shaderMode;
            activeLayer.Palette = paletteName;
            activeLayer.IsElevation = true;

            TxtStatus.Text = $"Computing {shaderMode.ToUpperInvariant()} shader for {activeLayer.Name}...";
            if (ProgressBarFileLoad != null) ProgressBarFileLoad.Visibility = Visibility.Visible;

            var sw = Stopwatch.StartNew();
            try
            {
                var meta = await Task.Run(() => GdalRasterService.ApplyTerrainShader(filePath, shaderMode, paletteName));
                long calcMs = sw.ElapsedMilliseconds;

                if (!string.IsNullOrEmpty(meta.PreviewUrl))
                {
                    if (meta.MinElevation != 0 || meta.MaxElevation != 0)
                    {
                        activeLayer.MinElevation = meta.MinElevation;
                        activeLayer.MaxElevation = meta.MaxElevation;
                    }

                    PostMessageToMap(new
                    {
                        action = "updateRasterOverview",
                        id = activeLayer.Id,
                        name = activeLayer.Name,
                        bounds = meta.BoundingBox,
                        imageUrl = meta.PreviewUrl,
                        shaderMode = shaderMode,
                        palette = paletteName,
                        minElev = activeLayer.MinElevation,
                        maxElev = activeLayer.MaxElevation,
                        isElevation = true,
                        visible = activeLayer.IsVisible
                    });
                    TxtStatus.Text = $"Applied {shaderMode.ToUpperInvariant()} to {activeLayer.Name} in {calcMs}ms • Real-time elevation engine ready";
                }

                if (string.Equals(shaderMode, "slope", StringComparison.OrdinalIgnoreCase))
                {
                    await GenerateTemporarySlopeLayerAsync(filePath);
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Terrain shader error: {ex.Message}";
            }
            finally
            {
                if (ProgressBarFileLoad != null) ProgressBarFileLoad.Visibility = Visibility.Collapsed;
            }
        }

        private async Task GenerateTemporarySlopeLayerAsync(string demFilePath)
        {
            string slopeDir = Path.Combine(Path.GetTempPath(), "GeoStudio", "Slope");
            Directory.CreateDirectory(slopeDir);
            string baseName = Path.GetFileNameWithoutExtension(demFilePath);
            string tempSlopePath = Path.Combine(slopeDir, $"{baseName}_slope_{Guid.NewGuid().ToString("N")[..6]}.tif");

            TxtStatus.Text = $"Generating temporary Slope GeoTIFF for {Path.GetFileName(demFilePath)}...";
            var res = await PythonPipelineService.ExecuteTaskAsync(
                task: "terrain",
                inputFile: demFilePath,
                outputFile: tempSlopePath,
                mode: "slope",
                param1: "percent",
                onProgress: (pct, msg) => Dispatcher.Invoke(() => TxtStatus.Text = $"Slope ({pct}%): {msg}"));

            if (res.Success && File.Exists(tempSlopePath))
            {
                await LoadRasterFile(tempSlopePath, zoomTo: false);
                TxtStatus.Text = $"Temporary Slope layer created: {tempSlopePath}";
            }
            else
            {
                TxtStatus.Text = $"Slope shader applied (temp GeoTIFF generation skipped: {res.ErrorMessage})";
            }
        }

        internal void ComboShader_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized || TxtStatus == null || ComboShader.SelectedItem == null) return;
            string text = (ComboShader.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
            if (text.Contains("Shader ▾")) return;

            string mode = "atlas";
            if (text.Contains("Atlas")) mode = "atlas";
            else if (text.Contains("Elevation")) mode = "terrain";
            else if (text.Contains("Slope")) mode = "slope";
            else if (text.Contains("Aspect")) mode = "aspect";
            else if (text.Contains("Hillshade")) mode = "hillshade";
            else if (text.Contains("TRI")) mode = "tri";
            else if (text.Contains("TPI")) mode = "tpi";
            else if (text.Contains("TWI")) mode = "twi";
            else if (text.Contains("Curvature")) mode = "curvature";

            ApplyActiveShader(mode);
        }

        internal void ComboAtlas_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized || TxtStatus == null || ComboAtlas.SelectedItem == null) return;
            string text = (ComboAtlas.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
            if (text.Contains("Atlas ▾")) return;

            string palette = "GLOBAL_MAPPER_ATLAS";
            if (text.Contains("Terrain")) palette = "TERRAIN";
            else if (text.Contains("Magma")) palette = "MAGMA";
            else if (text.Contains("Viridis")) palette = "VIRIDIS";

            ApplyActiveShader("atlas", palette);
        }

        internal void MenuElevation_Click(object sender, RoutedEventArgs e) =>
            ApplyActiveShader("atlas", "GLOBAL_MAPPER_ATLAS");

        internal void MenuHillshade_Click(object sender, RoutedEventArgs e) =>
            ApplyActiveShader("hillshade");

        internal void MenuSlope_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetElevationRasterLayers("Slope Analysis", "Please load a DEM / Elevation raster layer first.", out var rasterLayers))
                return;

            var activeRaster = (_activeRasterLayerId != null ? FindLayer(_activeRasterLayerId) : null)
                ?? rasterLayers.LastOrDefault();

            var win = new GeoStudio.UI.Dialogs.Common.GenericToolDialog(
                this,
                GeoStudio.UI.Dialogs.Common.ToolSchemas.Slope(activeRaster?.FilePath, async (slopeFilePath, zoomTo) =>
                {
                    await LoadRasterFile(slopeFilePath, zoomTo: zoomTo);
                    TxtStatus.Text = $"Slope raster generated: {Path.GetFileName(slopeFilePath)}";
                }));
            win.ShowDialog();
        }

        internal void MenuAspect_Click(object sender, RoutedEventArgs e) =>
            ApplyActiveShader("aspect");

        internal void MenuTri_Click(object sender, RoutedEventArgs e) =>
            ApplyActiveShader("tri");

        internal void MenuTpi_Click(object sender, RoutedEventArgs e) =>
            ApplyActiveShader("tpi");

        internal void MenuTwi_Click(object sender, RoutedEventArgs e) =>
            ApplyActiveShader("twi");

        internal void MenuCurvature_Click(object sender, RoutedEventArgs e) =>
            ApplyActiveShader("curvature");

        internal void MenuProfile_Click(object sender, RoutedEventArgs e)
        {
            var activeRaster = (_activeRasterLayerId != null ? FindLayer(_activeRasterLayerId) : null)
                ?? Layers.LastOrDefault(l => (l.Type == LayerType.Raster || l.Type == LayerType.Elevation) && l.IsElevation && !string.IsNullOrEmpty(l.FilePath) && File.Exists(l.FilePath))
                ?? Layers.LastOrDefault(l => (l.Type == LayerType.Raster || l.Type == LayerType.Elevation) && !string.IsNullOrEmpty(l.FilePath) && File.Exists(l.FilePath));
            if (activeRaster == null || string.IsNullOrEmpty(activeRaster.FilePath) || !File.Exists(activeRaster.FilePath))
            {
                MessageBox.Show("Please load a DEM / Elevation raster layer first.", "Elevation Profile", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            PostMessageToMap(new { action = "clearProfileLine" });
            PostMessageToMap(new { action = "setTool", tool = "elevation_profile" });
            TxtStatus.Text = $"Elevation Profile tool active: Click two points across {activeRaster.Name} on map canvas to extract cross-section transect.";
        }

        private bool TryGetElevationRasterLayers(string title, string emptyMessage, out System.Collections.Generic.List<LayerItem> layers, bool requireExistingFile = true)
        {
            layers = Layers.Where(l =>
                (l.Type == LayerType.Raster || l.Type == LayerType.Elevation) &&
                (!requireExistingFile || (!string.IsNullOrEmpty(l.FilePath) && File.Exists(l.FilePath)))).ToList();
            if (layers.Count == 0)
            {
                MessageBox.Show(emptyMessage, title, MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }
            return true;
        }

        internal void MenuContour_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetElevationRasterLayers("Contour Generator", "Please load a DEM / Elevation raster layer first.", out var rasterLayers))
                return;

            var activeRaster = (_activeRasterLayerId != null ? FindLayer(_activeRasterLayerId) : null)
                ?? rasterLayers.LastOrDefault();

            var win = new GeoStudio.UI.Dialogs.Common.GenericToolDialog(
                this,
                GeoStudio.UI.Dialogs.Common.ToolSchemas.Contour(activeRaster?.FilePath, (contourFilePath, colorHex, zoomTo, interval) =>
                {
                    LoadVectorFile(contourFilePath, customColor: colorHex, isContour: true, zoomTo: zoomTo, contourInterval: interval);
                    TxtStatus.Text = $"Contours generated and rendered on canvas: {Path.GetFileName(contourFilePath)}";
                }));
            win.ShowDialog();
        }

        internal void MenuCutFill_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetElevationRasterLayers("Cut & Fill Volume", "Please load at least one DEM elevation raster surface (e.g. DTM or DSM) to compute Cut & Fill earthwork volumes.", out var rasterLayers, requireExistingFile: false))
                return;

            var win = new CutFillWindow(rasterLayers);
            win.Owner = this;
            win.ShowDialog();
        }

        internal void MenuWatershed_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetElevationRasterLayers("Watershed Analysis", "Please load a DEM / Elevation raster layer first before running Watershed Delineation.", out _))
                return;

            var win = new GeoStudio.UI.Dialogs.Common.GenericToolDialog(
                this,
                GeoStudio.UI.Dialogs.Common.ToolSchemas.Watershed(this, _activeRasterFilePath));
            win.ShowDialog();
        }

        internal void MenuVolumetric_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetElevationRasterLayers("Volumetric Analysis", "Please load at least one DEM elevation raster surface to compute Volumetrics & Stage-Storage Capacity.", out var rasterLayers))
                return;

            var win = new GeoStudio.UI.Dialogs.Terrain.VolumetricAnalysisWindow(rasterLayers);
            win.Owner = this;
            win.ShowDialog();
        }

        internal void MenuViewshed_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetElevationRasterLayers("Viewshed Analysis", "Please load a DEM / Elevation raster layer first before running 3D Viewshed Line-of-Sight Analysis.", out _))
                return;

            var win = new GeoStudio.UI.Dialogs.Common.GenericToolDialog(
                this,
                GeoStudio.UI.Dialogs.Common.ToolSchemas.Viewshed(this, _activeRasterFilePath));
            win.ShowDialog();
        }

        internal void MenuLulc_Click(object sender, RoutedEventArgs e)
        {
            var win = new GeoStudio.UI.Dialogs.Raster.LulcIntelligenceWindow(this);
            win.Owner = this;
            win.ShowDialog();
        }

        internal void Btn3dMesh_Click(object sender, RoutedEventArgs e)
        {
            var visible = Layers.FirstOrDefault(l =>
                l.IsVisible &&
                (l.Type == LayerType.PointCloud || l.Type == LayerType.Elevation || l.Type == LayerType.Raster) &&
                !string.IsNullOrEmpty(l.FilePath));

            string? targetFile = visible?.FilePath
                ?? _activeRasterFilePath
                ?? Layers.FirstOrDefault(l =>
                    (l.Type == LayerType.PointCloud || l.Type == LayerType.Elevation || l.Type == LayerType.Raster) &&
                    !string.IsNullOrEmpty(l.FilePath))?.FilePath;

            if (string.IsNullOrEmpty(targetFile) || !System.IO.File.Exists(targetFile))
            {
                System.Windows.MessageBox.Show(this,
                    "Please load or select a LAZ/LAS Point Cloud or DEM/DTM/DSM Raster layer first.",
                    "3D Workstation", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            TxtStatus.Text = $"Opening 3D Workstation: {System.IO.Path.GetFileName(targetFile)}";
            var win = new GeoStudio.Viewer3D.Viewer3DWindow(targetFile, this);
            win.Show();
        }
        #endregion
    }
}
