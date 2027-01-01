using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Wpf;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class MapLayoutWindow : Window
    {
        private const double MmToPx = MapLayoutElementRenderer.MmToPx;
        private const double MarginMm = 10.0;

        private readonly MainWindow _mainWindow;
        public ObservableCollection<LayoutElementModel> Elements { get; } = new();

        private PagePreset _pagePreset = PagePreset.All[0];
        private bool _isLandscape = true;
        private string _currentTemplateName = "A4 Landscape Classic";
        private double _canvasZoom = 0.85;
        private bool _isUpdatingUi = false;
        private string? _activatedMapFrameId;
        private bool IsAnyMapActivated => _activatedMapFrameId != null;

        private LayoutElementModel? _selectedElement;
        private readonly List<LayoutElementModel> _selectedElements = new();
        private readonly Dictionary<string, FrameworkElement> _elementContainers = new();

        private sealed class MapFrameState
        {
            public required string ElementId { get; init; }
            public WebView2? WebView { get; set; }
            public System.Windows.Controls.Image? SnapshotImage { get; set; }
            public Canvas? GridOverlay { get; set; }
            public Canvas? ExtentOverlay { get; set; }
            public Grid? InnerGrid { get; set; }
            public Border? OverlayCatcher { get; set; }
            public Grid? FrameContainer { get; set; }
            public bool IsWebViewReady { get; set; }
            public int SnapshotVersion { get; set; }
            public double[]? Center { get; set; }
            public double? Resolution { get; set; }
        }

        private readonly Dictionary<string, MapFrameState> _mapFrames = new();
        private double[]? _defaultMapCenter;
        private double? _defaultMapResolution;
        private string? _mapCrs;

        // Drag / Resize state
        private bool _isDragging = false;
        private string? _resizeHandle = null;
        private Point _dragStartMousePagePx;
        private double _dragOrigXMm, _dragOrigYMm, _dragOrigWMm, _dragOrigHMm;
        private readonly Dictionary<string, (double X, double Y)> _multiDragOrigPositions = new();

        public MapLayoutWindow(MainWindow mainWindow)
        {
            InitializeComponent();
            _mainWindow = mainWindow;

            _isUpdatingUi = true;
            CmbPageSize.ItemsSource = PagePreset.All.Select(p => p.Name).ToList();
            CmbPageSize.SelectedIndex = 0;
            LstContents.ItemsSource = Elements;
            _isUpdatingUi = false;

            Loaded += MapLayoutWindow_Loaded;
            KeyDown += MapLayoutWindow_KeyDown;
            Closed += MapLayoutWindow_Closed;
        }

        private void MapLayoutWindow_Closed(object? sender, EventArgs e)
        {
            DisposeAllMapFrames();

            if (_mainWindow.IsLoaded)
            {
                _mainWindow.PostMessageToMap(new { action = "refresh" });
            }
        }

        private void DisposeAllMapFrames()
        {
            foreach (var id in _mapFrames.Keys.ToList())
                DisposeMapFrame(id);
        }

        private void DisposeMapFrame(string elementId)
        {
            if (!_mapFrames.TryGetValue(elementId, out var state)) return;
            if (state.WebView != null)
            {
                if (state.WebView.CoreWebView2 != null)
                    state.WebView.CoreWebView2.WebMessageReceived -= MapWebView_WebMessageReceived;
                if (state.WebView.Parent is Panel p)
                    p.Children.Remove(state.WebView);
                state.WebView.Dispose();
                state.WebView = null;
            }
            _mapFrames.Remove(elementId);
        }

        private LayoutElementModel? GetPrimaryMapFrame()
            => Elements.FirstOrDefault(e => e.Kind == LayoutItemKind.MapFrame);

        private LayoutElementModel? GetActiveOrSelectedMapFrame()
        {
            if (_activatedMapFrameId != null)
            {
                var active = Elements.FirstOrDefault(e => e.Id == _activatedMapFrameId && e.Kind == LayoutItemKind.MapFrame);
                if (active != null) return active;
            }
            if (_selectedElement?.Kind == LayoutItemKind.MapFrame)
                return _selectedElement;
            return GetPrimaryMapFrame();
        }

        private MapFrameState? GetMapFrameState(LayoutElementModel? model)
            => model != null && _mapFrames.TryGetValue(model.Id, out var s) ? s : null;

        private (double[]? Center, double? Resolution) GetMapCamera(LayoutElementModel? model)
        {
            var state = GetMapFrameState(model);
            return (state?.Center ?? _defaultMapCenter, state?.Resolution ?? _defaultMapResolution);
        }

        private void MapLayoutWindow_Loaded(object sender, RoutedEventArgs e)
        {
            var cam = _mainWindow.GetLastCameraState();
            _defaultMapCenter = cam.Center;
            _defaultMapResolution = cam.Resolution;
            _mapCrs = _mainWindow.GetActiveProjectCrsDisplay();

            ApplyTemplate("A4 Landscape Classic");
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(FitPageToViewport));
        }

        private void MapLayoutWindow_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && IsAnyMapActivated)
            {
                SetMapActivated(false);
                e.Handled = true;
            }
            else if (e.Key == Key.Delete && _selectedElement != null && !IsAnyMapActivated &&
                     Keyboard.FocusedElement is not TextBox)
            {
                BtnDeleteSelected_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.D0 && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                FitPageToViewport();
                e.Handled = true;
            }
            else if (e.Key == Key.G && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                BtnUngroupSelected_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.G && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                BtnGroupSelected_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }

        public void SyncFromMainMap()
        {
            _mapCrs = _mainWindow.GetActiveProjectCrsDisplay();
            var cam = _mainWindow.GetLastCameraState();
            if (cam.Center != null) _defaultMapCenter = cam.Center;
            if (cam.Resolution.HasValue) _defaultMapResolution = cam.Resolution;

            foreach (var mapFrame in Elements.Where(e => e.Kind == LayoutItemKind.MapFrame))
            {
                var state = GetMapFrameState(mapFrame);
                if (state == null) continue;

                if (mapFrame.LockMapExtent)
                {
                    ReplayMapLayersOnly(mapFrame, state);
                }
                else
                {
                    if (cam.Center != null) state.Center = cam.Center;
                    if (cam.Resolution.HasValue) state.Resolution = cam.Resolution;
                    ReplayMapLayersAndCamera(mapFrame, state);
                }
                _ = ScheduleMapSnapshotCaptureAsync(state, 350);
            }

            RefreshDynamicElements();
        }

        private double PageWidthMm => _isLandscape ? Math.Max(_pagePreset.WidthMm, _pagePreset.HeightMm) : Math.Min(_pagePreset.WidthMm, _pagePreset.HeightMm);
        private double PageHeightMm => _isLandscape ? Math.Min(_pagePreset.WidthMm, _pagePreset.HeightMm) : Math.Max(_pagePreset.WidthMm, _pagePreset.HeightMm);

        private void UpdatePageGeometry()
        {
            double wPx = PageWidthMm * MmToPx;
            double hPx = PageHeightMm * MmToPx;
            PaperHost.Width = wPx;
            PaperHost.Height = hPx;
            PageCanvas.Width = wPx;
            PageCanvas.Height = hPx;
            SnapGuideCanvas.Width = wPx;
            SnapGuideCanvas.Height = hPx;
            SelectionOverlayCanvas.Width = wPx;
            SelectionOverlayCanvas.Height = hPx;

            string orient = _isLandscape ? "Landscape" : "Portrait";
            TxtStatusPage.Text = $"{_pagePreset.Name} {orient} ({PageWidthMm:0} × {PageHeightMm:0} mm)";
        }

        private void ApplyTemplate(string templateName)
        {
            _currentTemplateName = templateName;
            _isUpdatingUi = true;
            if (templateName == "A3 Survey / Engineering")
            {
                _pagePreset = PagePreset.All.First(p => p.Name == "A3");
                CmbPageSize.SelectedItem = "A3";
                _isLandscape = true;
                CmbOrientation.SelectedIndex = 0;
            }
            else if (templateName == "Portrait Report")
            {
                _pagePreset = PagePreset.All.First(p => p.Name == "A4");
                CmbPageSize.SelectedItem = "A4";
                _isLandscape = false;
                CmbOrientation.SelectedIndex = 1;
            }
            else if (templateName == "A4 Landscape Classic" || templateName == "Clean Map + Legend" || templateName == "Main + Inset Overview")
            {
                _pagePreset = PagePreset.All.First(p => p.Name == "A4");
                CmbPageSize.SelectedItem = "A4";
                _isLandscape = true;
                CmbOrientation.SelectedIndex = 0;
            }
            _isUpdatingUi = false;

            SetMapActivated(false);
            DisposeAllMapFrames();
            UpdatePageGeometry();
            Elements.Clear();
            foreach (var el in LayoutTemplateFactory.CreateTemplate(templateName, PageWidthMm, PageHeightMm))
            {
                Elements.Add(el);
            }

            RebuildPageCanvas();
            SelectElement(Elements.FirstOrDefault(e => e.Kind == LayoutItemKind.MapFrame));
        }

        private void CanvasScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                SetZoom(_canvasZoom * (e.Delta > 0 ? 1.12 : 0.89));
                e.Handled = true;
            }
        }

        private void BtnZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_canvasZoom * 1.15);
        private void BtnZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_canvasZoom * 0.87);
        private void BtnZoomFit_Click(object sender, RoutedEventArgs e) => FitPageToViewport();

        private void FitPageToViewport()
        {
            double availW = Math.Max(300, CanvasScrollViewer.ActualWidth - 90);
            double availH = Math.Max(250, CanvasScrollViewer.ActualHeight - 90);
            double scale = Math.Min(availW / (PageWidthMm * MmToPx), availH / (PageHeightMm * MmToPx));
            SetZoom(Math.Clamp(scale, 0.25, 2.0));
        }

        private void SetZoom(double z)
        {
            _canvasZoom = Math.Clamp(z, 0.2, 3.0);
            PageScaleTransform.ScaleX = _canvasZoom;
            PageScaleTransform.ScaleY = _canvasZoom;
            TxtZoomPct.Text = $"{_canvasZoom * 100:0}%";
        }
    }
}
