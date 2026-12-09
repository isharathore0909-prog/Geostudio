using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using GeoStudio.Models;

namespace GeoStudio.UI.Dialogs.Layout
{
    internal static class MapLayoutElementRenderer
    {
        internal const double MmToPx = 96.0 / 25.4;

        public static Canvas BuildMapGridOverlay(LayoutElementModel model, double[]? mapCenter, double? mapResolution)
        {
            var gridCanvas = new Canvas { ClipToBounds = true };
            if (model.GridStyle == MapGridStyle.None) return gridCanvas;

            double w = model.WidthMm * MmToPx;
            double h = model.HeightMm * MmToPx;
            const int divisions = 4;
            var lineBrush = new SolidColorBrush(Color.FromArgb(110, 30, 41, 59));
            var labelBrush = ColorBrush(15, 23, 42);

            double res = mapResolution ?? 150.0;
            double cx = mapCenter != null && mapCenter.Length >= 2 ? mapCenter[0] : 8500000;
            double cy = mapCenter != null && mapCenter.Length >= 2 ? mapCenter[1] : 2500000;
            double halfW = (w * 0.5) * res;
            double halfH = (h * 0.5) * res;

            for (int i = 1; i < divisions; i++)
            {
                double frac = (double)i / divisions;
                double xPx = w * frac;
                double yPx = h * frac;

                if (model.ShowGridLines)
                {
                    var dash = model.GridStyle == MapGridStyle.Graticule ? new DoubleCollection { 4, 3 } : null;
                    gridCanvas.Children.Add(new Line { X1 = xPx, Y1 = 0, X2 = xPx, Y2 = h, Stroke = lineBrush, StrokeThickness = 0.7, StrokeDashArray = dash });
                    gridCanvas.Children.Add(new Line { X1 = 0, Y1 = yPx, X2 = w, Y2 = yPx, Stroke = lineBrush, StrokeThickness = 0.7, StrokeDashArray = dash });
                }

                if (model.ShowGridLabels)
                {
                    double wx = (cx - halfW) + (2 * halfW * frac);
                    double wy = (cy + halfH) - (2 * halfH * frac);

                    string xLabel = model.GridStyle == MapGridStyle.Graticule ? FormatLon(MercatorToLon(wx)) : $"{wx:0}m";
                    string yLabel = model.GridStyle == MapGridStyle.Graticule ? FormatLat(MercatorToLat(wy)) : $"{wy:0}m";

                    var labelBg = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255));
                    var topLbl = new TextBlock { Text = xLabel, FontSize = 8.5, Foreground = labelBrush, Background = labelBg, Padding = new Thickness(2, 0, 2, 0) };
                    Canvas.SetLeft(topLbl, xPx - 18);
                    Canvas.SetTop(topLbl, 2);
                    gridCanvas.Children.Add(topLbl);

                    var leftLbl = new TextBlock { Text = yLabel, FontSize = 8.5, Foreground = labelBrush, Background = labelBg, Padding = new Thickness(2, 0, 2, 0) };
                    Canvas.SetLeft(leftLbl, 2);
                    Canvas.SetTop(leftLbl, yPx - 6);
                    gridCanvas.Children.Add(leftLbl);
                }
            }

            return gridCanvas;
        }

        public static FrameworkElement BuildTextVisual(LayoutElementModel model, IEnumerable<LayerItem> layers, double[]? mapCenter, double? mapResolution)
        {
            return new Border
            {
                Background = ParseBrush(model.BackgroundHex, Colors.Transparent),
                BorderBrush = ParseBrush(model.BorderHex, Colors.Transparent),
                BorderThickness = new Thickness(model.BorderThickness),
                Padding = new Thickness(4, 2, 4, 2),
                Child = new TextBlock
                {
                    Text = ResolveDynamicTokens(model.Text, layers, mapCenter, mapResolution),
                    FontSize = model.FontSize,
                    FontWeight = model.IsBold ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = ParseBrush(model.ForegroundHex, Color.FromRgb(15, 23, 42)),
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        public static FrameworkElement BuildLegendVisual(LayoutElementModel model, IEnumerable<LayerItem> allLayers)
        {
            var stack = new StackPanel { Margin = new Thickness(6) };
            stack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(model.Text) ? "LEGEND" : model.Text,
                FontSize = model.FontSize + 1,
                FontWeight = FontWeights.Bold,
                Foreground = ColorBrush(15, 23, 42),
                Margin = new Thickness(0, 0, 0, 5)
            });

            var layers = model.SyncLegendToMainMap ? allLayers.Where(l => l.IsVisible).ToList() : allLayers.ToList();
            if (layers.Count == 0)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "(No active layers)",
                    FontSize = Math.Max(8, model.FontSize - 1),
                    FontStyle = FontStyles.Italic,
                    Foreground = ColorBrush(100, 116, 139)
                });
            }
            else
            {
                foreach (var layer in layers.Take(14))
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                    row.Children.Add(new Border
                    {
                        Width = 14, Height = 10, CornerRadius = new CornerRadius(2),
                        Margin = new Thickness(0, 0, 6, 0),
                        Background = GetLayerSwatchBrush(layer.Type),
                        BorderBrush = ColorBrush(71, 85, 105),
                        BorderThickness = new Thickness(0.6)
                    });
                    row.Children.Add(new TextBlock
                    {
                        Text = layer.Name,
                        FontSize = Math.Max(8, model.FontSize - 0.5),
                        Foreground = ColorBrush(30, 41, 59),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = Math.Max(40, model.WidthMm * MmToPx - 36)
                    });
                    stack.Children.Add(row);
                }
            }

            return new Border
            {
                Background = ParseBrush(model.BackgroundHex, Colors.White),
                BorderBrush = ParseBrush(model.BorderHex, Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(model.BorderThickness),
                ClipToBounds = true,
                Child = stack
            };
        }

        public static FrameworkElement BuildScaleBarVisual(LayoutElementModel model, double? mapResolution)
        {
            double barWidthPx = Math.Max(60, model.WidthMm * MmToPx - 24);
            double res = mapResolution ?? 100.0;
            double groundMeters = barWidthPx * res;

            double displayVal = model.ScaleBarUnits == "km" ? groundMeters / 1000.0
                : (model.ScaleBarUnits == "mi" ? groundMeters / 1609.344 : groundMeters);
            double niceTotal = NiceRound(Math.Max(0.1, displayVal));
            double actualBarPx = Math.Clamp(barWidthPx * (niceTotal / Math.Max(0.001, displayVal)), 40, barWidthPx);

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var barGrid = new Grid { Width = actualBarPx, Height = 8, HorizontalAlignment = HorizontalAlignment.Left };
            for (int i = 0; i < 4; i++) barGrid.ColumnDefinitions.Add(new ColumnDefinition());

            for (int i = 0; i < 4; i++)
            {
                var seg = new Border
                {
                    BorderBrush = ColorBrush(15, 23, 42),
                    BorderThickness = model.ScaleBarStyle == ScaleBarStyle.SingleLine
                        ? new Thickness(i == 0 ? 1 : 0, 0, 1, 1.5)
                        : new Thickness(0.8),
                    Background = model.ScaleBarStyle == ScaleBarStyle.SingleLine
                        ? Brushes.Transparent
                        : (i % 2 == 0 ? ColorBrush(15, 23, 42) : Brushes.White)
                };
                Grid.SetColumn(seg, i);
                barGrid.Children.Add(seg);
            }

            var labels = new Grid { Width = actualBarPx, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) };
            labels.Children.Add(new TextBlock { Text = "0", FontSize = 8.5, Foreground = ColorBrush(15, 23, 42), HorizontalAlignment = HorizontalAlignment.Left });
            labels.Children.Add(new TextBlock { Text = $"{niceTotal / 2:0.##}", FontSize = 8.5, Foreground = ColorBrush(15, 23, 42), HorizontalAlignment = HorizontalAlignment.Center });
            labels.Children.Add(new TextBlock { Text = $"{niceTotal:0.##} {model.ScaleBarUnits}", FontSize = 8.5, FontWeight = FontWeights.SemiBold, Foreground = ColorBrush(15, 23, 42), HorizontalAlignment = HorizontalAlignment.Right });

            stack.Children.Add(barGrid);
            stack.Children.Add(labels);

            return new Border
            {
                Background = ParseBrush(model.BackgroundHex, Colors.Transparent),
                BorderBrush = ParseBrush(model.BorderHex, Colors.Transparent),
                BorderThickness = new Thickness(model.BorderThickness),
                Padding = new Thickness(6, 4, 6, 4),
                Child = stack
            };
        }

        public static FrameworkElement BuildNorthArrowVisual(LayoutElementModel model)
        {
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new TextBlock { Text = "N", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = ColorBrush(15, 23, 42), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 1) });

            var canvas = new Canvas { Width = 24, Height = 28 };
            if (model.NorthArrowStyle == NorthArrowStyle.Classic)
            {
                canvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 12,0 L 20,26 L 12,20 Z"), Fill = ColorBrush(15, 23, 42) });
                canvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 12,0 L 4,26 L 12,20 Z"), Fill = Brushes.White, Stroke = ColorBrush(15, 23, 42), StrokeThickness = 1.1 });
            }
            else
            {
                string pathData = model.NorthArrowStyle == NorthArrowStyle.Modern
                    ? "M 12,0 L 22,28 L 12,21 L 2,28 Z"
                    : "M 12,0 L 18,12 L 13.5,12 L 13.5,28 L 10.5,28 L 10.5,12 L 6,12 Z";
                canvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(pathData), Fill = ColorBrush(15, 23, 42) });
            }

            stack.Children.Add(new Viewbox { Width = 28, Height = 32, Child = canvas });
            return new Border { Background = ParseBrush(model.BackgroundHex, Colors.Transparent), Child = stack };
        }

        public static FrameworkElement BuildImageVisual(LayoutElementModel model)
        {
            var border = new Border { BorderBrush = ParseBrush(model.BorderHex, Colors.LightGray), BorderThickness = new Thickness(model.BorderThickness), Background = Brushes.White };
            if (!string.IsNullOrEmpty(model.ImagePath) && File.Exists(model.ImagePath))
                border.Child = new Image { Source = new BitmapImage(new Uri(model.ImagePath)), Stretch = Stretch.Uniform };
            return border;
        }

        public static double ComputeScaleDenominator(double? mapResolution)
            => mapResolution.HasValue ? mapResolution.Value * 96.0 / 0.0254 : 0;

        public static string ResolveDynamicTokens(string raw, IEnumerable<LayerItem> layers, double[]? mapCenter, double? mapResolution)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            double scaleDenom = ComputeScaleDenominator(mapResolution);
            string scaleStr = scaleDenom > 0 ? $"1:{scaleDenom:N0}" : "Auto";
            string title = layers.FirstOrDefault()?.Name ?? "GeoStudio Cartographic Map";
            string extentStr = mapCenter != null && mapCenter.Length >= 2
                ? $"{MercatorToLon(mapCenter[0]):0.000}°, {MercatorToLat(mapCenter[1]):0.000}°"
                : "Global";

            return raw
                .Replace("{title}", title, StringComparison.OrdinalIgnoreCase)
                .Replace("{date}", DateTime.Now.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
                .Replace("{scale}", scaleStr, StringComparison.OrdinalIgnoreCase)
                .Replace("{crs}", "EPSG:3857 (WGS84)", StringComparison.OrdinalIgnoreCase)
                .Replace("{extent}", extentStr, StringComparison.OrdinalIgnoreCase);
        }

        public static SolidColorBrush ColorBrush(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

        public static Brush ParseBrush(string hex, Color fallback)
        {
            try { return (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; }
            catch { return new SolidColorBrush(fallback); }
        }

        private static double NiceRound(double v)
        {
            double exp = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double f = v / exp;
            return (f < 1.5 ? 1 : (f < 3.5 ? 2 : (f < 7.5 ? 5 : 10))) * exp;
        }

        private static double MercatorToLon(double x) => x / 20037508.34 * 180.0;
        private static double MercatorToLat(double y) => 180.0 / Math.PI * (2.0 * Math.Atan(Math.Exp((y / 20037508.34 * 180.0) * Math.PI / 180.0)) - Math.PI / 2.0);
        private static string FormatLon(double lon) => $"{Math.Abs(lon):0.00}°{(lon >= 0 ? "E" : "W")}";
        private static string FormatLat(double lat) => $"{Math.Abs(lat):0.00}°{(lat >= 0 ? "N" : "S")}";

        private static Brush GetLayerSwatchBrush(LayerType type) => type switch
        {
            LayerType.Raster => ColorBrush(14, 165, 233),
            LayerType.Vector => ColorBrush(34, 197, 94),
            LayerType.PointCloud => ColorBrush(168, 85, 247),
            _ => ColorBrush(100, 116, 139)
        };
    }
}
