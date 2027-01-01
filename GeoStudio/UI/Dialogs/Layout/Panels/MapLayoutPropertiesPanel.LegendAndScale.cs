using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeoStudio.Models;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutPropertiesPanel
    {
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

        private void UpdateScaleStylePreview(ScaleBarStyle style)
        {
            TxtScaleStyleName.Text = ScaleBarGalleryWindow.GetStyleDisplayName(style);
            ScaleStylePreviewHost.Child = ScaleBarGalleryWindow.BuildStylePreview(style, 6, 8);
        }

        private void BtnOpenScaleGallery_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement?.Kind != LayoutItemKind.ScaleBar) return;
            var dlg = new ScaleBarGalleryWindow(_selectedElement.ScaleBarStyle) { Owner = Window.GetWindow(this) };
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
            var dlg = new NorthArrowGalleryWindow(_selectedElement.NorthArrowStyle) { Owner = Window.GetWindow(this) };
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
