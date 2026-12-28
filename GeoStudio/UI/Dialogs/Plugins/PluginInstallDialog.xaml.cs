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
            _plugin.PropertyChanged += OnPluginPropertyChanged;
            UpdateUi();
        }

        private void OnPluginPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            Dispatcher.Invoke(UpdateUi);
        }

        protected override void OnClosed(System.EventArgs e)
        {
            _plugin.PropertyChanged -= OnPluginPropertyChanged;
            base.OnClosed(e);
        }

        private void UpdateUi()
        {
            TxtName.Text = _plugin.Name;
            TxtCategory.Text = $"{_plugin.Category}  |  v{_plugin.Version}";
            TxtDescription.Text = _plugin.Description;
            TxtSize.Text = $"{_plugin.DownloadSizeMb:F1} MB";
            TxtEngine.Text = _plugin.EngineType;

            if (_plugin.Status == PluginStatus.Installing)
            {
                TxtInstallState.Text = string.IsNullOrWhiteSpace(_plugin.StatusMessage)
                    ? "Installing..."
                    : _plugin.StatusMessage;
            }
            else if (_plugin.IsInstalledOnDisk)
            {
                string stateLabel = _plugin.Status == PluginStatus.Disabled ? "Disabled" : "Installed";
                TxtInstallState.Text = $"{stateLabel} ({_plugin.InstallPath})";
            }
            else
            {
                TxtInstallState.Text = "Not installed (Available in repository)";
            }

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
                bool ok = await PluginManagerService.Instance.InstallPluginAsync(_plugin);
                if (!ok && !string.IsNullOrWhiteSpace(PluginManagerService.Instance.LastError))
                {
                    MessageBox.Show(
                        PluginManagerService.Instance.LastError,
                        "Installation Failed",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
                UpdateUi();
            }
            finally
            {
                BtnInstall.IsEnabled = true;
                BtnInstall.Content = "Install Plugin";
            }
        }

        private async void BtnUninstall_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(
                $"Are you sure you want to uninstall '{_plugin.Name}' and remove its files from disk?",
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
                BtnUninstall.Content = "Uninstall Plugin";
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
