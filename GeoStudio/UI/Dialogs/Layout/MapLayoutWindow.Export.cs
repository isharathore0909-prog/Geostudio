using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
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
                var rtb = RenderPaperToBitmap(300.0);
                BitmapEncoder encoder = Path.GetExtension(dlg.FileName).ToLowerInvariant() switch
                {
                    ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
                    ".tif" or ".tiff" => new TiffBitmapEncoder(),
                    _ => new PngBitmapEncoder()
                };
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(dlg.FileName)) encoder.Save(fs);

                MessageBox.Show($"Layout exported at 300 DPI:\n{dlg.FileName}", "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { MessageBox.Show($"Export failed: {ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { DetachWebViewSnapshot(snapshotImg); }
        }

        private async void BtnPrintPdf_Click(object sender, RoutedEventArgs e)
        {
            var snapshotImg = await AttachWebViewSnapshotForRenderAsync();
            string tempDir = Path.Combine(Path.GetTempPath(), "GeoStudioPrint_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempDir);
            string pngPath = Path.Combine(tempDir, "layout.png");
            string htmlPath = Path.Combine(tempDir, "print.html");

            try
            {
                var rtb = RenderPaperToBitmap(300.0);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(pngPath)) encoder.Save(fs);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Print preparation failed: {ex.Message}", "Print Error", MessageBoxButton.OK, MessageBoxImage.Error);
                try { Directory.Delete(tempDir, true); } catch { }
                return;
            }
            finally
            {
                DetachWebViewSnapshot(snapshotImg);
            }

            string wMm = PageWidthMm.ToString("0.##", CultureInfo.InvariantCulture);
            string hMm = PageHeightMm.ToString("0.##", CultureInfo.InvariantCulture);
            string html = $@"<!DOCTYPE html>
<html>
<head>
<meta charset='utf-8'/>
<style>
  @page {{ size: {wMm}mm {hMm}mm; margin: 0; }}
  html, body {{ margin: 0; padding: 0; width: 100%; height: 100%; background: #fff; overflow: hidden; }}
  img {{ width: 100%; height: 100%; object-fit: contain; display: block; }}
</style>
</head>
<body>
  <img src='layout.png'/>
  <script>
    window.onafterprint = function() {{
      try {{ window.chrome.webview.postMessage('afterprint'); }} catch(e) {{}}
    }};
  </script>
</body>
</html>";
            File.WriteAllText(htmlPath, html);

            var printWin = new Window
            {
                Title = $"Print / Save PDF — {_pagePreset.Name} {(_isLandscape ? "Landscape" : "Portrait")}",
                Width = 1040,
                Height = 780,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = Brushes.White
            };
            var webView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.White };
            printWin.Content = webView;

            printWin.Loaded += async (_, _) =>
            {
                try
                {
                    var env = _mainWindow.SharedWebViewEnvironment;
                    if (env != null)
                        await webView.EnsureCoreWebView2Async(env);
                    else
                        await webView.EnsureCoreWebView2Async();

                    if (webView.CoreWebView2 == null) return;
                    webView.CoreWebView2.WebMessageReceived += (_, args) =>
                    {
                        if (args.TryGetWebMessageAsString() == "afterprint")
                            Dispatcher.Invoke(() => { if (printWin.IsVisible) printWin.Close(); });
                    };
                    webView.CoreWebView2.NavigationCompleted += (_, _) =>
                    {
                        webView.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
                    };
                    webView.CoreWebView2.Navigate(new Uri(htmlPath).AbsoluteUri);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Print preview failed: {ex.Message}", "Print Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    printWin.Close();
                }
            };

            printWin.Closed += (_, _) =>
            {
                try { webView.Dispose(); } catch { }
                try { Directory.Delete(tempDir, true); } catch { }
            };

            printWin.ShowDialog();
        }

        private RenderTargetBitmap RenderPaperToBitmap(double dpi)
        {
            var oldSelVis = SelectionOverlayCanvas.Visibility;
            SelectionOverlayCanvas.Visibility = Visibility.Collapsed;
            try
            {
                double scale = dpi / 96.0;
                var rtb = new RenderTargetBitmap(
                    Math.Max(1, (int)Math.Round(PageWidthMm * MmToPx * scale)),
                    Math.Max(1, (int)Math.Round(PageHeightMm * MmToPx * scale)),
                    dpi, dpi, PixelFormats.Pbgra32);

                var dv = new DrawingVisual();
                using (var ctx = dv.RenderOpen())
                    ctx.DrawRectangle(new VisualBrush(PaperHost), null, new Rect(0, 0, PaperHost.ActualWidth, PaperHost.ActualHeight));
                rtb.Render(dv);
                rtb.Freeze();
                return rtb;
            }
            finally
            {
                SelectionOverlayCanvas.Visibility = oldSelVis;
            }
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
