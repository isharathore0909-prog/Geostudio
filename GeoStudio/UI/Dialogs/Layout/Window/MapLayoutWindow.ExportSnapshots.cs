using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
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

        private async Task<List<(MapFrameState State, Image TempImg)>> AttachWebViewSnapshotsForRenderAsync(double dpi = 96.0)
        {
            var attached = new List<(MapFrameState State, Image TempImg)>();
            double scale = Math.Clamp(dpi / 96.0, 1.0, 3.5);

            foreach (var mf in Elements.Where(e => e.Kind == LayoutItemKind.MapFrame && e.IsVisible))
            {
                var state = GetMapFrameState(mf);
                if (state == null || !state.IsWebViewReady || state.WebView?.CoreWebView2 == null) continue;

                if (scale > 1.05 && state.InnerGrid != null)
                {
                    try
                    {
                        string raw = await state.WebView.CoreWebView2.ExecuteScriptAsync(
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
                            int insertIdx = state.ExtentOverlay != null ? state.InnerGrid.Children.IndexOf(state.ExtentOverlay) : state.InnerGrid.Children.Count;
                            if (insertIdx < 0) insertIdx = state.InnerGrid.Children.Count;
                            state.InnerGrid.Children.Insert(insertIdx, hiImg);
                            state.WebView.Visibility = Visibility.Hidden;
                            attached.Add((state, hiImg));
                            continue;
                        }
                    }
                    catch { }
                }

                if (_activatedMapFrameId != mf.Id)
                {
                    if (state.SnapshotImage?.Source == null)
                    {
                        await CaptureMapSnapshotAsync(state);
                    }
                    continue;
                }

                if (state.WebView.Parent is Grid hostGrid)
                {
                    using var ms = new MemoryStream();
                    await state.WebView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                    ms.Position = 0;

                    var bmp = new BitmapImage();
                    bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = ms; bmp.EndInit();
                    var img = new Image { Source = bmp, Stretch = Stretch.Fill };
                    hostGrid.Children.Insert(Math.Max(0, hostGrid.Children.IndexOf(state.WebView)), img);
                    state.WebView.Visibility = Visibility.Hidden;
                    attached.Add((state, img));
                }
            }

            PaperHost.UpdateLayout();
            return attached;
        }

        private void DetachWebViewSnapshots(List<(MapFrameState State, Image TempImg)> attached)
        {
            foreach (var (state, tempImg) in attached)
            {
                if (state.WebView != null)
                    state.WebView.Visibility = _activatedMapFrameId == state.ElementId ? Visibility.Visible : Visibility.Hidden;
                if (tempImg.Parent is Panel p) p.Children.Remove(tempImg);
            }
        }
    }
}
