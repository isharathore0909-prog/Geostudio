using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class SarScatterPlotWindow
    {
        private void RenderPlot()
        {
            OverlayCanvas.Children.Clear();
            if (!_hasData || !TryGetPlotRect(out double plotL, out double plotT, out double plotW, out double plotH))
            {
                ScatterBitmapImage.Source = null;
                return;
            }

            int bmpW = Math.Max(1, (int)Math.Round(plotW));
            int bmpH = Math.Max(1, (int)Math.Round(plotH));
            double xr = Math.Max(1e-12, _viewXMax - _viewXMin);
            double yr = Math.Max(1e-12, _viewYMax - _viewYMin);

            if (ChkGrid.IsChecked == true)
                DrawGridAndTicks(plotL, plotT, plotW, plotH, xr, yr);
            else
                DrawAxesOnly(plotL, plotT, plotW, plotH, xr, yr);

            var counts = new int[bmpW, bmpH];
            int maxCount = 0;

            for (int i = 0; i < _xVals.Length; i++)
            {
                double x = _xVals[i];
                double y = _yVals[i];
                if (x < _viewXMin || x > _viewXMax || y < _viewYMin || y > _viewYMax) continue;

                int px = (int)((x - _viewXMin) / xr * (bmpW - 1));
                int py = (int)((1.0 - (y - _viewYMin) / yr) * (bmpH - 1));
                if (px < 0 || px >= bmpW || py < 0 || py >= bmpH) continue;

                int c = ++counts[px, py];
                if (c > maxCount) maxCount = c;
            }

            _densityGrid = counts;
            _gridW = bmpW;
            _gridH = bmpH;

            string cmap = (CmbColormap.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "viridis";
            int[] pixels = RasterizeDensityBitmap(counts, bmpW, bmpH, maxCount, cmap);

            var wb = new WriteableBitmap(bmpW, bmpH, 96, 96, PixelFormats.Bgra32, null);
            wb.WritePixels(new Int32Rect(0, 0, bmpW, bmpH), pixels, bmpW * 4, 0);
            ScatterBitmapImage.Source = wb;
            ScatterBitmapImage.Margin = new Thickness(plotL, plotT, 0, 0);

            if (ChkIdentity.IsChecked == true)
            {
                DrawClippedLine(_viewXMin, _viewXMin, _viewXMax, _viewXMax, plotL, plotT, plotW, plotH,
                    Color.FromRgb(100, 116, 139), 1.4, new DoubleCollection { 5, 4 });
            }

            if (ChkRegression.IsChecked == true)
            {
                DrawClippedLine(_viewXMin, _slope * _viewXMin + _intercept, _viewXMax, _slope * _viewXMax + _intercept,
                    plotL, plotT, plotW, plotH, Color.FromRgb(220, 38, 38), 2.0, null);
            }

            var borderRect = new Rectangle
            {
                Width = plotW,
                Height = plotH,
                Stroke = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                StrokeThickness = 1
            };
            Canvas.SetLeft(borderRect, plotL);
            Canvas.SetTop(borderRect, plotT);
            OverlayCanvas.Children.Add(borderRect);

            if (cmap != "solid")
                DrawColorbar(plotL + plotW + 14, plotT, 14, plotH, cmap, maxCount);

            DrawAxisTitles(plotL, plotT, plotW, plotH);
        }

        private static int[] RasterizeDensityBitmap(int[,] counts, int bmpW, int bmpH, int maxCount, string cmap)
        {
            int[] pixels = new int[bmpW * bmpH];
            double logMax = maxCount > 1 ? Math.Log(1.0 + maxCount) : 1.0;

            for (int y = 0; y < bmpH; y++)
            {
                for (int x = 0; x < bmpW; x++)
                {
                    int c = counts[x, y];
                    if (c == 0) continue;

                    double t = maxCount > 1 ? Math.Log(1.0 + c) / logMax : 0.65;
                    int bgra = SampleColormap(cmap, t);

                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = y + dy;
                        if (ny < 0 || ny >= bmpH) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx;
                            if (nx < 0 || nx >= bmpW) continue;
                            if (counts[nx, ny] <= c)
                                pixels[ny * bmpW + nx] = bgra;
                        }
                    }
                }
            }
            return pixels;
        }

        private void DrawAxisTitles(double plotL, double plotT, double plotW, double plotH)
        {
            var titleBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            var xTitle = new TextBlock { Text = _xLabel, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = titleBrush };
            xTitle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(xTitle, plotL + (plotW - xTitle.DesiredSize.Width) * 0.5);
            Canvas.SetTop(xTitle, plotT + plotH + 24);
            OverlayCanvas.Children.Add(xTitle);

            var yTitle = new TextBlock
            {
                Text = _yLabel,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = titleBrush,
                RenderTransform = new RotateTransform(-90)
            };
            yTitle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(yTitle, 14);
            Canvas.SetTop(yTitle, plotT + (plotH + yTitle.DesiredSize.Width) * 0.5);
            OverlayCanvas.Children.Add(yTitle);
        }

        private void DrawGridAndTicks(double plotL, double plotT, double plotW, double plotH, double xr, double yr)
        {
            var gridBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            var labelBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105));
            int xTicks = Math.Max(3, Math.Min(8, (int)(plotW / 110)));
            int yTicks = Math.Max(3, Math.Min(7, (int)(plotH / 75)));

            for (int i = 0; i <= xTicks; i++)
            {
                double frac = (double)i / xTicks;
                double px = plotL + frac * plotW;
                if (i > 0 && i < xTicks)
                {
                    OverlayCanvas.Children.Add(new Line { X1 = px, Y1 = plotT, X2 = px, Y2 = plotT + plotH, Stroke = gridBrush, StrokeThickness = 1 });
                }
                AddTickLabel(FormatTick(_viewXMin + frac * xr, xr), labelBrush, px, plotT + plotH + 5, centerX: true);
            }

            for (int i = 0; i <= yTicks; i++)
            {
                double frac = (double)i / yTicks;
                double py = plotT + (1.0 - frac) * plotH;
                if (i > 0 && i < yTicks)
                {
                    OverlayCanvas.Children.Add(new Line { X1 = plotL, Y1 = py, X2 = plotL + plotW, Y2 = py, Stroke = gridBrush, StrokeThickness = 1 });
                }
                AddTickLabel(FormatTick(_viewYMin + frac * yr, yr), labelBrush, plotL - 7, py, rightAlignX: true, centerY: true);
            }
        }

        private void DrawAxesOnly(double plotL, double plotT, double plotW, double plotH, double xr, double yr)
        {
            var labelBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105));
            AddTickLabel(FormatTick(_viewXMin, xr), labelBrush, plotL, plotT + plotH + 5);
            AddTickLabel(FormatTick(_viewXMax, xr), labelBrush, plotL + plotW, plotT + plotH + 5, rightAlignX: true);
            AddTickLabel(FormatTick(_viewYMin, yr), labelBrush, plotL - 7, plotT + plotH, rightAlignX: true, centerY: true);
            AddTickLabel(FormatTick(_viewYMax, yr), labelBrush, plotL - 7, plotT, rightAlignX: true, centerY: true);
        }

        private void AddTickLabel(string text, Brush brush, double x, double y, bool centerX = false, bool rightAlignX = false, bool centerY = false)
        {
            var lbl = new TextBlock { Text = text, FontSize = 10.5, Foreground = brush };
            lbl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double left = centerX ? x - lbl.DesiredSize.Width * 0.5 : (rightAlignX ? x - lbl.DesiredSize.Width : x);
            double top = centerY ? y - lbl.DesiredSize.Height * 0.5 : y;
            Canvas.SetLeft(lbl, left);
            Canvas.SetTop(lbl, top);
            OverlayCanvas.Children.Add(lbl);
        }

        private void DrawClippedLine(
            double x0, double y0, double x1, double y1,
            double plotL, double plotT, double plotW, double plotH,
            Color color, double thickness, DoubleCollection? dashArray)
        {
            double dx = x1 - x0, dy = y1 - y0;
            double t0 = 0.0, t1 = 1.0;

            bool Clip(double p, double q)
            {
                if (Math.Abs(p) < 1e-15) return q >= 0;
                double r = q / p;
                if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
                else { if (r < t0) return false; if (r < t1) t1 = r; }
                return true;
            }

            if (!Clip(-dx, x0 - _viewXMin) || !Clip(dx, _viewXMax - x0) ||
                !Clip(-dy, y0 - _viewYMin) || !Clip(dy, _viewYMax - y0))
                return;

            double xr = _viewXMax - _viewXMin;
            double yr = _viewYMax - _viewYMin;
            var line = new Line
            {
                X1 = plotL + (x0 + t0 * dx - _viewXMin) / xr * plotW,
                Y1 = plotT + (1.0 - (y0 + t0 * dy - _viewYMin) / yr) * plotH,
                X2 = plotL + (x0 + t1 * dx - _viewXMin) / xr * plotW,
                Y2 = plotT + (1.0 - (y0 + t1 * dy - _viewYMin) / yr) * plotH,
                Stroke = new SolidColorBrush(color),
                StrokeThickness = thickness
            };
            if (dashArray != null) line.StrokeDashArray = dashArray;
            OverlayCanvas.Children.Add(line);
        }

        private void DrawColorbar(double left, double top, double width, double height, string cmap, int maxCount)
        {
            int steps = Math.Max(32, (int)height);
            int w = (int)width;
            int[] barPixels = new int[w * steps];
            for (int y = 0; y < steps; y++)
            {
                int bgra = SampleColormap(cmap, 1.0 - (double)y / (steps - 1));
                for (int x = 0; x < w; x++) barPixels[y * w + x] = bgra;
            }

            var wb = new WriteableBitmap(w, steps, 96, 96, PixelFormats.Bgra32, null);
            wb.WritePixels(new Int32Rect(0, 0, w, steps), barPixels, w * 4, 0);

            var img = new Image { Source = wb, Width = width, Height = height, Stretch = Stretch.Fill };
            Canvas.SetLeft(img, left);
            Canvas.SetTop(img, top);
            OverlayCanvas.Children.Add(img);

            var rect = new Rectangle { Width = width, Height = height, Stroke = new SolidColorBrush(Color.FromRgb(148, 163, 184)), StrokeThickness = 1 };
            Canvas.SetLeft(rect, left);
            Canvas.SetTop(rect, top);
            OverlayCanvas.Children.Add(rect);

            var labelBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105));
            AddTickLabel($"{maxCount}", labelBrush, left + width + 4, top - 2);
            AddTickLabel("1", labelBrush, left + width + 4, top + height - 12);
            AddTickLabel("Density", labelBrush, left - 4, top - 16);
        }

        private static string FormatTick(double val, double range)
        {
            if (range < 0.05) return val.ToString("F4", CultureInfo.InvariantCulture);
            if (range < 1.0) return val.ToString("F3", CultureInfo.InvariantCulture);
            if (range < 20.0) return val.ToString("F2", CultureInfo.InvariantCulture);
            return val.ToString("F1", CultureInfo.InvariantCulture);
        }

        private static int SampleColormap(string cmap, double t)
        {
            t = Math.Clamp(t, 0.0, 1.0);
            if (cmap == "solid") return (220 << 24) | (2 << 16) | (132 << 8) | 199;

            (byte r, byte g, byte b)[] stops = cmap switch
            {
                "plasma" => new[] { ((byte)13, (byte)8, (byte)135), ((byte)126, (byte)3, (byte)168), ((byte)204, (byte)71, (byte)120), ((byte)248, (byte)149, (byte)64), ((byte)240, (byte)249, (byte)33) },
                "turbo"  => new[] { ((byte)48, (byte)18, (byte)59), ((byte)40, (byte)188, (byte)235), ((byte)164, (byte)252, (byte)60), ((byte)251, (byte)126, (byte)33), ((byte)122, (byte)4, (byte)3) },
                _        => new[] { ((byte)68, (byte)1, (byte)84), ((byte)59, (byte)82, (byte)139), ((byte)33, (byte)145, (byte)140), ((byte)94, (byte)201, (byte)98), ((byte)253, (byte)231, (byte)37) }
            };

            double scaled = t * (stops.Length - 1);
            int idx = Math.Min(stops.Length - 2, (int)scaled);
            double frac = scaled - idx;
            byte r = (byte)(stops[idx].r + (stops[idx + 1].r - stops[idx].r) * frac);
            byte g = (byte)(stops[idx].g + (stops[idx + 1].g - stops[idx].g) * frac);
            byte b = (byte)(stops[idx].b + (stops[idx + 1].b - stops[idx].b) * frac);
            return (255 << 24) | (r << 16) | (g << 8) | b;
        }
    }
}
