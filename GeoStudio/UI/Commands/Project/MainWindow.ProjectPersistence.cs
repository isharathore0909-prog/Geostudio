using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using GeoStudio.Models;
using GeoStudio.Services;
using GeoStudio.UI.Dialogs.Project;
using Microsoft.Win32;

namespace GeoStudio
{
    public partial class MainWindow
    {
        #region Project Persistence & Restoration
        private async Task<bool> SaveProjectInteractiveAsync(bool forceSaveAs)
        {
            string? targetPath = _currentProjectPath;
            if (forceSaveAs || string.IsNullOrEmpty(targetPath))
            {
                var dlg = new SaveFileDialog
                {
                    Title = forceSaveAs ? "Save GeoStudio Project As" : "Save GeoStudio Project",
                    Filter = "GeoStudio Project (*.geoproj)|*.geoproj|Portable Project Bundle (*.geoproz)|*.geoproz",
                    DefaultExt = ".geoproj",
                    AddExtension = true,
                    FileName = string.IsNullOrEmpty(_currentProjectPath)
                        ? "Untitled_Project.geoproj"
                        : Path.GetFileName(_currentProjectPath)
                };
                if (dlg.ShowDialog() != true) return false;
                targetPath = dlg.FileName;
            }

            try
            {
                var snapshot = ProjectService.CreateSnapshot(_currentProjectPath, _projectCreatedAt, _currentExtent, Layers);
                await ProjectService.SaveProjectAsync(targetPath, snapshot);
                _currentProjectPath = Path.GetFullPath(targetPath);
                _projectCreatedAt = snapshot.CreatedAt;
                _isProjectDirty = false;
                UpdateProjectTitle();
                TxtStatus.Text = $"Project saved to {Path.GetFileName(_currentProjectPath)}";
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to save project:\n{ex.Message}", "Save Project", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        public async Task OpenProjectFromPathAsync(string filePath)
        {
            ProjectLoadResult loadResult;
            try
            {
                // Transactional validation before modifying the current workspace
                loadResult = await ProjectService.LoadProjectAsync(filePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not open project:\n{ex.Message}", "Open Project", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var project = loadResult.Project;
            var layersToLoad = new List<ProjectLayerDto>(project.Layers);

            if (loadResult.MissingLayers.Count > 0)
            {
                var recoveryDlg = new MissingLayersDialog(loadResult.MissingLayers) { Owner = this };
                if (recoveryDlg.ShowDialog() != true)
                {
                    TxtStatus.Text = "Project open cancelled";
                    return;
                }

                foreach (var item in recoveryDlg.Items)
                {
                    if (item.Resolution == MissingLayerResolution.Locate && !string.IsNullOrEmpty(item.ResolvedPath))
                        item.LayerDto.FilePath = item.ResolvedPath;
                    else
                        layersToLoad.Remove(item.LayerDto);
                }
            }

            _isRestoringProject = true;
            try
            {
                // Preserve disk caches (GDAL overviews & vector GeoJSON) so reopening projects is fast
                ResetWorkspaceForProject(clearCaches: false);

                var priorityGroups = layersToLoad
                    .GroupBy(GetLayerRestorePriority)
                    .OrderBy(g => g.Key);

                foreach (var group in priorityGroups)
                {
                    await Task.WhenAll(group.OrderBy(l => l.Order).Select(RestoreLayerAsync));
                }

                ReconcileLayerOrder(layersToLoad);

                if (project.Viewport != null)
                {
                    _currentExtent = (project.Viewport.Lon, project.Viewport.Lat, project.Viewport.Zoom);
                    PostMessageToMap(new
                    {
                        action = "setCenterZoom",
                        lon = project.Viewport.Lon,
                        lat = project.Viewport.Lat,
                        zoom = project.Viewport.Zoom
                    });
                }

                _currentProjectPath = Path.GetFullPath(filePath);
                _projectCreatedAt = project.CreatedAt;
                _isProjectDirty = false;
                ProjectService.AddRecentProject(_currentProjectPath);
                UpdateProjectTitle();
                TxtStatus.Text = $"Loaded project: {Path.GetFileName(_currentProjectPath)} ({Layers.Count} layers)";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error restoring project layers:\n{ex.Message}", "Open Project", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _isRestoringProject = false;
            }
        }

        private void ReconcileLayerOrder(List<ProjectLayerDto> layersToLoad)
        {
            var orderMap = layersToLoad.ToDictionary(l => l.Id, l => l.Order);
            var sorted = Layers.OrderBy(l => orderMap.TryGetValue(l.Id, out int ord) ? ord : int.MaxValue).ToList();
            for (int targetIdx = 0; targetIdx < sorted.Count; targetIdx++)
            {
                int currentIdx = Layers.IndexOf(sorted[targetIdx]);
                if (currentIdx >= 0 && currentIdx != targetIdx)
                    Layers.Move(currentIdx, targetIdx);
            }
            UpdateLayerCount();
            SyncLayerOrderToMap();
            SyncMultiViewerLayerList();
        }

        private static int GetLayerRestorePriority(ProjectLayerDto dto) => dto.Type switch
        {
            LayerType.Basemap => 0,
            LayerType.Elevation => 1,
            LayerType.Raster => 2,
            LayerType.Vector => 3,
            LayerType.PointCloud => 4,
            _ => 5
        };

        private async Task RestoreLayerAsync(ProjectLayerDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.FilePath) || !File.Exists(dto.FilePath)) return;

            switch (dto.Type)
            {
                case LayerType.Vector:
                    await LoadVectorFileAsync(dto.FilePath, customColor: dto.ColorHex, zoomTo: false, existingLayerId: dto.Id, initialVisible: dto.IsVisible, initialOpacity: dto.Opacity);
                    break;
                case LayerType.Raster:
                case LayerType.Elevation:
                    await LoadRasterFile(dto.FilePath, existingLayerId: dto.Id, zoomTo: false, initialVisible: dto.IsVisible, initialOpacity: dto.Opacity);
                    break;
                case LayerType.PointCloud:
                    await LoadLidarFile(dto.FilePath, existingLayerId: dto.Id);
                    if (!dto.IsVisible)
                        PostMessageToMap(new { action = "toggleLayer", id = dto.Id, visible = false, type = dto.Type.ToString() });
                    if (Math.Abs(dto.Opacity - 1.0) > 0.001)
                        PostMessageToMap(new { action = "setLayerOpacity", id = dto.Id, opacity = dto.Opacity, type = dto.Type.ToString() });
                    break;
            }

            var restored = FindLayer(dto.Id);
            if (restored == null) return;

            restored.Name = string.IsNullOrWhiteSpace(dto.Name) ? restored.Name : dto.Name;
            restored.IsVisible = dto.IsVisible;
            restored.Opacity = dto.Opacity;
            restored.UseGpuAcceleration = dto.UseGpuAcceleration;
            if (!string.IsNullOrWhiteSpace(dto.Crs))
            {
                restored.Crs = dto.Crs;
                restored.CrsName = string.IsNullOrWhiteSpace(dto.CrsName)
                    ? GeoStudio.Services.CrsService.ResolveCrsName(dto.Crs)
                    : dto.CrsName;
            }

            if (dto.Type == LayerType.Vector)
            {
                restored.ColorHex = dto.ColorHex;
                restored.FillColorHex = dto.FillColorHex ?? dto.ColorHex;
                restored.StrokeWidth = dto.StrokeWidth;
                restored.FillOpacity = dto.FillOpacity;
                restored.DashPattern = dto.DashPattern;
                restored.PointRadius = dto.PointRadius;
                restored.VectorRenderType = dto.VectorRenderType;
                restored.VectorSymbology = dto.VectorSymbology?.Clone() ?? new VectorSymbologyConfig();
                var vCfg = restored.VectorSymbology;

                if (restored.VectorRenderType == "categorized" && vCfg.Categories.Count > 0)
                    restored.LulcClasses = new System.Collections.ObjectModel.ObservableCollection<GeoStudio.Raster.Services.RasterClassItem>(
                        vCfg.Categories.Select((c, idx) => new GeoStudio.Raster.Services.RasterClassItem { Value = idx, Label = c.Label, ColorHex = c.ColorHex, IsVisible = c.IsVisible }));
                else if (restored.VectorRenderType == "graduated" && vCfg.GraduatedRanges.Count > 0)
                    restored.LulcClasses = new System.Collections.ObjectModel.ObservableCollection<GeoStudio.Raster.Services.RasterClassItem>(
                        vCfg.GraduatedRanges.Select((g, idx) => new GeoStudio.Raster.Services.RasterClassItem { Value = idx, Label = g.Label, ColorHex = g.ColorHex, IsVisible = g.IsVisible }));
                else if (restored.VectorRenderType == "rule" && vCfg.Rules.Count > 0)
                    restored.LulcClasses = new System.Collections.ObjectModel.ObservableCollection<GeoStudio.Raster.Services.RasterClassItem>(
                        vCfg.Rules.Select((r, idx) => new GeoStudio.Raster.Services.RasterClassItem { Value = idx, Label = r.Label, ColorHex = r.ColorHex, IsVisible = r.IsVisible }));

                PostMessageToMap(new
                {
                    action = "updateVectorLayerStyle",
                    id = restored.Id,
                    mode = restored.VectorRenderType,
                    attributeField = restored.VectorRenderType == "categorized" ? vCfg.CategorizedField : (restored.VectorRenderType == "graduated" ? vCfg.GraduatedField : null),
                    categories = vCfg.Categories.Select(c => new { value = c.Value, color = c.ColorHex, visible = c.IsVisible }).ToArray(),
                    ranges = vCfg.GraduatedRanges.Select(g => new { min = g.Min, max = g.Max, color = g.ColorHex, visible = g.IsVisible }).ToArray(),
                    rules = vCfg.Rules.Select(r => new { label = r.Label, expression = r.Expression, color = r.ColorHex, visible = r.IsVisible }).ToArray(),
                    maskColor = vCfg.InvertedMaskColor,
                    maskOpacity = vCfg.InvertedMaskOpacity,
                    heightField = vCfg.HeightField25D,
                    angle = vCfg.Angle25D,
                    roofColor = vCfg.RoofColor25D,
                    wallColor = vCfg.WallColor25D,
                    color = restored.ColorHex,
                    strokeColor = restored.ColorHex,
                    fillColor = restored.FillColorHex,
                    strokeWidth = restored.StrokeWidth,
                    fillOpacity = restored.FillOpacity,
                    dashPattern = restored.DashPattern,
                    markerShape = vCfg.MarkerShape,
                    pointRadius = restored.PointRadius,
                    blendMode = vCfg.BlendMode,
                    opacity = restored.Opacity
                });
            }
            else if (dto.Type == LayerType.Raster || dto.Type == LayerType.Elevation)
            {
                if (!string.IsNullOrEmpty(dto.ShaderMode)) restored.ShaderMode = dto.ShaderMode;
                if (!string.IsNullOrEmpty(dto.Palette)) restored.Palette = dto.Palette;
                restored.IsElevation = dto.IsElevation;
                if (dto.RasterSymbology != null)
                {
                    restored.RasterSymbology = dto.RasterSymbology.Clone();
                    GeoStudio.Raster.Services.RasterSymbologyService.ApplyRasterSymbologyConfig(restored.FilePath, restored.RasterSymbology);
                    if (restored.RasterSymbology.Classes.Count > 0)
                    {
                        restored.LulcClasses = new System.Collections.ObjectModel.ObservableCollection<GeoStudio.Raster.Services.RasterClassItem>(
                            restored.RasterSymbology.Classes.Where(c => c.Value != 0 && c.A > 0 && c.IsVisible)
                            .Select(c => new GeoStudio.Raster.Services.RasterClassItem { Value = c.Value, Label = c.Label, ColorHex = c.ColorHex, R = c.R, G = c.G, B = c.B, A = c.A, IsVisible = c.IsVisible }));
                    }
                    var rCfg = restored.RasterSymbology;
                    var meta = await Task.Run(() => GeoStudio.Raster.GdalOverviewGenerator.InspectAndGeneratePreview(
                        restored.FilePath, 2048, restored.ShaderMode ?? "paletted", restored.Palette ?? "LULC"));
                    PostMessageToMap(new
                    {
                        action = "updateRasterLayerStyle",
                        id = restored.Id,
                        layerId = restored.Id,
                        imageUrl = meta.PreviewUrl,
                        imageUri = meta.PreviewUrl,
                        shaderMode = restored.ShaderMode,
                        palette = restored.Palette,
                        isElevation = restored.IsElevation,
                        opacity = restored.Opacity,
                        blendMode = rCfg.BlendMode,
                        interpolate = rCfg.ResampleIn != "nearest"
                    });
                }
            }
            else if (dto.Type == LayerType.PointCloud && dto.LidarClassVisibility != null && restored.LidarClasses.Count > 0)
            {
                restored.IsClassificationActive = dto.IsClassificationActive;
                foreach (var cls in restored.LidarClasses)
                {
                    if (dto.LidarClassVisibility.TryGetValue(cls.ClassId, out bool isSel))
                        cls.IsSelected = isSel;
                }
                var selectedIds = restored.LidarClasses.Where(c => c.IsSelected).Select(c => c.ClassId).ToList();
                if (selectedIds.Count < restored.LidarClasses.Count)
                    FilterLidarClasses(selectedIds);
            }
        }
        #endregion
    }
}
