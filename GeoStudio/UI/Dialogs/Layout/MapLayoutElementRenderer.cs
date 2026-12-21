using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GeoStudio.Models;

namespace GeoStudio.UI.Dialogs.Layout
{
    internal static partial class MapLayoutElementRenderer
    {
        internal const double MmToPx = 96.0 / 25.4;

        public static FrameworkElement BuildTextVisual(LayoutElementModel model, IEnumerable<LayerItem> layers, double[]? mapCenter, double? mapResolution)
        {
            return new Border
            {
                Background = ParseBrush(model.BackgroundHex, Colors.Transparent),
                BorderBrush = ParseBrush(model.BorderHex, Colors.Transparent),
                BorderThickness = new Thickness(model.BorderThickness),
                Padding = new Thickness(4, 2, 4, 2),
                ClipToBounds = true,
                Child = new TextBlock
                {
                    Text = ResolveDynamicTokens(model.Text, layers, mapCenter, mapResolution),
                    FontSize = model.FontSize,
                    FontWeight = model.IsBold ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = ParseBrush(model.ForegroundHex, Color.FromRgb(15, 23, 42)),
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        public static FrameworkElement BuildLegendVisual(LayoutElementModel model, IEnumerable<LayerItem> allLayers)
        {
            var fgBrush = ParseBrush(model.ForegroundHex, Color.FromRgb(15, 23, 42));
            var outer = new StackPanel { Margin = new Thickness(6) };

            if (model.ShowLegendTitle && !string.IsNullOrWhiteSpace(model.Text))
            {
                outer.Children.Add(new TextBlock
                {
                    Text = model.Text,
                    FontSize = model.FontSize + 1,
                    FontWeight = FontWeights.Bold,
                    Foreground = fgBrush,
                    Margin = new Thickness(0, 0, 0, 5)
                });
            }

            var layers = (model.SyncLegendToMainMap ? allLayers.Where(l => l.IsVisible) : allLayers)
                .Where(l => !model.ExcludedLegendLayerIds.Contains(l.Id))
                .ToList();

            if (layers.Count == 0)
            {
                outer.Children.Add(new TextBlock
                {
                    Text = "(No active layers)",
                    FontSize = Math.Max(8, model.FontSize - 1),
                    FontStyle = FontStyles.Italic,
                    Foreground = ColorBrush(100, 116, 139)
                });
            }
            else
            {
                int cols = Math.Clamp(model.LegendColumns, 1, 3);
                double totalW = Math.Max(60, model.WidthMm * MmToPx - 16);
                double colW = totalW / cols;

                Panel itemsHost = cols > 1
                    ? new WrapPanel { Orientation = Orientation.Horizontal, Width = totalW }
                    : new StackPanel();

                foreach (var layer in layers.Take(18))
                {
                    var itemPanel = new StackPanel
                    {
                        Margin = new Thickness(0, 2, cols > 1 ? 4 : 0, 2),
                        Width = cols > 1 ? Math.Max(40, colW - 4) : double.NaN
                    };
                    var row = new StackPanel { Orientation = Orientation.Horizontal };

                    Brush swatchBrush = layer.Type == LayerType.Vector && !string.IsNullOrWhiteSpace(layer.ColorHex)
                        ? ParseBrush(layer.ColorHex, Color.FromRgb(34, 197, 94))
                        : GetLayerSwatchBrush(layer.Type);

                    CornerRadius corner = model.LegendPatchShape switch
                    {
                        LegendPatchShape.Rectangle => new CornerRadius(0),
                        LegendPatchShape.Circle => new CornerRadius(6),
                        _ => new CornerRadius(2)
                    };
                    double swatchW = model.LegendPatchShape == LegendPatchShape.Circle ? 11 : 14;
                    double swatchH = model.LegendPatchShape == LegendPatchShape.Circle ? 11 : 10;

                    row.Children.Add(new Border
                    {
                        Width = swatchW, Height = swatchH, CornerRadius = corner,
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Background = swatchBrush,
                        BorderBrush = ColorBrush(71, 85, 105),
                        BorderThickness = new Thickness(0.6)
                    });

                    string labelText = model.LegendLabelOverrides.TryGetValue(layer.Id, out var customLabel) && !string.IsNullOrWhiteSpace(customLabel)
                        ? customLabel
                        : layer.Name;

                    row.Children.Add(new TextBlock
                    {
                        Text = labelText,
                        FontSize = Math.Max(8, model.FontSize - 0.5),
                        Foreground = fgBrush,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center,
                        MaxWidth = Math.Max(30, colW - 24)
                    });
                    itemPanel.Children.Add(row);

                    if (model.ShowElevationRamp &&
                        (layer.IsElevation || layer.Type == LayerType.Elevation || !string.IsNullOrWhiteSpace(layer.ShaderMode)) &&
                        layer.MaxElevation > layer.MinElevation)
                    {
                        var rampBar = new Border
                        {
                            Height = 6,
                            Margin = new Thickness(20, 2, 4, 1),
                            CornerRadius = new CornerRadius(1),
                            Background = new LinearGradientBrush
                            {
                                StartPoint = new Point(0, 0),
                                EndPoint = new Point(1, 0),
                                GradientStops = new GradientStopCollection
                                {
                                    new GradientStop(Color.FromRgb(13, 71, 161), 0.0),
                                    new GradientStop(Color.FromRgb(16, 185, 129), 0.5),
                                    new GradientStop(Color.FromRgb(239, 68, 68), 1.0)
                                }
                            }
                        };
                        var rangeRow = new Grid { Margin = new Thickness(20, 0, 4, 2) };
                        rangeRow.Children.Add(new TextBlock { Text = $"{layer.MinElevation:0.#} m", FontSize = 7.5, Foreground = ColorBrush(100, 116, 139), HorizontalAlignment = HorizontalAlignment.Left });
                        rangeRow.Children.Add(new TextBlock { Text = $"{layer.MaxElevation:0.#} m", FontSize = 7.5, Foreground = ColorBrush(100, 116, 139), HorizontalAlignment = HorizontalAlignment.Right });
                        itemPanel.Children.Add(rampBar);
                        itemPanel.Children.Add(rangeRow);
                    }

                    itemsHost.Children.Add(itemPanel);
                }
                outer.Children.Add(itemsHost);
            }

            return new Border
            {
                Background = ParseBrush(model.BackgroundHex, Colors.White),
                BorderBrush = ParseBrush(model.BorderHex, Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(model.BorderThickness),
                ClipToBounds = true,
                Child = outer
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
