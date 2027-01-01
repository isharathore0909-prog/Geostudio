using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
        private void MapOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var mapModel = (sender as FrameworkElement)?.Tag as LayoutElementModel
                           ?? GetPrimaryMapFrame();
            if (mapModel == null) return;

            if (e.ClickCount >= 2)
            {
                SetMapActivated(true, mapModel);
                e.Handled = true;
                return;
            }

            StartElementDrag(mapModel, e);
        }

        private void Element_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (IsAnyMapActivated) return;
            if (sender is FrameworkElement fe && fe.Tag is LayoutElementModel model)
            {
                StartElementDrag(model, e);
            }
        }

        private void StartElementDrag(LayoutElementModel model, MouseButtonEventArgs e)
        {
            bool multiMod = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
            if (multiMod)
            {
                ToggleElementSelection(model);
            }
            else if (!_selectedElements.Contains(model))
            {
                SelectElement(model);
            }
            else
            {
                _selectedElement = model;
                PopulatePropertyPanel();
            }

            if (model.IsLocked) { e.Handled = true; return; }

            _isDragging = true;
            _resizeHandle = null;
            _dragStartMousePagePx = e.GetPosition(PageCanvas);
            _dragOrigXMm = model.XMm;
            _dragOrigYMm = model.YMm;
            _dragOrigWMm = model.WidthMm;
            _dragOrigHMm = model.HeightMm;
            _multiDragOrigPositions.Clear();
            foreach (var sel in _selectedElements)
            {
                if (!sel.IsLocked)
                    _multiDragOrigPositions[sel.Id] = (sel.XMm, sel.YMm);
            }
            PageCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void ResizeHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_selectedElement == null || _selectedElement.IsLocked) return;
            if (sender is FrameworkElement h && h.Tag is string handleName)
            {
                _isDragging = true;
                _resizeHandle = handleName;
                _dragStartMousePagePx = e.GetPosition(PageCanvas);
                _dragOrigXMm = _selectedElement.XMm;
                _dragOrigYMm = _selectedElement.YMm;
                _dragOrigWMm = _selectedElement.WidthMm;
                _dragOrigHMm = _selectedElement.HeightMm;
                PageCanvas.CaptureMouse();
                e.Handled = true;
            }
        }

        private void PageCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == PageCanvas)
                SelectElement(null);
        }

        private void PageCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            Point pt = e.GetPosition(PageCanvas);
            TxtStatusCoords.Text = $"X: {pt.X / MmToPx:0.0} mm  Y: {pt.Y / MmToPx:0.0} mm";

            if (!_isDragging || _selectedElement == null) return;

            double dxMm = (pt.X - _dragStartMousePagePx.X) / MmToPx;
            double dyMm = (pt.Y - _dragStartMousePagePx.Y) / MmToPx;

            SnapGuideCanvas.Children.Clear();

            if (_resizeHandle == null)
            {
                double nx = _dragOrigXMm + dxMm;
                double ny = _dragOrigYMm + dyMm;
                if (TglSnap.IsChecked == true && _selectedElements.Count <= 1)
                {
                    (nx, ny) = SnapPosition(nx, ny, _selectedElement.WidthMm, _selectedElement.HeightMm);
                }
                double appliedDx = nx - _dragOrigXMm;
                double appliedDy = ny - _dragOrigYMm;

                if (_selectedElements.Count > 1)
                {
                    foreach (var sel in _selectedElements)
                    {
                        if (sel.IsLocked || !_multiDragOrigPositions.TryGetValue(sel.Id, out var orig)) continue;
                        sel.XMm = orig.X + appliedDx;
                        sel.YMm = orig.Y + appliedDy;
                        if (_elementContainers.TryGetValue(sel.Id, out var sfe))
                            PositionVisual(sfe, sel);
                    }
                }
                else
                {
                    _selectedElement.XMm = nx;
                    _selectedElement.YMm = ny;
                }
            }
            else
            {
                double x = _dragOrigXMm, y = _dragOrigYMm, w = _dragOrigWMm, h = _dragOrigHMm;
                if (_resizeHandle.Contains('E')) w = Math.Max(8, _dragOrigWMm + dxMm);
                if (_resizeHandle.Contains('S')) h = Math.Max(5, _dragOrigHMm + dyMm);
                if (_resizeHandle.Contains('W'))
                {
                    double newW = Math.Max(8, _dragOrigWMm - dxMm);
                    x = _dragOrigXMm + (_dragOrigWMm - newW);
                    w = newW;
                }
                if (_resizeHandle.Contains('N'))
                {
                    double newH = Math.Max(5, _dragOrigHMm - dyMm);
                    y = _dragOrigYMm + (_dragOrigYMm - newH);
                    h = newH;
                }
                _selectedElement.XMm = x;
                _selectedElement.YMm = y;
                _selectedElement.WidthMm = w;
                _selectedElement.HeightMm = h;
            }

            if (_elementContainers.TryGetValue(_selectedElement.Id, out var fe))
                PositionVisual(fe, _selectedElement);
            UpdateSelectionOverlay();
            PropsPanel.UpdateGeometryFields(_selectedElement);
        }

        private void PageCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            bool wasResize = _resizeHandle != null;
            _isDragging = false;
            _resizeHandle = null;
            SnapGuideCanvas.Children.Clear();
            PageCanvas.ReleaseMouseCapture();

            if (_selectedElement?.Kind == LayoutItemKind.MapFrame && wasResize)
            {
                RefreshMapGridOverlay(_selectedElement);
                RefreshAllExtentIndicators();
                var state = GetMapFrameState(_selectedElement);
                if (state != null && _activatedMapFrameId != _selectedElement.Id)
                    _ = ScheduleMapSnapshotCaptureAsync(state, 300);
            }
            else if (_selectedElement != null && wasResize &&
                     _selectedElement.Kind is LayoutItemKind.ScaleBar or LayoutItemKind.Legend or LayoutItemKind.Group)
            {
                RefreshElementVisual(_selectedElement);
            }
        }

        private (double X, double Y) SnapPosition(double xMm, double yMm, double wMm, double hMm)
        {
            const double tol = 2.5;
            var xTargets = new System.Collections.Generic.List<double> { MarginMm, PageWidthMm / 2.0, PageWidthMm - MarginMm };
            var yTargets = new System.Collections.Generic.List<double> { MarginMm, PageHeightMm / 2.0, PageHeightMm - MarginMm };

            foreach (var other in Elements)
            {
                if (!other.IsVisible || ReferenceEquals(other, _selectedElement)) continue;
                xTargets.Add(other.XMm);
                xTargets.Add(other.XMm + other.WidthMm / 2.0);
                xTargets.Add(other.XMm + other.WidthMm);
                yTargets.Add(other.YMm);
                yTargets.Add(other.YMm + other.HeightMm / 2.0);
                yTargets.Add(other.YMm + other.HeightMm);
            }

            foreach (double tx in xTargets)
            {
                if (Math.Abs(xMm - tx) < tol) { xMm = tx; DrawSnapLine(tx * MmToPx, 0, tx * MmToPx, PageHeightMm * MmToPx); break; }
                if (Math.Abs((xMm + wMm) - tx) < tol) { xMm = tx - wMm; DrawSnapLine(tx * MmToPx, 0, tx * MmToPx, PageHeightMm * MmToPx); break; }
                if (Math.Abs((xMm + wMm / 2.0) - tx) < tol) { xMm = tx - wMm / 2.0; DrawSnapLine(tx * MmToPx, 0, tx * MmToPx, PageHeightMm * MmToPx); break; }
            }
            foreach (double ty in yTargets)
            {
                if (Math.Abs(yMm - ty) < tol) { yMm = ty; DrawSnapLine(0, ty * MmToPx, PageWidthMm * MmToPx, ty * MmToPx); break; }
                if (Math.Abs((yMm + hMm) - ty) < tol) { yMm = ty - hMm; DrawSnapLine(0, ty * MmToPx, PageWidthMm * MmToPx, ty * MmToPx); break; }
                if (Math.Abs((yMm + hMm / 2.0) - ty) < tol) { yMm = ty - hMm / 2.0; DrawSnapLine(0, ty * MmToPx, PageWidthMm * MmToPx, ty * MmToPx); break; }
            }
            return (xMm, yMm);
        }

        private void DrawSnapLine(double x1, double y1, double x2, double y2)
        {
            SnapGuideCanvas.Children.Add(new Line
            {
                X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                Stroke = MapLayoutElementRenderer.ColorBrush(2, 132, 199),
                StrokeThickness = 1.0,
                StrokeDashArray = new DoubleCollection { 4, 3 }
            });
        }

        private void SelectElement(LayoutElementModel? model)
        {
            _selectedElement = model;
            _selectedElements.Clear();
            if (model != null) _selectedElements.Add(model);
            SyncContentsSelection();
            UpdateSelectionOverlay();
            PopulatePropertyPanel();
            if (model?.Kind == LayoutItemKind.MapFrame)
            {
                var (_, res) = GetMapCamera(model);
                double scaleDenom = MapLayoutElementRenderer.ComputeScaleDenominator(res);
                TxtStatusScale.Text = scaleDenom > 0 ? $"Map Scale: 1:{scaleDenom:N0}" : "Map Scale: Auto";
                UpdateScaleComboText(scaleDenom);
            }
        }

        private void ToggleElementSelection(LayoutElementModel model)
        {
            if (_selectedElements.Contains(model))
            {
                _selectedElements.Remove(model);
                _selectedElement = _selectedElements.LastOrDefault();
            }
            else
            {
                _selectedElements.Add(model);
                _selectedElement = model;
            }
            SyncContentsSelection();
            UpdateSelectionOverlay();
            PopulatePropertyPanel();
        }
    }
}
