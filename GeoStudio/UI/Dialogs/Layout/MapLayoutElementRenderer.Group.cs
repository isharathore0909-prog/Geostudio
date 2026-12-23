using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeoStudio.Models;

namespace GeoStudio.UI.Dialogs.Layout
{
    internal static partial class MapLayoutElementRenderer
    {
        public static List<LayoutElementModel> ConvertLegendToGraphics(LayoutElementModel model, IEnumerable<LayerItem> allLayers)
        {
            var result = new List<LayoutElementModel>();
            double baseX = model.XMm, baseY = model.YMm, padMm = model.LegendPadding / MmToPx;

            if (model.BorderThickness > 0 || !string.Equals(model.BackgroundHex, "#00FFFFFF", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(new LayoutElementModel
                {
                    Kind = LayoutItemKind.Rectangle, Name = "Legend Frame",
                    XMm = baseX, YMm = baseY, WidthMm = model.WidthMm, HeightMm = model.HeightMm,
                    BackgroundHex = model.BackgroundHex, BorderHex = model.BorderHex,
                    BorderThickness = model.BorderThickness, CornerRadius = model.CornerRadius
                });
            }

            double curY = baseY + padMm;
            double innerW = Math.Max(10, model.WidthMm - 2 * padMm);
            if (model.ShowLegendTitle && !string.IsNullOrWhiteSpace(model.Text))
            {
                double titleH = Math.Max(5.0, ((model.FontSize + 1) * 1.4) / MmToPx);
                result.Add(new LayoutElementModel
                {
                    Kind = LayoutItemKind.Text, Name = "Legend Title",
                    XMm = baseX + padMm, YMm = curY, WidthMm = innerW, HeightMm = titleH,
                    Text = ResolveLegendTitle(model), FontFamilyName = model.FontFamilyName,
                    FontSize = model.FontSize + 1, IsBold = true, IsItalic = model.IsItalic,
                    ForegroundHex = model.ForegroundHex, BackgroundHex = "#00FFFFFF", BorderThickness = 0
                });
                curY += titleH + (6.0 / MmToPx);
            }

            var layers = GetOrderedLegendLayers(model, allLayers);
            var (cols, buckets, colWPx) = DistributeColumns(model, layers);
            double colWMm = colWPx / MmToPx, colGapMm = model.LegendColumnGap / MmToPx;
            var (swatchWPx, swatchHPx, swatchCorner) = GetPatchMetrics(model);
            double swatchWMm = swatchWPx / MmToPx, swatchHMm = swatchHPx / MmToPx;

            for (int c = 0; c < cols; c++)
            {
                double colX = baseX + padMm + c * (colWMm + colGapMm);
                double y = curY;
                foreach (var entry in buckets[c])
                {
                    double entryHMm = Math.Max(3.5, entry.HeightPx / MmToPx);
                    if (entry.IsHeading)
                    {
                        result.Add(new LayoutElementModel
                        {
                            Kind = LayoutItemKind.Text, Name = $"Heading: {entry.Label}",
                            XMm = colX, YMm = y, WidthMm = colWMm, HeightMm = entryHMm,
                            Text = entry.Label, FontFamilyName = model.FontFamilyName,
                            FontSize = Math.Max(7.5, model.FontSize), IsBold = true, IsItalic = model.IsItalic,
                            ForegroundHex = model.ForegroundHex, BackgroundHex = "#00FFFFFF", BorderThickness = 0
                        });
                    }
                    else
                    {
                        double indentMm = entry.IsIndented ? (10.0 / MmToPx) : 0;
                        double rowH = Math.Max(4.2, Math.Max(swatchHMm, entryHMm - (entry.HasRamp ? 5.0 : 0)));
                        result.Add(new LayoutElementModel
                        {
                            Kind = LayoutItemKind.Rectangle, Name = $"Patch: {entry.Label}",
                            XMm = colX + indentMm, YMm = y + Math.Max(0, (rowH - swatchHMm) / 2.0),
                            WidthMm = swatchWMm, HeightMm = swatchHMm,
                            BackgroundHex = entry.ColorHex,
                            BorderHex = model.LegendPatchShape == LegendPatchShape.Line ? "#00FFFFFF" : "#475569",
                            BorderThickness = model.LegendPatchShape == LegendPatchShape.Line ? 0 : 0.6,
                            CornerRadius = swatchCorner
                        });

                        double labelX = colX + indentMm + swatchWMm + (6.0 / MmToPx);
                        result.Add(new LayoutElementModel
                        {
                            Kind = LayoutItemKind.Text, Name = $"Label: {entry.Label}",
                            XMm = labelX, YMm = y, WidthMm = Math.Max(6.0, colWMm - indentMm - swatchWMm - (6.0 / MmToPx)), HeightMm = rowH,
                            Text = entry.Label, FontFamilyName = model.FontFamilyName,
                            FontSize = Math.Max(7.0, model.FontSize - 0.5), IsBold = model.IsBold, IsItalic = model.IsItalic,
                            ForegroundHex = model.ForegroundHex, BackgroundHex = "#00FFFFFF", BorderThickness = 0
                        });
                    }
                    y += entryHMm;
                }
            }

            return result;
        }

        public static FrameworkElement BuildGroupVisual(LayoutElementModel groupModel, IEnumerable<LayerItem> layers, double[]? mapCenter, double? mapResolution, string? mapCrs = null, Size? mapFrameSizeMm = null)
        {
            var canvas = new Canvas
            {
                Width = Math.Max(1, groupModel.WidthMm * MmToPx),
                Height = Math.Max(1, groupModel.HeightMm * MmToPx),
                ClipToBounds = false
            };
            if (groupModel.ChildElements.Count == 0) return canvas;

            double origMinX = groupModel.ChildElements.Min(c => c.XMm);
            double origMinY = groupModel.ChildElements.Min(c => c.YMm);
            double origW = Math.Max(0.1, groupModel.ChildElements.Max(c => c.XMm + c.WidthMm) - origMinX);
            double origH = Math.Max(0.1, groupModel.ChildElements.Max(c => c.YMm + c.HeightMm) - origMinY);
            double sx = groupModel.WidthMm / origW, sy = groupModel.HeightMm / origH;

            foreach (var child in groupModel.ChildElements)
            {
                if (!child.IsVisible) continue;
                FrameworkElement childVisual = child.Kind switch
                {
                    LayoutItemKind.Text => BuildTextVisual(child, layers, mapCenter, mapResolution, mapCrs, mapFrameSizeMm),
                    LayoutItemKind.Legend => BuildLegendVisual(child, layers),
                    LayoutItemKind.ScaleBar => BuildScaleBarVisual(child, mapResolution),
                    LayoutItemKind.NorthArrow => BuildNorthArrowVisual(child),
                    LayoutItemKind.Image => BuildImageVisual(child),
                    LayoutItemKind.Group => BuildGroupVisual(child, layers, mapCenter, mapResolution, mapCrs, mapFrameSizeMm),
                    _ => new Border
                    {
                        Background = ParseBrush(child.BackgroundHex, Colors.Transparent),
                        BorderBrush = ParseBrush(child.BorderHex, Colors.SlateGray),
                        BorderThickness = new Thickness(child.BorderThickness),
                        CornerRadius = new CornerRadius(child.CornerRadius)
                    }
                };
                childVisual.Width = Math.Max(1, child.WidthMm * sx * MmToPx);
                childVisual.Height = Math.Max(1, child.HeightMm * sy * MmToPx);
                Canvas.SetLeft(childVisual, (child.XMm - origMinX) * sx * MmToPx);
                Canvas.SetTop(childVisual, (child.YMm - origMinY) * sy * MmToPx);
                canvas.Children.Add(childVisual);
            }

            return canvas;
        }
    }
}
