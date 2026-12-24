using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using GeoStudio.UI.Services;
using Microsoft.Win32;

namespace GeoStudio.UI
{
    public partial class ElevationProfileWindow : Window
    {
        private string _layerName;
        private double[] _distances;
        private double[] _elevations;
        private bool _isInverted = false;

        public ElevationProfileWindow(string layerName, double[] distances, double[] elevations)
        {
            InitializeComponent();
            _layerName = layerName;
            _distances = distances ?? Array.Empty<double>();
            _elevations = elevations ?? Array.Empty<double>();

            TxtTitle.Text = $"Elevation Profile: {_layerName}";
            TxtSubtitle.Text = $"Cross-section transect ({_elevations.Length} sampled elevation points)";

            ComputeStatistics();
            Loaded += (s, e) => DrawProfile();
        }

        public void UpdateData(string layerName, double[] distances, double[] elevations)
        {
            _layerName = layerName;
            _distances = distances ?? Array.Empty<double>();
            _elevations = elevations ?? Array.Empty<double>();
            _isInverted = false;

            TxtTitle.Text = $"Elevation Profile: {_layerName}";
            TxtSubtitle.Text = $"Cross-section transect ({_elevations.Length} sampled elevation points)";

            ComputeStatistics();
            DrawProfile();
        }

        private void ComputeStatistics()
        {
            if (_distances.Length == 0 || _elevations.Length == 0) return;

            double totalDist = _distances[_distances.Length - 1];
            double minElev = _elevations.Min();
            double maxElev = _elevations.Max();
            double relief = maxElev - minElev;

            double gain = 0;
            double loss = 0;
            double maxSlopeDeg = 0;
            double sumSlopeDeg = 0;
            int slopeCount = 0;

            for (int i = 1; i < _elevations.Length; i++)
            {
                double dz = _elevations[i] - _elevations[i - 1];
                double dx = _distances[i] - _distances[i - 1];

                if (dz > 0) gain += dz;
                else loss += Math.Abs(dz);

                if (dx > 0.001)
                {
                    double slopeDeg = Math.Atan(Math.Abs(dz) / dx) * (180.0 / Math.PI);
                    if (slopeDeg > maxSlopeDeg) maxSlopeDeg = slopeDeg;
                    sumSlopeDeg += slopeDeg;
                    slopeCount++;
                }
            }

            double avgSlopeDeg = slopeCount > 0 ? (sumSlopeDeg / slopeCount) : 0;

            TxtLength.Text = totalDist >= 1000 ? $"{totalDist / 1000.0:F2} km" : $"{totalDist:F1} m";
            TxtMinElev.Text = $"{minElev:F1} m";
            TxtMaxElev.Text = $"{maxElev:F1} m";
            TxtRelief.Text = $"{relief:F1} m";
            TxtGainLoss.Text = $"+{gain:F1}m / -{loss:F1}m";
            TxtSlope.Text = $"{avgSlopeDeg:F1}° / {maxSlopeDeg:F1}°";
        }

        private void PlotContainer_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            DrawProfile();
        }

        private void DrawProfile()
        {
            PlotCanvas.Children.Clear();
            if (_distances.Length < 2 || _elevations.Length < 2) return;

            double w = PlotContainer.ActualWidth;
            double h = PlotContainer.ActualHeight;
            if (w < 100 || h < 100) return;

            const double padLeft = 65;
            const double padRight = 30;
            const double padTop = 30;
            const double padBottom = 40;

            double plotW = Math.Max(10, w - padLeft - padRight);
            double plotH = Math.Max(10, h - padTop - padBottom);

            double totalDist = _distances[_distances.Length - 1];
            if (totalDist <= 0.001) totalDist = 1.0;

            double minElev = _elevations.Min();
            double maxElev = _elevations.Max();
            double elevRange = maxElev - minElev;
            if (elevRange <= 0.001) elevRange = 10.0;

            // Add 10% breathing room to elevation range
            double elevMinPlot = minElev - elevRange * 0.08;
            double elevMaxPlot = maxElev + elevRange * 0.08;
            double plotElevRange = elevMaxPlot - elevMinPlot;

            // 1. Grid Lines & Axis Labels (Elevations)
            int yTicks = 5;
            for (int i = 0; i <= yTicks; i++)
            {
                double frac = (double)i / yTicks;
                double y = padTop + plotH * (1.0 - frac);
                double elevVal = elevMinPlot + frac * plotElevRange;

                var gridLine = new Line
                {
                    X1 = padLeft,
                    Y1 = y,
                    X2 = padLeft + plotW,
                    Y2 = y,
                    Stroke = new SolidColorBrush(Color.FromArgb(60, 203, 213, 225)),
                    StrokeThickness = 1,
                    StrokeDashArray = new DoubleCollection { 3, 3 }
                };
                PlotCanvas.Children.Add(gridLine);

                var txt = new TextBlock
                {
                    Text = $"{elevVal:F0} m",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontFamily = new FontFamily("Consolas")
                };
                Canvas.SetLeft(txt, 10);
                Canvas.SetTop(txt, y - 8);
                PlotCanvas.Children.Add(txt);
            }

            // 2. Grid Lines & Axis Labels (Distances)
            int xTicks = 6;
            for (int i = 0; i <= xTicks; i++)
            {
                double frac = (double)i / xTicks;
                double x = padLeft + plotW * frac;
                double distVal = frac * totalDist;

                var gridLine = new Line
                {
                    X1 = x,
                    Y1 = padTop,
                    X2 = x,
                    Y2 = padTop + plotH,
                    Stroke = new SolidColorBrush(Color.FromArgb(60, 203, 213, 225)),
                    StrokeThickness = 1,
                    StrokeDashArray = new DoubleCollection { 3, 3 }
                };
                PlotCanvas.Children.Add(gridLine);

                string dStr = distVal >= 1000 ? $"{distVal / 1000.0:F1}k" : $"{distVal:F0}m";
                var txt = new TextBlock
                {
                    Text = dStr,
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontFamily = new FontFamily("Consolas")
                };
                Canvas.SetLeft(txt, x - 12);
                Canvas.SetTop(txt, padTop + plotH + 8);
                PlotCanvas.Children.Add(txt);
            }

            // 3. Build Polyline and Polygon Area Fill
            var points = new PointCollection(_distances.Length);
            for (int i = 0; i < _distances.Length; i++)
            {
                double d = _distances[i];
                double e = _elevations[i];
                double px = padLeft + (d / totalDist) * plotW;
                double py = padTop + plotH * (1.0 - (e - elevMinPlot) / plotElevRange);
                points.Add(new Point(px, py));
            }

            // Fill area under profile
            var fillPoints = new PointCollection(points)
            {
                new Point(padLeft + plotW, padTop + plotH),
                new Point(padLeft, padTop + plotH)
            };

            var polyFill = new Polygon
            {
                Points = fillPoints,
                Fill = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(0, 1),
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(90, 2, 132, 199), 0.0),
                        new GradientStop(Color.FromArgb(10, 14, 165, 233), 1.0)
                    }
                }
            };
            PlotCanvas.Children.Add(polyFill);

            // Profile Line
            var polyLine = new System.Windows.Shapes.Polyline
            {
                Points = points,
                Stroke = new SolidColorBrush(Color.FromRgb(2, 132, 199)),
                StrokeThickness = 2.5,
                StrokeLineJoin = PenLineJoin.Round
            };
            PlotCanvas.Children.Add(polyLine);

            // Bounding Box Axes
            var box = new Rectangle
            {
                Width = plotW,
                Height = plotH,
                Stroke = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                StrokeThickness = 1
            };
            Canvas.SetLeft(box, padLeft);
            Canvas.SetTop(box, padTop);
            PlotCanvas.Children.Add(box);

            // 4. Min and Max Point Markers
            int minIdx = 0;
            int maxIdx = 0;
            for (int i = 1; i < _elevations.Length; i++)
            {
                if (_elevations[i] < _elevations[minIdx]) minIdx = i;
                if (_elevations[i] > _elevations[maxIdx]) maxIdx = i;
            }

            DrawExtremaMarker(maxIdx, "Max", preferAbove: true, padLeft, padTop, plotW, plotH, points);
            if (minIdx != maxIdx)
            {
                DrawExtremaMarker(minIdx, "Min", preferAbove: false, padLeft, padTop, plotW, plotH, points);
            }
        }

        private void DrawExtremaMarker(int index, string labelPrefix, bool preferAbove, double padLeft, double padTop, double plotW, double plotH, PointCollection points)
        {
            Point pt = points[index];
            double elev = _elevations[index];
            double dist = _distances[index];

            var accentBrush = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            var lineBrush = new SolidColorBrush(Color.FromRgb(2, 132, 199));

            // Point marker dot on the curve
            const double dotSize = 9;
            var dot = new Ellipse
            {
                Width = dotSize,
                Height = dotSize,
                Fill = Brushes.White,
                Stroke = accentBrush,
                StrokeThickness = 2.2
            };
            Canvas.SetLeft(dot, pt.X - dotSize / 2.0);
            Canvas.SetTop(dot, pt.Y - dotSize / 2.0);
            PlotCanvas.Children.Add(dot);

            // Callout label
            string distStr = dist >= 1000 ? $"{dist / 1000.0:F2} km" : $"{dist:F1} m";
            var badgeText = new TextBlock
            {
                Text = $"{labelPrefix}: {elev:F1} m ({distStr})",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = accentBrush
            };

            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(235, 248, 250, 252)),
                BorderBrush = lineBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Child = badgeText
            };

            badge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size badgeSize = badge.DesiredSize;

            double badgeX = pt.X - badgeSize.Width / 2.0;
            badgeX = Math.Max(padLeft + 4, Math.Min(padLeft + plotW - badgeSize.Width - 4, badgeX));

            double aboveY = pt.Y - dotSize / 2.0 - badgeSize.Height - 6;
            double belowY = pt.Y + dotSize / 2.0 + 6;
            double badgeY = preferAbove
                ? (aboveY >= 4 ? aboveY : belowY)
                : (belowY + badgeSize.Height <= padTop + plotH - 4 ? belowY : aboveY);

            // Short leader line connecting dot and badge
            double leaderY1 = badgeY < pt.Y ? pt.Y - dotSize / 2.0 : pt.Y + dotSize / 2.0;
            double leaderY2 = badgeY < pt.Y ? badgeY + badgeSize.Height : badgeY;
            var leader = new Line
            {
                X1 = pt.X,
                Y1 = leaderY1,
                X2 = Math.Max(badgeX + 4, Math.Min(badgeX + badgeSize.Width - 4, pt.X)),
                Y2 = leaderY2,
                Stroke = accentBrush,
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 2, 2 }
            };
            PlotCanvas.Children.Add(leader);

            Canvas.SetLeft(badge, badgeX);
            Canvas.SetTop(badge, badgeY);
            PlotCanvas.Children.Add(badge);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Detach Owner before Win32 destroys the child HWND so the main window isn't minimized or pushed behind other apps.
            Owner = null;
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            WindowHelper.RestoreAndFocusMainWindow();
        }
    }
}
