using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using GeoStudio.Models;

namespace GeoStudio.UI.Views.Sidebar
{
    public partial class LayerSidebarView : UserControl
    {
        private Point _dragStartPoint;
        private double _lastPointerY;
        private double _lastSwapY;
        private LayerItem? _draggedLayer;
        private bool _isDragging;

        public LayerSidebarView()
        {
            InitializeComponent();
        }

        private MainWindow? Main => Application.Current.MainWindow as MainWindow;

        private void LayerItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject dep &&
                (FindVisualParent<CheckBox>(dep) != null ||
                 FindVisualParent<ToggleButton>(dep) != null ||
                 FindVisualParent<Button>(dep) != null))
            {
                return;
            }

            if (e.ClickCount == 2)
            {
                EndDrag();
                e.Handled = true;
                if (sender is FrameworkElement fe && fe.DataContext is LayerItem layer)
                {
                    Main?.OpenLayerOptions(layer);
                }
                return;
            }

            if (e.ClickCount == 1 && sender is FrameworkElement element && element.DataContext is LayerItem dragLayer)
            {
                _dragStartPoint = e.GetPosition(LayersListControl);
                _lastPointerY = _dragStartPoint.Y;
                _lastSwapY = _dragStartPoint.Y;
                _draggedLayer = dragLayer;
                LayersListControl.CaptureMouse();
            }
        }

        private void LayersListControl_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _draggedLayer == null)
            {
                if (_isDragging) EndDrag();
                return;
            }

            Point currentPos = e.GetPosition(LayersListControl);
            if (!_isDragging)
            {
                Vector diff = _dragStartPoint - currentPos;
                if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
                {
                    _isDragging = true;
                    _draggedLayer.IsDragging = true;
                    LayersListControl.Cursor = Cursors.SizeNS;
                }
                else
                {
                    return;
                }
            }

            double deltaY = currentPos.Y - _lastPointerY;
            _lastPointerY = currentPos.Y;

            if (Main == null || Math.Abs(currentPos.Y - _lastSwapY) < 6)
            {
                return;
            }

            LayerItem? targetLayer = FindLayerAtPoint(currentPos);
            if (targetLayer == null || ReferenceEquals(targetLayer, _draggedLayer))
            {
                return;
            }

            int srcIdx = Main.Layers.IndexOf(_draggedLayer);
            int tgtIdx = Main.Layers.IndexOf(targetLayer);
            if (srcIdx < 0 || tgtIdx < 0 || srcIdx == tgtIdx)
            {
                return;
            }

            // Only swap in the direction the user is actively dragging to prevent oscillation
            if ((tgtIdx < srcIdx && deltaY <= 0) || (tgtIdx > srcIdx && deltaY >= 0))
            {
                _lastSwapY = currentPos.Y;
                Main.MoveLayer(_draggedLayer, targetLayer);
            }
        }

        private void LayersListControl_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            EndDrag();
        }

        private void LayersListControl_LostMouseCapture(object sender, MouseEventArgs e)
        {
            EndDrag();
        }

        private void EndDrag()
        {
            if (_draggedLayer != null)
            {
                _draggedLayer.IsDragging = false;
                _draggedLayer = null;
            }
            _isDragging = false;
            LayersListControl.ClearValue(CursorProperty);
            if (LayersListControl.IsMouseCaptured)
            {
                LayersListControl.ReleaseMouseCapture();
            }
        }

        private LayerItem? FindLayerAtPoint(Point pointInList)
        {
            for (int i = 0; i < LayersListControl.Items.Count; i++)
            {
                if (LayersListControl.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement container)
                {
                    Point topLeft = container.TranslatePoint(new Point(0, 0), LayersListControl);
                    var bounds = new Rect(topLeft, new Size(container.ActualWidth, container.ActualHeight));
                    if (bounds.Contains(pointInList))
                    {
                        return LayersListControl.Items[i] as LayerItem;
                    }
                }
            }
            return null;
        }

        private void MenuLayerOptions_Click(object s, RoutedEventArgs e)
        {
            if (s is FrameworkElement fe && fe.DataContext is LayerItem layer)
            {
                Main?.OpenLayerOptions(layer);
            }
        }

        private void LayerItemContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (sender is not ContextMenu cm) return;

            LayerItem? layer = cm.DataContext as LayerItem
                ?? (cm.PlacementTarget as FrameworkElement)?.DataContext as LayerItem;
            if (layer == null) return;

            foreach (var obj in cm.Items)
            {
                if (obj is MenuItem mi)
                {
                    string header = mi.Header?.ToString() ?? string.Empty;
                    if (header.Contains("Layer CRS", StringComparison.OrdinalIgnoreCase))
                    {
                        PopulateLayerCrsSubmenu(mi, layer);
                    }
                    else if (header.Contains("Export", StringComparison.OrdinalIgnoreCase) && !header.Contains("Classes", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = UpdateExportSubmenuStateAsync(mi, layer);
                    }
                }
            }
        }

        private void LayerCrsMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem crsMenu) return;
            LayerItem? layer = crsMenu.Tag as LayerItem ?? crsMenu.DataContext as LayerItem;
            if (layer != null)
            {
                PopulateLayerCrsSubmenu(crsMenu, layer);
            }
        }

        private void PopulateLayerCrsSubmenu(MenuItem crsMenu, LayerItem layer)
        {
            crsMenu.Items.Clear();

            crsMenu.Items.Add(new MenuItem
            {
                Header = layer.CrsDisplay,
                IsEnabled = false
            });

            var setProjectItem = new MenuItem
            {
                Header = "Set Project CRS from Layer"
            };
            setProjectItem.Click += (_, _) => Main?.SetProjectCrsFromLayer(layer);
            crsMenu.Items.Add(setProjectItem);

            var recentCrs = GeoStudio.Services.CrsService.GetRecentCrsList();
            if (recentCrs.Count > 0)
            {
                crsMenu.Items.Add(new Separator());
                int added = 0;
                foreach (var entry in recentCrs)
                {
                    if (added >= 5) break;
                    var quickItem = new MenuItem
                    {
                        Header = $"Set to {entry.AuthorityId}",
                        ToolTip = entry.DisplayLabel
                    };
                    var captured = entry;
                    quickItem.Click += (_, _) => Main?.SetLayerCrs(layer, captured.AuthorityId, captured.Name);
                    crsMenu.Items.Add(quickItem);
                    added++;
                }
            }

            crsMenu.Items.Add(new Separator());

            var setLayerCrsItem = new MenuItem
            {
                Header = "Set Layer CRS..."
            };
            setLayerCrsItem.Click += (_, _) => Main?.OpenSetLayerCrsDialog(layer);
            crsMenu.Items.Add(setLayerCrsItem);
        }

        private void MenuSetProjectCrsFromLayer_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is LayerItem layer)
            {
                Main?.SetProjectCrsFromLayer(layer);
            }
        }

        private void MenuSetLayerCrs_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is LayerItem layer)
            {
                Main?.OpenSetLayerCrsDialog(layer);
            }
        }

        private void LayerExportMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem exportMenu) return;
            LayerItem? layer = exportMenu.Tag as LayerItem ?? exportMenu.DataContext as LayerItem;
            if (layer != null)
            {
                _ = UpdateExportSubmenuStateAsync(exportMenu, layer);
            }
        }

        private async System.Threading.Tasks.Task UpdateExportSubmenuStateAsync(MenuItem exportMenu, LayerItem layer)
        {
            bool isVector = layer.Type == LayerType.Vector;
            bool isRaster = layer.Type == LayerType.Raster || layer.Type == LayerType.Elevation;
            bool hasSelected = isVector && Main != null && await Main.HasSelectedFeaturesAsync(layer);

            foreach (var obj in exportMenu.Items)
            {
                if (obj is not MenuItem item) continue;
                string h = item.Header?.ToString() ?? string.Empty;
                if (h.Equals("Save Features As...", StringComparison.OrdinalIgnoreCase) ||
                    h.Equals("Save As...", StringComparison.OrdinalIgnoreCase))
                {
                    item.Header = isRaster ? "Save As..." : "Save Features As...";
                    item.IsEnabled = isVector || isRaster;
                }
                else if (h.Equals("Save Selected Features As...", StringComparison.OrdinalIgnoreCase))
                {
                    item.Visibility = isVector ? Visibility.Visible : Visibility.Collapsed;
                    item.IsEnabled = isVector && hasSelected;
                }
            }
        }

        private void MenuSaveFeaturesAs_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not LayerItem layer) return;
            if (layer.Type == LayerType.Vector)
            {
                Main?.OpenSaveVectorLayerDialog(layer, saveOnlySelected: false);
            }
            else if (layer.Type == LayerType.Raster || layer.Type == LayerType.Elevation)
            {
                Main?.OpenSaveRasterLayerDialog(layer);
            }
        }

        private void MenuSaveSelectedFeaturesAs_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is LayerItem layer)
            {
                Main?.OpenSaveVectorLayerDialog(layer, saveOnlySelected: true);
            }
        }

        private void MenuSaveLayerDefinition_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is LayerItem layer)
            {
                Main?.SaveLayerDefinitionFile(layer);
            }
        }

        private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
        {
            while (child != null)
            {
                if (child is T parent) return parent;
                child = VisualTreeHelper.GetParent(child);
            }
            return null;
        }

        private void BtnSymbology_Click(object s, RoutedEventArgs e) => Main?.BtnSymbology_Click(s, e);
        private void MenuSymbology_Click(object s, RoutedEventArgs e) => Main?.BtnSymbology_Click(s, e);
        private void BtnZoomToLayer_Click(object s, RoutedEventArgs e) => Main?.BtnZoomToLayer_Click(s, e);
        private void BtnRemoveLayer_Click(object s, RoutedEventArgs e) => Main?.BtnRemoveLayer_Click(s, e);
        private void LayerCheckBox_Checked(object s, RoutedEventArgs e) => Main?.LayerCheckBox_Checked(s, e);
        private void LayerCheckBox_Unchecked(object s, RoutedEventArgs e) => Main?.LayerCheckBox_Unchecked(s, e);
        private void LayerOpacity_ValueChanged(object s, RoutedPropertyChangedEventArgs<double> e) => Main?.LayerOpacity_ValueChanged(s, e);

        private void TxtSearchLayers_TextChanged(object s, TextChangedEventArgs e) => Main?.TxtSearchLayers_TextChanged(s, e);
        private void BtnAddVector_Click(object s, RoutedEventArgs e) => Main?.BtnAddVector_Click(s, e);
        private void BtnAddRaster_Click(object s, RoutedEventArgs e) => Main?.BtnAddRaster_Click(s, e);
        private void BtnAddLidar_Click(object s, RoutedEventArgs e) => Main?.BtnAddLidar_Click(s, e);
        private void BtnDatabase_Click(object s, RoutedEventArgs e) => Main?.BtnDatabase_Click(s, e);
        private void BtnAddOsm_Click(object s, RoutedEventArgs e) => Main?.BtnAddOsm_Click(s, e);
        private void BtnDigitizePoint_Click(object s, RoutedEventArgs e) => Main?.BtnDigitizePoint_Click(s, e);
        private void BtnDigitizeLine_Click(object s, RoutedEventArgs e) => Main?.BtnDigitizeLine_Click(s, e);
        private void BtnDigitizePolygon_Click(object s, RoutedEventArgs e) => Main?.BtnDigitizePolygon_Click(s, e);
        private void MenuOpenProject_Click(object s, RoutedEventArgs e) => Main?.MenuOpenProject_Click(s, e);
        private void MenuNewProject_Click(object s, RoutedEventArgs e) => Main?.MenuNewProject_Click(s, e);
        private void BtnZoomFull_Click(object s, RoutedEventArgs e) => Main?.BtnZoomFull_Click(s, e);
        private void BtnRefresh_Click(object s, RoutedEventArgs e) => Main?.BtnRefresh_Click(s, e);
        private void BtnToggleTelemetry_Click(object s, RoutedEventArgs e) => Main?.BtnToggleTelemetry_Click(s, e);
        private void MenuToggleGpu_Click(object s, RoutedEventArgs e) => Main?.MenuToggleGpu_Click(s, e);

        private void LayersScrollViewer_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            bool hasLayers = Main?.Layers.Count > 0;
            Visibility batchVis = hasLayers ? Visibility.Visible : Visibility.Collapsed;
            SepLayerBatchActions.Visibility = batchVis;
            MenuShowAllLayers.Visibility = batchVis;
            MenuHideAllLayers.Visibility = batchVis;

            MenuEmptyRecentProjects.Items.Clear();
            var recent = GeoStudio.Services.ProjectService.GetRecentProjects();
            if (recent.Count == 0)
            {
                MenuEmptyRecentProjects.Items.Add(new MenuItem { Header = "No recent projects", IsEnabled = false });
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
                        if (Main == null) return;
                        if (!await Main.ConfirmSaveIfDirtyAsync()) return;
                        await Main.OpenProjectFromPathAsync(entry.FilePath);
                    };
                    MenuEmptyRecentProjects.Items.Add(item);
                }
            }
        }

        private void MenuShowAllLayers_Click(object sender, RoutedEventArgs e)
        {
            Main?.SetAllLayersVisibility(true);
        }

        private void MenuHideAllLayers_Click(object sender, RoutedEventArgs e)
        {
            Main?.SetAllLayersVisibility(false);
        }

        private void LidarClassItem_Click(object sender, RoutedEventArgs e)
        {
            // The CheckBox.Tag is bound to the parent LayerItem via RelativeSource.
            // Fall back to visual-tree search if Tag is not set (design-time or fallback).
            LayerItem? layer = null;
            if (sender is FrameworkElement fe)
            {
                layer = fe.Tag as LayerItem
                     ?? FindVisualParent<Border>(fe)?.DataContext as LayerItem;
            }
            if (layer == null) return;

            var activeClasses = System.Linq.Enumerable.ToList(
                System.Linq.Enumerable.Select(
                    System.Linq.Enumerable.Where(layer.LidarClasses, c => c.IsSelected),
                    c => c.ClassId));

            if (activeClasses.Count == layer.LidarClasses.Count)
            {
                Main?.FilterLidarClasses(null);
            }
            else
            {
                Main?.FilterLidarClasses(activeClasses);
            }
        }

        private void BtnLidarTreeAll_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is LayerItem layer)
            {
                foreach (var c in layer.LidarClasses) c.IsSelected = true;
                Main?.FilterLidarClasses(null);
            }
        }

        private void BtnLidarTreeGround_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is LayerItem layer)
            {
                foreach (var c in layer.LidarClasses) c.IsSelected = (c.ClassId == 2 || c.ClassId == 8);
                Main?.FilterLidarClasses(new byte[] { 2, 8 });
            }
        }

        private void BtnLidarTreeVeg_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is LayerItem layer)
            {
                foreach (var c in layer.LidarClasses) c.IsSelected = (c.ClassId >= 3 && c.ClassId <= 5);
                Main?.FilterLidarClasses(new byte[] { 3, 4, 5 });
            }
        }

        private void BtnLidarTreeBuildings_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is LayerItem layer)
            {
                foreach (var c in layer.LidarClasses) c.IsSelected = (c.ClassId == 6);
                Main?.FilterLidarClasses(new byte[] { 6 });
            }
        }

        private void BtnLidarTreeNone_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is LayerItem layer)
            {
                foreach (var c in layer.LidarClasses) c.IsSelected = false;
                Main?.FilterLidarClasses(System.Array.Empty<byte>());
            }
        }

        private void BtnMenuLidarExport_Click(object sender, RoutedEventArgs e)
        {
            LayerItem? layer = (sender as FrameworkElement)?.DataContext as LayerItem
                            ?? (sender as FrameworkElement)?.Tag as LayerItem
                            ?? Main?.Layers.FirstOrDefault(l => l.Type == LayerType.PointCloud);
            if (layer != null)
            {
                layer.IsClassificationActive = true;
                layer.IsLidarTreeExpanded = true;
                var sel = System.Linq.Enumerable.ToList(
                    System.Linq.Enumerable.Select(
                        System.Linq.Enumerable.Where(layer.LidarClasses, c => c.IsSelected),
                        c => c.ClassId));
                Main?.OpenLidarFilterDialog(sel);
            }
        }

        private void BtnLidarTreeExport_Click(object sender, RoutedEventArgs e)
        {
            LayerItem? layer = (sender as FrameworkElement)?.DataContext as LayerItem
                            ?? (sender as FrameworkElement)?.Tag as LayerItem
                            ?? Main?.Layers.FirstOrDefault(l => l.Type == LayerType.PointCloud);
            if (layer != null)
            {
                var sel = System.Linq.Enumerable.ToList(
                    System.Linq.Enumerable.Select(
                        System.Linq.Enumerable.Where(layer.LidarClasses, c => c.IsSelected),
                        c => c.ClassId));
                Main?.OpenLidarFilterDialog(sel);
            }
        }
    }
}
