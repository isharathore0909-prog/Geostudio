using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
        private void RebuildPageCanvas()
        {
            foreach (var state in _mapFrames.Values)
            {
                if (state.WebView?.Parent is Panel oldParent)
                    oldParent.Children.Remove(state.WebView);
            }

            PageCanvas.Children.Clear();
            _elementContainers.Clear();

            foreach (var model in Elements)
            {
                var visual = BuildElementVisual(model);
                _elementContainers[model.Id] = visual;
                PageCanvas.Children.Add(visual);
                PositionVisual(visual, model);
            }

            UpdateSelectionOverlay();
            RefreshAllExtentIndicators();
        }

        private FrameworkElement BuildElementVisual(LayoutElementModel model)
        {
            if (model.Kind == LayoutItemKind.MapFrame)
            {
                var mapVisual = BuildMapFrameVisual(model);
                mapVisual.MouseLeftButtonDown += Element_MouseLeftButtonDown;
                mapVisual.ContextMenu = BuildElementContextMenu(model);
                mapVisual.ContextMenuOpening += (_, _) =>
                {
                    if (!_selectedElements.Contains(model))
                        SelectElement(model);
                    mapVisual.ContextMenu = BuildElementContextMenu(model);
                };
                return mapVisual;
            }

            var container = new Grid
            {
                Tag = model,
                Visibility = model.IsVisible ? Visibility.Visible : Visibility.Collapsed,
                Cursor = Cursors.SizeAll
            };

            var mapFrame = GetPrimaryMapFrame();
            var (mapCenter, mapResolution) = GetMapCamera(mapFrame);
            Size? mapFrameSizeMm = mapFrame != null ? new Size(mapFrame.WidthMm, mapFrame.HeightMm) : null;

            FrameworkElement child = model.Kind switch
            {
                LayoutItemKind.Text => MapLayoutElementRenderer.BuildTextVisual(model, _mainWindow.Layers, mapCenter, mapResolution, _mapCrs, mapFrameSizeMm),
                LayoutItemKind.Legend => MapLayoutElementRenderer.BuildLegendVisual(model, _mainWindow.Layers),
                LayoutItemKind.ScaleBar => MapLayoutElementRenderer.BuildScaleBarVisual(model, mapResolution),
                LayoutItemKind.NorthArrow => MapLayoutElementRenderer.BuildNorthArrowVisual(model),
                LayoutItemKind.Image => MapLayoutElementRenderer.BuildImageVisual(model),
                LayoutItemKind.Group => MapLayoutElementRenderer.BuildGroupVisual(model, _mainWindow.Layers, mapCenter, mapResolution, _mapCrs, mapFrameSizeMm),
                _ => new Border
                {
                    Background = MapLayoutElementRenderer.ParseBrush(model.BackgroundHex, Colors.Transparent),
                    BorderBrush = MapLayoutElementRenderer.ParseBrush(model.BorderHex, Colors.SlateGray),
                    BorderThickness = new Thickness(model.BorderThickness),
                    CornerRadius = new CornerRadius(model.CornerRadius)
                }
            };

            container.Children.Add(child);
            container.MouseLeftButtonDown += Element_MouseLeftButtonDown;
            container.ContextMenu = BuildElementContextMenu(model);
            container.ContextMenuOpening += (_, _) =>
            {
                if (!_selectedElements.Contains(model))
                    SelectElement(model);
                container.ContextMenu = BuildElementContextMenu(model);
            };
            return container;
        }

        private ContextMenu BuildElementContextMenu(LayoutElementModel model)
        {
            var menu = new ContextMenu();

            if (model.Kind == LayoutItemKind.Legend)
            {
                var miUngroupLegend = new MenuItem { Header = "Ungroup Legend (Convert to Graphics)" };
                miUngroupLegend.Click += (_, _) => UngroupLegendToGraphics(model);
                menu.Items.Add(miUngroupLegend);
                menu.Items.Add(new Separator());
            }
            else if (model.Kind == LayoutItemKind.Group)
            {
                var miUngroup = new MenuItem { Header = "Ungroup Elements" };
                miUngroup.Click += (_, _) => UngroupGroupElement(model);
                menu.Items.Add(miUngroup);
                menu.Items.Add(new Separator());
            }

            if (_selectedElements.Count >= 2 && _selectedElements.All(e => e.Kind != LayoutItemKind.MapFrame))
            {
                var miGroup = new MenuItem { Header = $"Group Selected ({_selectedElements.Count} items)" };
                miGroup.Click += (_, _) => BtnGroupSelected_Click(this, new RoutedEventArgs());
                menu.Items.Add(miGroup);
                menu.Items.Add(new Separator());
            }

            var miFwd = new MenuItem { Header = "Bring Forward" };
            miFwd.Click += (_, _) => MoveSelectedZ(1);
            menu.Items.Add(miFwd);

            var miBack = new MenuItem { Header = "Send Backward" };
            miBack.Click += (_, _) => MoveSelectedZ(-1);
            menu.Items.Add(miBack);

            bool canDelete = model.Kind != LayoutItemKind.MapFrame || Elements.Count(e => e.Kind == LayoutItemKind.MapFrame) > 1;
            if (canDelete)
            {
                menu.Items.Add(new Separator());
                var miDel = new MenuItem { Header = "Delete" };
                miDel.Click += (_, _) => BtnDeleteSelected_Click(this, new RoutedEventArgs());
                menu.Items.Add(miDel);
            }

            return menu;
        }

        private void RefreshDynamicElements()
        {
            var activeMap = GetActiveOrSelectedMapFrame();
            var (_, activeRes) = GetMapCamera(activeMap);
            double scaleDenom = MapLayoutElementRenderer.ComputeScaleDenominator(activeRes);
            TxtStatusScale.Text = scaleDenom > 0 ? $"Map Scale: 1:{scaleDenom:N0}" : "Map Scale: Auto";
            UpdateScaleComboText(scaleDenom);

            foreach (var model in Elements)
            {
                if (model.Kind == LayoutItemKind.MapFrame)
                {
                    RefreshMapGridOverlay(model);
                }
                else if (model.Kind is LayoutItemKind.Text or LayoutItemKind.ScaleBar)
                {
                    RefreshElementVisual(model);
                }
            }

            if (_selectedElement?.Kind == LayoutItemKind.Legend)
            {
                PopulateLegendLayerControls(_selectedElement);
            }
        }

        private void RefreshElementVisual(LayoutElementModel model)
        {
            if (!_elementContainers.TryGetValue(model.Id, out var oldVisual)) return;
            int idx = PageCanvas.Children.IndexOf(oldVisual);
            if (idx < 0) return;

            if (model.Kind == LayoutItemKind.MapFrame && _mapFrames.TryGetValue(model.Id, out var state) && state.WebView?.Parent is Panel p)
                p.Children.Remove(state.WebView);

            PageCanvas.Children.RemoveAt(idx);
            var newVisual = BuildElementVisual(model);
            _elementContainers[model.Id] = newVisual;
            PageCanvas.Children.Insert(idx, newVisual);
            PositionVisual(newVisual, model);
        }

        private static void PositionVisual(FrameworkElement fe, LayoutElementModel model)
        {
            Canvas.SetLeft(fe, model.XMm * MmToPx);
            Canvas.SetTop(fe, model.YMm * MmToPx);
            fe.Width = model.WidthMm * MmToPx;
            fe.Height = model.HeightMm * MmToPx;
        }
    }
}
