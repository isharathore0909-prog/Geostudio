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
        private IReadOnlyList<LayoutElementModel> _allElements = Array.Empty<LayoutElementModel>();
        private bool _isUpdatingUi;

        public event Action<LayoutElementModel>? ElementVisualChanged;
        public event Action<LayoutElementModel>? ElementGeometryChanged;
        public event Action<LayoutElementModel>? MapGridChanged;
        public event Action<LayoutElementModel>? MapFrameLayersChanged;
        public event Action<LayoutElementModel>? MapFrameExtentChanged;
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

        public void Populate(LayoutElementModel? selected, IEnumerable<LayerItem> layers, IEnumerable<LayoutElementModel>? allElements = null)
        {
            _selectedElement = selected;
            _layers = layers.ToList();
            if (allElements != null) _allElements = allElements.ToList();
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

                if (selected.Kind == LayoutItemKind.MapFrame)
                {
                    PropMapSyncMainLayers.IsChecked = selected.SyncLayersFromMainMap;
                    BorderMapFrameLayers.Visibility = selected.SyncLayersFromMainMap ? Visibility.Collapsed : Visibility.Visible;
                    PopulateMapFrameLayers(selected);

                    PropShowExtentIndicator.IsChecked = selected.ShowExtentIndicator;
                    PanelExtentIndicatorOpts.Visibility = selected.ShowExtentIndicator ? Visibility.Visible : Visibility.Collapsed;
                    var otherMaps = _allElements
                        .Where(e => e.Kind == LayoutItemKind.MapFrame && e.Id != selected.Id)
                        .ToList();
                    PropExtentTargetFrame.ItemsSource = otherMaps;
                    if (!string.IsNullOrEmpty(selected.ExtentTargetMapFrameId) && otherMaps.Any(m => m.Id == selected.ExtentTargetMapFrameId))
                        PropExtentTargetFrame.SelectedValue = selected.ExtentTargetMapFrameId;
                    else if (otherMaps.Count > 0)
                        PropExtentTargetFrame.SelectedIndex = 0;
                    PropExtentThickness.Text = selected.ExtentIndicatorThickness.ToString("0.#");
                    UpdateColorSwatch(SwatchExtentColor, BtnExtentColor, selected.ExtentIndicatorHex, "#DC2626");
                }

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

        public void UpdateGeometryFields(LayoutElementModel model)
        {
            if (_selectedElement?.Id != model.Id) return;
            _isUpdatingUi = true;
            PropX.Text = model.XMm.ToString("0.0");
            PropY.Text = model.YMm.ToString("0.0");
            PropW.Text = model.WidthMm.ToString("0.0");
            PropH.Text = model.HeightMm.ToString("0.0");
            _isUpdatingUi = false;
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
                "ExtentBox" => _selectedElement.ExtentIndicatorHex,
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
                case "ExtentBox":
                    _selectedElement.ExtentIndicatorHex = chosen;
                    UpdateColorSwatch(SwatchExtentColor, BtnExtentColor, chosen, "#DC2626");
                    MapFrameExtentChanged?.Invoke(_selectedElement);
                    break;
            }
        }
    }
}
