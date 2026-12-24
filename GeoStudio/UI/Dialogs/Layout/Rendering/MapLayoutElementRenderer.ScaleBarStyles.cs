using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GeoStudio.UI.Dialogs.Layout
{
    internal static partial class MapLayoutElementRenderer
    {
        private static void DrawLineStyleGraphic(
            Canvas canvas, ScaleBarStyle style, double width, double height,
            int totalDivisions, int subdivisions, double divPx, Brush fgBrush, bool labelsAbove)
        {
            double baseY = labelsAbove ? 0 : height, tickEndY = labelsAbove ? height : 0;
            double subEndY = labelsAbove ? height * 0.55 : height * 0.45;
            bool hasSubdiv = subdivisions > 1;
            double subPx = hasSubdiv ? divPx / subdivisions : 0;

            switch (style)
            {
                case ScaleBarStyle.SingleLine:
                    AddLine(canvas, 0, baseY, width, baseY, fgBrush, 1.4);
                    for (int d = 0; d <= totalDivisions; d++) AddLine(canvas, d * divPx, baseY, d * divPx, tickEndY, fgBrush, 1.1);
                    if (hasSubdiv)
                        for (int s = 1; s < subdivisions; s++) AddLine(canvas, s * subPx, baseY, s * subPx, subEndY, fgBrush, 0.85);
                    break;

                case ScaleBarStyle.GraduatedLine:
                    int gSub = Math.Max(4, subdivisions);
                    double gSubPx = divPx / gSub;
                    AddLine(canvas, 0, baseY, width, baseY, fgBrush, 1.4);
                    for (int d = 0; d < totalDivisions; d++)
                    {
                        AddLine(canvas, d * divPx, baseY, d * divPx, tickEndY, fgBrush, 1.2);
                        for (int s = 1; s < gSub; s++)
                            AddLine(canvas, d * divPx + s * gSubPx, baseY, d * divPx + s * gSubPx, subEndY, fgBrush, 0.75);
                    }
                    AddLine(canvas, width, baseY, width, tickEndY, fgBrush, 1.2);
                    break;

                case ScaleBarStyle.TickedLine:
                    AddLine(canvas, 0, height / 2.0, width, height / 2.0, fgBrush, 1.3);
                    for (int d = 0; d <= totalDivisions; d++) AddLine(canvas, d * divPx, 0, d * divPx, height, fgBrush, 1.1);
                    if (hasSubdiv)
                        for (int s = 1; s < subdivisions; s++) AddLine(canvas, s * subPx, height * 0.22, s * subPx, height * 0.78, fgBrush, 0.85);
                    break;

                case ScaleBarStyle.EndpointLine:
                    AddLine(canvas, 0, height / 2.0, width, height / 2.0, fgBrush, 1.4);
                    AddLine(canvas, 0, 0, 0, height, fgBrush, 1.5);
                    AddLine(canvas, width, 0, width, height, fgBrush, 1.5);
                    break;

                case ScaleBarStyle.RulerScale:
                    AddLine(canvas, 0, baseY, width, baseY, fgBrush, 1.4);
                    for (int d = 0; d < totalDivisions; d++)
                    {
                        AddLine(canvas, d * divPx, baseY, d * divPx, tickEndY, fgBrush, 1.2);
                        for (int s = 1; s < 5; s++)
                        {
                            double x = d * divPx + s * (divPx / 5.0);
                            double len = s == 2 || s == 3 ? height * 0.55 : height * 0.35;
                            AddLine(canvas, x, baseY, x, labelsAbove ? len : height - len, fgBrush, 0.7);
                        }
                    }
                    AddLine(canvas, width, baseY, width, tickEndY, fgBrush, 1.2);
                    break;

                case ScaleBarStyle.DoubleLine:
                    AddLine(canvas, 0, 0, width, 0, fgBrush, 1.2);
                    AddLine(canvas, 0, height, width, height, fgBrush, 1.2);
                    for (int d = 0; d <= totalDivisions; d++) AddLine(canvas, d * divPx, 0, d * divPx, height, fgBrush, 1.0);
                    if (hasSubdiv)
                        for (int s = 1; s < subdivisions; s++) AddLine(canvas, s * subPx, height * 0.3, s * subPx, height, fgBrush, 0.75);
                    break;

                case ScaleBarStyle.SteppedLine:
                    AddLine(canvas, 0, 0, 0, height, fgBrush, 1.1);
                    for (int d = 0; d < totalDivisions; d++)
                    {
                        double x0 = d * divPx, x1 = (d + 1) * divPx, y = (d % 2 == 0) ? height : 0;
                        AddLine(canvas, x0, y, x1, y, fgBrush, 1.4);
                        if (d < totalDivisions - 1) AddLine(canvas, x1, 0, x1, height, fgBrush, 1.1);
                    }
                    AddLine(canvas, width, 0, width, height, fgBrush, 1.1);
                    if (hasSubdiv)
                        for (int s = 1; s < subdivisions; s++) AddLine(canvas, s * subPx, height, s * subPx, height * 0.6, fgBrush, 0.85);
                    break;
            }
        }

        private static Brush BuildHatchBrush(Brush fgBrush) => new DrawingBrush
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 5, 5),
            ViewportUnits = BrushMappingMode.Absolute,
            Drawing = new GeometryDrawing
            {
                Pen = new Pen(fgBrush, 1.1),
                Geometry = Geometry.Parse("M 0,5 L 5,0 M -2,2 L 2,-2 M 3,7 L 7,3")
            }
        };

        private static Brush BuildGradientBrush(Brush fgBrush)
        {
            Color c = fgBrush is SolidColorBrush sb ? sb.Color : Color.FromRgb(15, 23, 42);
            return new LinearGradientBrush(c, Color.FromArgb(30, c.R, c.G, c.B), new Point(0, 0), new Point(1, 0));
        }

        private static Brush GetMulticolorBrush(int index)
        {
            Color[] palette =
            {
                Color.FromRgb(15, 23, 42),
                Color.FromRgb(2, 132, 199),
                Color.FromRgb(13, 148, 136),
                Color.FromRgb(217, 119, 6),
                Color.FromRgb(220, 38, 38),
                Color.FromRgb(99, 102, 241)
            };
            return new SolidColorBrush(palette[Math.Abs(index) % palette.Length]);
        }

        private static FrameworkElement BuildCircularScaleVisual(LayoutElementModel model, double? mapResolution, Brush fgBrush, double fontSize)
        {
            double size = Math.Clamp(Math.Min(model.WidthMm, model.HeightMm) * MmToPx - 14, 56, 150);
            var (nicePerDiv, _, totalDivisions, zeroIndex, subdivBeforeZero, _) = ComputeScaleMetrics(model, size, mapResolution);
            double cx = size / 2.0, cy = size / 2.0, rOuter = size * 0.36, rInner = rOuter - 5.0;

            var canvas = new Canvas { Width = size, Height = size };
            var ring = new Ellipse { Width = rOuter * 2, Height = rOuter * 2, Stroke = fgBrush, StrokeThickness = 1.4 };
            Canvas.SetLeft(ring, cx - rOuter);
            Canvas.SetTop(ring, cy - rOuter);
            canvas.Children.Add(ring);

            for (int i = 0; i < totalDivisions; i++)
            {
                double angle = (-90.0 + (270.0 * i / Math.Max(1, totalDivisions - 1))) * Math.PI / 180.0;
                AddLine(canvas, cx + rInner * Math.Cos(angle), cy + rInner * Math.Sin(angle),
                    cx + rOuter * Math.Cos(angle), cy + rOuter * Math.Sin(angle), fgBrush, 1.3);

                if (ShouldLabelDivision(i, totalDivisions - 1, zeroIndex, model.ScaleBarLabelFrequency))
                {
                    double val = subdivBeforeZero ? Math.Abs(i - 1) * nicePerDiv : i * nicePerDiv;
                    var tb = new TextBlock { Text = $"{val:0.##}", FontSize = Math.Max(6.5, fontSize - 1), Foreground = fgBrush };
                    tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    double lr = rOuter + 7.5;
                    Canvas.SetLeft(tb, cx + lr * Math.Cos(angle) - tb.DesiredSize.Width / 2.0);
                    Canvas.SetTop(tb, cy + lr * Math.Sin(angle) - tb.DesiredSize.Height / 2.0);
                    canvas.Children.Add(tb);
                }
            }

            var centerLbl = new TextBlock { Text = model.ScaleBarUnits, FontSize = Math.Max(7.0, fontSize), FontWeight = FontWeights.SemiBold, Foreground = fgBrush };
            centerLbl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(centerLbl, cx - centerLbl.DesiredSize.Width / 2.0);
            Canvas.SetTop(centerLbl, cy - centerLbl.DesiredSize.Height / 2.0);
            canvas.Children.Add(centerLbl);
            return canvas;
        }

        private static FrameworkElement BuildVerticalScaleVisual(LayoutElementModel model, double? mapResolution, Brush fgBrush, double barW, double fontSize)
        {
            double barHeightPx = Math.Clamp(model.HeightMm * MmToPx - 24, 48, 220);
            var (nicePerDiv, actualH, totalDivisions, zeroIndex, subdivBeforeZero, _) = ComputeScaleMetrics(model, barHeightPx, mapResolution);
            double divPx = actualH / totalDivisions;

            var canvas = new Canvas { Width = Math.Max(36, barW + 34), Height = actualH + 14 };
            for (int d = 0; d < totalDivisions; d++)
            {
                bool isDark = ((d - zeroIndex) & 1) == 0;
                double yTop = actualH - (d + 1) * divPx + 7;
                AddRect(canvas, 0, yTop, barW, divPx + 0.3, isDark ? fgBrush : Brushes.White, fgBrush, 0.8);
            }

            for (int i = 0; i <= totalDivisions; i++)
            {
                if (!ShouldLabelDivision(i, totalDivisions, zeroIndex, model.ScaleBarLabelFrequency)) continue;
                double val = subdivBeforeZero ? Math.Abs(i - 1) * nicePerDiv : i * nicePerDiv;
                string txt = i == totalDivisions ? $"{val:0.##} {model.ScaleBarUnits}" : $"{val:0.##}";
                var tb = new TextBlock { Text = txt, FontSize = fontSize, Foreground = fgBrush };
                tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double y = actualH - i * divPx + 7;
                Canvas.SetLeft(tb, barW + 4);
                Canvas.SetTop(tb, y - tb.DesiredSize.Height / 2.0);
                canvas.Children.Add(tb);
            }

            return canvas;
        }
    }
}
