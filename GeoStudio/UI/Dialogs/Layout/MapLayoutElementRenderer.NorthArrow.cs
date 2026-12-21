using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GeoStudio.UI.Dialogs.Layout
{
    internal static partial class MapLayoutElementRenderer
    {
        public static FrameworkElement BuildNorthArrowVisual(LayoutElementModel model)
        {
            var fg = ParseBrush(model.ForegroundHex, Color.FromRgb(15, 23, 42));
            var canvas = new Canvas { Width = 48, Height = 56 };
            string lblN = model.Language == LayoutLanguage.Hindi ? "उ" : "N";

            switch (model.NorthArrowStyle)
            {
                case NorthArrowStyle.Classic:
                    AddLabel(canvas, lblN, 24, 7, 11, FontWeights.Bold, fg);
                    AddPoly(canvas, fg, null, 0, (24, 15), (34, 51), (24, 42));
                    AddPoly(canvas, Brushes.White, fg, 1.3, (24, 15), (14, 51), (24, 42));
                    break;

                case NorthArrowStyle.Modern:
                    AddLabel(canvas, lblN, 24, 7, 11, FontWeights.Bold, fg);
                    AddPath(canvas, "M 24,15 L 37,51 L 24,41 L 11,51 Z", fg, null, 0);
                    break;

                case NorthArrowStyle.MinimalN:
                    AddLabel(canvas, lblN, 24, 7, 11, FontWeights.Bold, fg);
                    AddPath(canvas, "M 24,15 L 34,31 L 27,31 L 27,51 L 21,51 L 21,31 L 14,31 Z", fg, null, 0);
                    break;

                case NorthArrowStyle.ThinLine:
                    AddLabel(canvas, lblN, 24, 7, 10.5, FontWeights.SemiBold, fg);
                    AddLine(canvas, 24, 16, 24, 51, fg, 1.6);
                    AddPath(canvas, "M 16,27 L 24,16 L 32,27", null, fg, 1.6);
                    AddLine(canvas, 18, 51, 30, 51, fg, 1.4);
                    break;

                case NorthArrowStyle.DoubleArrow:
                    AddLabel(canvas, lblN, 24, 7, 10.5, FontWeights.Bold, fg);
                    AddPath(canvas, "M 24,15 L 35,36 L 24,30 L 13,36 Z", fg, null, 0);
                    AddPath(canvas, "M 24,33 L 35,51 L 24,45 L 13,51 Z", fg, null, 0);
                    break;

                case NorthArrowStyle.Triangle:
                    AddPoly(canvas, fg, null, 0, (24, 7), (39, 41), (9, 41));
                    AddLabel(canvas, lblN, 24, 49, 10.5, FontWeights.Bold, fg);
                    break;

                case NorthArrowStyle.CompassRose4:
                    BuildFourPointRose(canvas, 24, 30, 17, 4.5, fg, showCardinals: true, model.Language);
                    break;

                case NorthArrowStyle.CompassRose8:
                    BuildEightPointRose(canvas, 24, 30, 17, fg);
                    break;

                case NorthArrowStyle.CircleCompass:
                    AddRing(canvas, 24, 31, 18, Brushes.White, fg, 1.5);
                    AddRing(canvas, 24, 31, 14.5, null, fg, 0.7);
                    AddLabel(canvas, lblN, 24, 7, 10, FontWeights.Bold, fg);
                    AddPoly(canvas, fg, null, 0, (24, 15), (30, 39), (24, 34));
                    AddPoly(canvas, Brushes.White, fg, 1.0, (24, 15), (18, 39), (24, 34));
                    break;

                case NorthArrowStyle.CrosshairCompass:
                    AddRing(canvas, 24, 31, 15, null, fg, 1.3);
                    AddLine(canvas, 24, 11, 24, 51, fg, 1.0);
                    AddLine(canvas, 4, 31, 44, 31, fg, 1.0);
                    AddPoly(canvas, fg, null, 0, (24, 11), (28, 22), (20, 22));
                    AddLabel(canvas, lblN, 24, 5, 9.5, FontWeights.Bold, fg);
                    break;

                case NorthArrowStyle.NauticalRose:
                    AddRing(canvas, 24, 30, 17, null, fg, 1.3);
                    AddRing(canvas, 24, 30, 14.5, null, fg, 0.6);
                    BuildFourPointRose(canvas, 24, 30, 13.5, 4.0, fg, showCardinals: true, model.Language);
                    break;

                case NorthArrowStyle.SunburstCompass:
                    AddRing(canvas, 24, 31, 16, Brushes.White, fg, 1.4);
                    for (int i = 0; i < 12; i++)
                    {
                        double rad = i * Math.PI / 6.0;
                        double rIn = (i % 3 == 0) ? 12.0 : 13.8;
                        AddLine(canvas, 24 + rIn * Math.Sin(rad), 31 - rIn * Math.Cos(rad),
                                        24 + 16 * Math.Sin(rad), 31 - 16 * Math.Cos(rad), fg, i % 3 == 0 ? 1.3 : 0.8);
                    }
                    AddPoly(canvas, fg, null, 0, (24, 17), (28, 31), (24, 31));
                    AddPoly(canvas, Brushes.White, fg, 0.9, (24, 17), (20, 31), (24, 31));
                    AddPoly(canvas, Brushes.White, fg, 0.9, (24, 45), (28, 31), (20, 31));
                    AddLabel(canvas, lblN, 24, 7, 10, FontWeights.Bold, fg);
                    break;

                case NorthArrowStyle.BannerNorth:
                    AddPoly(canvas, fg, null, 0, (24, 5), (34, 21), (14, 21));
                    AddPath(canvas, "M 14,24 L 34,24 L 34,42 L 24,51 L 14,42 Z", fg, null, 0);
                    AddLabel(canvas, lblN, 24, 36, 13, FontWeights.Bold, Brushes.White);
                    break;

                case NorthArrowStyle.Ornamental:
                    AddLabel(canvas, lblN, 24, 7, 10.5, FontWeights.Bold, fg);
                    AddPoly(canvas, fg, null, 0, (24, 14), (29, 34), (24, 34));
                    AddPoly(canvas, Brushes.White, fg, 1.1, (24, 14), (19, 34), (24, 34));
                    AddLine(canvas, 13, 34, 35, 34, fg, 1.4);
                    AddLine(canvas, 24, 34, 24, 51, fg, 1.5);
                    AddPoly(canvas, fg, null, 0, (24, 45), (28, 52), (20, 52));
                    break;

                case NorthArrowStyle.TrueMagnetic:
                    // True North (left vertical shaft + star/arrow)
                    AddLabel(canvas, "TN", 15, 7, 8.5, FontWeights.Bold, fg);
                    AddLine(canvas, 16, 15, 16, 50, fg, 1.5);
                    AddPoly(canvas, fg, null, 0, (16, 13), (20, 23), (12, 23));
                    // Magnetic North (angled right shaft + half barb)
                    AddLabel(canvas, "MN", 34, 10, 8.5, FontWeights.Bold, fg);
                    AddLine(canvas, 16, 50, 32, 18, fg, 1.3);
                    AddPoly(canvas, fg, null, 0, (32, 18), (34, 27), (28, 25));
                    break;

                case NorthArrowStyle.GridNorth:
                    AddLabel(canvas, "GN", 24, 7, 10, FontWeights.Bold, fg);
                    AddLine(canvas, 24, 15, 24, 49, fg, 1.7);
                    AddPoly(canvas, fg, null, 0, (24, 15), (31, 27), (24, 24));
                    AddLine(canvas, 12, 49, 36, 49, fg, 1.3);
                    AddLine(canvas, 12, 45, 12, 52, fg, 1.1);
                    AddLine(canvas, 36, 45, 36, 52, fg, 1.1);
                    break;

                case NorthArrowStyle.HollowCircle:
                    AddRing(canvas, 24, 29, 17, fg, null, 0);
                    AddPoly(canvas, Brushes.White, null, 0, (24, 15), (34, 39), (24, 34), (14, 39));
                    AddLabel(canvas, lblN, 24, 51, 10, FontWeights.Bold, fg);
                    break;

                case NorthArrowStyle.BoldPointer:
                    AddLabel(canvas, lblN, 24, 7, 10.5, FontWeights.Bold, fg);
                    AddPoly(canvas, fg, null, 0, (24, 14), (31, 33), (24, 33));
                    AddPoly(canvas, Brushes.White, fg, 1.1, (24, 14), (17, 33), (24, 33));
                    AddPoly(canvas, Brushes.White, fg, 1.1, (24, 51), (31, 33), (24, 33));
                    AddPoly(canvas, fg, null, 0, (24, 51), (17, 33), (24, 33));
                    AddLine(canvas, 11, 33, 37, 33, fg, 1.2);
                    break;
            }

            var viewbox = new Viewbox
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = canvas
            };

            return new Border
            {
                Background = ParseBrush(model.BackgroundHex, Colors.Transparent),
                BorderBrush = ParseBrush(model.BorderHex, Colors.Transparent),
                BorderThickness = new Thickness(model.BorderThickness),
                Padding = new Thickness(2),
                Child = viewbox
            };
        }

        private static void BuildFourPointRose(Canvas canvas, double cx, double cy, double r, double inner, Brush fg, bool showCardinals, LayoutLanguage lang = LayoutLanguage.English)
        {
            // North point
            AddPoly(canvas, fg, null, 0, (cx, cy - r), (cx + inner, cy - inner), (cx, cy));
            AddPoly(canvas, Brushes.White, fg, 0.9, (cx, cy - r), (cx - inner, cy - inner), (cx, cy));
            // East point
            AddPoly(canvas, fg, null, 0, (cx + r, cy), (cx + inner, cy + inner), (cx, cy));
            AddPoly(canvas, Brushes.White, fg, 0.9, (cx + r, cy), (cx + inner, cy - inner), (cx, cy));
            // South point
            AddPoly(canvas, fg, null, 0, (cx, cy + r), (cx - inner, cy + inner), (cx, cy));
            AddPoly(canvas, Brushes.White, fg, 0.9, (cx, cy + r), (cx + inner, cy + inner), (cx, cy));
            // West point
            AddPoly(canvas, fg, null, 0, (cx - r, cy), (cx - inner, cy - inner), (cx, cy));
            AddPoly(canvas, Brushes.White, fg, 0.9, (cx - r, cy), (cx - inner, cy + inner), (cx, cy));

            if (showCardinals)
            {
                bool hi = lang == LayoutLanguage.Hindi;
                AddLabel(canvas, hi ? "उ" : "N", cx, cy - r - 6.5, 9.5, FontWeights.Bold, fg);
                AddLabel(canvas, hi ? "द" : "S", cx, cy + r + 6.5, 8.0, FontWeights.SemiBold, fg);
                AddLabel(canvas, hi ? "पू" : "E", cx + r + 5.5, cy, 8.0, FontWeights.SemiBold, fg);
                AddLabel(canvas, hi ? "प" : "W", cx - r - 5.5, cy, 8.0, FontWeights.SemiBold, fg);
            }
        }

        private static void BuildEightPointRose(Canvas canvas, double cx, double cy, double r, Brush fg)
        {
            double diagR = r * 0.72;
            double inner = r * 0.24;
            for (int i = 0; i < 4; i++)
            {
                double angle = (i * 90 + 45) * Math.PI / 180.0;
                double aL = angle - 0.28;
                double aR = angle + 0.28;
                AddPoly(canvas, fg, null, 0,
                    (cx + diagR * Math.Sin(angle), cy - diagR * Math.Cos(angle)),
                    (cx + inner * Math.Sin(aR), cy - inner * Math.Cos(aR)),
                    (cx, cy));
                AddPoly(canvas, Brushes.White, fg, 0.7,
                    (cx + diagR * Math.Sin(angle), cy - diagR * Math.Cos(angle)),
                    (cx + inner * Math.Sin(aL), cy - inner * Math.Cos(aL)),
                    (cx, cy));
            }
            BuildFourPointRose(canvas, cx, cy, r, r * 0.26, fg, showCardinals: true);
        }

        private static void AddPoly(Canvas canvas, Brush fill, Brush? stroke, double thickness, params (double x, double y)[] pts)
        {
            var poly = new Polygon { Fill = fill, Stroke = stroke, StrokeThickness = thickness };
            foreach (var (x, y) in pts)
                poly.Points.Add(new Point(x, y));
            canvas.Children.Add(poly);
        }

        private static void AddPath(Canvas canvas, string data, Brush? fill, Brush? stroke, double thickness = 1.0)
        {
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                Fill = fill,
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
        }

        private static void AddRing(Canvas canvas, double cx, double cy, double r, Brush? fill, Brush? stroke, double thickness = 1.2)
        {
            var el = new Ellipse { Width = r * 2, Height = r * 2, Fill = fill, Stroke = stroke, StrokeThickness = thickness };
            Canvas.SetLeft(el, cx - r);
            Canvas.SetTop(el, cy - r);
            canvas.Children.Add(el);
        }

        private static void AddLabel(Canvas canvas, string text, double cx, double cy, double size, FontWeight weight, Brush fg)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = size,
                FontWeight = weight,
                Foreground = fg,
                TextAlignment = TextAlignment.Center,
                Width = 24
            };
            Canvas.SetLeft(tb, cx - 12);
            Canvas.SetTop(tb, cy - size * 0.65);
            canvas.Children.Add(tb);
        }
    }
}
