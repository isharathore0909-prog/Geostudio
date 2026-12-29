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
        private bool TryGetSelectedExportDpi(out double dpi)
        {
            string raw = (TxtExportDpi?.Text ?? string.Empty).Replace("DPI", "", StringComparison.OrdinalIgnoreCase).Trim();
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out dpi))
            {
                MessageBox.Show("Please enter a valid numeric DPI value between 72 and 1200.", "Invalid DPI",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                TxtExportDpi?.Focus();
                TxtExportDpi?.SelectAll();
                dpi = 300.0;
                return false;
            }

            if (dpi < 72 || dpi > 1200)
            {
                MessageBox.Show(
                    $"DPI must be between 72 and 1200 (entered: {dpi:0}).",
                    "DPI Out of Range",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                TxtExportDpi?.Focus();
                TxtExportDpi?.SelectAll();
                return false;
            }

            return true;
        }

        private async void BtnExportImage_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetSelectedExportDpi(out double dpi)) return;
            string dpiLabel = $"{dpi:0} DPI";
            var dlg = new SaveFileDialog
            {
                Title = "Export Map Layout",
                Filter = $"PNG Image ({dpiLabel})|*.png|JPEG Image ({dpiLabel})|*.jpg|TIFF Image ({dpiLabel})|*.tif",
                FileName = $"GeoStudio_Layout_{DateTime.Now:yyyyMMdd_HHmm}"
            };
            if (dlg.ShowDialog() != true) return;

            var snapshotImg = await AttachWebViewSnapshotForRenderAsync(dpi);
            try
            {
                var rtb = RenderPaperToBitmap(dpi);
                DetachWebViewSnapshot(snapshotImg);
                snapshotImg = null;

                string fileName = dlg.FileName;
                await Task.Run(() =>
                {
                    BitmapEncoder encoder = Path.GetExtension(fileName).ToLowerInvariant() switch
                    {
                        ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
                        ".tif" or ".tiff" => new TiffBitmapEncoder(),
                        _ => new PngBitmapEncoder()
                    };
                    encoder.Frames.Add(BitmapFrame.Create(rtb));
                    using var fs = File.Create(fileName);
                    encoder.Save(fs);
                });

                MessageBox.Show($"Layout exported at {dpiLabel}:\n{dlg.FileName}", "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { MessageBox.Show($"Export failed: {ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { DetachWebViewSnapshot(snapshotImg); }
        }

        private async void BtnPrintPdf_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetSelectedExportDpi(out double dpi)) return;
            if (sender is FrameworkElement fe) fe.IsEnabled = false;
            var oldCursor = Cursor;
            Cursor = System.Windows.Input.Cursors.Wait;

            RenderTargetBitmap rtb;
            var snapshotImg = await AttachWebViewSnapshotForRenderAsync(dpi);
            try
            {
                rtb = RenderPaperToBitmap(dpi);
            }
            catch (Exception ex)
            {
                Cursor = oldCursor;
                if (sender is FrameworkElement feErr) feErr.IsEnabled = true;
                MessageBox.Show($"Print preparation failed: {ex.Message}", "Print Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            finally
            {
                DetachWebViewSnapshot(snapshotImg);
                Cursor = oldCursor;
                if (sender is FrameworkElement feDone) feDone.IsEnabled = true;
            }

            string tempDir = Path.Combine(Path.GetTempPath(), "GeoStudioPrint_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempDir);
            string imgPath = Path.Combine(tempDir, "layout.bmp");
            string htmlPath = Path.Combine(tempDir, "print.html");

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
  <img src='layout.bmp'/>
  <script>
    window.onafterprint = function() {{
      try {{ window.chrome.webview.postMessage('afterprint'); }} catch(e) {{}}
    }};
  </script>
</body>
</html>";

            // Use uncompressed BMP for instant lossless encoding (avoids multi-second PNG zlib compression at 300+ DPI)
            Task prepareFilesTask = Task.Run(() =>
            {
                var encoder = new BmpBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(imgPath)) encoder.Save(fs);
                File.WriteAllText(htmlPath, html);
            });

            var printWin = new Window
            {
                Title = $"Print / Save PDF — {_pagePreset.Name} {(_isLandscape ? "Landscape" : "Portrait")}",
                Width = 1040,
                Height = 780,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = Brushes.White
            };

            var rootGrid = new Grid { Background = Brushes.White };
            var webView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.White };
            var loadingOverlay = new TextBlock
            {
                Text = $"Preparing {dpi:0} DPI Print / PDF preview...",
                FontSize = 14,
                Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            rootGrid.Children.Add(webView);
            rootGrid.Children.Add(loadingOverlay);
            printWin.Content = rootGrid;

            bool printDialogShown = false;
            printWin.Loaded += async (_, _) =>
            {
                try
                {
                    var env = _mainWindow.SharedWebViewEnvironment;
                    Task initWebViewTask = env != null
                        ? webView.EnsureCoreWebView2Async(env)
                        : webView.EnsureCoreWebView2Async();

                    await Task.WhenAll(initWebViewTask, prepareFilesTask);

                    if (webView.CoreWebView2 == null) return;
                    webView.CoreWebView2.WebMessageReceived += (_, args) =>
                    {
                        if (args.TryGetWebMessageAsString() == "afterprint")
                            Dispatcher.Invoke(() => { if (printWin.IsVisible) printWin.Close(); });
                    };
                    webView.CoreWebView2.NavigationCompleted += (_, _) =>
                    {
                        loadingOverlay.Visibility = Visibility.Collapsed;
                        if (!printDialogShown)
                        {
                            printDialogShown = true;
                            webView.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
                        }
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

        private async Task<Image?> AttachWebViewSnapshotForRenderAsync(double dpi = 96.0)
        {
            if (!_isMapWebViewReady || _mapWebView?.CoreWebView2 == null) return null;

            double scale = Math.Clamp(dpi / 96.0, 1.0, 3.5);
            if (scale > 1.05 && _mapInnerGrid != null)
            {
                try
                {
                    string raw = await _mapWebView.CoreWebView2.ExecuteScriptAsync(
                        $"window.captureHighResMapDataUrl ? window.captureHighResMapDataUrl({scale.ToString("0.###", CultureInfo.InvariantCulture)}) : null");
                    string? dataUrl = System.Text.Json.JsonSerializer.Deserialize<string?>(raw);
                    if (!string.IsNullOrEmpty(dataUrl) && dataUrl.StartsWith("data:image/png;base64,", StringComparison.Ordinal))
                    {
                        byte[] bytes = Convert.FromBase64String(dataUrl["data:image/png;base64,".Length..]);
                        using var msHigh = new MemoryStream(bytes);
                        var bmpHigh = new BitmapImage();
                        bmpHigh.BeginInit();
                        bmpHigh.CacheOption = BitmapCacheOption.OnLoad;
                        bmpHigh.StreamSource = msHigh;
                        bmpHigh.EndInit();
                        bmpHigh.Freeze();

                        var hiImg = new Image { Source = bmpHigh, Stretch = Stretch.Fill };
                        RenderOptions.SetBitmapScalingMode(hiImg, BitmapScalingMode.HighQuality);
                        _mapInnerGrid.Children.Insert(_mapInnerGrid.Children.Count, hiImg);
                        _mapWebView.Visibility = Visibility.Hidden;
                        PaperHost.UpdateLayout();
                        return hiImg;
                    }
                }
                catch { }
            }

            if (!_isMapActivated)
            {
                if (_mapSnapshotImage?.Source == null)
                {
                    await CaptureMapSnapshotAsync();
                    PaperHost.UpdateLayout();
                }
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
