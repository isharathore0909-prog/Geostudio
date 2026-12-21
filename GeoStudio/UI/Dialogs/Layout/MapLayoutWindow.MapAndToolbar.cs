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

        private void BtnAddLegend_Click(object sender, RoutedEventArgs e) => AddAndSelect(new LayoutElementModel
        { Kind = LayoutItemKind.Legend, Name = "Legend", XMm = PageWidthMm - 64, YMm = 30, WidthMm = 50, HeightMm = 70, Text = "LEGEND", FontSize = 10, BackgroundHex = "#F8FAFC", BorderHex = "#CBD5E1", BorderThickness = 0.8 });

        private void BtnAddScaleBar_Click(object sender, RoutedEventArgs e) => AddAndSelect(new LayoutElementModel
        { Kind = LayoutItemKind.ScaleBar, Name = "Scale Bar", XMm = 20, YMm = PageHeightMm - 26, WidthMm = 58, HeightMm = 14, FontSize = 8.5, BackgroundHex = "#EBFFFFFF", BorderThickness = 0 });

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
            if (_selectedElement == null || _selectedElement.Kind == LayoutItemKind.MapFrame) return;
            Elements.Remove(_selectedElement);
            _selectedElement = null;
            RebuildPageCanvas();
            SelectElement(null);
        }

        private void LstContents_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isUpdatingUi) SelectElement(LstContents.SelectedItem as LayoutElementModel);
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
