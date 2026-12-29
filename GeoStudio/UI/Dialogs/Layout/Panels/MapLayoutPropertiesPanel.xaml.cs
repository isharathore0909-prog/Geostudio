using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutPropertiesPanel : UserControl
    {
        private LayoutElementModel? _selectedElement;
        private IReadOnlyList<LayerItem> _layers = Array.Empty<LayerItem>();
        private bool _isUpdatingUi;

        public event Action<LayoutElementModel>? ElementVisualChanged;
        public event Action<LayoutElementModel>? ElementGeometryChanged;
        public event Action<LayoutElementModel>? MapGridChanged;
        public event Action<LayoutElementModel>? LegendUngroupRequested;

        private static readonly IReadOnlyList<string> SystemFontNames = System.Windows.Media.Fonts.SystemFontFamilies
            .Select(f => f.Source)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        public MapLayoutPropertiesPanel()
        {
            InitializeComponent();
            PopulateFontCombo(PropGridFontFamily);
            PopulateFontCombo(PropTextFontFamily);
            PopulateFontCombo(PropLegendFontFamily);
        }

        private static void PopulateFontCombo(ComboBox combo)
        {
            combo.ItemsSource = SystemFontNames;
            combo.SelectedItem = "Segoe UI";
        }

        private static void SelectFontInCombo(ComboBox combo, string? fontName)
        {
            string target = string.IsNullOrWhiteSpace(fontName) ? "Segoe UI" : fontName;
            string? match = SystemFontNames.FirstOrDefault(n => string.Equals(n, target, StringComparison.OrdinalIgnoreCase));
            combo.SelectedItem = match ?? SystemFontNames.FirstOrDefault(n => string.Equals(n, "Segoe UI", StringComparison.OrdinalIgnoreCase)) ?? SystemFontNames.FirstOrDefault();
        }

        public void Populate(LayoutElementModel? selected, IEnumerable<LayerItem> layers)
        {
            _selectedElement = selected;
            _layers = layers.ToList();
            _isUpdatingUi = true;

            bool hasSel = selected != null;
            TxtNoSelection.Visibility = hasSel ? Visibility.Collapsed : Visibility.Visible;
            PanelCommonProps.Visibility = hasSel ? Visibility.Visible : Visibility.Collapsed;
            PanelMapFrameProps.Visibility = selected?.Kind == LayoutItemKind.MapFrame ? Visibility.Visible : Visibility.Collapsed;
            PanelTextProps.Visibility = selected?.Kind == LayoutItemKind.Text ? Visibility.Visible : Visibility.Collapsed;
            PanelScaleBarProps.Visibility = selected?.Kind == LayoutItemKind.ScaleBar ? Visibility.Visible : Visibility.Collapsed;
            PanelNorthArrowProps.Visibility = selected?.Kind == LayoutItemKind.NorthArrow ? Visibility.Visible : Visibility.Collapsed;
            PanelLegendProps.Visibility = selected?.Kind == LayoutItemKind.Legend ? Visibility.Visible : Visibility.Collapsed;

            if (selected != null)
            {
                TxtFormatHeader.Text = $"FORMAT — {selected.Name.ToUpperInvariant()}";
                PropName.Text = selected.Name;
                PropLanguage.SelectedIndex = (int)selected.Language;
                PropX.Text = selected.XMm.ToString("0.0");
                PropY.Text = selected.YMm.ToString("0.0");
                PropW.Text = selected.WidthMm.ToString("0.0");
                PropH.Text = selected.HeightMm.ToString("0.0");
                PropBorderWidth.Text = selected.BorderThickness.ToString("0.0");
                UpdateColorSwatch(SwatchBorderColor, BtnBorderColor, selected.BorderHex, "#334155");

                PropLockExtent.IsChecked = selected.LockMapExtent;
                PropGridStyle.SelectedIndex = (int)selected.GridStyle;
                PropGridInterval.Text = selected.GridInterval.ToString("0.####");
                PropShowGridLines.IsChecked = selected.ShowGridLines;
                PropShowGridLabels.IsChecked = selected.ShowGridLabels;
                PropGridLabelPos.SelectedIndex = (int)selected.GridLabelPosition;
                PropGridLabelOrient.SelectedIndex = (int)selected.GridLabelOrientation;
                PropGridLabelTop.IsChecked = selected.GridLabelTop;
                PropGridLabelBottom.IsChecked = selected.GridLabelBottom;
                PropGridLabelLeft.IsChecked = selected.GridLabelLeft;
                PropGridLabelRight.IsChecked = selected.GridLabelRight;
                SelectFontInCombo(PropGridFontFamily, selected.FontFamilyName);
                PropGridFontSize.Text = selected.GridFontSize.ToString("0.#");
                PropGridBold.IsChecked = selected.IsBold;
                PropGridItalic.IsChecked = selected.IsItalic;
                UpdateColorSwatch(SwatchGridLabelColor, BtnGridLabelColor, selected.ForegroundHex, "#0F172A");

                PropText.Text = selected.Text;
                SelectFontInCombo(PropTextFontFamily, selected.FontFamilyName);
                PropFontSize.Text = selected.FontSize.ToString("0.#");
                PropBold.IsChecked = selected.IsBold;
                PropItalic.IsChecked = selected.IsItalic;
                UpdateColorSwatch(SwatchTextColor, BtnTextColor, selected.ForegroundHex, "#0F172A");

                UpdateScaleStylePreview(selected.ScaleBarStyle);
                PropScaleUnits.SelectedIndex = selected.ScaleBarUnits switch
                {
                    "m" => 1,
                    "mi" => 2,
                    "ft" => 3,
                    "yd" => 4,
                    _ => 0
                };
                PropScaleUnitPos.SelectedIndex = (int)selected.ScaleBarUnitPosition;
                PropScaleDivisions.Text = selected.ScaleBarDivisions.ToString();
                PropScaleSubdivisions.Text = selected.ScaleBarSubdivisions.ToString();
                PropScaleSubdivBeforeZero.IsChecked = selected.ScaleBarSubdivisionsBeforeZero;
                PropScaleLabelPos.SelectedIndex = (int)selected.ScaleBarLabelPosition;
                PropScaleLabelFreq.SelectedIndex = (int)selected.ScaleBarLabelFrequency;
                PropScaleBarHeight.Text = selected.ScaleBarBarHeight.ToString("0.#");
                PropScaleFontSize.Text = selected.FontSize.ToString("0.#");
                UpdateColorSwatch(SwatchScaleFgColor, BtnScaleFgColor, selected.ForegroundHex, "#0F172A");
                PropScaleShowRatio.IsChecked = selected.ShowScaleBarRatio;

                UpdateNorthStylePreview(selected.NorthArrowStyle, selected.ForegroundHex);
                UpdateColorSwatch(SwatchNorthFgColor, BtnNorthFgColor, selected.ForegroundHex, "#0F172A");
                PropLegendTitle.Text = selected.Text;
                PropLegendShowTitle.IsChecked = selected.ShowLegendTitle;
                PropLegendTitleAlign.SelectedIndex = (int)selected.LegendTitleAlignment;
                SelectFontInCombo(PropLegendFontFamily, selected.FontFamilyName);
                PropLegendBold.IsChecked = selected.IsBold;
                PropLegendItalic.IsChecked = selected.IsItalic;
                PropLegendFontSize.Text = selected.FontSize.ToString("0.#");
                PropLegendColumns.SelectedIndex = Math.Clamp(selected.LegendColumns - 1, 0, 5);
                PropLegendAutoFitColumns.IsChecked = selected.LegendAutoFitColumns;
                PropLegendColGap.Text = selected.LegendColumnGap.ToString("0.#");
                PropLegendItemGap.Text = selected.LegendItemGap.ToString("0.#");
                PropLegendPadding.Text = selected.LegendPadding.ToString("0.#");
                PropLegendPatchShape.SelectedIndex = (int)selected.LegendPatchShape;
                PropLegendPatchW.Text = selected.LegendPatchWidth.ToString("0.#");
                PropLegendPatchH.Text = selected.LegendPatchHeight.ToString("0.#");
                UpdateColorSwatch(SwatchLegendBgColor, BtnLegendBgColor, selected.BackgroundHex, "#FFFFFF");
                UpdateColorSwatch(SwatchLegendFgColor, BtnLegendFgColor, selected.ForegroundHex, "#0F172A");
                PropLegendAutoSync.IsChecked = selected.SyncLegendToMainMap;
                PropLegendShowClasses.IsChecked = selected.ShowSymbologyClasses;
                PropLegendGroupByLayer.IsChecked = selected.GroupLegendByLayer;
                PropLegendShowHeadings.IsChecked = selected.ShowLayerHeadings;
                PropLegendShowHeadings.IsEnabled = selected.GroupLegendByLayer;
                PropLegendWrapLabels.IsChecked = selected.WrapLegendLabels;
                PropLegendShowRamp.IsChecked = selected.ShowElevationRamp;

                if (selected.Kind == LayoutItemKind.Legend)
                    PopulateLegendLayerControls(selected, _layers);
            }
            else
            {
                TxtFormatHeader.Text = "FORMAT ELEMENT";
            }

            _isUpdatingUi = false;
        }

        public void PopulateLegendLayerControls(LayoutElementModel legendModel, IEnumerable<LayerItem> allLayers)
        {
            _layers = allLayers.ToList();
            PanelLegendLayers.Children.Clear();
            var baseLayers = (legendModel.SyncLegendToMainMap ? _layers.Where(l => l.IsVisible) : _layers).ToList();

            if (baseLayers.Count == 0)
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

            // Ensure LegendLayerOrder contains current layer IDs in order
            foreach (var l in baseLayers)
            {
                if (!legendModel.LegendLayerOrder.Contains(l.Id))
                    legendModel.LegendLayerOrder.Add(l.Id);
            }

            var orderMap = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < legendModel.LegendLayerOrder.Count; i++)
                orderMap[legendModel.LegendLayerOrder[i]] = i;

            var layers = baseLayers
                .OrderBy(l => orderMap.TryGetValue(l.Id, out int p) ? p : int.MaxValue)
                .ToList();

            for (int idx = 0; idx < layers.Count; idx++)
            {
                var layer = layers[idx];
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                string layerId = layer.Id;
                var cb = new CheckBox
                {
                    IsChecked = !legendModel.ExcludedLegendLayerIds.Contains(layerId),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                    ToolTip = "Include layer in legend"
                };
                cb.Checked += (_, _) => { legendModel.ExcludedLegendLayerIds.Remove(layerId); ElementVisualChanged?.Invoke(legendModel); };
                cb.Unchecked += (_, _) => { legendModel.ExcludedLegendLayerIds.Add(layerId); ElementVisualChanged?.Invoke(legendModel); };
                Grid.SetColumn(cb, 0);
                row.Children.Add(cb);

                string currentLabel = legendModel.LegendLabelOverrides.TryGetValue(layerId, out var ov) && !string.IsNullOrWhiteSpace(ov)
                    ? ov : layer.Name;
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
                    if (string.IsNullOrEmpty(val) || val == defaultName) { legendModel.LegendLabelOverrides.Remove(layerId); tb.Text = defaultName; }
                    else legendModel.LegendLabelOverrides[layerId] = val;
                    ElementVisualChanged?.Invoke(legendModel);
                };
                Grid.SetColumn(tb, 1);
                row.Children.Add(tb);

                var btnUp = new Button
                {
                    Content = "↑",
                    Width = 20,
                    Height = 20,
                    FontSize = 10,
                    Padding = new Thickness(0),
                    Margin = new Thickness(3, 0, 1, 0),
                    Background = Brushes.White,
                    BorderBrush = MapLayoutElementRenderer.ColorBrush(203, 213, 225),
                    IsEnabled = idx > 0,
                    ToolTip = "Move layer up in legend"
                };
                int captureIdx = idx;
                btnUp.Click += (_, _) =>
                {
                    MoveLegendLayerOrder(legendModel, layers[captureIdx].Id, layers[captureIdx - 1].Id);
                    PopulateLegendLayerControls(legendModel, _layers);
                    ElementVisualChanged?.Invoke(legendModel);
                };
                Grid.SetColumn(btnUp, 2);
                row.Children.Add(btnUp);

                var btnDown = new Button
                {
                    Content = "↓",
                    Width = 20,
                    Height = 20,
                    FontSize = 10,
                    Padding = new Thickness(0),
                    Margin = new Thickness(1, 0, 0, 0),
                    Background = Brushes.White,
                    BorderBrush = MapLayoutElementRenderer.ColorBrush(203, 213, 225),
                    IsEnabled = idx < layers.Count - 1,
                    ToolTip = "Move layer down in legend"
                };
                btnDown.Click += (_, _) =>
                {
                    MoveLegendLayerOrder(legendModel, layers[captureIdx].Id, layers[captureIdx + 1].Id);
                    PopulateLegendLayerControls(legendModel, _layers);
                    ElementVisualChanged?.Invoke(legendModel);
                };
                Grid.SetColumn(btnDown, 3);
                row.Children.Add(btnDown);

                PanelLegendLayers.Children.Add(row);
            }
        }

        private static void MoveLegendLayerOrder(LayoutElementModel legendModel, string idA, string idB)
        {
            int posA = legendModel.LegendLayerOrder.IndexOf(idA);
            int posB = legendModel.LegendLayerOrder.IndexOf(idB);
            if (posA >= 0 && posB >= 0)
            {
                legendModel.LegendLayerOrder[posA] = idB;
                legendModel.LegendLayerOrder[posB] = idA;
            }
        }

        private void PropCommon_Changed(object sender, TextChangedEventArgs e)
        {
            if (!_isUpdatingUi && _selectedElement != null) _selectedElement.Name = PropName.Text;
        }

        private void PropLanguage_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement == null) return;
            _selectedElement.Language = (LayoutLanguage)Math.Max(0, PropLanguage.SelectedIndex);
            if (_selectedElement.Kind == LayoutItemKind.MapFrame)
                MapGridChanged?.Invoke(_selectedElement);
            else
                ElementVisualChanged?.Invoke(_selectedElement);
        }

        private void PropGeometry_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement == null) return;
            if (double.TryParse(PropX.Text, out double x)) _selectedElement.XMm = x;
            if (double.TryParse(PropY.Text, out double y)) _selectedElement.YMm = y;
            if (double.TryParse(PropW.Text, out double w)) _selectedElement.WidthMm = w;
            if (double.TryParse(PropH.Text, out double h)) _selectedElement.HeightMm = h;
            ElementGeometryChanged?.Invoke(_selectedElement);
        }

        private void PropAppearance_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement == null) return;
            if (double.TryParse(PropBorderWidth.Text, out double bw)) _selectedElement.BorderThickness = bw;
            ElementVisualChanged?.Invoke(_selectedElement);
        }

        private static void UpdateColorSwatch(Border swatch, Button btn, string? hex, string fallbackHex)
        {
            string effective = string.IsNullOrWhiteSpace(hex) ? fallbackHex : hex;
            try
            {
                swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(effective));
            }
            catch
            {
                swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallbackHex));
            }
            btn.ToolTip = effective;
        }

        private void BtnColorPicker_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement == null || sender is not Button btn || btn.Tag is not string kind) return;

            string currentHex = kind switch
            {
                "Border" => _selectedElement.BorderHex,
                "LegendBg" => _selectedElement.BackgroundHex,
                _ => _selectedElement.ForegroundHex
            };

            string? chosen = ColorDialogHelper.PromptColorHex(currentHex, Window.GetWindow(this));
            if (string.IsNullOrWhiteSpace(chosen)) return;

            switch (kind)
            {
                case "Border":
                    _selectedElement.BorderHex = chosen;
                    UpdateColorSwatch(SwatchBorderColor, BtnBorderColor, chosen, "#334155");
                    ElementVisualChanged?.Invoke(_selectedElement);
                    break;
                case "GridLabel":
                    _selectedElement.ForegroundHex = chosen;
                    UpdateColorSwatch(SwatchGridLabelColor, BtnGridLabelColor, chosen, "#0F172A");
                    MapGridChanged?.Invoke(_selectedElement);
                    break;
                case "TextFg":
                    _selectedElement.ForegroundHex = chosen;
                    UpdateColorSwatch(SwatchTextColor, BtnTextColor, chosen, "#0F172A");
                    ElementVisualChanged?.Invoke(_selectedElement);
                    break;
                case "ScaleFg":
                    _selectedElement.ForegroundHex = chosen;
                    UpdateColorSwatch(SwatchScaleFgColor, BtnScaleFgColor, chosen, "#0F172A");
                    ElementVisualChanged?.Invoke(_selectedElement);
                    break;
                case "NorthFg":
                    _selectedElement.ForegroundHex = chosen;
                    UpdateColorSwatch(SwatchNorthFgColor, BtnNorthFgColor, chosen, "#0F172A");
                    UpdateNorthStylePreview(_selectedElement.NorthArrowStyle, chosen);
                    ElementVisualChanged?.Invoke(_selectedElement);
                    break;
                case "LegendBg":
                    _selectedElement.BackgroundHex = chosen;
                    UpdateColorSwatch(SwatchLegendBgColor, BtnLegendBgColor, chosen, "#FFFFFF");
                    ElementVisualChanged?.Invoke(_selectedElement);
                    break;
                case "LegendFg":
                    _selectedElement.ForegroundHex = chosen;
                    UpdateColorSwatch(SwatchLegendFgColor, BtnLegendFgColor, chosen, "#0F172A");
                    ElementVisualChanged?.Invoke(_selectedElement);
                    break;
            }
        }

        private void PropMapFrame_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.MapFrame) return;
            var oldStyle = _selectedElement.GridStyle;
            var newStyle = (MapGridStyle)Math.Max(0, PropGridStyle.SelectedIndex);
            _selectedElement.LockMapExtent = PropLockExtent.IsChecked == true;
            _selectedElement.GridStyle = newStyle;

            if (newStyle != oldStyle)
            {
                if (newStyle == MapGridStyle.MetricGrid && _selectedElement.GridInterval < 10.0)
                {
                    _selectedElement.GridInterval = 1000.0;
                }
                else if (newStyle == MapGridStyle.Graticule && _selectedElement.GridInterval > 10.0)
                {
                    _selectedElement.GridInterval = 1.0;
                }

                _isUpdatingUi = true;
                PropGridInterval.Text = _selectedElement.GridInterval.ToString("0.####");
                _isUpdatingUi = false;
            }
            else if ((double.TryParse(PropGridInterval.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double interval)
                      || double.TryParse(PropGridInterval.Text, out interval)) && interval > 0)
            {
                _selectedElement.GridInterval = interval;
            }
            _selectedElement.ShowGridLines = PropShowGridLines.IsChecked == true;
            _selectedElement.ShowGridLabels = PropShowGridLabels.IsChecked == true;
            _selectedElement.GridLabelPosition = (GridLabelPosition)Math.Max(0, PropGridLabelPos.SelectedIndex);
            _selectedElement.GridLabelOrientation = (GridLabelOrientation)Math.Max(0, PropGridLabelOrient.SelectedIndex);
            _selectedElement.GridLabelTop = PropGridLabelTop.IsChecked == true;
            _selectedElement.GridLabelBottom = PropGridLabelBottom.IsChecked == true;
            _selectedElement.GridLabelLeft = PropGridLabelLeft.IsChecked == true;
            _selectedElement.GridLabelRight = PropGridLabelRight.IsChecked == true;
            if (PropGridFontFamily.SelectedItem is string gf) _selectedElement.FontFamilyName = gf;
            if (double.TryParse(PropGridFontSize.Text, out double gfs)) _selectedElement.GridFontSize = gfs;
            _selectedElement.IsBold = PropGridBold.IsChecked == true;
            _selectedElement.IsItalic = PropGridItalic.IsChecked == true;
            MapGridChanged?.Invoke(_selectedElement);
        }

        private void PropGridTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                PropMapFrame_Changed(sender, e);
                e.Handled = true;
            }
        }

        private void PropText_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.Text) return;
            _selectedElement.Text = PropText.Text;
            if (PropTextFontFamily.SelectedItem is string tf) _selectedElement.FontFamilyName = tf;
            _selectedElement.IsBold = PropBold.IsChecked == true;
            _selectedElement.IsItalic = PropItalic.IsChecked == true;
            ElementVisualChanged?.Invoke(_selectedElement);
        }

        private void PropTextAppearance_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.Text) return;
            if (double.TryParse(PropFontSize.Text, out double fs)) _selectedElement.FontSize = fs;
            ElementVisualChanged?.Invoke(_selectedElement);
        }

        private void BtnInsertToken_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement?.Kind == LayoutItemKind.Text && sender is Button btn && btn.Tag is string token)
                PropText.Text = (PropText.Text + " " + token).Trim();
        }

        private void UpdateScaleStylePreview(ScaleBarStyle style)
        {
            TxtScaleStyleName.Text = ScaleBarGalleryWindow.GetStyleDisplayName(style);
            ScaleStylePreviewHost.Child = ScaleBarGalleryWindow.BuildStylePreview(style, 6, 8);
        }

        private void BtnOpenScaleGallery_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement?.Kind != LayoutItemKind.ScaleBar) return;
            var dlg = new ScaleBarGalleryWindow(_selectedElement.ScaleBarStyle)
            {
                Owner = Window.GetWindow(this)
            };
            if (dlg.ShowDialog() == true)
            {
                _selectedElement.ScaleBarStyle = dlg.SelectedStyle;
                UpdateScaleStylePreview(dlg.SelectedStyle);
                ElementVisualChanged?.Invoke(_selectedElement);
            }
        }

        private void PropScaleBar_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.ScaleBar) return;
            _selectedElement.ScaleBarUnits = (PropScaleUnits.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "km";
            _selectedElement.ScaleBarUnitPosition = (ScaleBarUnitPosition)Math.Max(0, PropScaleUnitPos.SelectedIndex);
            _selectedElement.ScaleBarLabelPosition = (ScaleBarLabelPosition)Math.Max(0, PropScaleLabelPos.SelectedIndex);
            _selectedElement.ScaleBarLabelFrequency = (ScaleBarLabelFrequency)Math.Max(0, PropScaleLabelFreq.SelectedIndex);
            ElementVisualChanged?.Invoke(_selectedElement);
        }

        private void PropScaleBarCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.ScaleBar) return;
            _selectedElement.ScaleBarSubdivisionsBeforeZero = PropScaleSubdivBeforeZero.IsChecked == true;
            _selectedElement.ShowScaleBarRatio = PropScaleShowRatio.IsChecked == true;
            ElementVisualChanged?.Invoke(_selectedElement);
        }

        private void PropScaleBarNumeric_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.ScaleBar) return;
            if (int.TryParse(PropScaleDivisions.Text, out int divs)) _selectedElement.ScaleBarDivisions = divs;
            if (int.TryParse(PropScaleSubdivisions.Text, out int subdivs)) _selectedElement.ScaleBarSubdivisions = subdivs;
            if (double.TryParse(PropScaleBarHeight.Text, out double bh)) _selectedElement.ScaleBarBarHeight = bh;
            if (double.TryParse(PropScaleFontSize.Text, out double fs)) _selectedElement.FontSize = fs;
            ElementVisualChanged?.Invoke(_selectedElement);
        }

        private void UpdateNorthStylePreview(NorthArrowStyle style, string foregroundHex)
        {
            TxtNorthStyleName.Text = NorthArrowGalleryWindow.GetStyleDisplayName(style);
            NorthStylePreviewHost.Child = NorthArrowGalleryWindow.BuildStylePreview(style, foregroundHex);
        }

        private void BtnOpenNorthGallery_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement?.Kind != LayoutItemKind.NorthArrow) return;
            var dlg = new NorthArrowGalleryWindow(_selectedElement.NorthArrowStyle)
            {
                Owner = Window.GetWindow(this)
            };
            if (dlg.ShowDialog() == true)
            {
                _selectedElement.NorthArrowStyle = dlg.SelectedStyle;
                UpdateNorthStylePreview(dlg.SelectedStyle, _selectedElement.ForegroundHex);
                ElementVisualChanged?.Invoke(_selectedElement);
            }
        }

        private void PropLegend_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.Legend) return;
            _selectedElement.ShowLegendTitle = PropLegendShowTitle.IsChecked == true;
            _selectedElement.LegendTitleAlignment = (LegendTitleAlignment)Math.Max(0, PropLegendTitleAlign.SelectedIndex);
            if (PropLegendFontFamily.SelectedItem is string lf) _selectedElement.FontFamilyName = lf;
            _selectedElement.IsBold = PropLegendBold.IsChecked == true;
            _selectedElement.IsItalic = PropLegendItalic.IsChecked == true;
            _selectedElement.LegendColumns = Math.Max(1, PropLegendColumns.SelectedIndex + 1);
            _selectedElement.LegendAutoFitColumns = PropLegendAutoFitColumns.IsChecked == true;
            _selectedElement.LegendPatchShape = (LegendPatchShape)Math.Max(0, PropLegendPatchShape.SelectedIndex);
            _selectedElement.SyncLegendToMainMap = PropLegendAutoSync.IsChecked == true;
            _selectedElement.ShowSymbologyClasses = PropLegendShowClasses.IsChecked == true;
            _selectedElement.GroupLegendByLayer = PropLegendGroupByLayer.IsChecked == true;
            _selectedElement.ShowLayerHeadings = PropLegendShowHeadings.IsChecked == true;
            PropLegendShowHeadings.IsEnabled = _selectedElement.GroupLegendByLayer;
            _selectedElement.WrapLegendLabels = PropLegendWrapLabels.IsChecked == true;
            _selectedElement.ShowElevationRamp = PropLegendShowRamp.IsChecked == true;
            PopulateLegendLayerControls(_selectedElement, _layers);
            ElementVisualChanged?.Invoke(_selectedElement);
        }

        private void PropLegendTitle_Changed(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.Legend) return;
            _selectedElement.Text = PropLegendTitle.Text;
            ElementVisualChanged?.Invoke(_selectedElement);
        }

        private void PropLegendAppearance_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.Legend) return;
            if (double.TryParse(PropLegendFontSize.Text, out double fs)) _selectedElement.FontSize = fs;
            if (double.TryParse(PropLegendColGap.Text, out double cg)) _selectedElement.LegendColumnGap = cg;
            if (double.TryParse(PropLegendItemGap.Text, out double ig)) _selectedElement.LegendItemGap = ig;
            if (double.TryParse(PropLegendPadding.Text, out double pad)) _selectedElement.LegendPadding = pad;
            if (double.TryParse(PropLegendPatchW.Text, out double pw)) _selectedElement.LegendPatchWidth = pw;
            if (double.TryParse(PropLegendPatchH.Text, out double ph)) _selectedElement.LegendPatchHeight = ph;
            ElementVisualChanged?.Invoke(_selectedElement);
        }

        private void BtnUngroupLegend_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement?.Kind == LayoutItemKind.Legend)
                LegendUngroupRequested?.Invoke(_selectedElement);
        }
    }
}
