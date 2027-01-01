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

        private async void SetMapActivated(bool active, LayoutElementModel? targetMapFrame = null)
        {
            if (active)
            {
                var mapFrame = targetMapFrame ?? GetActiveOrSelectedMapFrame();
                var state = GetMapFrameState(mapFrame);
                if (mapFrame == null || state == null) return;

                if (mapFrame.LockMapExtent)
                {
                    _isUpdatingUi = true;
                    TglActivateMap.IsChecked = false;
                    _isUpdatingUi = false;
                    TxtStatusScale.Text = $"{mapFrame.Name}: Extent Locked (unlock in Properties to pan/zoom)";
                    return;
                }

                if (_activatedMapFrameId != null && _activatedMapFrameId != mapFrame.Id)
                {
                    var prevState = _mapFrames.TryGetValue(_activatedMapFrameId, out var ps) ? ps : null;
                    _activatedMapFrameId = null;
                    if (prevState != null)
                    {
                        if (prevState.OverlayCatcher != null) prevState.OverlayCatcher.Visibility = Visibility.Visible;
                        await CaptureMapSnapshotAsync(prevState);
                        if (prevState.SnapshotImage != null) prevState.SnapshotImage.Visibility = Visibility.Visible;
                        if (prevState.WebView != null) prevState.WebView.Visibility = Visibility.Hidden;
                    }
                }

                _activatedMapFrameId = mapFrame.Id;
                _isUpdatingUi = true;
                TglActivateMap.IsChecked = true;
                _isUpdatingUi = false;

                BannerActivated.Visibility = Visibility.Visible;
                if (state.OverlayCatcher != null) state.OverlayCatcher.Visibility = Visibility.Collapsed;
                if (state.WebView != null) state.WebView.Visibility = Visibility.Visible;
                if (state.SnapshotImage != null) state.SnapshotImage.Visibility = Visibility.Collapsed;
                UpdateSelectionOverlay();
                RefreshDynamicElements();
            }
            else
            {
                string? prevId = _activatedMapFrameId;
                _activatedMapFrameId = null;
                _isUpdatingUi = true;
                TglActivateMap.IsChecked = false;
                _isUpdatingUi = false;

                BannerActivated.Visibility = Visibility.Collapsed;
                UpdateSelectionOverlay();

                if (prevId != null && _mapFrames.TryGetValue(prevId, out var state))
                {
                    if (state.OverlayCatcher != null) state.OverlayCatcher.Visibility = Visibility.Visible;
                    await CaptureMapSnapshotAsync(state);
                    if (_activatedMapFrameId != prevId)
                    {
                        if (state.SnapshotImage != null) state.SnapshotImage.Visibility = Visibility.Visible;
                        if (state.WebView != null) state.WebView.Visibility = Visibility.Hidden;
                    }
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
                    var (_, res) = GetMapCamera(GetActiveOrSelectedMapFrame());
                    UpdateScaleComboText(MapLayoutElementRenderer.ComputeScaleDenominator(res));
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
                var (_, res) = GetMapCamera(GetActiveOrSelectedMapFrame());
                UpdateScaleComboText(MapLayoutElementRenderer.ComputeScaleDenominator(res));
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
            var mapFrame = GetActiveOrSelectedMapFrame();
            var state = GetMapFrameState(mapFrame);
            if (mapFrame == null || state == null || !state.IsWebViewReady || state.WebView?.CoreWebView2 == null) return;

            if (mapFrame.LockMapExtent)
            {
                UpdateScaleComboText(MapLayoutElementRenderer.ComputeScaleDenominator(state.Resolution));
                TxtStatusScale.Text = $"{mapFrame.Name}: Extent Locked (unlock in Properties to pan/zoom)";
                return;
            }

            string cleaned = (rawText ?? "").Trim();
            if (cleaned.StartsWith("1:", StringComparison.OrdinalIgnoreCase))
                cleaned = cleaned[2..];
            cleaned = cleaned.Replace(",", "").Replace(" ", "");

            if (!double.TryParse(cleaned, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double denom) ||
                denom < 1.0 || denom > 1_000_000_000.0)
            {
                UpdateScaleComboText(MapLayoutElementRenderer.ComputeScaleDenominator(state.Resolution));
                return;
            }

            state.Center ??= _defaultMapCenter ?? _mainWindow.GetLastCameraState().Center;
            if (state.Center == null) return;

            double res = denom * 0.0254 / 96.0;
            state.Resolution = res;
            state.WebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { action = "syncCamera", center = state.Center, resolution = res }));
            RefreshDynamicElements();
            RefreshAllExtentIndicators();
            if (_activatedMapFrameId != mapFrame.Id) _ = ScheduleMapSnapshotCaptureAsync(state, 400);
        }

        private void BtnAddMapFrame_Click(object sender, RoutedEventArgs e)
        {
            int count = Elements.Count(el => el.Kind == LayoutItemKind.MapFrame);
            double w = Math.Round(Math.Clamp(PageWidthMm * 0.28, 52.0, 96.0), 1);
            double h = Math.Round(Math.Clamp(PageHeightMm * 0.30, 44.0, 84.0), 1);
            double offset = (count % 4) * 6.0;
            double x = Math.Max(MarginMm, PageWidthMm - MarginMm - w - 4 - offset);
            double y = Math.Min(PageHeightMm - MarginMm - h, MarginMm + 18 + offset);

            var primary = GetPrimaryMapFrame();
            var model = new LayoutElementModel
            {
                Kind = LayoutItemKind.MapFrame,
                Name = $"Map Frame {count + 1}",
                XMm = x,
                YMm = y,
                WidthMm = w,
                HeightMm = h,
                BorderHex = "#334155",
                BorderThickness = 1.0,
                GridStyle = MapGridStyle.Graticule,
                ShowGridLabels = true,
                ShowGridLines = false,
                GridFontSize = 7.0,
                SyncLayersFromMainMap = true,
                ExtentTargetMapFrameId = primary?.Id
            };
            AddAndSelect(model);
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
            int mapCount = Elements.Count(el => el.Kind == LayoutItemKind.MapFrame);
            var toDelete = new System.Collections.Generic.List<LayoutElementModel>();
            foreach (var el in _selectedElements)
            {
                if (el.Kind == LayoutItemKind.MapFrame)
                {
                    if (mapCount > 1)
                    {
                        toDelete.Add(el);
                        mapCount--;
                    }
                }
                else
                {
                    toDelete.Add(el);
                }
            }
            if (toDelete.Count == 0) return;
            foreach (var el in toDelete)
            {
                if (el.Kind == LayoutItemKind.MapFrame)
                {
                    if (_activatedMapFrameId == el.Id) SetMapActivated(false);
                    DisposeMapFrame(el.Id);
                }
                Elements.Remove(el);
            }
            _selectedElement = null;
            _selectedElements.Clear();
            RebuildPageCanvas();
            SelectElement(null);
        }
    }
}
