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

            if (dto.Type == LayerType.Vector)
            {
                restored.ColorHex = dto.ColorHex;
                restored.FillColorHex = dto.FillColorHex ?? dto.ColorHex;
                restored.StrokeWidth = dto.StrokeWidth;
                restored.FillOpacity = dto.FillOpacity;
                restored.DashPattern = dto.DashPattern;
                restored.PointRadius = dto.PointRadius;
                restored.VectorRenderType = dto.VectorRenderType;

                PostMessageToMap(new
                {
                    action = "updateVectorLayerStyle",
                    id = restored.Id,
                    mode = restored.VectorRenderType,
                    color = restored.ColorHex,
                    strokeColor = restored.ColorHex,
                    fillColor = restored.FillColorHex,
                    strokeWidth = restored.StrokeWidth,
                    fillOpacity = restored.FillOpacity,
                    dashPattern = restored.DashPattern,
                    pointRadius = restored.PointRadius,
                    opacity = restored.Opacity
                });
            }
            else if (dto.Type == LayerType.Raster || dto.Type == LayerType.Elevation)
            {
                if (!string.IsNullOrEmpty(dto.ShaderMode)) restored.ShaderMode = dto.ShaderMode;
                if (!string.IsNullOrEmpty(dto.Palette)) restored.Palette = dto.Palette;
                restored.IsElevation = dto.IsElevation;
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
