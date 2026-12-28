using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Plugins
{
    public partial class PluginManagerWindow : Window
    {
        private readonly PluginManagerService _service = PluginManagerService.Instance;
        private List<PluginManifest> _allPlugins = new();
        private bool _isLoaded = false;
        private readonly string? _initialFilterQuery;
        private PluginManifest? _selectedPlugin;

        public PluginManagerWindow(string? initialFilterQuery = null)
        {
            _initialFilterQuery = initialFilterQuery;
            InitializeComponent();
            _isLoaded = true;

            _service.PluginStatusChanged += OnPluginStatusChanged;
            LoadPlugins();

            if (!string.IsNullOrEmpty(_initialFilterQuery) && TxtSearch != null)
            {
                TxtSearch.Text = _initialFilterQuery;
            }
        }

        private void LoadPlugins()
        {
            _service.DiscoverPlugins();
            _allPlugins = _service.AvailablePlugins.ToList();
            ApplyFilter();
        }

        private void OnPluginStatusChanged(PluginManifest plugin)
        {
            Dispatcher.Invoke(() =>
            {
                ApplyFilter();
                UpdateDetailsPane(_selectedPlugin);
            });
        }

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            if (!_isLoaded) return;
            ApplyFilter();
        }

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isLoaded) return;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            if (!_isLoaded || PluginsListBox == null || _allPlugins == null) return;

            string? prevId = _selectedPlugin?.Id;
            string query = (TxtSearch?.Text ?? string.Empty).Trim().ToLowerInvariant();
            bool filterInstalled = RadioInstalled?.IsChecked == true;
            bool filterAvailable = RadioAvailable?.IsChecked == true;

            var filtered = _allPlugins.Where(p =>
            {
                bool matchesQuery = string.IsNullOrEmpty(query) ||
                                    p.Name.ToLowerInvariant().Contains(query) ||
                                    p.Description.ToLowerInvariant().Contains(query) ||
                                    p.Category.ToLowerInvariant().Contains(query);

                if (!matchesQuery) return false;
                if (filterInstalled) return p.IsInstalled;
                if (filterAvailable) return !p.IsInstalled;
                return true;
            }).ToList();

            PluginsListBox.ItemsSource = filtered;

            if (!string.IsNullOrEmpty(prevId))
            {
                var match = filtered.FirstOrDefault(p => p.Id.Equals(prevId, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    PluginsListBox.SelectedItem = match;
                    return;
                }
            }

            if (filtered.Count > 0)
            {
                PluginsListBox.SelectedIndex = 0;
            }
            else
            {
                UpdateDetailsPane(null);
            }
        }

        private void PluginsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_selectedPlugin != null)
            {
                _selectedPlugin.PropertyChanged -= OnSelectedPluginPropertyChanged;
            }

            _selectedPlugin = PluginsListBox.SelectedItem as PluginManifest;
            if (_selectedPlugin != null)
            {
                _selectedPlugin.PropertyChanged += OnSelectedPluginPropertyChanged;
            }

            UpdateDetailsPane(_selectedPlugin);
        }

        private void OnSelectedPluginPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            Dispatcher.Invoke(() => UpdateDetailsPane(_selectedPlugin));
        }

        private void UpdateDetailsPane(PluginManifest? plugin)
        {
            if (DetailsPanel == null) return;

            if (plugin == null)
            {
                DetailsPanel.Visibility = Visibility.Collapsed;
                BtnDetailInstall.Visibility = Visibility.Collapsed;
                BtnDetailUninstall.Visibility = Visibility.Collapsed;
                return;
            }

            DetailsPanel.Visibility = Visibility.Visible;
            TxtDetailName.Text = plugin.Name;
            TxtDetailMeta.Text = $"{plugin.Category}  |  Version {plugin.Version}  |  ID: {plugin.Id}";
            TxtDetailDesc.Text = plugin.Description;
            TxtDetailAuthor.Text = string.IsNullOrWhiteSpace(plugin.Author) ? "GeoStudio" : plugin.Author;
            TxtDetailEngine.Text = plugin.EngineType;
            TxtDetailSize.Text = $"{plugin.DownloadSizeMb:F1} MB";
            TxtDetailDeps.Text = plugin.Dependencies.Count > 0 ? string.Join(", ", plugin.Dependencies) : "None";

            if (plugin.Status == PluginStatus.Installing)
            {
                TxtDetailStatus.Text = string.IsNullOrWhiteSpace(plugin.StatusMessage) ? "Installing..." : plugin.StatusMessage;
                BtnDetailInstall.Visibility = Visibility.Visible;
                BtnDetailInstall.IsEnabled = false;
                BtnDetailInstall.Content = "Installing...";
                BtnDetailUninstall.Visibility = Visibility.Collapsed;
            }
            else if (plugin.IsInstalled)
            {
                string state = plugin.Status == PluginStatus.Disabled ? "Installed (Disabled)" : "Installed & Active";
                TxtDetailStatus.Text = $"{state}\n{plugin.InstallPath}";
                BtnDetailInstall.Visibility = Visibility.Collapsed;
                BtnDetailUninstall.Visibility = Visibility.Visible;
                BtnDetailUninstall.IsEnabled = true;
                BtnDetailUninstall.Content = "Uninstall Plugin";
            }
            else
            {
                TxtDetailStatus.Text = "Not installed";
                BtnDetailInstall.Visibility = Visibility.Visible;
                BtnDetailInstall.IsEnabled = true;
                BtnDetailInstall.Content = "Install Plugin";
                BtnDetailUninstall.Visibility = Visibility.Collapsed;
            }
        }

        private async void BtnDetailInstall_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedPlugin == null) return;
            BtnDetailInstall.IsEnabled = false;
            bool ok = await _service.InstallPluginAsync(_selectedPlugin);
            if (!ok && !string.IsNullOrWhiteSpace(_service.LastError))
            {
                MessageBox.Show(_service.LastError, "Installation Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            UpdateDetailsPane(_selectedPlugin);
        }

        private async void BtnDetailUninstall_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedPlugin == null) return;
            var confirm = MessageBox.Show(
                $"Uninstall '{_selectedPlugin.Name}' and remove its files from disk?",
                "Confirm Uninstall",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            BtnDetailUninstall.IsEnabled = false;
            await _service.UninstallPluginAsync(_selectedPlugin);
            LoadPlugins();
        }

        private async void ChkListEnabled_Click(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox chk && chk.DataContext is PluginManifest plugin)
            {
                await _service.SetPluginEnabledAsync(plugin, chk.IsChecked == true);
                UpdateDetailsPane(_selectedPlugin);
            }
        }

        private async void BtnInstallFromFile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select Plugin Package Archive",
                Filter = "GeoStudio Plugin Packages (*.zip;*.geoplugin)|*.zip;*.geoplugin|All Files (*.*)|*.*",
                CheckFileExists = true
            };

            if (dlg.ShowDialog() == true)
            {
                BtnInstallFromFile.IsEnabled = false;
                try
                {
                    var result = await _service.InstallFromZipAsync(dlg.FileName);
                    if (result.Success)
                    {
                        MessageBox.Show(result.Message, "Plugin Installed", MessageBoxButton.OK, MessageBoxImage.Information);
                        LoadPlugins();
                    }
                    else
                    {
                        MessageBox.Show(result.Message, "Installation Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
                finally
                {
                    BtnInstallFromFile.IsEnabled = true;
                }
            }
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e) => LoadPlugins();
        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        protected override void OnClosed(EventArgs e)
        {
            if (_selectedPlugin != null)
            {
                _selectedPlugin.PropertyChanged -= OnSelectedPluginPropertyChanged;
            }
            _service.PluginStatusChanged -= OnPluginStatusChanged;
            base.OnClosed(e);
        }
    }
}
