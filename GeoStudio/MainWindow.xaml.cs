using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using GeoStudio.Models;
using GeoStudio.Raster;
using GeoStudio.PointCloud;

namespace GeoStudio
{
    public partial class MainWindow : Window
    {
        public ObservableCollection<LayerItem> Layers { get; set; } = new ObservableCollection<LayerItem>();
        private bool _isMapReady = false;
        private bool _isInitialized = false;
        private System.Threading.CancellationTokenSource? _rasterCts = null;
        private string? _activeRasterFilePath = null;
        public string? ActiveRasterFilePath => _activeRasterFilePath;
        private string? _activeRasterLayerId = null;
        private string? _activeRasterShaderMode = null;
        private string? _activeRasterPalette = null;
        private UI.ElevationProfileWindow? _activeProfileWindow = null;
        public UI.Dialogs.ClipRasterWindow? ActiveClipRasterWindow { get; set; }
        public UI.Dialogs.GeoprocessingWindow? ActiveClipVectorWindow { get; set; }
        public UI.Dialogs.Routing.RoutingWindow? ActiveRoutingWindow { get; set; }
        public UI.Dialogs.PointCloud.LidarClassFilterWindow? ActiveLidarClassFilterWindow { get; set; }
        public UI.Dialogs.Layout.MapLayoutWindow? ActiveMapLayoutWindow { get; set; }
        private PointCloud.PointCloudBatch? _activePointCloudBatch = null;
        public PointCloud.PointCloudBatch? ActivePointCloudBatch => _activePointCloudBatch;
        private bool _lidarClassifiedWithSmrf = false;
        private string? _activeLidarClassificationState = null;

        public CoreWebView2Environment? SharedWebViewEnvironment { get; private set; }
        public string? MapEngineDirectory { get; private set; }
        private readonly System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> _layerIpcHistory = new();
        private readonly System.Collections.Generic.List<UI.Dialogs.Navigation.MultiViewerChildWindow> _multiViewerWindows = new();

        public void FilterLidarClasses(IEnumerable<byte>? classes)
        {
            if (classes == null)
            {
                PostMessageToMap(new { action = "filterLidarClasses", classes = (object?)null });
            }
            else
            {
                var list = classes.Select(c => (int)c).ToList();
                PostMessageToMap(new { action = "filterLidarClasses", classes = list });
            }
        }

        public void StartOriginPicker(UI.Dialogs.Routing.RoutingWindow window)
        {
            ActiveRoutingWindow = window;
            PostMessageToMap(new { action = "setTool", tool = "pick_origin" });
            TxtStatus.Text = "📍 Click anywhere on the map canvas to set Origin...";
        }

        private void ApplyWebViewTheme(bool isDark)
        {
            try
            {
                if (MapWebView?.CoreWebView2 == null) return;
                string script = $"if(document.body) document.body.classList.toggle('dark-theme', {(isDark ? "true" : "false")});";
                _ = MapWebView.CoreWebView2.ExecuteScriptAsync(script);
            }
            catch { }
        }

        public MainWindow()
        {
            InitializeComponent();
            MapWebView.DefaultBackgroundColor = System.Drawing.Color.Transparent;
            _isInitialized = true;
            LayersListControl.ItemsSource = Layers;
            InitializeProjectTracking();
            SourceInitialized += (_, _) => UI.Services.ThemeService.ApplyTitleBarTheme(this);
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
            KeyDown += MainWindow_KeyDown;
        }

        private void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Z && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == System.Windows.Input.ModifierKeys.Control)
            {
                BtnUndo_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Y && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == System.Windows.Input.ModifierKeys.Control)
            {
                BtnRedo_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }

        #region Tabbed Ribbon Navigation
        private string _lastActiveRibbonTab = "Home";

        internal void RibbonTab_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is string tag)
            {
                SwitchRibbonTab(tag);
            }
        }

        internal void SwitchRibbonTab(string tabName)
        {
            if (tabName == "Project" || tabName == "File")
            {
                if (MapWebView != null) MapWebView.Visibility = Visibility.Collapsed;
                if (MainWorkspaceGrid != null) MainWorkspaceGrid.Visibility = Visibility.Collapsed;
                if (ProjectBackstage != null)
                {
                    ProjectBackstage.OpenBackstage("Open");
                }
                return;
            }

            _lastActiveRibbonTab = tabName;
            if (ProjectBackstage != null && ProjectBackstage.Visibility == Visibility.Visible)
            {
                ProjectBackstage.Visibility = Visibility.Collapsed;
            }
            if (MainWorkspaceGrid != null) MainWorkspaceGrid.Visibility = Visibility.Visible;
            if (MapWebView != null)
            {
                MapWebView.Visibility = Visibility.Visible;
            }

            if (PanelRibbonFile == null) return;

            if (PanelRibbonHome != null)
                PanelRibbonHome.Visibility = tabName == "Home" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonData != null)
                PanelRibbonData.Visibility = (tabName == "Data" || tabName == "Layer") ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonStyle != null)
                PanelRibbonStyle.Visibility = tabName == "Style" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonAnalyze != null)
                PanelRibbonAnalyze.Visibility = (tabName == "Analyze" || tabName == "Terrain") ? Visibility.Visible : Visibility.Collapsed;

            if (PanelRibbonFile != null) PanelRibbonFile.Visibility = (tabName == "File" || tabName == "Project") ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonEdit != null) PanelRibbonEdit.Visibility = tabName == "Edit" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonView != null) PanelRibbonView.Visibility = tabName == "View" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonLayer != null) PanelRibbonLayer.Visibility = tabName == "Layer" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonPlugins != null) PanelRibbonPlugins.Visibility = tabName == "Plugins" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonVector != null) PanelRibbonVector.Visibility = tabName == "Vector" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonRaster != null)
            {
                PanelRibbonRaster.Visibility = tabName == "Raster" ? Visibility.Visible : Visibility.Collapsed;
                if (tabName == "Raster") PanelRibbonRaster.IsEnabled = true;
            }
            if (PanelRibbonSatellite != null)
            {
                PanelRibbonSatellite.Visibility = tabName == "Satellite" ? Visibility.Visible : Visibility.Collapsed;
                if (tabName == "Satellite") PanelRibbonSatellite.IsEnabled = true;
            }
            if (PanelRibbonTerrain != null) PanelRibbonTerrain.Visibility = tabName == "Terrain" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonLidar != null) PanelRibbonLidar.Visibility = tabName == "LiDAR" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonProcessing != null) PanelRibbonProcessing.Visibility = tabName == "Processing" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbon3D != null) PanelRibbon3D.Visibility = tabName == "3D" ? Visibility.Visible : Visibility.Collapsed;
            if (PanelRibbonHelp != null) PanelRibbonHelp.Visibility = tabName == "Help" ? Visibility.Visible : Visibility.Collapsed;
        }

        internal void ReturnFromProjectBackstage()
        {
            if (MainWorkspaceGrid != null) MainWorkspaceGrid.Visibility = Visibility.Visible;
            if (MapWebView != null)
            {
                MapWebView.Visibility = Visibility.Visible;
            }
            var targetTab = string.IsNullOrWhiteSpace(_lastActiveRibbonTab) ? "Home" : _lastActiveRibbonTab;
            switch (targetTab)
            {
                case "Data": if (TabData != null) TabData.IsChecked = true; break;
                case "Style": if (TabStyle != null) TabStyle.IsChecked = true; break;
                case "Edit": if (TabEdit != null) TabEdit.IsChecked = true; break;
                case "Analyze": if (TabAnalyze != null) TabAnalyze.IsChecked = true; break;
                case "View": if (TabView != null) TabView.IsChecked = true; break;
                case "LiDAR": if (TabLidar != null) TabLidar.IsChecked = true; break;
                case "Vector": if (TabVector != null) TabVector.IsChecked = true; break;
                case "Raster": if (TabRaster != null) TabRaster.IsChecked = true; break;
                case "Satellite": if (TabSatellite != null) TabSatellite.IsChecked = true; break;
                case "Processing": if (TabProcessing != null) TabProcessing.IsChecked = true; break;
                case "3D": if (Tab3D != null) Tab3D.IsChecked = true; break;
                case "Plugins": if (TabPlugins != null) TabPlugins.IsChecked = true; break;
                case "Help": if (TabHelp != null) TabHelp.IsChecked = true; break;
                default: if (TabHome != null) TabHome.IsChecked = true; break;
            }
        }

        internal (string Name, string? FilePath, int LayerCount, string Crs, bool IsDirty) GetProjectBackstageInfo()
        {
            string name = string.IsNullOrWhiteSpace(_currentProjectPath)
                ? "Untitled Project"
                : Path.GetFileNameWithoutExtension(_currentProjectPath);
            string crs = TxtCrs?.Text?.Replace("CRS:", "").Trim() ?? "EPSG:4326";
            return (name, _currentProjectPath, Layers.Count, crs, _isProjectDirty);
        }

        internal string GetActiveProjectCrsDisplay()
        {
            string? raw = TxtCrs?.Text?.Replace("CRS:", "").Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                var primaryLayer = Layers.FirstOrDefault(l => l.IsVisible) ?? Layers.FirstOrDefault();
                if (primaryLayer != null) return primaryLayer.CrsDisplay;
                raw = "EPSG:4326";
            }

            string normalized = GeoStudio.Services.CrsService.NormalizeAuthorityId(raw);
            string name = GeoStudio.Services.CrsService.ResolveCrsName(normalized);
            return !string.IsNullOrWhiteSpace(name) && !string.Equals(name, normalized, StringComparison.OrdinalIgnoreCase)
                ? $"{normalized} ({name})"
                : normalized;
        }

        private void CrsStatus_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            OpenSetProjectCrsDialog();
        }

        internal void BtnToggleRibbon_Click(object sender, RoutedEventArgs e)
        {
            if (RibbonContentBorder != null)
            {
                if (RibbonContentBorder.Visibility == Visibility.Visible)
                {
                    RibbonContentBorder.Visibility = Visibility.Collapsed;
                    BtnToggleRibbon.Content = "⌄";
                }
                else
                {
                    RibbonContentBorder.Visibility = Visibility.Visible;
                    BtnToggleRibbon.Content = "⌃";
                }
            }
        }

        private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Escape && ProjectBackstage != null && ProjectBackstage.Visibility == Visibility.Visible)
            {
                ProjectBackstage.CloseBackstage();
                e.Handled = true;
                return;
            }

            var ctrl = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0;
            var shift = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0;
            var alt = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) != 0;

            if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.N) { MenuNewProject_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.O) { MenuOpenProject_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.S) { MenuSaveProject_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && shift && !alt && e.Key == System.Windows.Input.Key.S) { MenuSaveProjectAs_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.P) { BtnPrint_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.Z) { BtnUndo_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.Y) { BtnRedo_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.E) { BtnToggleEdit_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.Q) { MenuExit_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && shift && !alt && e.Key == System.Windows.Input.Key.R) { BtnAddRaster_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && shift && !alt && e.Key == System.Windows.Input.Key.V) { BtnAddVector_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && shift && !alt && e.Key == System.Windows.Input.Key.F) { BtnZoomFull_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && shift && !alt && e.Key == System.Windows.Input.Key.W) { BtnSplit_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && alt && !shift && e.Key == System.Windows.Input.Key.P) { MenuPythonConsole_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (ctrl && alt && !shift && e.Key == System.Windows.Input.Key.T) { MenuProcessingToolbox_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.F5) { BtnRefresh_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.F6) { BtnIdentify_Click(this, new RoutedEventArgs()); e.Handled = true; }
        }
        #endregion

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            InitializeTelemetry();
            try { new GeoStudio.UI.Services.DynamicRibbonManager(this).InitializeRibbonState(); } catch { }
            Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "0x00FFFFFF");
            try
            {
                UpdateLayerCount();

                string mapEngineDir = "";
                foreach (var cand in ProjectPaths.Directories.GetMapEngineCandidates())
                {
                    if (Directory.Exists(cand)) { mapEngineDir = cand; break; }
                }
                if (string.IsNullOrEmpty(mapEngineDir))
                    mapEngineDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebView", "MapEngine");

                bool webViewRuntimeAvailable = true;
                try
                {
                    _ = CoreWebView2Environment.GetAvailableBrowserVersionString();
                }
                catch (WebView2RuntimeNotFoundException)
                {
                    webViewRuntimeAvailable = false;
                    MessageBox.Show(
                        "Microsoft Edge WebView2 Runtime is not installed on this system.\n\n" +
                        "Please install the Microsoft Edge WebView2 Evergreen Runtime (x64) to display the map canvas.",
                        "WebView2 Runtime Missing",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                catch { }

                bool initialized = false;
                for (int attempt = 0; attempt < 3 && !initialized && webViewRuntimeAvailable; attempt++)
                {
                    try
                    {
                        string folder = attempt == 0
                            ? Path.Combine(Path.GetTempPath(), "GeoStudio", $"WV2_{Environment.ProcessId}")
                            : Path.Combine(Path.GetTempPath(), "GeoStudio", $"WV2_{Guid.NewGuid():N}");

                        Directory.CreateDirectory(folder);
                        var options = new CoreWebView2EnvironmentOptions();
                        if (attempt < 2)
                        {
                            options.AdditionalBrowserArguments = "--enable-gpu-rasterization --enable-zero-copy --ignore-gpu-blocklist --enable-webgl --enable-webgl2-compute-context --enable-features=CanvasOopRasterization";
                        }
                        var env = await CoreWebView2Environment.CreateAsync(null, folder, options);
                        SharedWebViewEnvironment = env;
                        var controllerOptions = env.CreateCoreWebView2ControllerOptions();
                        controllerOptions.DefaultBackgroundColor = System.Drawing.Color.Transparent;
                        await MapWebView.EnsureCoreWebView2Async(env, controllerOptions);
                        MapWebView.DefaultBackgroundColor = System.Drawing.Color.Transparent;
                        initialized = true;
                    }
                    catch
                    {
                        await System.Threading.Tasks.Task.Delay(150);
                    }
                }

                if (MapWebView.CoreWebView2 != null)
                {
                    MapWebView.AllowExternalDrop = true;
                    MapWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                    MapWebView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;
                    MapWebView.CoreWebView2.NavigationCompleted += (_, _) => ApplyWebViewTheme(UI.Services.ThemeService.IsDarkActive);
                    UI.Services.ThemeService.ThemeChanged += dark => Dispatcher.InvokeAsync(() => ApplyWebViewTheme(dark));

                    GdalRasterService.OverviewReady += (filePath, previewUrl) =>
                    {
                        Dispatcher.InvokeAsync(() =>
                        {
                            if (ProgressBarFileLoad != null) ProgressBarFileLoad.Visibility = Visibility.Collapsed;
                            var matchingLayers = Layers
                                .Where(l => string.Equals(l.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                                .ToList();

                            foreach (var lyr in matchingLayers)
                            {
                                TxtStatus.Text = $"Rendered: {Path.GetFileName(filePath)} (Overview ready)";
                                PostMessageToMap(new
                                {
                                    action = "updateRasterOverview",
                                    id = lyr.Id,
                                    imageUrl = previewUrl,
                                    imageUri = previewUrl,
                                    shaderMode = lyr.ShaderMode ?? _activeRasterShaderMode,
                                    palette = lyr.Palette ?? _activeRasterPalette,
                                    minElev = lyr.MinElevation,
                                    maxElev = lyr.MaxElevation,
                                    isElevation = lyr.IsElevation,
                                    visible = lyr.IsVisible
                                });
                            }
                        });
                    };

                    string rasterCacheDir = GdalRasterService.GetCacheDirectory();
                    MapWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                        ProjectPaths.Hosts.Cache,
                        rasterCacheDir,
                        Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);

                    MapEngineDirectory = mapEngineDir;
                    if (Directory.Exists(mapEngineDir))
                    {
                        MapWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                            ProjectPaths.Hosts.MapEngine,
                            mapEngineDir,
                            Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);

                        MapWebView.CoreWebView2.Navigate(ProjectPaths.Urls.MapEngineIndex);
                    }
                    else
                    {
                        string htmlPath = Path.Combine(mapEngineDir, "index.html");
                        if (File.Exists(htmlPath))
                        {
                            MapWebView.CoreWebView2.Navigate(new Uri(htmlPath).AbsoluteUri);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Map initialization warning: {ex.Message}";
            }
        }

        public void PostMessageToMap(object payload)
        {
            if (!_isMapReady || MapWebView.CoreWebView2 == null) return;
            string json = JsonSerializer.Serialize(payload);
            RecordLayerIpcMessage(json);
            MapWebView.CoreWebView2.PostWebMessageAsJson(json);
        }

        protected override void OnClosed(EventArgs e)
        {
            foreach (var win in _multiViewerWindows.ToArray())
            {
                try { win.Close(); } catch { }
            }
            _multiViewerWindows.Clear();
            base.OnClosed(e);
        }
    }
}