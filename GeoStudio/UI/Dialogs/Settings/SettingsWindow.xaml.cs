using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Python;
using GeoStudio.Services;
using GeoStudio.UI.Dialogs.Layers;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Settings
{
    public enum SettingsSectionTab
    {
        System = 0,
        Map = 1,
        Raster = 2,
        Environment = 3,
        Engines = 4
    }

    public partial class SettingsWindow : Window
    {
        private readonly Action? _onGpuStatus;
        private readonly Action? _onClearCache;
        private readonly Action? _onOpenOfflineBasemap;
        private readonly Action? _onResetLayout;

        public GeoStudioSettings? SavedSettings { get; private set; }

        public SettingsWindow(
            SettingsSectionTab initialTab = SettingsSectionTab.System,
            Action? onGpuStatus = null,
            Action? onClearCache = null,
            Action? onOpenOfflineBasemap = null,
            Action? onResetLayout = null)
        {
            _onGpuStatus = onGpuStatus;
            _onClearCache = onClearCache;
            _onOpenOfflineBasemap = onOpenOfflineBasemap;
            _onResetLayout = onResetLayout;

            InitializeComponent();
            PopulateDefaultCrsOptions();
            SourceInitialized += (_, _) => UI.Services.ThemeService.ApplyTitleBarTheme(this);
            TabsSettings.SelectedIndex = (int)initialTab;
            LoadFromCurrent();
        }

        private void PopulateDefaultCrsOptions()
        {
            CmbDefaultCrs.Items.Clear();
            CmbDefaultCrs.Items.Add("EPSG:4326");
            CmbDefaultCrs.Items.Add("EPSG:3857");

            for (int zone = 1; zone <= 60; zone++)
                CmbDefaultCrs.Items.Add($"EPSG:{32600 + zone}");

            for (int zone = 1; zone <= 60; zone++)
                CmbDefaultCrs.Items.Add($"EPSG:{32700 + zone}");
        }

        private void LoadFromCurrent()
        {
            var s = GeoStudioSettingsService.Current;

            TxtMaxThreads.Text = s.MaxWorkerThreads.ToString();
            TxtRamLimit.Text = s.RamCacheLimitMb.ToString();
            ChkDebugLogging.IsChecked = s.DebugLoggingEnabled;

            CmbDefaultCrs.Text = s.DefaultCrs;
            SelectComboValue(CmbDistanceUnit, s.DistanceUnit);
            SelectComboValue(CmbAreaUnit, s.AreaUnit);
            TxtCoordDecimals.Text = s.CoordinateDecimals.ToString();
            TxtBasemapCacheDir.Text = s.BasemapCacheDirectory;
            TxtBasemapCacheLimit.Text = s.BasemapCacheLimitMb.ToString();

            SelectComboValue(CmbResampling, s.DefaultResampling);
            SelectComboValue(CmbStretchType, s.DefaultStretchType);
            TxtNoDataColor.Text = s.DefaultNoDataColorHex;
            ChkAutoPyramids.IsChecked = s.AutoBuildPyramids;
            SelectComboValue(CmbPyramidCompression, s.PyramidCompression);
            SelectComboValue(CmbSensorPreset, s.DefaultSensorPreset);
            TxtRedBand.Text = s.DefaultRedBand.ToString();
            TxtGreenBand.Text = s.DefaultGreenBand.ToString();
            TxtBlueBand.Text = s.DefaultBlueBand.ToString();

            SelectComboValue(CmbTheme, s.Theme);
            TxtSettingsPath.Text = GeoStudioSettingsService.SettingsFilePath;

            RefreshEnginePacksUi();
            TxtCustomPython.Text = PythonPipelineService.GetCustomPythonExecutable() ?? "";
        }

        private static void SelectComboValue(ComboBox combo, string value)
        {
            foreach (var item in combo.Items)
            {
                if (item is ComboBoxItem cbi &&
                    string.Equals(cbi.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedItem = cbi;
                    return;
                }
            }
            if (combo.Items.Count > 0)
                combo.SelectedIndex = 0;
        }

        private static string GetComboValue(ComboBox combo, string fallback)
        {
            if (combo.SelectedItem is ComboBoxItem cbi && cbi.Content != null)
                return cbi.Content.ToString() ?? fallback;
            return string.IsNullOrWhiteSpace(combo.Text) ? fallback : combo.Text.Trim();
        }

        private void CmbSensorPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            string preset = GetComboValue(CmbSensorPreset, "StandardRGB");
            switch (preset)
            {
                case "Landsat8_9_Natural":
                case "Sentinel2_Natural":
                    TxtRedBand.Text = "4";
                    TxtGreenBand.Text = "3";
                    TxtBlueBand.Text = "2";
                    break;
                case "Landsat8_9_FalseColor":
                    TxtRedBand.Text = "5";
                    TxtGreenBand.Text = "4";
                    TxtBlueBand.Text = "3";
                    break;
                case "Sentinel2_FalseColor":
                    TxtRedBand.Text = "8";
                    TxtGreenBand.Text = "4";
                    TxtBlueBand.Text = "3";
                    break;
                default:
                    TxtRedBand.Text = "1";
                    TxtGreenBand.Text = "2";
                    TxtBlueBand.Text = "3";
                    break;
            }
        }

        private void BtnOpenLogs_Click(object sender, RoutedEventArgs e)
        {
            string dir = GeoStudioSettingsService.EnsureLogsDirectory();
            Process.Start(new ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }

        private void BtnGpuStatus_Click(object sender, RoutedEventArgs e)
        {
            _onGpuStatus?.Invoke();
        }

        private void BtnClearCache_Click(object sender, RoutedEventArgs e)
        {
            _onClearCache?.Invoke();
        }

        private void BtnOpenOfflineBasemap_Click(object sender, RoutedEventArgs e)
        {
            _onOpenOfflineBasemap?.Invoke();
        }

        private void BtnResetLayout_Click(object sender, RoutedEventArgs e)
        {
            _onResetLayout?.Invoke();
        }

        private void BtnBrowseCacheDir_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFolderDialog
            {
                Title = "Select Basemap Cache Directory",
                InitialDirectory = Directory.Exists(TxtBasemapCacheDir.Text)
                    ? TxtBasemapCacheDir.Text
                    : GeoStudioSettingsService.Current.BasemapCacheDirectory
            };
            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            {
                TxtBasemapCacheDir.Text = dlg.FolderName;
            }
        }

        private void BtnSelectDefaultCrs_Click(object sender, RoutedEventArgs e)
        {
            string current = string.IsNullOrWhiteSpace(CmbDefaultCrs.Text) ? "EPSG:4326" : CmbDefaultCrs.Text.Trim();
            var dlg = new SetLayerCrsWindow("Default Project CRS", current, isProjectCrs: true)
            {
                Owner = this
            };
            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.SelectedCrs))
            {
                CmbDefaultCrs.Text = dlg.SelectedCrs;
            }
        }

        private void BtnResetDefaults_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(
                    "Restore all GeoStudio settings to their default values?",
                    "Reset Settings",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            GeoStudioSettingsService.ResetToDefaults();
            LoadFromCurrent();
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            var s = new GeoStudioSettings
            {
                MaxWorkerThreads = int.TryParse(TxtMaxThreads.Text, out int threads) ? Math.Max(0, threads) : 0,
                RamCacheLimitMb = int.TryParse(TxtRamLimit.Text, out int ram) ? Math.Max(256, ram) : 2048,
                DebugLoggingEnabled = ChkDebugLogging.IsChecked == true,

                DefaultCrs = string.IsNullOrWhiteSpace(CmbDefaultCrs.Text) ? "EPSG:4326" : CmbDefaultCrs.Text.Trim(),
                DistanceUnit = GetComboValue(CmbDistanceUnit, "Meters"),
                AreaUnit = GetComboValue(CmbAreaUnit, "SquareMeters"),
                CoordinateDecimals = int.TryParse(TxtCoordDecimals.Text, out int dec) ? Math.Clamp(dec, 0, 10) : 5,
                BasemapCacheDirectory = TxtBasemapCacheDir.Text.Trim(),
                BasemapCacheLimitMb = int.TryParse(TxtBasemapCacheLimit.Text, out int cacheMb) ? Math.Max(128, cacheMb) : 2048,

                DefaultResampling = GetComboValue(CmbResampling, "nearest"),
                DefaultStretchType = GetComboValue(CmbStretchType, "minmax"),
                DefaultNoDataColorHex = string.IsNullOrWhiteSpace(TxtNoDataColor.Text) ? "#00000000" : TxtNoDataColor.Text.Trim(),
                AutoBuildPyramids = ChkAutoPyramids.IsChecked == true,
                PyramidCompression = GetComboValue(CmbPyramidCompression, "LZW"),
                DefaultSensorPreset = GetComboValue(CmbSensorPreset, "StandardRGB"),
                DefaultRedBand = int.TryParse(TxtRedBand.Text, out int r) ? Math.Max(1, r) : 1,
                DefaultGreenBand = int.TryParse(TxtGreenBand.Text, out int g) ? Math.Max(1, g) : 2,
                DefaultBlueBand = int.TryParse(TxtBlueBand.Text, out int b) ? Math.Max(1, b) : 3,

                Theme = GetComboValue(CmbTheme, "Light")
            };

            GeoStudioSettingsService.Save(s);
            UI.Services.ThemeService.ApplyTheme(s.Theme);
            SavedSettings = s;
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
