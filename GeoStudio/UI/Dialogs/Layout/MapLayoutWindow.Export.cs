using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
        private async void BtnExportImage_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Title = "Export Map Layout",
                Filter = "PNG Image (300 DPI)|*.png|JPEG Image (300 DPI)|*.jpg|TIFF Image (300 DPI)|*.tif",
                FileName = $"GeoStudio_Layout_{DateTime.Now:yyyyMMdd_HHmm}"
            };
            if (dlg.ShowDialog() != true) return;

            var snapshotImg = await AttachWebViewSnapshotForRenderAsync();
            try
            {
                var oldSelVis = SelectionOverlayCanvas.Visibility;
                SelectionOverlayCanvas.Visibility = Visibility.Collapsed;

                const double exportDpi = 300.0;
                double scale = exportDpi / 96.0;
                var rtb = new RenderTargetBitmap(
                    (int)Math.Round(PageWidthMm * MmToPx * scale),
                    (int)Math.Round(PageHeightMm * MmToPx * scale),
                    exportDpi, exportDpi, PixelFormats.Pbgra32);

                var dv = new DrawingVisual();
                using (var ctx = dv.RenderOpen())
                    ctx.DrawRectangle(new VisualBrush(PaperHost), null, new Rect(0, 0, PaperHost.ActualWidth, PaperHost.ActualHeight));
                rtb.Render(dv);

                BitmapEncoder encoder = Path.GetExtension(dlg.FileName).ToLowerInvariant() switch
                {
                    ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
                    ".tif" or ".tiff" => new TiffBitmapEncoder(),
                    _ => new PngBitmapEncoder()
                };
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(dlg.FileName)) encoder.Save(fs);

                SelectionOverlayCanvas.Visibility = oldSelVis;
                MessageBox.Show($"Layout exported at 300 DPI:\n{dlg.FileName}", "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { MessageBox.Show($"Export failed: {ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { DetachWebViewSnapshot(snapshotImg); }
        }

        private async void BtnPrintPdf_Click(object sender, RoutedEventArgs e)
        {
            var printDlg = new PrintDialog();
            if (printDlg.ShowDialog() != true) return;

            var snapshotImg = await AttachWebViewSnapshotForRenderAsync();
            try
            {
                var oldSelVis = SelectionOverlayCanvas.Visibility;
                SelectionOverlayCanvas.Visibility = Visibility.Collapsed;
                printDlg.PrintVisual(PaperHost, "GeoStudio Map Layout");
                SelectionOverlayCanvas.Visibility = oldSelVis;
            }
            catch (Exception ex) { MessageBox.Show($"Print failed: {ex.Message}", "Print Error", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { DetachWebViewSnapshot(snapshotImg); }
        }

        private async Task<Image?> AttachWebViewSnapshotForRenderAsync()
        {
            if (!_isMapWebViewReady || _mapWebView?.CoreWebView2 == null) return null;

            if (!_isMapActivated)
            {
                await CaptureMapSnapshotAsync();
                PaperHost.UpdateLayout();
                return null;
            }

            if (_mapWebView.Parent is not Grid hostGrid) return null;
            using var ms = new MemoryStream();
            await _mapWebView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = ms; bmp.EndInit();
            var img = new Image { Source = bmp, Stretch = Stretch.Fill };
            hostGrid.Children.Insert(Math.Max(0, hostGrid.Children.IndexOf(_mapWebView)), img);
            _mapWebView.Visibility = Visibility.Hidden;
            PaperHost.UpdateLayout();
            return img;
        }

        private void DetachWebViewSnapshot(Image? snapshotImg)
        {
            if (_mapWebView != null)
                _mapWebView.Visibility = _isMapActivated ? Visibility.Visible : Visibility.Hidden;
            if (snapshotImg?.Parent is Panel p) p.Children.Remove(snapshotImg);
        }
    }
}
