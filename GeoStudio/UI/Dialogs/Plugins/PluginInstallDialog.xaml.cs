using System.Windows;
using System.Windows.Media;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Plugins
{
    public partial class PluginInstallDialog : Window
    {
        private readonly PluginManifest _plugin;

        public PluginInstallDialog(PluginManifest plugin)
        {
            InitializeComponent();
            _plugin = plugin;
            UpdateUi();
        }

        private void UpdateUi()
        {
            TxtIcon.Text = _plugin.IconEmoji;
            TxtName.Text = _plugin.Name;
            TxtCategory.Text = $"{_plugin.Category} • v{_plugin.Version}";
            TxtDescription.Text = _plugin.Description;
            TxtSize.Text = $"{_plugin.DownloadSizeMb:F1} MB";
            TxtEngine.Text = _plugin.EngineType;

            if (_plugin.IsInstalled)
            {
                BtnInstall.Visibility = Visibility.Collapsed;
                BtnUninstall.Visibility = Visibility.Visible;
            }
            else
            {
                BtnInstall.Visibility = Visibility.Visible;
                BtnUninstall.Visibility = Visibility.Collapsed;
            }
        }

        private async void BtnInstall_Click(object sender, RoutedEventArgs e)
        {
            BtnInstall.IsEnabled = false;
            BtnInstall.Content = "Installing...";
            try
            {
                await PluginManagerService.Instance.InstallPluginAsync(_plugin);
                UpdateUi();
            }
            finally
            {
                BtnInstall.IsEnabled = true;
                BtnInstall.Content = "📥 Install Plugin";
            }
        }

        private async void BtnUninstall_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(
                $"Are you sure you want to uninstall '{_plugin.Name}'?",
                "Confirm Uninstall",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            BtnUninstall.IsEnabled = false;
            BtnUninstall.Content = "Uninstalling...";
            try
            {
                await PluginManagerService.Instance.UninstallPluginAsync(_plugin);
                UpdateUi();
            }
            finally
            {
                BtnUninstall.IsEnabled = true;
                BtnUninstall.Content = "🗑️ Uninstall";
            }
        }

        private void BtnOpenAll_Click(object sender, RoutedEventArgs e)
        {
            Close();
            var hub = new PluginManagerWindow { Owner = Application.Current.MainWindow };
            hub.ShowDialog();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
    }
}
