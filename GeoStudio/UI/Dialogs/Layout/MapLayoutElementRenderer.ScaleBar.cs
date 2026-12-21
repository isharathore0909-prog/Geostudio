using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GeoStudio.UI.Dialogs.Layout
{
    internal static partial class MapLayoutElementRenderer
    {
        public static FrameworkElement BuildScaleBarVisual(LayoutElementModel model, double? mapResolution)
        {
            var fgBrush = ParseBrush(model.ForegroundHex, Color.FromRgb(15, 23, 42));
            double labelFontSize = Math.Clamp(model.FontSize, 6.0, 20.0);
            double barH = Math.Clamp(model.ScaleBarBarHeight, 2.0, 18.0);

            if (model.ScaleBarStyle == ScaleBarStyle.Circular)
                return WrapScaleBarBorder(model, BuildCircularScaleVisual(model, mapResolution, fgBrush, labelFontSize));
            if (model.ScaleBarStyle == ScaleBarStyle.Vertical)
                return WrapScaleBarBorder(model, BuildVerticalScaleVisual(model, mapResolution, fgBrush, barH, labelFontSize));

            double barWidthPx = Math.Max(60, model.WidthMm * MmToPx - 36);
            var (nicePerDiv, actualBarPx, totalDivisions, zeroIndex, subdivBeforeZero, subdivisions) =
                ComputeScaleMetrics(model, barWidthPx, mapResolution);
            double divPx = actualBarPx / totalDivisions;
            bool labelsAbove = model.ScaleBarLabelPosition == ScaleBarLabelPosition.Above;

            var barCanvas = BuildScaleBarGraphic(model.ScaleBarStyle, actualBarPx, barH, totalDivisions, zeroIndex, subdivisions, divPx, fgBrush, labelsAbove);
            var labelCanvas = BuildScaleBarLabels(model, actualBarPx, divPx, totalDivisions, zeroIndex, subdivBeforeZero, nicePerDiv, labelFontSize, fgBrush);

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

            if (model.ScaleBarUnitPosition == ScaleBarUnitPosition.AboveCenter)
                stack.Children.Add(MakeCaptionText(GetUnitDisplayName(model.ScaleBarUnits, model.Language), Math.Max(7.0, labelFontSize - 0.5), FontWeights.SemiBold, fgBrush, 1.0, new Thickness(0, 0, 0, 2)));

            if (labelsAbove)
            {
                labelCanvas.Margin = new Thickness(0, 0, 0, 2);
                stack.Children.Add(labelCanvas);
                stack.Children.Add(barCanvas);
            }
            else
            {
                stack.Children.Add(barCanvas);
                labelCanvas.Margin = new Thickness(0, 2, 0, 0);
                stack.Children.Add(labelCanvas);
            }

            if (model.ScaleBarUnitPosition == ScaleBarUnitPosition.BelowCenter)
                stack.Children.Add(MakeCaptionText(GetUnitDisplayName(model.ScaleBarUnits, model.Language), Math.Max(7.0, labelFontSize - 0.5), FontWeights.SemiBold, fgBrush, 1.0, new Thickness(0, 1, 0, 0)));

            if (model.ShowScaleBarRatio)
            {
                double denom = ComputeScaleDenominator(mapResolution);
                string autoTxt = model.Language == LayoutLanguage.Hindi ? "पैमाना: स्वतः" : "Scale: Auto";
                stack.Children.Add(MakeCaptionText(denom > 0 ? $"1 : {denom:N0}" : autoTxt, Math.Max(6.5, labelFontSize - 1.0), FontWeights.Normal, fgBrush, 0.85, new Thickness(0, 1, 0, 0)));
            }

            return WrapScaleBarBorder(model, stack);
        }

        private static Border WrapScaleBarBorder(LayoutElementModel model, FrameworkElement child) => new()
        {
            Background = ParseBrush(model.BackgroundHex, Colors.Transparent),
            BorderBrush = ParseBrush(model.BorderHex, Colors.Transparent),
            BorderThickness = new Thickness(model.BorderThickness),
            Padding = new Thickness(10, 4, 16, 4),
            Child = child
        };

        private static (double NicePerDiv, double ActualPx, int TotalDivs, int ZeroIdx, bool SubdivBeforeZero, int Subdivs)
            ComputeScaleMetrics(LayoutElementModel model, double availablePx, double? mapResolution)
        {
            double maxDisplayVal = ConvertMetersToUnit(availablePx * (mapResolution ?? 100.0), model.ScaleBarUnits);
            int divisions = Math.Clamp(model.ScaleBarDivisions, 1, 10);
            int subdivisions = Math.Clamp(model.ScaleBarSubdivisions, 0, 10);
            bool subdivBeforeZero = model.ScaleBarSubdivisionsBeforeZero && subdivisions > 1;
            int totalDivisions = divisions + (subdivBeforeZero ? 1 : 0);
            int zeroIndex = subdivBeforeZero ? 1 : 0;

            double nicePerDiv = NiceRound(Math.Max(0.001, maxDisplayVal / totalDivisions));
            if (nicePerDiv * totalDivisions > maxDisplayVal * 1.15) nicePerDiv = NiceStepDown(nicePerDiv);

            double actualPx = Math.Clamp(availablePx * (nicePerDiv * totalDivisions / Math.Max(0.0001, maxDisplayVal)), 40, availablePx);
            return (nicePerDiv, actualPx, totalDivisions, zeroIndex, subdivBeforeZero, subdivisions);
        }

        private static Canvas BuildScaleBarGraphic(
            ScaleBarStyle style, double width, double height, int totalDivisions,
            int zeroIndex, int subdivisions, double divPx, Brush fgBrush, bool labelsAbove)
        {
            var canvas = new Canvas { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Left };
            bool hasSubdiv = subdivisions > 1;
            double subPx = hasSubdiv ? divPx / subdivisions : 0;

            switch (style)
            {
                case ScaleBarStyle.Alternating:
                case ScaleBarStyle.Hatching:
                case ScaleBarStyle.Multicolor:
                    Brush altBrush = style == ScaleBarStyle.Hatching ? BuildHatchBrush(fgBrush) : fgBrush;
                    for (int d = 0; d < totalDivisions; d++)
                    {
                        if (d == 0 && hasSubdiv)
                            for (int s = 0; s < subdivisions; s++)
                                AddRect(canvas, s * subPx, 0, subPx + 0.3, height, style == ScaleBarStyle.Multicolor ? GetMulticolorBrush(s) : (s % 2 == 0 ? altBrush : Brushes.White), fgBrush, 0.6);
                        else
                        {
                            Brush fill = style == ScaleBarStyle.Multicolor
                                ? GetMulticolorBrush(d)
                                : (((d - zeroIndex) & 1) == 0 ? altBrush : Brushes.White);
                            AddRect(canvas, d * divPx, 0, divPx + 0.3, height, fill, fgBrush, 0.8);
                        }
                    }
                    break;

                case ScaleBarStyle.SingleBar:
                    AddRect(canvas, 0, 0, width, height, fgBrush, fgBrush, 0.8);
                    for (int d = 1; d < totalDivisions; d++)
                        AddLine(canvas, d * divPx, 0, d * divPx, height * 0.45, Brushes.White, 0.9);
                    break;

                case ScaleBarStyle.Double:
                    double rowH = Math.Max(2.5, height / 2.0);
                    for (int d = 0; d < totalDivisions; d++)
                    {
                        if (d == 0 && hasSubdiv)
                            for (int s = 0; s < subdivisions; s++)
                            {
                                bool topDark = s % 2 == 0;
                                AddRect(canvas, s * subPx, 0, subPx + 0.3, rowH, topDark ? fgBrush : Brushes.White, fgBrush, 0.55);
                                AddRect(canvas, s * subPx, rowH, subPx + 0.3, rowH, !topDark ? fgBrush : Brushes.White, fgBrush, 0.55);
                            }
                        else
                        {
                            bool topDark = ((d - zeroIndex) & 1) == 0;
                            AddRect(canvas, d * divPx, 0, divPx + 0.3, rowH, topDark ? fgBrush : Brushes.White, fgBrush, 0.75);
                            AddRect(canvas, d * divPx, rowH, divPx + 0.3, rowH, !topDark ? fgBrush : Brushes.White, fgBrush, 0.75);
                        }
                    }
                    break;

                case ScaleBarStyle.SubdividedBar:
                    int subCount = Math.Max(4, subdivisions);
                    double sPx = divPx / subCount;
                    for (int s = 0; s < subCount; s++)
                        AddRect(canvas, s * sPx, 0, sPx + 0.3, height, (s % 2 == 0) ? fgBrush : Brushes.White, fgBrush, 0.65);
                    for (int d = 1; d < totalDivisions; d++)
                        AddRect(canvas, d * divPx, 0, divPx + 0.3, height, ((d - zeroIndex) & 1) == 0 ? fgBrush : Brushes.White, fgBrush, 0.8);
                    break;

                case ScaleBarStyle.GraduatedBar:
                    for (int d = 0; d < totalDivisions; d++)
                    {
                        var gFill = fgBrush.Clone();
                        gFill.Opacity = 0.25 + 0.75 * ((double)(d + 1) / totalDivisions);
                        AddRect(canvas, d * divPx, 0, divPx + 0.3, height, gFill, fgBrush, 0.8);
                    }
                    break;

                case ScaleBarStyle.Gradient:
                    AddRect(canvas, 0, 0, width, height, BuildGradientBrush(fgBrush), fgBrush, 0.9);
                    for (int d = 1; d < totalDivisions; d++)
                        AddLine(canvas, d * divPx, 0, d * divPx, height, fgBrush, 0.75);
                    break;

                case ScaleBarStyle.Hollow:
                    AddRect(canvas, 0, 0, width, height, Brushes.White, fgBrush, 1.0);
                    for (int d = 1; d < totalDivisions; d++)
                        AddLine(canvas, d * divPx, 0, d * divPx, height, fgBrush, 0.9);
                    if (hasSubdiv)
                    {
                        double y1 = labelsAbove ? 0 : height * 0.45, y2 = labelsAbove ? height * 0.55 : height;
                        for (int s = 1; s < subdivisions; s++) AddLine(canvas, s * subPx, y1, s * subPx, y2, fgBrush, 0.75);
                    }
                    break;

                default:
                    DrawLineStyleGraphic(canvas, style, width, height, totalDivisions, subdivisions, divPx, fgBrush, labelsAbove);
                    break;
            }

            return canvas;
        }

        private static Canvas BuildScaleBarLabels(
            LayoutElementModel model, double actualBarPx, double divPx, int totalDivisions,
            int zeroIndex, bool subdivBeforeZero, double nicePerDiv, double fontSize, Brush fgBrush)
        {
            var canvas = new Canvas { Width = actualBarPx, Height = fontSize * 1.45, HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = false };
            for (int i = 0; i <= totalDivisions; i++)
            {
                if (!ShouldLabelDivision(i, totalDivisions, zeroIndex, model.ScaleBarLabelFrequency)) continue;

                double val = subdivBeforeZero ? Math.Abs(i - 1) * nicePerDiv : i * nicePerDiv;
                bool isLastWithUnit = i == totalDivisions && model.ScaleBarUnitPosition == ScaleBarUnitPosition.AfterLastLabel;
                string numText = $"{val:0.##}";
                string unitShort = GetUnitShortName(model.ScaleBarUnits, model.Language);
                var tb = new TextBlock
                {
                    Text = isLastWithUnit ? $"{numText} {unitShort}" : numText,
                    FontSize = fontSize,
                    FontWeight = isLastWithUnit ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = fgBrush
                };
                tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

                double x = i * divPx;
                double left;
                if (i == 0)
                {
                    left = Math.Max(-4, x - tb.DesiredSize.Width / 2.0);
                }
                else if (isLastWithUnit)
                {
                    var numMeasure = new TextBlock { Text = numText, FontSize = fontSize, FontWeight = FontWeights.SemiBold };
                    numMeasure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    left = x - numMeasure.DesiredSize.Width / 2.0;
                }
                else
                {
                    left = x - tb.DesiredSize.Width / 2.0;
                }
                Canvas.SetLeft(tb, left);
                Canvas.SetTop(tb, 0);
                canvas.Children.Add(tb);
            }
            return canvas;
        }

        private static void AddRect(Canvas canvas, double x, double y, double w, double h, Brush fill, Brush stroke, double strokeThickness)
        {
            var r = new Rectangle { Width = w, Height = h, Fill = fill, Stroke = stroke, StrokeThickness = strokeThickness };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            canvas.Children.Add(r);
        }

        private static void AddLine(Canvas canvas, double x1, double y1, double x2, double y2, Brush stroke, double thickness) =>
            canvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = stroke, StrokeThickness = thickness });

        private static TextBlock MakeCaptionText(string text, double fontSize, FontWeight weight, Brush fg, double opacity, Thickness margin) =>
            new() { Text = text, FontSize = fontSize, FontWeight = weight, Foreground = fg, Opacity = opacity, HorizontalAlignment = HorizontalAlignment.Center, Margin = margin };

        private static bool ShouldLabelDivision(int index, int totalDivisions, int zeroIndex, ScaleBarLabelFrequency freq) => freq switch
        {
            ScaleBarLabelFrequency.EndsOnly => index == 0 || index == totalDivisions || index == zeroIndex,
            ScaleBarLabelFrequency.EndsAndMidpoint => index == 0 || index == totalDivisions || index == zeroIndex ||
                                                      index == zeroIndex + (totalDivisions - zeroIndex) / 2,
            _ => true
        };

        private static double ConvertMetersToUnit(double meters, string unit) => unit switch
        {
            "km" => meters / 1000.0,
            "mi" => meters / 1609.344,
            "ft" => meters / 0.3048,
            "yd" => meters / 0.9144,
            _ => meters
        };

        private static string GetUnitDisplayName(string unit, LayoutLanguage lang = LayoutLanguage.English) =>
            lang == LayoutLanguage.Hindi
                ? unit switch
                {
                    "km" => "किलोमीटर",
                    "mi" => "मील",
                    "ft" => "फीट",
                    "yd" => "गज",
                    _ => "मीटर"
                }
                : unit switch
                {
                    "km" => "Kilometers",
                    "mi" => "Miles",
                    "ft" => "Feet",
                    "yd" => "Yards",
                    _ => "Meters"
                };

        private static string GetUnitShortName(string unit, LayoutLanguage lang) =>
            lang == LayoutLanguage.Hindi
                ? unit switch
                {
                    "km" => "किमी",
                    "mi" => "मील",
                    "ft" => "फीट",
                    "yd" => "गज",
                    _ => "मी"
                }
                : unit;

        private static double NiceStepDown(double niceVal)
        {
            double exp = Math.Pow(10, Math.Floor(Math.Log10(niceVal)));
            double f = niceVal / exp;
            return (f > 7.5 ? 5.0 : f > 3.5 ? 2.0 : f > 1.5 ? 1.0 : 0.5) * exp;
        }
    }
}
