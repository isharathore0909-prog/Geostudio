using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
        private void TglActivateMap_Changed(object sender, RoutedEventArgs e)
        {
            if (!_isUpdatingUi) SetMapActivated(TglActivateMap.IsChecked == true);
        }

        private void BtnExitMapActivation_Click(object sender, RoutedEventArgs e) => SetMapActivated(false);

        private async void SetMapActivated(bool active)
        {
            var mapFrame = Elements.FirstOrDefault(x => x.Kind == LayoutItemKind.MapFrame);
            if (active && mapFrame?.LockMapExtent == true)
            {
                _isUpdatingUi = true;
                TglActivateMap.IsChecked = false;
                _isUpdatingUi = false;
                TxtStatusScale.Text = "Map Extent Locked (unlock in Properties to pan/zoom)";
                return;
            }

            _isMapActivated = active;
            _isUpdatingUi = true;
            TglActivateMap.IsChecked = active;
            _isUpdatingUi = false;

            BannerActivated.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (_mapOverlayCatcher != null)
                _mapOverlayCatcher.Visibility = active ? Visibility.Collapsed : Visibility.Visible;

            if (active)
            {
                if (_mapWebView != null) _mapWebView.Visibility = Visibility.Visible;
                if (_mapSnapshotImage != null) _mapSnapshotImage.Visibility = Visibility.Collapsed;
                UpdateSelectionOverlay();
            }
            else
            {
                UpdateSelectionOverlay();
                await CaptureMapSnapshotAsync();
                if (!_isMapActivated)
                {
                    if (_mapSnapshotImage != null) _mapSnapshotImage.Visibility = Visibility.Visible;
                    if (_mapWebView != null) _mapWebView.Visibility = Visibility.Hidden;
                }
            }
        }

        private void BtnSyncFromMainMap_Click(object sender, RoutedEventArgs e) => SyncFromMainMap();

        private void UpdateScaleComboText(double scaleDenom)
        {
            if (CmbMapScale == null || scaleDenom <= 0) return;
            _isUpdatingUi = true;
            CmbMapScale.Text = $"1:{scaleDenom:N0}";
            _isUpdatingUi = false;
        }

        private void CmbMapScale_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || !IsLoaded) return;
            if (CmbMapScale.SelectedItem is ComboBoxItem item && item.Content is string text)
            {
                if (text == "Scale...")
                {
                    UpdateScaleComboText(MapLayoutElementRenderer.ComputeScaleDenominator(_mapResolution));
                    return;
                }
                ApplyMapScaleText(text);
            }
        }

        private void CmbMapScale_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                ApplyMapScaleText(CmbMapScale.Text);
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Escape)
            {
                UpdateScaleComboText(MapLayoutElementRenderer.ComputeScaleDenominator(_mapResolution));
                e.Handled = true;
            }
        }

        private void CmbMapScale_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || !IsLoaded) return;
            ApplyMapScaleText(CmbMapScale.Text);
        }

        private void ApplyMapScaleText(string? rawText)
        {
            if (!_isMapWebViewReady || _mapWebView?.CoreWebView2 == null) return;

            var mapFrame = Elements.FirstOrDefault(x => x.Kind == LayoutItemKind.MapFrame);
            if (mapFrame?.LockMapExtent == true)
            {
                UpdateScaleComboText(MapLayoutElementRenderer.ComputeScaleDenominator(_mapResolution));
                TxtStatusScale.Text = "Map Extent Locked (unlock in Properties to pan/zoom)";
                return;
            }

            string cleaned = (rawText ?? "").Trim();
            if (cleaned.StartsWith("1:", StringComparison.OrdinalIgnoreCase))
                cleaned = cleaned[2..];
            cleaned = cleaned.Replace(",", "").Replace(" ", "");

            if (!double.TryParse(cleaned, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double denom) ||
                denom < 1.0 || denom > 1_000_000_000.0)
            {
                UpdateScaleComboText(MapLayoutElementRenderer.ComputeScaleDenominator(_mapResolution));
                return;
            }

            _mapCenter ??= _mainWindow.GetLastCameraState().Center;
            if (_mapCenter == null) return;

            double res = denom * 0.0254 / 96.0;
            _mapResolution = res;
            _mapWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { action = "syncCamera", center = _mapCenter, resolution = res }));
            RefreshDynamicElements();
            if (!_isMapActivated) _ = ScheduleMapSnapshotCaptureAsync(400);
        }

        private void BtnAddText_Click(object sender, RoutedEventArgs e) => AddAndSelect(new LayoutElementModel
        { Kind = LayoutItemKind.Text, Name = "Text Label", XMm = 20, YMm = 20, WidthMm = 70, HeightMm = 12, Text = "New Map Text", FontSize = 13, BackgroundHex = "#00FFFFFF", BorderThickness = 0 });

        private void BtnAddLegend_Click(object sender, RoutedEventArgs e)
        {
            double sideW = Math.Round(Math.Clamp(PageWidthMm * 0.18, 50.0, 82.0), 1);
            AddAndSelect(new LayoutElementModel
            { Kind = LayoutItemKind.Legend, Name = "Legend", XMm = PageWidthMm - MarginMm - 4 - sideW, YMm = 56, WidthMm = sideW, HeightMm = Math.Max(30.0, PageHeightMm - 2 * MarginMm - 90), Text = "LEGEND", FontSize = 10, BackgroundHex = "#F8FAFC", BorderHex = "#CBD5E1", BorderThickness = 0.8 });
        }

        private void BtnAddScaleBar_Click(object sender, RoutedEventArgs e) => AddAndSelect(new LayoutElementModel
        { Kind = LayoutItemKind.ScaleBar, Name = "Scale Bar", XMm = PageWidthMm - MarginMm - 62, YMm = PageHeightMm - 26, WidthMm = 58, HeightMm = 14, FontSize = 8.5, BackgroundHex = "#EBFFFFFF", BorderThickness = 0 });

        private void BtnAddNorthArrow_Click(object sender, RoutedEventArgs e) => AddAndSelect(new LayoutElementModel
        { Kind = LayoutItemKind.NorthArrow, Name = "North Arrow", XMm = PageWidthMm - 32, YMm = 20, WidthMm = 18, HeightMm = 20, BackgroundHex = "#00FFFFFF", BorderThickness = 0 });

        private void BtnAddRect_Click(object sender, RoutedEventArgs e) => AddAndSelect(new LayoutElementModel
        { Kind = LayoutItemKind.Rectangle, Name = "Neatline Box", XMm = 15, YMm = 15, WidthMm = 60, HeightMm = 40, BackgroundHex = "#00FFFFFF", BorderHex = "#1E293B", BorderThickness = 1.2 });

        private void BtnAddImage_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp" };
            if (dlg.ShowDialog() != true) return;
            AddAndSelect(new LayoutElementModel
            { Kind = LayoutItemKind.Image, Name = Path.GetFileName(dlg.FileName), XMm = 20, YMm = 20, WidthMm = 35, HeightMm = 35, ImagePath = dlg.FileName, BorderThickness = 0 });
        }

        private void AddAndSelect(LayoutElementModel model) { Elements.Add(model); RebuildPageCanvas(); SelectElement(model); }
        private void BtnAlignLeft_Click(object sender, RoutedEventArgs e) => AlignSelected(MarginMm);
        private void BtnAlignCenterH_Click(object sender, RoutedEventArgs e) { if (_selectedElement != null) AlignSelected((PageWidthMm - _selectedElement.WidthMm) / 2.0); }
        private void BtnAlignRight_Click(object sender, RoutedEventArgs e) { if (_selectedElement != null) AlignSelected(PageWidthMm - MarginMm - _selectedElement.WidthMm); }

        private void AlignSelected(double newXMm)
        {
            if (_selectedElement == null || _selectedElement.IsLocked) return;
            _selectedElement.XMm = newXMm;
            PositionVisual(_elementContainers[_selectedElement.Id], _selectedElement);
            UpdateSelectionOverlay();
            PopulatePropertyPanel();
        }

        private void BtnBringForward_Click(object sender, RoutedEventArgs e) => MoveSelectedZ(1);
        private void BtnSendBackward_Click(object sender, RoutedEventArgs e) => MoveSelectedZ(-1);

        private void MoveSelectedZ(int delta)
        {
            if (_selectedElement == null) return;
            int idx = Elements.IndexOf(_selectedElement);
            int target = idx + delta;
            if (idx >= 0 && target >= 0 && target < Elements.Count)
            {
                var item = _selectedElement;
                Elements.Move(idx, target);
                RebuildPageCanvas();
                SelectElement(item);
            }
        }

        private void BtnDeleteSelected_Click(object sender, RoutedEventArgs e)
        {
            var toDelete = _selectedElements.Where(el => el.Kind != LayoutItemKind.MapFrame).ToList();
            if (toDelete.Count == 0) return;
            foreach (var el in toDelete)
                Elements.Remove(el);
            _selectedElement = null;
            _selectedElements.Clear();
            RebuildPageCanvas();
            SelectElement(null);
        }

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
