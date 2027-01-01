using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
        private void SyncContentsSelection()
        {
            _isUpdatingUi = true;
            LstContents.SelectedItems.Clear();
            foreach (var sel in _selectedElements)
                LstContents.SelectedItems.Add(sel);
            _isUpdatingUi = false;
        }

        private void UpdateSelectionOverlay()
        {
            SelectionOverlayCanvas.Children.Clear();
            var visibleSelected = _selectedElements.Where(e => e.IsVisible).ToList();
            if (visibleSelected.Count == 0 || IsAnyMapActivated)
            {
                SelectionOverlayCanvas.IsHitTestVisible = false;
                return;
            }

            SelectionOverlayCanvas.IsHitTestVisible = true;
            foreach (var sel in visibleSelected)
            {
                double sx = sel.XMm * MmToPx;
                double sy = sel.YMm * MmToPx;
                double sw = sel.WidthMm * MmToPx;
                double sh = sel.HeightMm * MmToPx;

                var box = new Rectangle
                {
                    Width = sw, Height = sh,
                    Stroke = MapLayoutElementRenderer.ColorBrush(2, 132, 199),
                    StrokeThickness = ReferenceEquals(sel, _selectedElement) ? 1.4 : 1.0,
                    StrokeDashArray = new DoubleCollection { 4, 2 },
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(box, sx);
                Canvas.SetTop(box, sy);
                SelectionOverlayCanvas.Children.Add(box);
            }

            if (visibleSelected.Count != 1 || _selectedElement == null || _selectedElement.IsLocked) return;

            double x = _selectedElement.XMm * MmToPx;
            double y = _selectedElement.YMm * MmToPx;
            double w = _selectedElement.WidthMm * MmToPx;
            double h = _selectedElement.HeightMm * MmToPx;

            (string Tag, double Hx, double Hy, Cursor Cur)[] handles =
            {
                ("NW", x, y, Cursors.SizeNWSE),
                ("N",  x + w / 2, y, Cursors.SizeNS),
                ("NE", x + w, y, Cursors.SizeNESW),
                ("W",  x, y + h / 2, Cursors.SizeWE),
                ("E",  x + w, y + h / 2, Cursors.SizeWE),
                ("SW", x, y + h, Cursors.SizeNESW),
                ("S",  x + w / 2, y + h, Cursors.SizeNS),
                ("SE", x + w, y + h, Cursors.SizeNWSE)
            };

            foreach (var hd in handles)
            {
                var rect = new Rectangle
                {
                    Width = 8, Height = 8,
                    Fill = Brushes.White,
                    Stroke = MapLayoutElementRenderer.ColorBrush(2, 132, 199),
                    StrokeThickness = 1.2,
                    Tag = hd.Tag,
                    Cursor = hd.Cur
                };
                rect.MouseLeftButtonDown += ResizeHandle_MouseLeftButtonDown;
                Canvas.SetLeft(rect, hd.Hx - 4);
                Canvas.SetTop(rect, hd.Hy - 4);
                SelectionOverlayCanvas.Children.Add(rect);
            }
        }
    }
}
