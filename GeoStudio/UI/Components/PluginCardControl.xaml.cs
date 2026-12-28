using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Components
{
    public partial class PluginCardControl : UserControl
    {
        public PluginCardControl()
        {
            InitializeComponent();
        }

        private async void BtnAction_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not PluginManifest plugin) return;

            if (plugin.IsInstalled)
            {
                var confirm = MessageBox.Show(
                    $"Uninstall '{plugin.Name}' and remove its files from disk?",
                    "Confirm Uninstall",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (confirm != MessageBoxResult.Yes) return;
            }

            BtnAction.IsEnabled = false;
            try
            {
                bool ok = await PluginManagerService.Instance.TogglePluginAsync(plugin);
                if (!ok && !string.IsNullOrWhiteSpace(PluginManagerService.Instance.LastError))
                {
                    MessageBox.Show(
                        PluginManagerService.Instance.LastError,
                        "Plugin Operation Failed",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
            finally
            {
                BtnAction.IsEnabled = true;
            }
        }

        private async void ChkEnabled_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not PluginManifest plugin) return;
            bool enable = ChkEnabled.IsChecked == true;
            await PluginManagerService.Instance.SetPluginEnabledAsync(plugin, enable);
        }
    }
}
