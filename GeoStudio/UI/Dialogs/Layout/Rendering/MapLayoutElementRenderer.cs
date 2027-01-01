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

        public static FrameworkElement BuildTextVisual(LayoutElementModel model, IEnumerable<LayerItem> layers, double[]? mapCenter, double? mapResolution, string? mapCrs = null, Size? mapFrameSizeMm = null)
        {
            bool hasBox = model.BorderThickness > 0 || !string.Equals(model.BackgroundHex, "#00FFFFFF", StringComparison.OrdinalIgnoreCase);
            return new Border
            {
                Background = ParseBrush(model.BackgroundHex, Colors.Transparent),
                BorderBrush = ParseBrush(model.BorderHex, Colors.Transparent),
                BorderThickness = new Thickness(model.BorderThickness),
                Padding = hasBox ? new Thickness(4, 2, 4, 2) : new Thickness(1, 0, 1, 0),
                ClipToBounds = true,
                Child = new TextBlock
                {
                    Text = ResolveDynamicTokens(model.Text, layers, mapCenter, mapResolution, model.Language, mapCrs, mapFrameSizeMm),
                    FontFamily = ParseFontFamily(model.FontFamilyName),
                    FontSize = model.FontSize,
                    FontWeight = model.IsBold ? FontWeights.Bold : FontWeights.Normal,
                    FontStyle = model.IsItalic ? FontStyles.Italic : FontStyles.Normal,
                    Foreground = ParseBrush(model.ForegroundHex, Color.FromRgb(15, 23, 42)),
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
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

        public static string ResolveDynamicTokens(string raw, IEnumerable<LayerItem> layers, double[]? mapCenter, double? mapResolution, LayoutLanguage lang = LayoutLanguage.English, string? mapCrs = null, Size? mapFrameSizeMm = null)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            double scaleDenom = ComputeScaleDenominator(mapResolution);
            string scaleStr = scaleDenom > 0 ? $"1:{scaleDenom:N0}" : (lang == LayoutLanguage.Hindi ? "स्वतः" : "Auto");
            string title = layers.FirstOrDefault()?.Name ?? "GeoStudio Cartographic Map";

            string crsStr = !string.IsNullOrWhiteSpace(mapCrs)
                ? mapCrs
                : (layers.FirstOrDefault(l => l.IsVisible)?.CrsDisplay
                   ?? layers.FirstOrDefault()?.CrsDisplay
                   ?? "EPSG:3857 (WGS84)");

            string extentStr;
            if (mapCenter != null && mapCenter.Length >= 2)
            {
                if (mapResolution.HasValue && mapFrameSizeMm.HasValue && mapFrameSizeMm.Value.Width > 0 && mapFrameSizeMm.Value.Height > 0)
                {
                    double halfW = (mapFrameSizeMm.Value.Width * MmToPx * 0.5) * mapResolution.Value;
                    double halfH = (mapFrameSizeMm.Value.Height * MmToPx * 0.5) * mapResolution.Value;
                    double lonMin = MercatorToLon(mapCenter[0] - halfW);
                    double lonMax = MercatorToLon(mapCenter[0] + halfW);
                    double latMin = MercatorToLat(mapCenter[1] - halfH);
                    double latMax = MercatorToLat(mapCenter[1] + halfH);
                    extentStr = $"{lonMin:0.000}°, {latMin:0.000}° – {lonMax:0.000}°, {latMax:0.000}°";
                }
                else
                {
                    extentStr = $"{MercatorToLon(mapCenter[0]):0.000}°, {MercatorToLat(mapCenter[1]):0.000}°";
                }
            }
            else
            {
                extentStr = lang == LayoutLanguage.Hindi ? "वैश्विक" : "Global";
            }

            string result = raw
                .Replace("{title}", title, StringComparison.OrdinalIgnoreCase)
                .Replace("{date}", DateTime.Now.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
                .Replace("{scale}", scaleStr, StringComparison.OrdinalIgnoreCase)
                .Replace("{crs}", crsStr, StringComparison.OrdinalIgnoreCase)
                .Replace("{extent}", extentStr, StringComparison.OrdinalIgnoreCase);

            if (lang == LayoutLanguage.Hindi)
            {
                result = result
                    .Replace("Scale:", "पैमाना:")
                    .Replace("CRS:", "सीआरएस:")
                    .Replace("Date:", "दिनांक:");
            }
            return result;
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
        private static string FormatLon(double lon, LayoutLanguage lang = LayoutLanguage.English, int decimals = 2)
        {
            string fmt = decimals switch { 4 => "0.0000", 3 => "0.000", _ => "0.00" };
            string hemi = lang == LayoutLanguage.Hindi ? (lon >= 0 ? "पू" : "प") : (lon >= 0 ? "E" : "W");
            return $"{Math.Abs(lon).ToString(fmt)}°{hemi}";
        }
        private static string FormatLat(double lat, LayoutLanguage lang = LayoutLanguage.English, int decimals = 2)
        {
            string fmt = decimals switch { 4 => "0.0000", 3 => "0.000", _ => "0.00" };
            string hemi = lang == LayoutLanguage.Hindi ? (lat >= 0 ? "उ" : "द") : (lat >= 0 ? "N" : "S");
            return $"{Math.Abs(lat).ToString(fmt)}°{hemi}";
        }

        internal static FontFamily ParseFontFamily(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return new FontFamily("Segoe UI");
            try { return new FontFamily(name); }
            catch { return new FontFamily("Segoe UI"); }
        }

        private static Brush GetLayerSwatchBrush(LayerType type) => type switch
        {
            LayerType.Raster => ColorBrush(14, 165, 233),
            LayerType.Vector => ColorBrush(34, 197, 94),
            LayerType.PointCloud => ColorBrush(168, 85, 247),
            _ => ColorBrush(100, 116, 139)
        };
    }
}
