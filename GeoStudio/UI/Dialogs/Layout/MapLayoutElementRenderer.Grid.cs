using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GeoStudio.UI.Dialogs.Layout
{
    internal static partial class MapLayoutElementRenderer
    {
        public static Canvas BuildMapGridOverlay(LayoutElementModel model, double[]? mapCenter, double? mapResolution)
        {
            var gridCanvas = new Canvas { ClipToBounds = true };
            if (model.GridStyle == MapGridStyle.None) return gridCanvas;

            double w = model.WidthMm * MmToPx;
            double h = model.HeightMm * MmToPx;
            const int divisions = 4;
            var lineBrush = new SolidColorBrush(Color.FromArgb(110, 30, 41, 59));
            var labelBrush = ColorBrush(15, 23, 42);
            var labelBg = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255));
            var dash = model.GridStyle == MapGridStyle.Graticule ? new DoubleCollection { 4, 3 } : null;

            double res = mapResolution ?? 150.0;
            double cx = mapCenter != null && mapCenter.Length >= 2 ? mapCenter[0] : 8500000;
            double cy = mapCenter != null && mapCenter.Length >= 2 ? mapCenter[1] : 2500000;
            double halfW = (w * 0.5) * res;
            double halfH = (h * 0.5) * res;

            if (model.GridStyle == MapGridStyle.Graticule)
            {
                double lonMin = MercatorToLon(cx - halfW), lonMax = MercatorToLon(cx + halfW);
                double latMin = MercatorToLat(cy - halfH), latMax = MercatorToLat(cy + halfH);
                double step = model.GridInterval;

                if (step > 0 && (lonMax - lonMin) / step is >= 1 and <= 16 && (latMax - latMin) / step is >= 1 and <= 16)
                {
                    for (double lon = Math.Ceiling(lonMin / step) * step; lon < lonMax; lon += step)
                    {
                        double xPx = ((lon - lonMin) / Math.Max(1e-9, lonMax - lonMin)) * w;
                        if (xPx > 2 && xPx < w - 2)
                            AddGridVertical(gridCanvas, model, xPx, h, FormatLon(lon), lineBrush, labelBrush, labelBg, dash);
                    }
                    for (double lat = Math.Ceiling(latMin / step) * step; lat < latMax; lat += step)
                    {
                        double yPx = ((latMax - lat) / Math.Max(1e-9, latMax - latMin)) * h;
                        if (yPx > 2 && yPx < h - 2)
                            AddGridHorizontal(gridCanvas, model, yPx, w, FormatLat(lat), lineBrush, labelBrush, labelBg, dash);
                    }
                    return gridCanvas;
                }
            }
            else if (model.GridStyle == MapGridStyle.MetricGrid && model.GridInterval > 1 && (2 * halfW) / model.GridInterval is >= 1 and <= 16)
            {
                double xMin = cx - halfW, xMax = cx + halfW;
                double yMin = cy - halfH, yMax = cy + halfH;
                double step = model.GridInterval;

                for (double wx = Math.Ceiling(xMin / step) * step; wx < xMax; wx += step)
                {
                    double xPx = ((wx - xMin) / Math.Max(1e-6, xMax - xMin)) * w;
                    if (xPx > 2 && xPx < w - 2)
                        AddGridVertical(gridCanvas, model, xPx, h, $"{wx:0}m", lineBrush, labelBrush, labelBg, null);
                }
                for (double wy = Math.Ceiling(yMin / step) * step; wy < yMax; wy += step)
                {
                    double yPx = ((yMax - wy) / Math.Max(1e-6, yMax - yMin)) * h;
                    if (yPx > 2 && yPx < h - 2)
                        AddGridHorizontal(gridCanvas, model, yPx, w, $"{wy:0}m", lineBrush, labelBrush, labelBg, null);
                }
                return gridCanvas;
            }

            for (int i = 1; i < divisions; i++)
            {
                double frac = (double)i / divisions;
                double wx = (cx - halfW) + (2 * halfW * frac);
                double wy = (cy + halfH) - (2 * halfH * frac);
                string xLabel = model.GridStyle == MapGridStyle.Graticule ? FormatLon(MercatorToLon(wx)) : $"{wx:0}m";
                string yLabel = model.GridStyle == MapGridStyle.Graticule ? FormatLat(MercatorToLat(wy)) : $"{wy:0}m";

                AddGridVertical(gridCanvas, model, w * frac, h, xLabel, lineBrush, labelBrush, labelBg, dash);
                AddGridHorizontal(gridCanvas, model, h * frac, w, yLabel, lineBrush, labelBrush, labelBg, dash);
            }

            return gridCanvas;
        }

        private static void AddGridVertical(Canvas canvas, LayoutElementModel model, double xPx, double h, string label, Brush lineBrush, Brush labelBrush, Brush labelBg, DoubleCollection? dash)
        {
            if (model.ShowGridLines)
                canvas.Children.Add(new Line { X1 = xPx, Y1 = 0, X2 = xPx, Y2 = h, Stroke = lineBrush, StrokeThickness = 0.7, StrokeDashArray = dash });
            if (model.ShowGridLabels)
            {
                var lbl = new TextBlock { Text = label, FontSize = 8.5, Foreground = labelBrush, Background = labelBg, Padding = new Thickness(2, 0, 2, 0) };
                Canvas.SetLeft(lbl, xPx - 18);
                Canvas.SetTop(lbl, 2);
                canvas.Children.Add(lbl);
            }
        }

        private static void AddGridHorizontal(Canvas canvas, LayoutElementModel model, double yPx, double w, string label, Brush lineBrush, Brush labelBrush, Brush labelBg, DoubleCollection? dash)
        {
            if (model.ShowGridLines)
                canvas.Children.Add(new Line { X1 = 0, Y1 = yPx, X2 = w, Y2 = yPx, Stroke = lineBrush, StrokeThickness = 0.7, StrokeDashArray = dash });
            if (model.ShowGridLabels)
            {
                var lbl = new TextBlock { Text = label, FontSize = 8.5, Foreground = labelBrush, Background = labelBg, Padding = new Thickness(2, 0, 2, 0) };
                Canvas.SetLeft(lbl, 2);
                Canvas.SetTop(lbl, yPx - 6);
                canvas.Children.Add(lbl);
            }
        }
    }
}
