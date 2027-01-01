using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
        private void BtnGroupSelected_Click(object sender, RoutedEventArgs e)
        {
            var items = _selectedElements
                .Where(el => el.Kind != LayoutItemKind.MapFrame)
                .OrderBy(el => Elements.IndexOf(el))
                .ToList();
            if (items.Count < 2)
            {
                TxtStatusScale.Text = "Select 2 or more elements (Ctrl+Click) to group";
                return;
            }

            double minX = items.Min(i => i.XMm);
            double minY = items.Min(i => i.YMm);
            double maxX = items.Max(i => i.XMm + i.WidthMm);
            double maxY = items.Max(i => i.YMm + i.HeightMm);

            var group = new LayoutElementModel
            {
                Kind = LayoutItemKind.Group,
                Name = $"Group ({items.Count} items)",
                XMm = minX,
                YMm = minY,
                WidthMm = Math.Max(5.0, maxX - minX),
                HeightMm = Math.Max(2.0, maxY - minY)
            };

            int insertIdx = items.Select(i => Elements.IndexOf(i)).Where(idx => idx >= 0).DefaultIfEmpty(Elements.Count).Min();
            foreach (var item in items)
            {
                Elements.Remove(item);
                group.ChildElements.Add(item);
            }

            Elements.Insert(Math.Clamp(insertIdx, 0, Elements.Count), group);
            RebuildPageCanvas();
            SelectElement(group);
        }

        private void BtnUngroupSelected_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement == null) return;
            if (_selectedElement.Kind == LayoutItemKind.Legend)
            {
                UngroupLegendToGraphics(_selectedElement);
            }
            else if (_selectedElement.Kind == LayoutItemKind.Group)
            {
                UngroupGroupElement(_selectedElement);
            }
        }

        private void UngroupLegendToGraphics(LayoutElementModel legend)
        {
            var graphics = MapLayoutElementRenderer.ConvertLegendToGraphics(legend, _mainWindow.Layers);
            if (graphics.Count == 0) return;

            int idx = Elements.IndexOf(legend);
            if (idx < 0) idx = Elements.Count;
            Elements.Remove(legend);

            for (int i = 0; i < graphics.Count; i++)
                Elements.Insert(Math.Clamp(idx + i, 0, Elements.Count), graphics[i]);

            RebuildPageCanvas();
            _selectedElements.Clear();
            _selectedElements.AddRange(graphics);
            _selectedElement = graphics.FirstOrDefault();
            SyncContentsSelection();
            UpdateSelectionOverlay();
            PopulatePropertyPanel();
        }

        private void UngroupGroupElement(LayoutElementModel group)
        {
            if (group.ChildElements.Count == 0) return;

            double origMinX = group.ChildElements.Min(c => c.XMm);
            double origMinY = group.ChildElements.Min(c => c.YMm);
            double origMaxX = group.ChildElements.Max(c => c.XMm + c.WidthMm);
            double origMaxY = group.ChildElements.Max(c => c.YMm + c.HeightMm);
            double origW = Math.Max(0.1, origMaxX - origMinX);
            double origH = Math.Max(0.1, origMaxY - origMinY);
            double sx = group.WidthMm / origW;
            double sy = group.HeightMm / origH;

            int idx = Elements.IndexOf(group);
            if (idx < 0) idx = Elements.Count;
            Elements.Remove(group);

            var ungrouped = new System.Collections.Generic.List<LayoutElementModel>();
            for (int i = 0; i < group.ChildElements.Count; i++)
            {
                var child = group.ChildElements[i];
                child.XMm = group.XMm + (child.XMm - origMinX) * sx;
                child.YMm = group.YMm + (child.YMm - origMinY) * sy;
                child.WidthMm = Math.Max(2.0, child.WidthMm * sx);
                child.HeightMm = Math.Max(1.5, child.HeightMm * sy);
                Elements.Insert(Math.Clamp(idx + i, 0, Elements.Count), child);
                ungrouped.Add(child);
            }

            RebuildPageCanvas();
            _selectedElements.Clear();
            _selectedElements.AddRange(ungrouped);
            _selectedElement = ungrouped.FirstOrDefault();
            SyncContentsSelection();
            UpdateSelectionOverlay();
            PopulatePropertyPanel();
        }

        private void LstContents_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            _selectedElements.Clear();
            foreach (var item in LstContents.SelectedItems)
            {
                if (item is LayoutElementModel m)
                    _selectedElements.Add(m);
            }
            _selectedElement = LstContents.SelectedItem as LayoutElementModel ?? _selectedElements.LastOrDefault();
            UpdateSelectionOverlay();
            PopulatePropertyPanel();
        }

        private void ElementVisibility_Changed(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.DataContext is LayoutElementModel model && _elementContainers.TryGetValue(model.Id, out var fe))
            {
                fe.Visibility = model.IsVisible ? Visibility.Visible : Visibility.Collapsed;
                UpdateSelectionOverlay();
            }
        }
    }
}
