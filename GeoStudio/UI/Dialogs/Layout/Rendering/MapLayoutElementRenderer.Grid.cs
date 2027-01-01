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
            var gridCanvas = new Canvas { ClipToBounds = false };
            if (model.GridStyle == MapGridStyle.None) return gridCanvas;

            double w = model.WidthMm * MmToPx;
            double h = model.HeightMm * MmToPx;
            const int divisions = 4;
            var lineBrush = new SolidColorBrush(Color.FromArgb(110, 30, 41, 59));
            var labelBrush = ParseBrush(model.ForegroundHex, Color.FromRgb(15, 23, 42));
            var labelBg = model.GridLabelPosition == GridLabelPosition.Inside
                ? new SolidColorBrush(Color.FromArgb(200, 255, 255, 255))
                : Brushes.Transparent;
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
                double maxSpan = Math.Max(lonMax - lonMin, latMax - latMin);
                double step = model.GridInterval > 0 ? model.GridInterval : 1.0;

                // Auto-subdivide if interval is larger than the visible frame (e.g. zoomed-in LiDAR/drone views)
                if (maxSpan > 0 && maxSpan / step < 1.5)
                    step = PickNiceGridStep(maxSpan, 4);

                // Safety cap: prevent UI freeze if user types a tiny interval on a huge extent
                while (maxSpan / step > 18.0) step *= 2.0;

                int decimals = step < 0.005 ? 4 : (step < 0.05 ? 3 : 2);

                double startLon = Math.Ceiling(lonMin / step) * step;
                for (double lon = startLon; lon <= lonMax + 1e-9; lon += step)
                {
                    double xPx = ((lon - lonMin) / Math.Max(1e-9, lonMax - lonMin)) * w;
                    if (xPx > 2 && xPx < w - 2)
                        AddGridVertical(gridCanvas, model, xPx, h, FormatLon(lon, model.Language, decimals), lineBrush, labelBrush, labelBg, dash);
                }
                double startLat = Math.Ceiling(latMin / step) * step;
                for (double lat = startLat; lat <= latMax + 1e-9; lat += step)
                {
                    double yPx = ((latMax - lat) / Math.Max(1e-9, latMax - latMin)) * h;
                    if (yPx > 2 && yPx < h - 2)
                        AddGridHorizontal(gridCanvas, model, yPx, w, FormatLat(lat, model.Language, decimals), lineBrush, labelBrush, labelBg, dash);
                }
                return gridCanvas;
            }
            else if (model.GridStyle == MapGridStyle.MetricGrid)
            {
                double xMin = cx - halfW, xMax = cx + halfW;
                double yMin = cy - halfH, yMax = cy + halfH;
                double maxSpan = Math.Max(xMax - xMin, yMax - yMin);
                double step = model.GridInterval > 0 ? model.GridInterval : 1000.0;

                if (maxSpan > 0 && maxSpan / step < 1.5)
                    step = PickNiceGridStep(maxSpan, 4);

                while (maxSpan / step > 18.0) step *= 2.0;

                string mUnit = model.Language == LayoutLanguage.Hindi ? "मी" : "m";
                double startX = Math.Ceiling(xMin / step) * step;
                for (double wx = startX; wx <= xMax + 1e-6; wx += step)
                {
                    double xPx = ((wx - xMin) / Math.Max(1e-6, xMax - xMin)) * w;
                    if (xPx > 2 && xPx < w - 2)
                        AddGridVertical(gridCanvas, model, xPx, h, $"{wx:0.##}{mUnit}", lineBrush, labelBrush, labelBg, null);
                }
                double startY = Math.Ceiling(yMin / step) * step;
                for (double wy = startY; wy <= yMax + 1e-6; wy += step)
                {
                    double yPx = ((yMax - wy) / Math.Max(1e-6, yMax - yMin)) * h;
                    if (yPx > 2 && yPx < h - 2)
                        AddGridHorizontal(gridCanvas, model, yPx, w, $"{wy:0.##}{mUnit}", lineBrush, labelBrush, labelBg, null);
                }
                return gridCanvas;
            }

            for (int i = 1; i < divisions; i++)
            {
                double frac = (double)i / divisions;
                double wx = (cx - halfW) + (2 * halfW * frac);
                double wy = (cy + halfH) - (2 * halfH * frac);
                string mUnit = model.Language == LayoutLanguage.Hindi ? "मी" : "m";
                string xLabel = model.GridStyle == MapGridStyle.Graticule ? FormatLon(MercatorToLon(wx), model.Language) : $"{wx:0}{mUnit}";
                string yLabel = model.GridStyle == MapGridStyle.Graticule ? FormatLat(MercatorToLat(wy), model.Language) : $"{wy:0}{mUnit}";

                AddGridVertical(gridCanvas, model, w * frac, h, xLabel, lineBrush, labelBrush, labelBg, dash);
                AddGridHorizontal(gridCanvas, model, h * frac, w, yLabel, lineBrush, labelBrush, labelBg, dash);
            }

            return gridCanvas;
        }

        private static double PickNiceGridStep(double span, int targetLines)
        {
            if (span <= 0 || targetLines <= 0) return 1.0;
            double raw = span / targetLines;
            double mag = Math.Pow(10.0, Math.Floor(Math.Log10(raw)));
            double norm = raw / mag;
            double nice = norm < 1.5 ? 1.0 : (norm < 3.5 ? 2.0 : (norm < 7.5 ? 5.0 : 10.0));
            return Math.Max(1e-5, nice * mag);
        }

        private static void AddGridVertical(Canvas canvas, LayoutElementModel model, double xPx, double h, string label, Brush lineBrush, Brush labelBrush, Brush labelBg, DoubleCollection? dash)
        {
            if (model.ShowGridLines)
                canvas.Children.Add(new Line { X1 = xPx, Y1 = 0, X2 = xPx, Y2 = h, Stroke = lineBrush, StrokeThickness = 0.7, StrokeDashArray = dash });
            if (!model.ShowGridLabels) return;

            bool isOutside = model.GridLabelPosition == GridLabelPosition.Outside;
            bool isVertical = model.GridLabelOrientation is GridLabelOrientation.Vertical or GridLabelOrientation.VerticalTopBottom;

            if (model.GridLabelTop)
            {
                AddTick(canvas, xPx, 0, xPx, isOutside ? -3.5 : 3.5, labelBrush);
                AddEdgeLabel(canvas, model, label, labelBrush, labelBg, xPx, isOutside ? -5.0 : 5.0, isHorizontalEdge: true, isStartEdge: true, isOutside, isVertical);
            }
            if (model.GridLabelBottom)
            {
                AddTick(canvas, xPx, h, xPx, isOutside ? h + 3.5 : h - 3.5, labelBrush);
                AddEdgeLabel(canvas, model, label, labelBrush, labelBg, xPx, isOutside ? h + 5.0 : h - 5.0, isHorizontalEdge: true, isStartEdge: false, isOutside, isVertical);
            }
        }

        private static void AddGridHorizontal(Canvas canvas, LayoutElementModel model, double yPx, double w, string label, Brush lineBrush, Brush labelBrush, Brush labelBg, DoubleCollection? dash)
        {
            if (model.ShowGridLines)
                canvas.Children.Add(new Line { X1 = 0, Y1 = yPx, X2 = w, Y2 = yPx, Stroke = lineBrush, StrokeThickness = 0.7, StrokeDashArray = dash });
            if (!model.ShowGridLabels) return;

            bool isOutside = model.GridLabelPosition == GridLabelPosition.Outside;
            bool isVertical = model.GridLabelOrientation is GridLabelOrientation.Vertical or GridLabelOrientation.VerticalLeftRight;

            if (model.GridLabelLeft)
            {
                AddTick(canvas, 0, yPx, isOutside ? -3.5 : 3.5, yPx, labelBrush);
                AddEdgeLabel(canvas, model, label, labelBrush, labelBg, isOutside ? -5.0 : 5.0, yPx, isHorizontalEdge: false, isStartEdge: true, isOutside, isVertical);
            }
            if (model.GridLabelRight)
            {
                AddTick(canvas, w, yPx, isOutside ? w + 3.5 : w - 3.5, yPx, labelBrush);
                AddEdgeLabel(canvas, model, label, labelBrush, labelBg, isOutside ? w + 5.0 : w - 5.0, yPx, isHorizontalEdge: false, isStartEdge: false, isOutside, isVertical);
            }
        }

        private static void AddTick(Canvas canvas, double x1, double y1, double x2, double y2, Brush stroke)
        {
            canvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = stroke, StrokeThickness = 0.8 });
        }

        private static void AddEdgeLabel(
            Canvas canvas, LayoutElementModel model, string text, Brush foreground, Brush background,
            double anchorX, double anchorY,
            bool isHorizontalEdge, bool isStartEdge, bool isOutside, bool isVertical)
        {
            var lbl = new TextBlock
            {
                Text = text,
                FontFamily = ParseFontFamily(model.FontFamilyName),
                FontSize = model.GridFontSize,
                FontWeight = model.IsBold ? FontWeights.Bold : FontWeights.Normal,
                FontStyle = model.IsItalic ? FontStyles.Italic : FontStyles.Normal,
                Foreground = foreground,
                Background = background,
                Padding = new Thickness(2, 0, 2, 0)
            };
            lbl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double lw = lbl.DesiredSize.Width;
            double lh = lbl.DesiredSize.Height;

            if (isVertical)
            {
                lbl.RenderTransformOrigin = new Point(0.5, 0.5);
                lbl.RenderTransform = new RotateTransform(-90);
            }

            double left, top;
            if (isHorizontalEdge)
            {
                // Top or Bottom edge: anchorX is xPx, anchorY is edge offset
                left = anchorX - lw * 0.5;
                double spanHalf = (isVertical ? lw : lh) * 0.5;
                bool placeAbove = isStartEdge ? isOutside : !isOutside;
                double centerY = placeAbove ? anchorY - spanHalf : anchorY + spanHalf;
                top = centerY - lh * 0.5;
            }
            else
            {
                // Left or Right edge: anchorX is edge offset, anchorY is yPx
                top = anchorY - lh * 0.5;
                double spanHalf = (isVertical ? lh : lw) * 0.5;
                bool placeLeft = isStartEdge ? isOutside : !isOutside;
                double centerX = placeLeft ? anchorX - spanHalf : anchorX + spanHalf;
                left = centerX - lw * 0.5;
            }

            Canvas.SetLeft(lbl, left);
            Canvas.SetTop(lbl, top);
            canvas.Children.Add(lbl);
        }
    }
}
