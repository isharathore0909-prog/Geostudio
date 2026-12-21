using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
        private void PopulatePropertyPanel()
        {
            _isUpdatingUi = true;
            bool hasSel = _selectedElement != null;
            TxtNoSelection.Visibility = hasSel ? Visibility.Collapsed : Visibility.Visible;
            PanelCommonProps.Visibility = hasSel ? Visibility.Visible : Visibility.Collapsed;
            PanelMapFrameProps.Visibility = _selectedElement?.Kind == LayoutItemKind.MapFrame ? Visibility.Visible : Visibility.Collapsed;
            PanelTextProps.Visibility = _selectedElement?.Kind == LayoutItemKind.Text ? Visibility.Visible : Visibility.Collapsed;
            PanelScaleBarProps.Visibility = _selectedElement?.Kind == LayoutItemKind.ScaleBar ? Visibility.Visible : Visibility.Collapsed;
            PanelNorthArrowProps.Visibility = _selectedElement?.Kind == LayoutItemKind.NorthArrow ? Visibility.Visible : Visibility.Collapsed;
            PanelLegendProps.Visibility = _selectedElement?.Kind == LayoutItemKind.Legend ? Visibility.Visible : Visibility.Collapsed;

            if (_selectedElement != null)
            {
                TxtFormatHeader.Text = $"FORMAT — {_selectedElement.Name.ToUpperInvariant()}";
                PropName.Text = _selectedElement.Name;
                PropX.Text = _selectedElement.XMm.ToString("0.0");
                PropY.Text = _selectedElement.YMm.ToString("0.0");
                PropW.Text = _selectedElement.WidthMm.ToString("0.0");
                PropH.Text = _selectedElement.HeightMm.ToString("0.0");
                PropBorderWidth.Text = _selectedElement.BorderThickness.ToString("0.0");
                PropBorderColor.Text = _selectedElement.BorderHex;

                PropLockExtent.IsChecked = _selectedElement.LockMapExtent;
                PropGridStyle.SelectedIndex = (int)_selectedElement.GridStyle;
                PropGridInterval.Text = _selectedElement.GridInterval.ToString("0.####");
                PropShowGridLines.IsChecked = _selectedElement.ShowGridLines;
                PropShowGridLabels.IsChecked = _selectedElement.ShowGridLabels;

                PropText.Text = _selectedElement.Text;
                PropFontSize.Text = _selectedElement.FontSize.ToString("0.#");
                PropBold.IsChecked = _selectedElement.IsBold;

                PropScaleStyle.SelectedIndex = (int)_selectedElement.ScaleBarStyle;
                PropScaleUnits.SelectedIndex = _selectedElement.ScaleBarUnits == "m" ? 1 : (_selectedElement.ScaleBarUnits == "mi" ? 2 : 0);
                PropNorthStyle.SelectedIndex = (int)_selectedElement.NorthArrowStyle;
                PropLegendTitle.Text = _selectedElement.Text;
                PropLegendShowTitle.IsChecked = _selectedElement.ShowLegendTitle;
                PropLegendFontSize.Text = _selectedElement.FontSize.ToString("0.#");
                PropLegendColumns.SelectedIndex = Math.Clamp(_selectedElement.LegendColumns - 1, 0, 2);
                PropLegendPatchShape.SelectedIndex = (int)_selectedElement.LegendPatchShape;
                PropLegendBgColor.Text = _selectedElement.BackgroundHex;
                PropLegendFgColor.Text = _selectedElement.ForegroundHex;
                PropLegendAutoSync.IsChecked = _selectedElement.SyncLegendToMainMap;
                PropLegendShowRamp.IsChecked = _selectedElement.ShowElevationRamp;
                if (_selectedElement.Kind == LayoutItemKind.Legend)
                {
                    PopulateLegendLayerControls(_selectedElement);
                }
            }
            else
            {
                TxtFormatHeader.Text = "FORMAT ELEMENT";
            }
            _isUpdatingUi = false;
        }

        private void CmbTemplate_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || !IsLoaded) return;
            if (CmbTemplate.SelectedItem is ComboBoxItem item && item.Content is string name)
                ApplyTemplate(name);
        }

        private void CmbPageSize_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || !IsLoaded) return;
            if (CmbPageSize.SelectedItem is string name)
            {
                double oldW = PageWidthMm;
                double oldH = PageHeightMm;
                _pagePreset = PagePreset.All.First(p => p.Name == name);
                UpdatePageGeometry();
                ReflowLayoutForPageChange(oldW, oldH);
                FitPageToViewport();
            }
        }

        private void CmbOrientation_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || !IsLoaded) return;
            double oldW = PageWidthMm;
            double oldH = PageHeightMm;
            _isLandscape = CmbOrientation.SelectedIndex == 0;
            UpdatePageGeometry();
            ReflowLayoutForPageChange(oldW, oldH);
            FitPageToViewport();
        }

        private void ReflowLayoutForPageChange(double oldWidthMm, double oldHeightMm)
        {
            string targetTemplate = _currentTemplateName switch
            {
                "Clean Map + Legend" => "Clean Map + Legend",
                "Portrait Report" => _isLandscape ? "A4 Landscape Classic" : "Portrait Report",
                "A3 Survey / Engineering" => _isLandscape ? "A3 Survey / Engineering" : "Portrait Report",
                _ => _isLandscape ? "A4 Landscape Classic" : "Portrait Report"
            };

            var templateItems = LayoutTemplateFactory.CreateTemplate(targetTemplate, PageWidthMm, PageHeightMm);
            var templateByRole = new Dictionary<string, LayoutElementModel>();
            foreach (var item in templateItems)
            {
                var role = GetTemplateRole(item);
                if (role != null)
                    templateByRole[role] = item;
            }

            double sx = oldWidthMm > 0 ? PageWidthMm / oldWidthMm : 1.0;
            double sy = oldHeightMm > 0 ? PageHeightMm / oldHeightMm : 1.0;
            var matchedRoles = new HashSet<string>();

            foreach (var el in Elements)
            {
                var role = GetTemplateRole(el);
                if (role != null && matchedRoles.Add(role) && templateByRole.TryGetValue(role, out var target))
                {
                    el.XMm = target.XMm;
                    el.YMm = target.YMm;
                    el.WidthMm = target.WidthMm;
                    el.HeightMm = target.HeightMm;

                    if (role == "metadata" &&
                        (el.Text == "Scale: {scale}\nCRS: {crs}\nDate: {date}" ||
                         el.Text == "Scale: {scale} | {crs} | {date}"))
                    {
                        el.Text = target.Text;
                    }
                }
                else
                {
                    el.WidthMm = Math.Clamp(el.WidthMm * sx, 5.0, Math.Max(5.0, PageWidthMm - 2 * MarginMm));
                    el.HeightMm = Math.Clamp(el.HeightMm * sy, 2.0, Math.Max(2.0, PageHeightMm - 2 * MarginMm));
                    el.XMm = Math.Clamp(el.XMm * sx, 0.0, Math.Max(0.0, PageWidthMm - el.WidthMm));
                    el.YMm = Math.Clamp(el.YMm * sy, 0.0, Math.Max(0.0, PageHeightMm - el.HeightMm));
                }

                RefreshElementVisual(el);
            }

            UpdateSelectionOverlay();
            PopulatePropertyPanel();
            if (!_isMapActivated) _ = ScheduleMapSnapshotCaptureAsync(300);
        }

        private static string? GetTemplateRole(LayoutElementModel el) => el.Kind switch
        {
            LayoutItemKind.Rectangle when el.Name == "Page Neatline" => "neatline",
            LayoutItemKind.MapFrame when el.Name == "Main Map Frame" => "map",
            LayoutItemKind.Text when el.Name is "Map Title" or "Report Title" or "Floating Title" => "title",
            LayoutItemKind.Text when el.Name is "Metadata Block" or "Map Info" => "metadata",
            LayoutItemKind.Legend when el.Name is "Legend" or "Floating Legend" => "legend",
            LayoutItemKind.ScaleBar when el.Name == "Scale Bar" => "scalebar",
            LayoutItemKind.NorthArrow when el.Name == "North Arrow" => "northarrow",
            _ => null
        };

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
        { Kind = LayoutItemKind.ScaleBar, Name = "Scale Bar", XMm = 20, YMm = PageHeightMm - 26, WidthMm = 54, HeightMm = 14, BackgroundHex = "#EBFFFFFF", BorderThickness = 0 });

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

        private void PropCommon_Changed(object sender, TextChangedEventArgs e) { if (!_isUpdatingUi && _selectedElement != null) _selectedElement.Name = PropName.Text; }

        private void PropGeometry_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement == null) return;
            if (double.TryParse(PropX.Text, out double x)) _selectedElement.XMm = x;
            if (double.TryParse(PropY.Text, out double y)) _selectedElement.YMm = y;
            if (double.TryParse(PropW.Text, out double w)) _selectedElement.WidthMm = w;
            if (double.TryParse(PropH.Text, out double h)) _selectedElement.HeightMm = h;
            PositionVisual(_elementContainers[_selectedElement.Id], _selectedElement);
            UpdateSelectionOverlay();
            if (_selectedElement.Kind == LayoutItemKind.MapFrame)
            {
                RefreshMapGridOverlay(_selectedElement);
                if (!_isMapActivated) _ = ScheduleMapSnapshotCaptureAsync(300);
            }
        }

        private void PropAppearance_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement == null) return;
            if (double.TryParse(PropBorderWidth.Text, out double bw)) _selectedElement.BorderThickness = bw;
            _selectedElement.BorderHex = PropBorderColor.Text.Trim();
            RefreshElementVisual(_selectedElement);
        }

        private void PropMapFrame_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.MapFrame) return;
            _selectedElement.LockMapExtent = PropLockExtent.IsChecked == true;
            _selectedElement.GridStyle = (MapGridStyle)Math.Max(0, PropGridStyle.SelectedIndex);
            if (double.TryParse(PropGridInterval.Text, out double interval) && interval > 0)
            {
                _selectedElement.GridInterval = interval;
            }
            _selectedElement.ShowGridLines = PropShowGridLines.IsChecked == true;
            _selectedElement.ShowGridLabels = PropShowGridLabels.IsChecked == true;
            RefreshMapGridOverlay(_selectedElement);
        }

        private void PropText_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.Text) return;
            _selectedElement.Text = PropText.Text;
            _selectedElement.IsBold = PropBold.IsChecked == true;
            RefreshElementVisual(_selectedElement);
        }

        private void PropTextAppearance_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.Text) return;
            if (double.TryParse(PropFontSize.Text, out double fs)) _selectedElement.FontSize = fs;
            RefreshElementVisual(_selectedElement);
        }

        private void BtnInsertToken_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement?.Kind == LayoutItemKind.Text && sender is Button btn && btn.Tag is string token)
                PropText.Text = (PropText.Text + " " + token).Trim();
        }

        private void PropScaleBar_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.ScaleBar) return;
            _selectedElement.ScaleBarStyle = (ScaleBarStyle)Math.Max(0, PropScaleStyle.SelectedIndex);
            _selectedElement.ScaleBarUnits = (PropScaleUnits.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "km";
            RefreshElementVisual(_selectedElement);
        }

        private void PropNorthArrow_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.NorthArrow) return;
            _selectedElement.NorthArrowStyle = (NorthArrowStyle)Math.Max(0, PropNorthStyle.SelectedIndex);
            RefreshElementVisual(_selectedElement);
        }

        private void PropLegend_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.Legend) return;
            _selectedElement.ShowLegendTitle = PropLegendShowTitle.IsChecked == true;
            _selectedElement.LegendColumns = Math.Max(1, PropLegendColumns.SelectedIndex + 1);
            _selectedElement.LegendPatchShape = (LegendPatchShape)Math.Max(0, PropLegendPatchShape.SelectedIndex);
            _selectedElement.SyncLegendToMainMap = PropLegendAutoSync.IsChecked == true;
            _selectedElement.ShowElevationRamp = PropLegendShowRamp.IsChecked == true;
            PopulateLegendLayerControls(_selectedElement);
            RefreshElementVisual(_selectedElement);
        }

        private void PropLegendTitle_Changed(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.Legend) return;
            _selectedElement.Text = PropLegendTitle.Text;
            RefreshElementVisual(_selectedElement);
        }

        private void PropLegendAppearance_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.Legend) return;
            if (double.TryParse(PropLegendFontSize.Text, out double fs)) _selectedElement.FontSize = fs;
            if (!string.IsNullOrWhiteSpace(PropLegendBgColor.Text)) _selectedElement.BackgroundHex = PropLegendBgColor.Text.Trim();
            if (!string.IsNullOrWhiteSpace(PropLegendFgColor.Text)) _selectedElement.ForegroundHex = PropLegendFgColor.Text.Trim();
            RefreshElementVisual(_selectedElement);
        }

        private void PopulateLegendLayerControls(LayoutElementModel legendModel)
        {
            PanelLegendLayers.Children.Clear();
            var layers = legendModel.SyncLegendToMainMap
                ? _mainWindow.Layers.Where(l => l.IsVisible).ToList()
                : _mainWindow.Layers.ToList();

            if (layers.Count == 0)
            {
                PanelLegendLayers.Children.Add(new TextBlock
                {
                    Text = "(No layers available)",
                    FontSize = 11,
                    FontStyle = FontStyles.Italic,
                    Foreground = MapLayoutElementRenderer.ColorBrush(100, 116, 139)
                });
                return;
            }

            foreach (var layer in layers)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var cb = new CheckBox
                {
                    IsChecked = !legendModel.ExcludedLegendLayerIds.Contains(layer.Id),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                    ToolTip = "Include layer in legend"
                };
                string layerId = layer.Id;
                cb.Checked += (_, _) =>
                {
                    legendModel.ExcludedLegendLayerIds.Remove(layerId);
                    RefreshElementVisual(legendModel);
                };
                cb.Unchecked += (_, _) =>
                {
                    legendModel.ExcludedLegendLayerIds.Add(layerId);
                    RefreshElementVisual(legendModel);
                };
                Grid.SetColumn(cb, 0);
                row.Children.Add(cb);

                string currentLabel = legendModel.LegendLabelOverrides.TryGetValue(layerId, out var ov) && !string.IsNullOrWhiteSpace(ov)
                    ? ov
                    : layer.Name;
                var tb = new TextBox
                {
                    Text = currentLabel,
                    FontSize = 11,
                    Padding = new Thickness(4, 2, 4, 2),
                    BorderBrush = MapLayoutElementRenderer.ColorBrush(203, 213, 225),
                    BorderThickness = new Thickness(1),
                    ToolTip = "Custom legend label (clear to reset)"
                };
                string defaultName = layer.Name;
                tb.LostFocus += (_, _) =>
                {
                    string val = tb.Text.Trim();
                    if (string.IsNullOrEmpty(val) || val == defaultName)
                    {
                        legendModel.LegendLabelOverrides.Remove(layerId);
                        tb.Text = defaultName;
                    }
                    else
                    {
                        legendModel.LegendLabelOverrides[layerId] = val;
                    }
                    RefreshElementVisual(legendModel);
                };
                Grid.SetColumn(tb, 1);
                row.Children.Add(tb);

                PanelLegendLayers.Children.Add(row);
            }
        }
    }
}
