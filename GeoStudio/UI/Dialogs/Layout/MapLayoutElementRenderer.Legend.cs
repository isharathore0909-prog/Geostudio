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
        private sealed record LegendEntry(bool IsHeading, bool IsIndented, string Label, string ColorHex, Brush? SwatchBrush, bool HasRamp, double MinElev, double MaxElev, double HeightPx);

        public static List<LayerItem> GetOrderedLegendLayers(LayoutElementModel model, IEnumerable<LayerItem> allLayers)
        {
            var filtered = (model.SyncLegendToMainMap ? allLayers.Where(l => l.IsVisible) : allLayers)
                .Where(l => !model.ExcludedLegendLayerIds.Contains(l.Id))
                .ToList();
            if (model.LegendLayerOrder.Count == 0) return filtered;

            var orderMap = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < model.LegendLayerOrder.Count; i++) orderMap[model.LegendLayerOrder[i]] = i;

            return filtered
                .Select((layer, idx) => (layer, order: orderMap.TryGetValue(layer.Id, out int pos) ? pos : int.MaxValue, idx))
                .OrderBy(x => x.order).ThenBy(x => x.idx)
                .Select(x => x.layer)
                .ToList();
        }

        public static FrameworkElement BuildLegendVisual(LayoutElementModel model, IEnumerable<LayerItem> allLayers)
        {
            var fgBrush = ParseBrush(model.ForegroundHex, Color.FromRgb(15, 23, 42));
            var outer = new StackPanel { Margin = new Thickness(model.LegendPadding) };

            if (model.ShowLegendTitle && !string.IsNullOrWhiteSpace(model.Text))
            {
                outer.Children.Add(new TextBlock
                {
                    Text = ResolveLegendTitle(model),
                    FontFamily = ParseFontFamily(model.FontFamilyName),
                    FontSize = model.FontSize + 1,
                    FontWeight = FontWeights.Bold,
                    FontStyle = model.IsItalic ? FontStyles.Italic : FontStyles.Normal,
                    Foreground = fgBrush,
                    TextAlignment = model.LegendTitleAlignment switch
                    {
                        LegendTitleAlignment.Center => TextAlignment.Center,
                        LegendTitleAlignment.Right => TextAlignment.Right,
                        _ => TextAlignment.Left
                    },
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 0, 0, 6)
                });
            }

            var layers = GetOrderedLegendLayers(model, allLayers);
            if (layers.Count == 0)
            {
                outer.Children.Add(new TextBlock
                {
                    Text = model.Language == LayoutLanguage.Hindi ? "(कोई सक्रिय परत नहीं)" : "(No active layers)",
                    FontFamily = ParseFontFamily(model.FontFamilyName),
                    FontSize = Math.Max(8, model.FontSize - 1),
                    FontStyle = FontStyles.Italic,
                    Foreground = ColorBrush(100, 116, 139)
                });
            }
            else
            {
                var (cols, buckets, _) = DistributeColumns(model, layers);
                var columnsGrid = new Grid();
                for (int c = 0; c < cols; c++)
                {
                    columnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    if (c < cols - 1) columnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(model.LegendColumnGap) });
                }

                for (int c = 0; c < cols; c++)
                {
                    var colStack = new StackPanel();
                    foreach (var entry in buckets[c]) colStack.Children.Add(BuildLegendEntryElement(model, entry, fgBrush));
                    Grid.SetColumn(colStack, c * 2);
                    columnsGrid.Children.Add(colStack);

                    if (c < cols - 1)
                    {
                        var sepBrush = fgBrush is SolidColorBrush scb
                            ? new SolidColorBrush(Color.FromArgb(64, scb.Color.R, scb.Color.G, scb.Color.B))
                            : new SolidColorBrush(Color.FromArgb(64, 148, 163, 184));
                        var sep = new Border
                        {
                            Width = 1,
                            Background = sepBrush,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Stretch,
                            Margin = new Thickness(0, 2, 0, 2)
                        };
                        Grid.SetColumn(sep, c * 2 + 1);
                        columnsGrid.Children.Add(sep);
                    }
                }
                outer.Children.Add(columnsGrid);
            }

            return new Border
            {
                Background = ParseBrush(model.BackgroundHex, Colors.White),
                BorderBrush = ParseBrush(model.BorderHex, Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(model.BorderThickness),
                CornerRadius = new CornerRadius(model.CornerRadius),
                ClipToBounds = true,
                Child = outer
            };
        }

        private static string ResolveLegendTitle(LayoutElementModel model) =>
            model.Language == LayoutLanguage.Hindi && string.Equals(model.Text.Trim(), "LEGEND", StringComparison.OrdinalIgnoreCase)
                ? "संकेत" : model.Text;

        private static (double WidthPx, double HeightPx, double Corner) GetPatchMetrics(LayoutElementModel model)
        {
            double w = model.LegendPatchShape == LegendPatchShape.Circle ? Math.Min(model.LegendPatchWidth, model.LegendPatchHeight) : model.LegendPatchWidth;
            double h = model.LegendPatchShape == LegendPatchShape.Line ? 3.0 : (model.LegendPatchShape == LegendPatchShape.Circle ? w : model.LegendPatchHeight);
            double corner = model.LegendPatchShape switch
            {
                LegendPatchShape.Rectangle => 0,
                LegendPatchShape.Circle => Math.Max(model.LegendPatchWidth, model.LegendPatchHeight) / 2.0,
                LegendPatchShape.Line => 1,
                _ => 2
            };
            return (w, h, corner);
        }

        private static (int Columns, List<List<LegendEntry>> Buckets, double ColWidthPx) DistributeColumns(LayoutElementModel model, IReadOnlyList<LayerItem> layers)
        {
            double pad = model.LegendPadding;
            double totalW = Math.Max(50, model.WidthMm * MmToPx - 2 * pad - 2 * model.BorderThickness);
            double titleH = (model.ShowLegendTitle && !string.IsNullOrWhiteSpace(model.Text)) ? (model.FontSize + 1) * 1.4 + 6 : 0;
            double availH = Math.Max(30, model.HeightMm * MmToPx - 2 * pad - 2 * model.BorderThickness - titleH);
            double colGap = model.LegendColumnGap;

            int cols = Math.Clamp(model.LegendColumns, 1, 8);
            double colW = Math.Max(40, (totalW - (cols - 1) * colGap) / cols);
            var entries = BuildLegendEntries(model, layers, colW);

            if (model.LegendAutoFitColumns && entries.Count > 1)
            {
                double totalH = entries.Sum(e => e.HeightPx);
                while (cols < 8 && totalH / cols > availH * 0.96)
                {
                    double nextColW = (totalW - cols * colGap) / (cols + 1);
                    if (nextColW < 52) break;
                    cols++;
                    colW = nextColW;
                    entries = BuildLegendEntries(model, layers, colW);
                    totalH = entries.Sum(e => e.HeightPx);
                }
            }

            var buckets = Enumerable.Range(0, cols).Select(_ => new List<LegendEntry>()).ToList();
            if (cols == 1 || entries.Count == 0) { buckets[0].AddRange(entries); return (cols, buckets, colW); }

            double targetColH = entries.Sum(e => e.HeightPx) / cols;
            int curCol = 0;
            double curH = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                double checkH = curH + entry.HeightPx + (entry.IsHeading && i + 1 < entries.Count ? entries[i + 1].HeightPx : 0);
                if (curCol < cols - 1 && buckets[curCol].Count > 0 && checkH > targetColH) { curCol++; curH = 0; }
                buckets[curCol].Add(entry);
                curH += entry.HeightPx;
            }
            return (cols, buckets, colW);
        }

        private static List<LegendEntry> BuildLegendEntries(LayoutElementModel model, IReadOnlyList<LayerItem> layers, double colWidthPx)
        {
            var entries = new List<LegendEntry>();
            double itemFs = Math.Max(7.0, model.FontSize - 0.5), headFs = Math.Max(7.5, model.FontSize);
            double patchH = model.LegendPatchShape == LegendPatchShape.Line ? 3.0 : model.LegendPatchHeight;

            foreach (var layer in layers)
            {
                string layerLabel = model.LegendLabelOverrides.TryGetValue(layer.Id, out var ov) && !string.IsNullOrWhiteSpace(ov) ? ov : layer.Name;
                var classes = model.ShowSymbologyClasses ? ExtractLayerClasses(layer) : null;
                if (classes is { Count: > 0 })
                {
                    if (model.GroupLegendByLayer && model.ShowLayerHeadings)
                        entries.Add(new LegendEntry(true, false, layerLabel, "", null, false, 0, 0, EstimateTextHeight(layerLabel, headFs, colWidthPx, model.WrapLegendLabels) + model.LegendItemGap + 2));

                    bool indent = model.GroupLegendByLayer && model.ShowLayerHeadings;
                    double textAvail = Math.Max(24, colWidthPx - (indent ? 10 : 0) - model.LegendPatchWidth - 8);
                    foreach (var (lbl, hex) in classes)
                    {
                        double rowH = Math.Max(patchH, EstimateTextHeight(lbl, itemFs, textAvail, model.WrapLegendLabels)) + model.LegendItemGap;
                        entries.Add(new LegendEntry(false, indent, lbl, hex, ParseBrush(hex, Color.FromRgb(34, 197, 94)), false, 0, 0, rowH));
                    }
                    continue;
                }

                bool hasRamp = model.ShowElevationRamp && (layer.IsElevation || layer.Type == LayerType.Elevation || !string.IsNullOrWhiteSpace(layer.ShaderMode)) && layer.MaxElevation > layer.MinElevation;
                string defaultHex = layer.Type == LayerType.Vector && !string.IsNullOrWhiteSpace(layer.ColorHex) ? layer.ColorHex : GetLayerDefaultHex(layer.Type);
                double avail = Math.Max(24, colWidthPx - model.LegendPatchWidth - 8);
                entries.Add(new LegendEntry(
                    false, false, layerLabel, defaultHex, ParseBrush(defaultHex, Color.FromRgb(34, 197, 94)),
                    hasRamp, layer.MinElevation, layer.MaxElevation,
                    Math.Max(patchH, EstimateTextHeight(layerLabel, itemFs, avail, model.WrapLegendLabels)) + model.LegendItemGap + (hasRamp ? 20 : 0)));
            }
            return entries;
        }

        private static List<(string Label, string ColorHex)>? ExtractLayerClasses(LayerItem layer)
        {
            if (layer.Type == LayerType.Vector && layer.VectorSymbology != null)
            {
                if (string.Equals(layer.VectorRenderType, "categorized", StringComparison.OrdinalIgnoreCase) && layer.VectorSymbology.Categories.Count > 0)
                    return layer.VectorSymbology.Categories.Where(c => c.IsVisible).Select(c => (string.IsNullOrWhiteSpace(c.Label) ? c.Value : c.Label, c.ColorHex)).ToList();
                if (string.Equals(layer.VectorRenderType, "graduated", StringComparison.OrdinalIgnoreCase) && layer.VectorSymbology.GraduatedRanges.Count > 0)
                    return layer.VectorSymbology.GraduatedRanges.Where(g => g.IsVisible).Select(g => (string.IsNullOrWhiteSpace(g.Label) ? $"{g.Min:0.##} - {g.Max:0.##}" : g.Label, g.ColorHex)).ToList();
                if (string.Equals(layer.VectorRenderType, "rule", StringComparison.OrdinalIgnoreCase) && layer.VectorSymbology.Rules.Count > 0)
                    return layer.VectorSymbology.Rules.Where(r => r.IsVisible).Select(r => (string.IsNullOrWhiteSpace(r.Label) ? r.Expression : r.Label, r.ColorHex)).ToList();
            }
            if (layer.HasLulcClasses && layer.LulcClasses.Count > 0)
                return layer.LulcClasses.Where(c => c.IsVisible).Select(c => (string.IsNullOrWhiteSpace(c.Label) ? $"Class {c.Value}" : c.Label, c.ColorHex)).ToList();
            if (layer.HasLidarClasses && layer.IsClassificationActive && layer.LidarClasses.Count > 0)
                return layer.LidarClasses.Where(c => c.IsSelected).Select(c => (c.Label, c.ColorHex)).ToList();
            return null;
        }

        private static double EstimateTextHeight(string text, double fontSize, double maxWidthPx, bool wrap)
        {
            double singleLine = fontSize * 1.35;
            if (!wrap || string.IsNullOrEmpty(text) || maxWidthPx <= 12) return singleLine;
            int charsPerLine = Math.Max(4, (int)Math.Floor(maxWidthPx / (fontSize * 0.56)));
            return Math.Max(1, (int)Math.Ceiling((double)text.Length / charsPerLine)) * singleLine;
        }

        private static FrameworkElement BuildLegendEntryElement(LayoutElementModel model, LegendEntry entry, Brush fgBrush)
        {
            if (entry.IsHeading)
            {
                return new TextBlock
                {
                    Text = entry.Label, FontFamily = ParseFontFamily(model.FontFamilyName),
                    FontSize = Math.Max(7.5, model.FontSize), FontWeight = FontWeights.SemiBold,
                    FontStyle = model.IsItalic ? FontStyles.Italic : FontStyles.Normal, Foreground = fgBrush,
                    TextWrapping = model.WrapLegendLabels ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    TextTrimming = model.WrapLegendLabels ? TextTrimming.None : TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, model.LegendItemGap)
                };
            }

            var itemPanel = new StackPanel { Margin = new Thickness(entry.IsIndented ? 10 : 0, 0, 0, model.LegendItemGap) };
            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var (swatchW, swatchH, corner) = GetPatchMetrics(model);
            var swatch = new Border
            {
                Width = swatchW, Height = swatchH, CornerRadius = new CornerRadius(corner),
                Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = entry.SwatchBrush ?? ColorBrush(34, 197, 94),
                BorderBrush = model.LegendPatchShape == LegendPatchShape.Line ? Brushes.Transparent : ColorBrush(71, 85, 105),
                BorderThickness = new Thickness(model.LegendPatchShape == LegendPatchShape.Line ? 0 : 0.6)
            };
            Grid.SetColumn(swatch, 0);
            rowGrid.Children.Add(swatch);

            var labelTb = new TextBlock
            {
                Text = entry.Label, FontFamily = ParseFontFamily(model.FontFamilyName),
                FontSize = Math.Max(7.0, model.FontSize - 0.5),
                FontWeight = model.IsBold ? FontWeights.Bold : FontWeights.Normal,
                FontStyle = model.IsItalic ? FontStyles.Italic : FontStyles.Normal, Foreground = fgBrush,
                TextWrapping = model.WrapLegendLabels ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextTrimming = model.WrapLegendLabels ? TextTrimming.None : TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(labelTb, 1);
            rowGrid.Children.Add(labelTb);
            itemPanel.Children.Add(rowGrid);

            if (entry.HasRamp)
            {
                itemPanel.Children.Add(new Border
                {
                    Height = 6, Margin = new Thickness(swatchW + 6, 2, 2, 1), CornerRadius = new CornerRadius(1),
                    Background = new LinearGradientBrush(new GradientStopCollection
                    {
                        new(Color.FromRgb(13, 71, 161), 0.0), new(Color.FromRgb(16, 185, 129), 0.5), new(Color.FromRgb(239, 68, 68), 1.0)
                    }, new Point(0, 0), new Point(1, 0))
                });
                string elevUnit = model.Language == LayoutLanguage.Hindi ? "मी" : "m";
                var rangeRow = new Grid { Margin = new Thickness(swatchW + 6, 0, 2, 1) };
                rangeRow.Children.Add(new TextBlock { Text = $"{entry.MinElev:0.#} {elevUnit}", FontSize = 7.5, Foreground = ColorBrush(100, 116, 139), HorizontalAlignment = HorizontalAlignment.Left });
                rangeRow.Children.Add(new TextBlock { Text = $"{entry.MaxElev:0.#} {elevUnit}", FontSize = 7.5, Foreground = ColorBrush(100, 116, 139), HorizontalAlignment = HorizontalAlignment.Right });
                itemPanel.Children.Add(rangeRow);
            }
            return itemPanel;
        }

        private static string GetLayerDefaultHex(LayerType type) => type switch
        { LayerType.Raster => "#0EA5E9", LayerType.Vector => "#22C55E", LayerType.PointCloud => "#A855F7", _ => "#64748B" };
    }
}
