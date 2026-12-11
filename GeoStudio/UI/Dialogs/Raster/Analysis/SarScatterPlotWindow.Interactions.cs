using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class SarScatterPlotWindow
    {
        private void PlotContainer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_hasData) return;
            if (e.ClickCount == 2)
            {
                ResetViewBounds();
                RenderPlot();
                return;
            }
            if (!TryGetPlotRect(out double l, out double t, out double w, out double h)) return;

            Point pos = e.GetPosition(PlotContainer);
            if (pos.X < l || pos.X > l + w || pos.Y < t || pos.Y > t + h) return;

            _isZoomDragging = true;
            _zoomStart = pos;
            _zoomRect = new Rectangle
            {
                Stroke = new SolidColorBrush(Color.FromRgb(2, 132, 199)),
                StrokeThickness = 1.2,
                Fill = new SolidColorBrush(Color.FromArgb(40, 56, 189, 248)),
                StrokeDashArray = new DoubleCollection { 4, 2 }
            };
            OverlayCanvas.Children.Add(_zoomRect);
            PlotContainer.CaptureMouse();
        }

        private void PlotContainer_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isZoomDragging) return;
            _isZoomDragging = false;
            PlotContainer.ReleaseMouseCapture();

            if (_zoomRect != null)
            {
                OverlayCanvas.Children.Remove(_zoomRect);
                _zoomRect = null;
            }

            if (!TryGetPlotRect(out double l, out double t, out double w, out double h)) return;
            Point end = e.GetPosition(PlotContainer);

            double x0 = Math.Clamp(Math.Min(_zoomStart.X, end.X), l, l + w);
            double x1 = Math.Clamp(Math.Max(_zoomStart.X, end.X), l, l + w);
            double y0 = Math.Clamp(Math.Min(_zoomStart.Y, end.Y), t, t + h);
            double y1 = Math.Clamp(Math.Max(_zoomStart.Y, end.Y), t, t + h);

            if (x1 - x0 > 12 && y1 - y0 > 12)
            {
                double xr = _viewXMax - _viewXMin;
                double yr = _viewYMax - _viewYMin;
                _viewXMax = _viewXMin + (x1 - l) / w * xr;
                _viewXMin = _viewXMin + (x0 - l) / w * xr;
                _viewYMax = _viewYMin + (1.0 - (y0 - t) / h) * yr;
                _viewYMin = _viewYMin + (1.0 - (y1 - t) / h) * yr;
                RenderPlot();
            }
        }

        private void PlotContainer_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_hasData) return;
            _isPanning = true;
            _panStart = e.GetPosition(PlotContainer);
            _panViewXMin = _viewXMin;
            _panViewXMax = _viewXMax;
            _panViewYMin = _viewYMin;
            _panViewYMax = _viewYMax;
            PlotContainer.CaptureMouse();
        }

        private void PlotContainer_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isPanning) return;
            _isPanning = false;
            PlotContainer.ReleaseMouseCapture();
        }

        private void PlotContainer_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_hasData || !TryGetPlotRect(out double l, out double t, out double w, out double h)) return;

            Point pos = e.GetPosition(PlotContainer);
            double fx = Math.Clamp((pos.X - l) / w, 0.0, 1.0);
            double fy = Math.Clamp(1.0 - (pos.Y - t) / h, 0.0, 1.0);
            double factor = e.Delta > 0 ? 0.8 : 1.25;

            double xr = _viewXMax - _viewXMin;
            double yr = _viewYMax - _viewYMin;
            double cx = _viewXMin + fx * xr;
            double cy = _viewYMin + fy * yr;

            _viewXMin = cx - fx * xr * factor;
            _viewXMax = cx + (1.0 - fx) * xr * factor;
            _viewYMin = cy - fy * yr * factor;
            _viewYMax = cy + (1.0 - fy) * yr * factor;
            RenderPlot();
        }

        private void PlotContainer_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_hasData || !TryGetPlotRect(out double l, out double t, out double w, out double h)) return;
            Point pos = e.GetPosition(PlotContainer);

            if (_isZoomDragging && _zoomRect != null)
            {
                double x0 = Math.Clamp(Math.Min(_zoomStart.X, pos.X), l, l + w);
                double x1 = Math.Clamp(Math.Max(_zoomStart.X, pos.X), l, l + w);
                double y0 = Math.Clamp(Math.Min(_zoomStart.Y, pos.Y), t, t + h);
                double y1 = Math.Clamp(Math.Max(_zoomStart.Y, pos.Y), t, t + h);
                Canvas.SetLeft(_zoomRect, x0);
                Canvas.SetTop(_zoomRect, y0);
                _zoomRect.Width = x1 - x0;
                _zoomRect.Height = y1 - y0;
                return;
            }

            if (_isPanning)
            {
                double dxData = -(pos.X - _panStart.X) / w * (_panViewXMax - _panViewXMin);
                double dyData = (pos.Y - _panStart.Y) / h * (_panViewYMax - _panViewYMin);
                _viewXMin = _panViewXMin + dxData;
                _viewXMax = _panViewXMax + dxData;
                _viewYMin = _panViewYMin + dyData;
                _viewYMax = _panViewYMax + dyData;
                RenderPlot();
                return;
            }

            if (pos.X < l || pos.X > l + w || pos.Y < t || pos.Y > t + h)
            {
                HoverCard.Visibility = Visibility.Collapsed;
                return;
            }

            double dataX = _viewXMin + (pos.X - l) / w * (_viewXMax - _viewXMin);
            double dataY = _viewYMin + (1.0 - (pos.Y - t) / h) * (_viewYMax - _viewYMin);
            int binCount = 0;
            if (_densityGrid != null)
            {
                int gx = Math.Clamp((int)(pos.X - l), 0, _gridW - 1);
                int gy = Math.Clamp((int)(pos.Y - t), 0, _gridH - 1);
                binCount = _densityGrid[gx, gy];
            }

            TxtHover.Text = $"X: {dataX:F4}\nY: {dataY:F4}\nBin Count: {binCount}";
            HoverCard.Visibility = Visibility.Visible;
            double tipX = pos.X + 14 + 150 > PlotContainer.ActualWidth ? pos.X - 150 : pos.X + 14;
            double tipY = pos.Y + 14 + 60 > PlotContainer.ActualHeight ? pos.Y - 60 : pos.Y + 14;
            HoverCard.Margin = new Thickness(tipX, tipY, 0, 0);
        }

        private void PlotContainer_MouseLeave(object sender, MouseEventArgs e) =>
            HoverCard.Visibility = Visibility.Collapsed;

        private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (!_hasData)
            {
                MessageBox.Show("Generate a scatter plot first before exporting CSV.", "Export CSV", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new SaveFileDialog { Title = "Export SAR Scatter Samples (CSV)", Filter = "CSV Files (*.csv)|*.csv", FileName = "sar_scatter_samples.csv" };
            if (dlg.ShowDialog() != true) return;

            var sb = new StringBuilder();
            sb.AppendLine($"\"{_xLabel}\",\"{_yLabel}\"");
            for (int i = 0; i < _xVals.Length; i++)
            {
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F4},{1:F4}", _xVals[i], _yVals[i]));
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
            TxtStatus.Text = $"Exported {_xVals.Length:N0} rows to CSV";
        }

        private void BtnExportPng_Click(object sender, RoutedEventArgs e)
        {
            if (!_hasData)
            {
                MessageBox.Show("Generate a scatter plot first before exporting PNG.", "Export PNG", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new SaveFileDialog { Title = "Export SAR Scatter Plot (PNG)", Filter = "PNG Image (*.png)|*.png", FileName = "sar_scatter_plot.png" };
            if (dlg.ShowDialog() != true) return;

            HoverCard.Visibility = Visibility.Collapsed;
            int w = Math.Max(1, (int)Math.Round(PlotContainer.ActualWidth));
            int h = Math.Max(1, (int)Math.Round(PlotContainer.ActualHeight));

            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(PlotContainer);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(dlg.FileName);
            encoder.Save(fs);
            TxtStatus.Text = "Exported plot PNG";
        }
    }
}
