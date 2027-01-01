using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutPropertiesPanel
    {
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
                    _selectedElement.GridInterval = 1000.0;
                else if (newStyle == MapGridStyle.Graticule && _selectedElement.GridInterval > 10.0)
                    _selectedElement.GridInterval = 1.0;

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

        private void PopulateMapFrameLayers(LayoutElementModel mapFrame)
        {
            PanelMapFrameLayers.Children.Clear();
            if (_layers.Count == 0)
            {
                PanelMapFrameLayers.Children.Add(new TextBlock
                {
                    Text = "(No layers in project)",
                    FontSize = 11,
                    FontStyle = FontStyles.Italic,
                    Foreground = MapLayoutElementRenderer.ColorBrush(100, 116, 139)
                });
                return;
            }

            foreach (var layer in _layers)
            {
                var cb = new CheckBox
                {
                    Content = layer.Name,
                    IsChecked = mapFrame.VisibleLayerIds.Contains(layer.Id),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 2, 0, 2)
                };
                string layerId = layer.Id;
                cb.Checked += (_, _) =>
                {
                    if (_isUpdatingUi) return;
                    mapFrame.VisibleLayerIds.Add(layerId);
                    MapFrameLayersChanged?.Invoke(mapFrame);
                };
                cb.Unchecked += (_, _) =>
                {
                    if (_isUpdatingUi) return;
                    mapFrame.VisibleLayerIds.Remove(layerId);
                    MapFrameLayersChanged?.Invoke(mapFrame);
                };
                PanelMapFrameLayers.Children.Add(cb);
            }
        }

        private void PropMapLayersSync_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.MapFrame) return;
            bool sync = PropMapSyncMainLayers.IsChecked == true;
            if (!sync && _selectedElement.SyncLayersFromMainMap && _selectedElement.VisibleLayerIds.Count == 0)
            {
                foreach (var l in _layers.Where(l => l.IsVisible))
                    _selectedElement.VisibleLayerIds.Add(l.Id);
            }
            _selectedElement.SyncLayersFromMainMap = sync;
            BorderMapFrameLayers.Visibility = sync ? Visibility.Collapsed : Visibility.Visible;
            _isUpdatingUi = true;
            PopulateMapFrameLayers(_selectedElement);
            _isUpdatingUi = false;
            MapFrameLayersChanged?.Invoke(_selectedElement);
        }

        private void PropMapExtent_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.MapFrame) return;
            bool show = PropShowExtentIndicator.IsChecked == true;
            _selectedElement.ShowExtentIndicator = show;
            PanelExtentIndicatorOpts.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _selectedElement.ExtentTargetMapFrameId = PropExtentTargetFrame.SelectedValue as string;
            MapFrameExtentChanged?.Invoke(_selectedElement);
        }

        private void PropMapExtent_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _selectedElement?.Kind != LayoutItemKind.MapFrame) return;
            if (double.TryParse(PropExtentThickness.Text, out double t))
                _selectedElement.ExtentIndicatorThickness = t;
            MapFrameExtentChanged?.Invoke(_selectedElement);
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
    }
}
