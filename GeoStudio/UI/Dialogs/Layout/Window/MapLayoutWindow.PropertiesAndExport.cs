using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
        private void PopulatePropertyPanel() => PropsPanel.Populate(_selectedElement, _mainWindow.Layers, Elements);

        private void PopulateLegendLayerControls(LayoutElementModel legendModel) =>
            PropsPanel.PopulateLegendLayerControls(legendModel, _mainWindow.Layers);

        private void PropsPanel_ElementVisualChanged(LayoutElementModel model) => RefreshElementVisual(model);

        private void PropsPanel_ElementGeometryChanged(LayoutElementModel model)
        {
            PositionVisual(_elementContainers[model.Id], model);
            UpdateSelectionOverlay();
            if (model.Kind == LayoutItemKind.MapFrame)
            {
                RefreshMapGridOverlay(model);
                RefreshDynamicElements();
                RefreshAllExtentIndicators();
                var state = GetMapFrameState(model);
                if (state != null && _activatedMapFrameId != model.Id)
                    _ = ScheduleMapSnapshotCaptureAsync(state, 300);
            }
        }

        private void PropsPanel_MapGridChanged(LayoutElementModel model) => RefreshMapGridOverlay(model);

        private void PropsPanel_MapFrameLayersChanged(LayoutElementModel model)
        {
            var state = GetMapFrameState(model);
            if (state == null) return;
            ReplayMapLayersOnly(model, state);
            if (_activatedMapFrameId != model.Id)
                _ = ScheduleMapSnapshotCaptureAsync(state, 300);
        }

        private void PropsPanel_MapFrameExtentChanged(LayoutElementModel model)
        {
            var state = GetMapFrameState(model);
            if (state != null)
                RefreshExtentIndicator(model, state);
        }

        private void PropsPanel_LegendUngroupRequested(LayoutElementModel model)
        {
            if (model.Kind == LayoutItemKind.Legend)
                UngroupLegendToGraphics(model);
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
                if (el.Kind == LayoutItemKind.MapFrame)
                    RefreshMapGridOverlay(el);
            }

            UpdateSelectionOverlay();
            PopulatePropertyPanel();
            RefreshAllExtentIndicators();
            foreach (var mf in Elements.Where(e => e.Kind == LayoutItemKind.MapFrame))
            {
                var st = GetMapFrameState(mf);
                if (st != null && _activatedMapFrameId != mf.Id)
                    _ = ScheduleMapSnapshotCaptureAsync(st, 300);
            }
        }

        private static string? GetTemplateRole(LayoutElementModel el) => el.Kind switch
        {
            LayoutItemKind.Rectangle when el.Name == "Page Neatline" => "neatline",
            LayoutItemKind.MapFrame => "map",
            LayoutItemKind.Text when el.Name is "Map Title" or "Report Title" or "Floating Title" => "title",
            LayoutItemKind.Text when el.Name is "Metadata Block" or "Map Info" => "metadata",
            LayoutItemKind.Legend => "legend",
            LayoutItemKind.ScaleBar => "scalebar",
            LayoutItemKind.NorthArrow => "northarrow",
            _ => null
        };
    }
}
