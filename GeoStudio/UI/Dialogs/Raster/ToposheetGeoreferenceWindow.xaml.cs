using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using GeoStudio.Models;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class ToposheetGeoreferenceWindow : Window
    {
        private readonly MainWindow? _main;
        public ObservableCollection<GcpPointItem> GcpList { get; } = new();

        private string? _imagePath;
        private string? _outputPath;
        private double _imgWidth;
        private double _imgHeight;
        private BitmapSource? _loadedBitmap;

        // Zoom / focus state in image pixel coordinates
        private double _focusPx;
        private double _focusPy;
        private double _zoomFactor = 2.0;

        // Reference layer (optional, from MainWindow)
        private double[]? _refBounds;
        private BitmapSource? _refBitmap;

        // Rectification settings
        private string _selectedCrs = "EPSG:4326";
        private string _selectedMethod = "affine";
        private string _selectedResample = "bilinear";
        private JsonElement? _lastCalculatedBounds;

        public ToposheetGeoreferenceWindow() : this(Application.Current.MainWindow as MainWindow, null) { }

        public ToposheetGeoreferenceWindow(MainWindow? main) : this(main, null) { }

        public ToposheetGeoreferenceWindow(MainWindow? main, string? initialImagePath)
        {
            InitializeComponent();
            _main = main;
            if (main != null)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = main.Left + Math.Max(0, (main.ActualWidth - Width) / 2.0);
                Top = main.Top + Math.Max(0, (main.ActualHeight - Height) / 2.0);
            }

            GridGcps.ItemsSource = GcpList;
            GcpList.CollectionChanged += (s, e) =>
            {
                RecomputeGcpErrors();
                RenderEntireOverlay();
            };

            LoadReferenceFromMain();

            string? pathToLoad = initialImagePath;
            if (string.IsNullOrEmpty(pathToLoad) && _main != null && !string.IsNullOrEmpty(_main.ActiveRasterFilePath))
                pathToLoad = _main.ActiveRasterFilePath;

            if (!string.IsNullOrEmpty(pathToLoad) && File.Exists(pathToLoad))
                LoadImageForRectification(pathToLoad);
        }

        public void LoadImageForRectification(string path)
        {
            if (!File.Exists(path)) return;
            _imagePath = path;
            string dir = Path.GetDirectoryName(path) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) ext = ".tif";
            _outputPath = Path.Combine(dir, $"{stem}_georef{ext}");

            Title = $"Image Rectifier [Automatic] ({Path.GetFileName(path)})";

            _loadedBitmap = LoadBitmapWithGdalFallback(path, out int w, out int h);
            _imgWidth = w;
            _imgHeight = h;

            ImgEntire.Source = _loadedBitmap;
            ImgZoomed.Source = _loadedBitmap;
            ImgZoomed.Width = _imgWidth;
            ImgZoomed.Height = _imgHeight;

            _focusPx = _imgWidth / 2.0;
            _focusPy = _imgHeight / 2.0;
            _zoomFactor = 0;

            TxtPixelX.Text = _focusPx.ToString("F0", CultureInfo.InvariantCulture);
            TxtPixelY.Text = _focusPy.ToString("F0", CultureInfo.InvariantCulture);

            TxtStatus.Text = $"Loaded {Path.GetFileName(path)} ({_imgWidth:F0} × {_imgHeight:F0} px). Click in Zoomed View to pick pixel coordinates.";
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_zoomFactor <= 0 && BorderZoomedView.ActualWidth > 1 && _imgWidth > 0)
                    _zoomFactor = Math.Clamp(BorderZoomedView.ActualWidth / (_imgWidth * 0.30), 0.15, 2.0);
                else if (_zoomFactor <= 0)
                    _zoomFactor = 0.5;

                RenderZoomedView();
                RenderEntireOverlay();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private static BitmapSource? LoadBitmapWithGdalFallback(string path, out int width, out int height)
        {
            width = 0;
            height = 0;
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is ".jpg" or ".jpeg" or ".png" or ".bmp")
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(path, UriKind.Absolute);
                    bmp.EndInit();
                    bmp.Freeze();
                    width = bmp.PixelWidth;
                    height = bmp.PixelHeight;
                    return bmp;
                }
            }
            catch { }

            try
            {
                GeoStudio.Raster.GdalCacheManager.Initialize();
                using var ds = OSGeo.GDAL.Gdal.Open(path, OSGeo.GDAL.Access.GA_ReadOnly);
                if (ds != null)
                {
                    width = ds.RasterXSize;
                    height = ds.RasterYSize;
                    int maxDim = 2048;
                    int outW = width;
                    int outH = height;
                    if (outW > maxDim || outH > maxDim)
                    {
                        double scale = Math.Min((double)maxDim / outW, (double)maxDim / outH);
                        outW = Math.Max(1, (int)(outW * scale));
                        outH = Math.Max(1, (int)(outH * scale));
                    }

                    int bands = Math.Min(3, ds.RasterCount);
                    byte[] rgb = new byte[outW * outH * 3];
                    byte[] bandBuf = new byte[outW * outH];
                    for (int b = 0; b < 3; b++)
                    {
                        int bandIdx = Math.Min(b + 1, bands);
                        using var band = ds.GetRasterBand(bandIdx);
                        band.ReadRaster(0, 0, width, height, bandBuf, outW, outH, 0, 0);
                        for (int i = 0; i < bandBuf.Length; i++)
                            rgb[i * 3 + b] = bandBuf[i];
                    }

                    var wb = BitmapSource.Create(outW, outH, 96, 96, PixelFormats.Rgb24, null, rgb, outW * 3);
                    wb.Freeze();
                    return wb;
                }
            }
            catch { }

            return null;
        }

        private void LoadReferenceFromMain()
        {
            if (_main == null) return;
            var refLayer = _main.Layers.FirstOrDefault(l =>
                (l.Type == LayerType.Raster || l.Type == LayerType.Elevation) &&
                l.BoundingBox != null && l.BoundingBox.Length == 4 &&
                !string.Equals(l.FilePath, _imagePath, StringComparison.OrdinalIgnoreCase));

            if (refLayer != null && File.Exists(refLayer.FilePath))
            {
                try
                {
                    _refBounds = refLayer.BoundingBox;
                    _refBitmap = LoadBitmapWithGdalFallback(refLayer.FilePath, out _, out _);
                    ImgReference.Source = _refBitmap;
                    TxtReferenceHint.Visibility = _refBitmap != null ? Visibility.Collapsed : Visibility.Visible;
                }
                catch { }
            }
        }

        private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RenderZoomedView();
            RenderEntireOverlay();
        }

        private void RenderZoomedView()
        {
            if (_loadedBitmap == null || _imgWidth <= 0 || _imgHeight <= 0) return;
            double vw = BorderZoomedView.ActualWidth;
            double vh = BorderZoomedView.ActualHeight;
            if (vw <= 1 || vh <= 1) return;

            if (_zoomFactor <= 0)
                _zoomFactor = Math.Clamp(vw / (_imgWidth * 0.30), 0.15, 2.0);

            ZoomScale.ScaleX = _zoomFactor;
            ZoomScale.ScaleY = _zoomFactor;

            ZoomTranslate.X = (vw / 2.0) - (_focusPx * _zoomFactor);
            ZoomTranslate.Y = (vh / 2.0) - (_focusPy * _zoomFactor);

            // Center dashed crosshair
            LineCrossV.X1 = vw / 2.0;
            LineCrossV.X2 = vw / 2.0;
            LineCrossV.Y1 = 0;
            LineCrossV.Y2 = vh;

            LineCrossH.X1 = 0;
            LineCrossH.X2 = vw;
            LineCrossH.Y1 = vh / 2.0;
            LineCrossH.Y2 = vh / 2.0;

            // Remove old GCP markers (keep the 2 crosshair lines)
            for (int i = CanvasZoomedOverlay.Children.Count - 1; i >= 0; i--)
            {
                if (CanvasZoomedOverlay.Children[i] != LineCrossV && CanvasZoomedOverlay.Children[i] != LineCrossH)
                    CanvasZoomedOverlay.Children.RemoveAt(i);
            }

            foreach (var gcp in GcpList)
            {
                double sx = (vw / 2.0) + (gcp.PixelX - _focusPx) * _zoomFactor;
                double sy = (vh / 2.0) + (gcp.PixelY - _focusPy) * _zoomFactor;
                if (sx >= -10 && sx <= vw + 10 && sy >= -10 && sy <= vh + 10)
                {
                    var marker = new Ellipse
                    {
                        Width = 10, Height = 10,
                        Stroke = Brushes.Red, StrokeThickness = 2,
                        Fill = new SolidColorBrush(Color.FromArgb(120, 255, 255, 0))
                    };
                    Canvas.SetLeft(marker, sx - 5);
                    Canvas.SetTop(marker, sy - 5);
                    CanvasZoomedOverlay.Children.Add(marker);

                    var lbl = new TextBlock
                    {
                        Text = gcp.Name, FontSize = 10, FontWeight = FontWeights.Bold,
                        Foreground = Brushes.DarkRed, Background = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255))
                    };
                    Canvas.SetLeft(lbl, sx + 6);
                    Canvas.SetTop(lbl, sy - 7);
                    CanvasZoomedOverlay.Children.Add(lbl);
                }
            }
        }

        private void RenderEntireOverlay()
        {
            CanvasEntireOverlay.Children.Clear();
            if (_loadedBitmap == null || _imgWidth <= 0 || _imgHeight <= 0) return;

            double cw = BorderEntireImage.ActualWidth;
            double ch = BorderEntireImage.ActualHeight;
            if (cw <= 1 || ch <= 1) return;

            double scale = Math.Min(cw / _imgWidth, ch / _imgHeight);
            double drawW = _imgWidth * scale;
            double drawH = _imgHeight * scale;
            double offX = (cw - drawW) / 2.0;
            double offY = (ch - drawH) / 2.0;

            // Blue grid & yellow border (matching Global Mapper Image Rectifier style)
            int cols = 20;
            int rows = 16;
            for (int c = 1; c < cols; c++)
            {
                double x = offX + (drawW * c / cols);
                CanvasEntireOverlay.Children.Add(new Line
                {
                    X1 = x, Y1 = offY, X2 = x, Y2 = offY + drawH,
                    Stroke = new SolidColorBrush(Color.FromArgb(150, 0, 60, 255)),
                    StrokeThickness = 1
                });
            }
            for (int r = 1; r < rows; r++)
            {
                double y = offY + (drawH * r / rows);
                CanvasEntireOverlay.Children.Add(new Line
                {
                    X1 = offX, Y1 = y, X2 = offX + drawW, Y2 = y,
                    Stroke = new SolidColorBrush(Color.FromArgb(150, 0, 60, 255)),
                    StrokeThickness = 1
                });
            }

            var borderRect = new Rectangle
            {
                Width = drawW, Height = drawH,
                Stroke = Brushes.Gold, StrokeThickness = 1.5
            };
            Canvas.SetLeft(borderRect, offX);
            Canvas.SetTop(borderRect, offY);
            CanvasEntireOverlay.Children.Add(borderRect);

            // Zoomed viewport indicator box
            double vw = BorderZoomedView.ActualWidth;
            double vh = BorderZoomedView.ActualHeight;
            if (vw > 1 && vh > 1 && _zoomFactor > 0)
            {
                double spanPxW = vw / _zoomFactor;
                double spanPxH = vh / _zoomFactor;
                double zx = offX + Math.Max(0, (_focusPx - spanPxW / 2.0) * scale);
                double zy = offY + Math.Max(0, (_focusPy - spanPxH / 2.0) * scale);
                double zw = Math.Min(drawW, spanPxW * scale);
                double zh = Math.Min(drawH, spanPxH * scale);

                var zoomBox = new Rectangle
                {
                    Width = Math.Max(4, zw), Height = Math.Max(4, zh),
                    Stroke = Brushes.Red, StrokeThickness = 1.5
                };
                Canvas.SetLeft(zoomBox, zx);
                Canvas.SetTop(zoomBox, zy);
                CanvasEntireOverlay.Children.Add(zoomBox);
            }

            // GCP markers
            foreach (var gcp in GcpList)
            {
                double gx = offX + gcp.PixelX * scale;
                double gy = offY + gcp.PixelY * scale;
                var dot = new Ellipse { Width = 6, Height = 6, Fill = Brushes.Red, Stroke = Brushes.White, StrokeThickness = 1 };
                Canvas.SetLeft(dot, gx - 3);
                Canvas.SetTop(dot, gy - 3);
                CanvasEntireOverlay.Children.Add(dot);
            }
        }

        private void EntireImage_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_imgWidth <= 0 || _imgHeight <= 0) return;
            double cw = BorderEntireImage.ActualWidth;
            double ch = BorderEntireImage.ActualHeight;
            double scale = Math.Min(cw / _imgWidth, ch / _imgHeight);
            double drawW = _imgWidth * scale;
            double drawH = _imgHeight * scale;
            double offX = (cw - drawW) / 2.0;
            double offY = (ch - drawH) / 2.0;

            Point p = e.GetPosition(BorderEntireImage);
            _focusPx = Math.Clamp((p.X - offX) / scale, 0, _imgWidth);
            _focusPy = Math.Clamp((p.Y - offY) / scale, 0, _imgHeight);

            TxtPixelX.Text = _focusPx.ToString("F1", CultureInfo.InvariantCulture);
            TxtPixelY.Text = _focusPy.ToString("F1", CultureInfo.InvariantCulture);

            RenderZoomedView();
            RenderEntireOverlay();
        }

        private void ZoomedView_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_imgWidth <= 0 || _imgHeight <= 0) return;
            double vw = BorderZoomedView.ActualWidth;
            double vh = BorderZoomedView.ActualHeight;
            Point p = e.GetPosition(BorderZoomedView);

            double clickedPx = Math.Clamp(_focusPx + (p.X - vw / 2.0) / _zoomFactor, 0, _imgWidth);
            double clickedPy = Math.Clamp(_focusPy + (p.Y - vh / 2.0) / _zoomFactor, 0, _imgHeight);

            _focusPx = clickedPx;
            _focusPy = clickedPy;

            TxtPixelX.Text = clickedPx.ToString("F1", CultureInfo.InvariantCulture);
            TxtPixelY.Text = clickedPy.ToString("F1", CultureInfo.InvariantCulture);

            RenderZoomedView();
            RenderEntireOverlay();
            TxtStatus.Text = $"Picked Pixel: ({clickedPx:F1}, {clickedPy:F1}) | Zoom: {_zoomFactor:F1}x";
        }

        private void ZoomedView_MouseMove(object sender, MouseEventArgs e)
        {
            if (_imgWidth <= 0 || _imgHeight <= 0) return;
            double vw = BorderZoomedView.ActualWidth;
            double vh = BorderZoomedView.ActualHeight;
            Point p = e.GetPosition(BorderZoomedView);

            double px = _focusPx + (p.X - vw / 2.0) / _zoomFactor;
            double py = _focusPy + (p.Y - vh / 2.0) / _zoomFactor;
            if (px >= 0 && px <= _imgWidth && py >= 0 && py <= _imgHeight)
                TxtStatus.Text = $"Cursor Pixel: ({px:F1}, {py:F1}) | Zoom: {_zoomFactor:F1}x (Scroll to zoom, Click to pick)";
        }

        private void ZoomedView_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_imgWidth <= 0 || _imgHeight <= 0) return;
            _zoomFactor = e.Delta > 0
                ? Math.Min(32.0, _zoomFactor * 1.25)
                : Math.Max(0.05, _zoomFactor / 1.25);
            RenderZoomedView();
            RenderEntireOverlay();
        }

        private void ReferenceView_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_refBitmap == null || _refBounds == null || _refBounds.Length != 4) return;
            double rw = BorderReferenceView.ActualWidth;
            double rh = BorderReferenceView.ActualHeight;
            double bw = _refBitmap.PixelWidth;
            double bh = _refBitmap.PixelHeight;
            if (bw <= 0 || bh <= 0) return;

            double scale = Math.Min(rw / bw, rh / bh);
            double drawW = bw * scale;
            double drawH = bh * scale;
            double offX = (rw - drawW) / 2.0;
            double offY = (rh - drawH) / 2.0;

            Point p = e.GetPosition(BorderReferenceView);
            double nx = Math.Clamp((p.X - offX) / drawW, 0, 1);
            double ny = Math.Clamp((p.Y - offY) / drawH, 0, 1);

            double lon = _refBounds[0] + nx * (_refBounds[2] - _refBounds[0]);
            double lat = _refBounds[3] - ny * (_refBounds[3] - _refBounds[1]);

            TxtGroundX.Text = lon.ToString("F6", CultureInfo.InvariantCulture);
            TxtGroundY.Text = lat.ToString("F6", CultureInfo.InvariantCulture);
            TxtStatus.Text = $"Picked Reference Coords: Lon {lon:F6}, Lat {lat:F6}";
        }

        private void MenuOpenImage_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Image to Rectify",
                Filter = "Images & Rasters (*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff)|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
                LoadImageForRectification(dlg.FileName);
        }

        private void MenuMethod_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem clicked && clicked.Tag is string tag)
            {
                _selectedMethod = tag;
                MenuMethodAffine.IsChecked = tag == "affine";
                MenuMethodPoly2.IsChecked = tag == "polynomial_2";
                MenuMethodTps.IsChecked = tag == "tps";
            }
        }

        private void MenuResample_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem clicked && clicked.Tag is string tag)
            {
                _selectedResample = tag;
                MenuResampleBilinear.IsChecked = tag == "bilinear";
                MenuResampleCubic.IsChecked = tag == "cubic";
                MenuResampleNear.IsChecked = tag == "near";
            }
        }

        private void BtnSelectProjection_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SelectProjectionWindow(_selectedCrs) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _selectedCrs = dlg.SelectedEpsg;
                TxtProjection.Text = dlg.SelectedDescription;
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            var main = _main ?? Application.Current?.MainWindow as MainWindow;
            if (main != null)
            {
                main.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (main.WindowState == WindowState.Minimized)
                        main.WindowState = WindowState.Normal;
                    main.Activate();
                    main.Focus();
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
        }

        private void BtnHelp_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show(
                "Image Rectifier Quick Guide:\n\n" +
                "1. Click in 'Entire Image' to jump to a region, or scroll in 'Zoomed View' to zoom in/out.\n" +
                "2. Click in 'Zoomed View' to capture exact Pixel X / Pixel Y coordinates.\n" +
                "3. Enter X/Easting/Lon and Y/Northing/Lat (decimal degrees or DMS, e.g. 72° 30' 00\" E).\n" +
                "4. Click 'Add Point to List'. Add at least 3–4 well-distributed GCPs.\n" +
                "5. Double-click any row in the GCP table to center Zoomed View on that point.\n" +
                "6. Click 'OK' or 'Apply' to rectify and load the GeoTIFF onto the map.",
                "Image Rectifier Help", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
