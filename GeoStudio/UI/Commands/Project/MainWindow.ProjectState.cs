using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using GeoStudio.DuckDB;
using GeoStudio.Models;
using GeoStudio.Raster;

namespace GeoStudio
{
    public partial class MainWindow
    {
        #region Project State & Dirty Tracking
        private string? _currentProjectPath;
        private DateTime _projectCreatedAt = DateTime.UtcNow;
        private bool _isProjectDirty;
        private bool _isRestoringProject;
        private bool _forceCloseConfirmed;

        private void InitializeProjectTracking()
        {
            Layers.CollectionChanged += Layers_CollectionChanged;
            UpdateProjectTitle();
        }

        private void Layers_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
            {
                foreach (LayerItem item in e.OldItems)
                    item.PropertyChanged -= LayerItem_ProjectPropertyChanged;
            }
            if (e.NewItems != null)
            {
                foreach (LayerItem item in e.NewItems)
                    item.PropertyChanged += LayerItem_ProjectPropertyChanged;
            }

            if (!_isRestoringProject)
                MarkProjectDirty();
        }

        private void LayerItem_ProjectPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_isRestoringProject) return;

            if (e.PropertyName is nameof(LayerItem.IsVisible)
                or nameof(LayerItem.Opacity)
                or nameof(LayerItem.ColorHex)
                or nameof(LayerItem.FillColorHex)
                or nameof(LayerItem.StrokeWidth)
                or nameof(LayerItem.FillOpacity)
                or nameof(LayerItem.DashPattern)
                or nameof(LayerItem.PointRadius)
                or nameof(LayerItem.VectorRenderType)
                or nameof(LayerItem.ShaderMode)
                or nameof(LayerItem.Palette)
                or nameof(LayerItem.IsElevation)
                or nameof(LayerItem.Name)
                or nameof(LayerItem.IsClassificationActive))
            {
                MarkProjectDirty();
            }
        }

        internal void MarkProjectDirty()
        {
            if (_isRestoringProject || _isProjectDirty) return;
            _isProjectDirty = true;
            UpdateProjectTitle();
        }

        private void UpdateProjectTitle()
        {
            string projectName = string.IsNullOrEmpty(_currentProjectPath)
                ? "Untitled Project"
                : Path.GetFileNameWithoutExtension(_currentProjectPath);
            string dirtyMarker = _isProjectDirty ? "*" : string.Empty;

            Title = $"{projectName}{dirtyMarker} — GeoStudio";
            if (TxtProjectTitle != null)
                TxtProjectTitle.Text = $"{projectName}{dirtyMarker} — GeoStudio";
        }

        private async void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (_forceCloseConfirmed || !_isProjectDirty) return;

            e.Cancel = true;
            if (await ConfirmSaveIfDirtyAsync())
            {
                _forceCloseConfirmed = true;
                _ = Dispatcher.BeginInvoke(new Action(Close));
            }
        }

        internal async Task<bool> ConfirmSaveIfDirtyAsync()
        {
            if (!_isProjectDirty) return true;

            string name = string.IsNullOrEmpty(_currentProjectPath)
                ? "Untitled Project"
                : Path.GetFileName(_currentProjectPath);

            var result = MessageBox.Show(
                $"Save changes to \"{name}\" before continuing?",
                "Unsaved Project Changes",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Cancel) return false;
            if (result == MessageBoxResult.No) return true;

            return await SaveProjectInteractiveAsync(forceSaveAs: false);
        }

        private void ResetWorkspaceForProject(bool clearCaches = true)
        {
            foreach (var layer in Layers)
                layer.PropertyChanged -= LayerItem_ProjectPropertyChanged;

            Layers.Clear();
            _activeRasterLayerId = null;
            _activeRasterFilePath = null;
            _activeRasterShaderMode = null;
            _activeRasterPalette = null;
            _activePointCloudBatch = null;
            _activeLidarClassificationState = null;
            _lidarClassifiedWithSmrf = false;
            _rasterCts?.Cancel();
            _undoExtents.Clear();
            _redoExtents.Clear();

            UpdateLayerCount();
            SyncMultiViewerLayerList();
            if (clearCaches)
            {
                GdalRasterService.ClearCache();
                DuckDbPointCloudService.Clear();
            }
            if (CardBenchmark != null) CardBenchmark.Visibility = Visibility.Collapsed;
            PostMessageToMap(new { action = "clearAllLayers" });
        }
        #endregion
    }
}
