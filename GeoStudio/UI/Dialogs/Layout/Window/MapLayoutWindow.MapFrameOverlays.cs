using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow
    {
        private void RefreshMapGridOverlay(LayoutElementModel model)
        {
            var state = GetMapFrameState(model);
            if (state?.FrameContainer == null) return;
            if (state.GridOverlay != null)
            {
                state.FrameContainer.Children.Remove(state.GridOverlay);
            }
            state.GridOverlay = MapLayoutElementRenderer.BuildMapGridOverlay(model, state.Center, state.Resolution);
            state.GridOverlay.IsHitTestVisible = false;
            state.FrameContainer.Children.Add(state.GridOverlay);
        }

        private void RefreshAllExtentIndicators()
        {
            foreach (var mapFrame in Elements.Where(e => e.Kind == LayoutItemKind.MapFrame))
            {
                var state = GetMapFrameState(mapFrame);
                if (state != null)
                    RefreshExtentIndicator(mapFrame, state);
            }
        }

        private void RefreshExtentIndicator(LayoutElementModel overviewModel, MapFrameState overviewState)
        {
            if (overviewState.ExtentOverlay == null) return;
            overviewState.ExtentOverlay.Children.Clear();

            if (!overviewModel.ShowExtentIndicator) return;
            if (overviewState.Center == null || overviewState.Center.Length < 2 || !overviewState.Resolution.HasValue) return;

            var targetModel = !string.IsNullOrEmpty(overviewModel.ExtentTargetMapFrameId)
                ? Elements.FirstOrDefault(e => e.Id == overviewModel.ExtentTargetMapFrameId && e.Kind == LayoutItemKind.MapFrame)
                : Elements.FirstOrDefault(e => e.Kind == LayoutItemKind.MapFrame && e.Id != overviewModel.Id);
            if (targetModel == null) return;

            var targetState = GetMapFrameState(targetModel);
            if (targetState?.Center == null || targetState.Center.Length < 2 || !targetState.Resolution.HasValue) return;

            double oRes = overviewState.Resolution.Value;
            double tRes = targetState.Resolution.Value;
            if (oRes <= 0 || tRes <= 0) return;

            double oHalfWM = (overviewModel.WidthMm * MmToPx * 0.5) * oRes;
            double oHalfHM = (overviewModel.HeightMm * MmToPx * 0.5) * oRes;
            double oMinX = overviewState.Center[0] - oHalfWM;
            double oMaxY = overviewState.Center[1] + oHalfHM;

            double tHalfWM = (targetModel.WidthMm * MmToPx * 0.5) * tRes;
            double tHalfHM = (targetModel.HeightMm * MmToPx * 0.5) * tRes;
            double tMinX = targetState.Center[0] - tHalfWM;
            double tMaxX = targetState.Center[0] + tHalfWM;
            double tMinY = targetState.Center[1] - tHalfHM;
            double tMaxY = targetState.Center[1] + tHalfHM;

            double leftPx = (tMinX - oMinX) / oRes;
            double rightPx = (tMaxX - oMinX) / oRes;
            double topPx = (oMaxY - tMaxY) / oRes;
            double bottomPx = (oMaxY - tMinY) / oRes;

            double rectW = Math.Max(2.0, rightPx - leftPx);
            double rectH = Math.Max(2.0, bottomPx - topPx);

            var stroke = MapLayoutElementRenderer.ParseBrush(overviewModel.ExtentIndicatorHex, Color.FromRgb(220, 38, 38));
            var rect = new System.Windows.Shapes.Rectangle
            {
                Width = rectW,
                Height = rectH,
                Stroke = stroke,
                StrokeThickness = overviewModel.ExtentIndicatorThickness,
                Fill = new SolidColorBrush(Color.FromArgb(24, 220, 38, 38)),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(rect, leftPx);
            Canvas.SetTop(rect, topPx);
            overviewState.ExtentOverlay.Children.Add(rect);
        }

        private async Task ScheduleMapSnapshotCaptureAsync(MapFrameState state, int delayMs = 150)
        {
            int version = ++state.SnapshotVersion;
            await Task.Delay(delayMs);
            if (version != state.SnapshotVersion || _activatedMapFrameId == state.ElementId) return;
            await CaptureMapSnapshotAsync(state);
        }

        private async Task CaptureMapSnapshotAsync(MapFrameState state)
        {
            if (!state.IsWebViewReady || state.WebView?.CoreWebView2 == null || state.SnapshotImage == null) return;
            try
            {
                try
                {
                    string raw = await state.WebView.CoreWebView2.ExecuteScriptAsync(
                        "window.captureHighResMapDataUrl ? window.captureHighResMapDataUrl(1.0) : null");
                    string? dataUrl = JsonSerializer.Deserialize<string?>(raw);
                    if (!string.IsNullOrEmpty(dataUrl) && dataUrl.StartsWith("data:image/png;base64,", StringComparison.Ordinal))
                    {
                        byte[] bytes = Convert.FromBase64String(dataUrl["data:image/png;base64,".Length..]);
                        using var msHigh = new MemoryStream(bytes);
                        var bmpHigh = new System.Windows.Media.Imaging.BitmapImage();
                        bmpHigh.BeginInit();
                        bmpHigh.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                        bmpHigh.StreamSource = msHigh;
                        bmpHigh.EndInit();
                        bmpHigh.Freeze();
                        state.SnapshotImage.Source = bmpHigh;
                        return;
                    }
                }
                catch { }

                using var ms = new MemoryStream();
                await state.WebView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                if (ms.Length == 0) return;
                ms.Position = 0;

                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                state.SnapshotImage.Source = bmp;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MapLayoutWindow] Snapshot capture error: {ex.Message}");
            }
        }
    }
}
