using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using GeoStudio.Services;
using GeoStudio.UI.Dialogs.Settings;

namespace GeoStudio
{
    public partial class MainWindow
    {
        internal void MenuOpenSettings_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SettingsWindow(
                SettingsSectionTab.System,
                onGpuStatus: () => MenuGpuStatus_Click(sender, e),
                onClearCache: () => MenuClearCache_Click(sender, e),
                onOpenOfflineBasemap: () => MenuOfflineBasemap_Click(sender, e),
                onResetLayout: () => MenuResetLayout_Click(sender, e))
            {
                Owner = this
            };

            if (dlg.ShowDialog() == true && dlg.SavedSettings != null)
            {
                ApplySettingsToWorkspace(dlg.SavedSettings);
            }
        }

        private void ApplySettingsToWorkspace(GeoStudioSettings s)
        {
            GeoStudio.UI.Services.ThemeService.ApplyTheme(s.Theme);

            if (TxtCrs != null && !string.IsNullOrWhiteSpace(s.DefaultCrs) && Layers.Count == 0)
            {
                TxtCrs.Text = $"CRS: {s.DefaultCrs}";
            }

            if (TxtStatus != null)
            {
                TxtStatus.Text = $"Settings saved ({s.DefaultCrs}, {s.DistanceUnit}, Theme: {s.Theme}).";
            }
        }

        internal void MenuOfflineBasemap_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OfflineBasemapDownloaderWindow(GetCurrentMapExtent4326Async)
            {
                Owner = this
            };
            dlg.ShowDialog();
        }

        private async Task<double[]?> GetCurrentMapExtent4326Async()
        {
            if (MapWebView?.CoreWebView2 == null) return null;
            try
            {
                string raw = await MapWebView.CoreWebView2.ExecuteScriptAsync(
                    "window.geoStudioGetMapExtent4326 ? window.geoStudioGetMapExtent4326() : null");
                if (!string.IsNullOrWhiteSpace(raw) && raw != "null")
                    return JsonSerializer.Deserialize<double[]>(raw);
            }
            catch
            {
                // Ignore WebView script errors.
            }
            return null;
        }

        internal void MenuResetLayout_Click(object sender, RoutedEventArgs e)
        {
            SidebarColumn.Width = new GridLength(280);
            SplitterColumn.Width = new GridLength(3);
            ToolboxSplitterColumn.Width = new GridLength(0);
            ToolboxColumn.Width = new GridLength(0);
            SetPythonConsoleVisible(false);

            if (TxtStatus != null)
                TxtStatus.Text = "Dock and panel layout restored to defaults.";
        }
    }
}
