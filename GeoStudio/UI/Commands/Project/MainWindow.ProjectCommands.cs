using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using GeoStudio.Models;
using GeoStudio.Services;
using GeoStudio.Python;
using GeoStudio.DuckDB;
using GeoStudio.Raster;
using GeoStudio.UI.Dialogs;

namespace GeoStudio
{
    public partial class MainWindow
    {
        #region Project File Operations
        internal async void MenuNewProject_Click(object sender, RoutedEventArgs e)
        {
            if (!await ConfirmSaveIfDirtyAsync()) return;

            _isRestoringProject = true;
            try
            {
                ResetWorkspaceForProject();
                _currentProjectPath = null;
                _projectCreatedAt = DateTime.UtcNow;
                _isProjectDirty = false;
                UpdateProjectTitle();
                TxtStatus.Text = "New GeoStudio Project Created";
            }
            finally
            {
                _isRestoringProject = false;
            }
        }

        internal async void MenuOpenProject_Click(object sender, RoutedEventArgs e)
        {
            if (!await ConfirmSaveIfDirtyAsync()) return;

            var dlg = new OpenFileDialog
            {
                Title = "Open GeoStudio Project",
                Filter = "GeoStudio Project (*.geoproj;*.geoproz)|*.geoproj;*.geoproz|Portable Bundle (*.geoproz)|*.geoproz|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                await OpenProjectFromPathAsync(dlg.FileName);
            }
        }

        internal async void MenuSaveProject_Click(object sender, RoutedEventArgs e)
        {
            await SaveProjectInteractiveAsync(forceSaveAs: false);
        }

        internal async void MenuSaveProjectAs_Click(object sender, RoutedEventArgs e)
        {
            await SaveProjectInteractiveAsync(forceSaveAs: true);
        }

        internal void MenuRecentProjects_Click(object sender, RoutedEventArgs e)
        {
            var recent = ProjectService.GetRecentProjects();
            var menu = new ContextMenu();

            if (recent.Count == 0)
            {
                menu.Items.Add(new MenuItem { Header = "No recent projects", IsEnabled = false });
            }
            else
            {
                foreach (var entry in recent)
                {
                    var item = new MenuItem
                    {
                        Header = $"{entry.Name}  —  {entry.FilePath}",
                        Tag = entry.FilePath
                    };
                    item.Click += async (_, _) =>
                    {
                        if (!await ConfirmSaveIfDirtyAsync()) return;
                        await OpenProjectFromPathAsync(entry.FilePath);
                    };
                    menu.Items.Add(item);
                }
            }

            if (sender is FrameworkElement target)
            {
                menu.PlacementTarget = target;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            }
            menu.IsOpen = true;
        }

        internal void MenuClearCache_Click(object sender, RoutedEventArgs e)
        {
            GdalRasterService.ClearCache();
            DuckDbPointCloudService.Clear();
            if (CardBenchmark != null) CardBenchmark.Visibility = Visibility.Collapsed;
            TxtStatus.Text = "Caches and memory completely cleared";
            MessageBox.Show("All disk tile caches and in-memory spatial databases have been purged. The next file load will measure raw cold-start disk time.", "Cache Purged", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        internal void BtnPrint_Click(object sender, RoutedEventArgs e)
        {
            if (ActiveMapLayoutWindow != null && ActiveMapLayoutWindow.IsLoaded)
            {
                ActiveMapLayoutWindow.SyncFromMainMap();
                if (ActiveMapLayoutWindow.WindowState == WindowState.Minimized)
                    ActiveMapLayoutWindow.WindowState = WindowState.Normal;
                ActiveMapLayoutWindow.Activate();
                TxtStatus.Text = "Map Layout Designer synced with current map";
                return;
            }

            ActiveMapLayoutWindow = new UI.Dialogs.Layout.MapLayoutWindow(this);
            ActiveMapLayoutWindow.Closed += (_, _) => ActiveMapLayoutWindow = null;
            ActiveMapLayoutWindow.Show();
            TxtStatus.Text = "Map Layout Designer opened";
        }

        internal void BtnUndo_Click(object sender, RoutedEventArgs e) => PostMessageToMap(new { action = "undo" });
        internal void BtnRedo_Click(object sender, RoutedEventArgs e) => PostMessageToMap(new { action = "redo" });
        internal void MenuExit_Click(object sender, RoutedEventArgs e) => Close();
        #endregion

        #region Satellite & Remote Sensing
        internal void OpenSpectralIndicesDialog(string mode)
        {
            var dlg = new UI.Dialogs.Common.GenericToolDialog(this, UI.Dialogs.Common.ToolSchemas.SpectralIndex(this, mode));
            dlg.Show();
        }

        internal void MenuNdvi_Click(object sender, RoutedEventArgs e) => OpenSpectralIndicesDialog("NDVI");
        internal void MenuNdwi_Click(object sender, RoutedEventArgs e) => OpenSpectralIndicesDialog("NDWI");
        internal void MenuEvi_Click(object sender, RoutedEventArgs e) => OpenSpectralIndicesDialog("EVI");
        internal void MenuNdbi_Click(object sender, RoutedEventArgs e) => OpenSpectralIndicesDialog("NDBI");
        internal void MenuNbr_Click(object sender, RoutedEventArgs e) => OpenSpectralIndicesDialog("NBR");
        internal void MenuFalseColor_Click(object sender, RoutedEventArgs e) => OpenSpectralIndicesDialog("FALSE_COLOR");
        #endregion

        #region Raster Operations & Diagnostics
        internal void MenuToposheetTool_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new GeoStudio.UI.Dialogs.Raster.ToposheetGeoreferenceWindow(this);
            dlg.Show();
        }

        internal void MenuClipRaster_Click(object sender, RoutedEventArgs e)
        {
            if (ActiveClipRasterWindow != null && ActiveClipRasterWindow.IsLoaded)
            {
                ActiveClipRasterWindow.Activate();
                return;
            }
            var dlg = new ClipRasterWindow(this);
            dlg.Show();
        }

        internal void MenuRasterStats_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new RasterStatsWindow(this);
            dlg.ShowDialog();
        }

        internal void MenuCompressRaster_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new RasterCompressionWindow(this);
            dlg.Show();
        }

        internal void MenuRemoveLayer_Click(object sender, RoutedEventArgs e)
        {
            if (Layers.Count > 0)
            {
                var layer = Layers[^1];
                Layers.Remove(layer);
                UpdateLayerCount();
                PostMessageToMap(new { action = "removeLayer", layerId = layer.Id });
                TxtStatus.Text = $"Removed layer: {layer.Name}";
            }
        }

        internal void MenuGpuStatus_Click(object sender, RoutedEventArgs e)
        {
            var p = Process.GetCurrentProcess();
            long memMb = p.WorkingSet64 / (1024 * 1024);
            MessageBox.Show(
                $"Hardware & GPU Performance Status:\n\n" +
                $"• Hardware Acceleration: Direct3D 11 / WebGL 2.0 (Active)\n" +
                $"• Working Set Memory: {memMb} MB\n" +
                $"• Point Cloud Engine: DuckDB Memory-Mapped Cache\n" +
                $"• BigTIFF Streamer: GDAL Window Pyramids\n" +
                $"• Python Scientific Bridge: Standalone Offline Ready",
                "Hardware Budget & GPU Status",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private bool _pythonConsoleInitialized;
        private Window? _pythonConsoleWindow;

        internal void MenuPythonConsole_Click(object sender, RoutedEventArgs e)
        {
            if (_pythonConsoleWindow != null)
            {
                _pythonConsoleWindow.Activate();
                return;
            }

            InitializePythonConsole();
            bool isCurrentlyVisible = PythonConsoleDockHost.Visibility == Visibility.Visible;
            SetPythonConsoleVisible(!isCurrentlyVisible);
        }

        private void InitializePythonConsole()
        {
            if (_pythonConsoleInitialized) return;
            _pythonConsoleInitialized = true;

            PythonConsoleControl.BindLayersProvider(() => Layers);
            PythonConsoleControl.CloseRequested += (_, _) => SetPythonConsoleVisible(false);
            PythonConsoleControl.PopOutRequested += (_, _) => TogglePythonConsolePopOut();
            PythonConsoleControl.UiActionRequested += HandlePythonConsoleUiAction;

            Layers.CollectionChanged += (_, _) => PythonConsoleControl.SyncLayers(Layers);
            Closed += (_, _) => PythonConsoleControl.Shutdown();
        }

        private void SetPythonConsoleVisible(bool visible)
        {
            if (visible)
            {
                ConsoleSplitterColumn.Width = new GridLength(5);
                ConsoleColumn.Width = new GridLength(480);
                ConsoleSplitter.Visibility = Visibility.Visible;
                PythonConsoleDockHost.Visibility = Visibility.Visible;
                PythonConsoleControl.EnsureSessionStarted();
                PythonConsoleControl.SyncLayers(Layers);
            }
            else
            {
                ConsoleSplitterColumn.Width = new GridLength(0);
                ConsoleColumn.Width = new GridLength(0);
                ConsoleSplitter.Visibility = Visibility.Collapsed;
                PythonConsoleDockHost.Visibility = Visibility.Collapsed;
            }
        }

        private void TogglePythonConsolePopOut()
        {
            if (_pythonConsoleWindow == null)
            {
                PythonConsoleDockHost.Child = null;
                SetPythonConsoleVisible(false);
                PythonConsoleControl.SetPopOutState(true);

                var win = new Window
                {
                    Title = "GeoStudio — Python Console",
                    Width = 960,
                    Height = 520,
                    Owner = this,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Content = PythonConsoleControl
                };
                win.Closed += (_, _) =>
                {
                    if (_pythonConsoleWindow != win) return;
                    win.Content = null;
                    _pythonConsoleWindow = null;
                    PythonConsoleControl.SetPopOutState(false);
                    PythonConsoleDockHost.Child = PythonConsoleControl;
                };

                _pythonConsoleWindow = win;
                win.Show();
                PythonConsoleControl.EnsureSessionStarted();
            }
            else
            {
                var win = _pythonConsoleWindow;
                _pythonConsoleWindow = null;
                win.Content = null;
                win.Close();
                PythonConsoleControl.SetPopOutState(false);
                PythonConsoleDockHost.Child = PythonConsoleControl;
                SetPythonConsoleVisible(true);
            }
        }

        private async void HandlePythonConsoleUiAction(System.Text.Json.JsonElement payload)
        {
            if (!payload.TryGetProperty("action", out var actionProp)) return;
            string action = actionProp.GetString() ?? "";

            switch (action)
            {
                case "addLayer":
                    if (payload.TryGetProperty("path", out var pathProp))
                    {
                        string? path = pathProp.GetString();
                        if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
                        {
                            await OpenDroppedFilesAsync(new[] { path });
                            if (payload.TryGetProperty("name", out var nameProp) &&
                                nameProp.ValueKind == System.Text.Json.JsonValueKind.String &&
                                !string.IsNullOrWhiteSpace(nameProp.GetString()) &&
                                Layers.Count > 0)
                            {
                                Layers[0].Name = nameProp.GetString()!;
                                UpdateLayerCount();
                            }
                            PythonConsoleControl.SyncLayers(Layers);
                        }
                    }
                    break;

                case "removeLayer":
                    if (payload.TryGetProperty("layerId", out var remIdProp))
                    {
                        var layer = FindLayer(remIdProp.GetString() ?? "");
                        if (layer != null) RemoveLayer(layer);
                    }
                    break;

                case "zoomTo":
                    if (payload.TryGetProperty("layerId", out var zoomIdProp))
                    {
                        var layer = FindLayer(zoomIdProp.GetString() ?? "");
                        if (layer != null) ZoomToLayer(layer);
                    }
                    break;

                case "zoomFull":
                    PostMessageToMap(new { action = "zoomFull" });
                    break;

                case "setLayerVisible":
                    if (payload.TryGetProperty("layerId", out var visIdProp) &&
                        payload.TryGetProperty("visible", out var visProp))
                    {
                        var layer = FindLayer(visIdProp.GetString() ?? "");
                        if (layer != null)
                        {
                            bool vis = visProp.GetBoolean();
                            layer.IsVisible = vis;
                            PostMessageToMap(new { action = "toggleLayer", id = layer.Id, visible = vis, type = layer.Type.ToString() });
                        }
                    }
                    break;

                case "setStatus":
                    if (payload.TryGetProperty("message", out var msgProp))
                    {
                        TxtStatus.Text = msgProp.GetString() ?? "Ready";
                    }
                    break;
            }
        }

        internal void MenuProcessingToolbox_Click(object sender, RoutedEventArgs e)
        {
            ToggleProcessingToolbox();
        }

        internal void ProcessingToolboxControl_CloseRequested(object? sender, EventArgs e)
        {
            SetProcessingToolboxVisible(false);
        }

        private void ToggleProcessingToolbox()
        {
            bool isCurrentlyVisible = ProcessingToolboxControl.Visibility == Visibility.Visible;
            SetProcessingToolboxVisible(!isCurrentlyVisible);
        }

        private void SetProcessingToolboxVisible(bool visible)
        {
            if (visible)
            {
                ToolboxSplitterColumn.Width = new GridLength(3);
                ToolboxColumn.Width = new GridLength(330);
                ToolboxSplitter.Visibility = Visibility.Visible;
                ProcessingToolboxControl.Visibility = Visibility.Visible;
            }
            else
            {
                ToolboxSplitterColumn.Width = new GridLength(0);
                ToolboxColumn.Width = new GridLength(0);
                ToolboxSplitter.Visibility = Visibility.Collapsed;
                ProcessingToolboxControl.Visibility = Visibility.Collapsed;
            }
        }

        internal void MenuPythonStatus_Click(object sender, RoutedEventArgs e)
        {
            string py = PythonPipelineService.ResolvePythonExecutable();
            string br = PythonPipelineService.ResolveBridgeScriptPath();
            MessageBox.Show(
                $"Python Pipeline Status:\n\n" +
                $"• Python Executable: {py}\n" +
                $"• Bridge Script: {br}\n" +
                $"• Bundled PythonEngine: d:\\GEO MAP\\GeoStudio\\PythonEngine\n" +
                $"• Standalone Offline Mode: ENABLED",
                "Python Pipeline Bridge Status",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        internal void MenuDocs_Click(object sender, RoutedEventArgs e) =>
            MessageBox.Show(
                "GeoStudio Standalone GIS Documentation:\n\n" +
                "• 100GB+ BigTIFF Streaming: Drag & drop or use File > Load BigTIFF\n" +
                "• LiDAR LAS/LAZ Point Cloud: Fast DuckDB querying and ASPRS classification\n" +
                "• 3D Viewer: Open 3D Map Canvas or click 3D Visualizer on toolbar\n" +
                "• Digitizing: Click pencil icon to toggle edit mode, then draw points/lines/polygons\n" +
                "• 100% Offline Standalone: No internet or external software installation required",
                "GeoStudio Documentation",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

        internal void MenuAbout_Click(object sender, RoutedEventArgs e) =>
            MessageBox.Show(
                "GeoStudio v1.0.0 — Standalone GIS\n\n" +
                "Engineered for high-throughput spatial analysis, 100GB+ BigTIFF raster streaming, ASPRS LiDAR point cloud visualization, and professional cartographic editing.\n\n" +
                "Framework: .NET 8 WPF with WebGL GPU Canvas\n" +
                "Spatial Engine: Memory-Mapped Tiled BigTIFF & ASPRS LAS/LAZ Streamer\n" +
                "Pipeline: High-Performance .NET Native + Standalone Python Engine",
                "About GeoStudio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        #endregion
    }
}
