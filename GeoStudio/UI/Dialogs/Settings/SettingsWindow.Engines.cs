using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeoStudio.Python;
using GeoStudio.Services;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Settings
{
    public partial class SettingsWindow
    {
        private void RefreshEnginePacksUi()
        {
            PanelEnginePacks.Children.Clear();
            CmbOfflinePack.Items.Clear();

            foreach (var st in EnginePackageManager.GetAllPackStatuses())
            {
                CmbOfflinePack.Items.Add(new ComboBoxItem { Content = st.Definition.DisplayName, Tag = st.PackId });

                var row = new Border
                {
                    BorderBrush = (Brush)FindResource("BorderSubtleBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel();
                string badge = st.Definition.Required ? " (Required)" : "";
                string sizeStr = st.IsInstalled
                    ? $"Installed ({st.DiskSizeBytes / (1024.0 * 1024.0):F1} MB)"
                    : $"Not installed (~{st.Definition.EstimatedDownloadMb} MB download)";

                info.Children.Add(new TextBlock
                {
                    Text = $"{st.Definition.DisplayName}{badge}  —  {sizeStr}",
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextPrimaryBrush")
                });
                info.Children.Add(new TextBlock
                {
                    Text = st.Definition.Description,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 10, 0),
                    Style = (Style)FindResource("DialogHelperText")
                });
                Grid.SetColumn(info, 0);
                grid.Children.Add(info);

                var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (st.IsInstalled)
                {
                    var updateBtn = new Button
                    {
                        Content = "Update",
                        Style = (Style)FindResource("DialogSecondaryButton"),
                        Margin = new Thickness(0, 0, 6, 0),
                        Tag = st.PackId
                    };
                    updateBtn.Click += BtnInstallOrUpdatePack_Click;
                    btns.Children.Add(updateBtn);

                    if (!st.Definition.Required)
                    {
                        var removeBtn = new Button
                        {
                            Content = "Remove",
                            Style = (Style)FindResource("DialogSecondaryButton"),
                            Tag = st.PackId
                        };
                        removeBtn.Click += BtnRemovePack_Click;
                        btns.Children.Add(removeBtn);
                    }
                }
                else
                {
                    var installBtn = new Button
                    {
                        Content = "Install",
                        Style = (Style)FindResource("DialogActionButton"),
                        Tag = st.PackId
                    };
                    installBtn.Click += BtnInstallOrUpdatePack_Click;
                    btns.Children.Add(installBtn);
                }
                Grid.SetColumn(btns, 1);
                grid.Children.Add(btns);

                row.Child = grid;
                PanelEnginePacks.Children.Add(row);
            }

            if (CmbOfflinePack.Items.Count > 0)
                CmbOfflinePack.SelectedIndex = 0;
        }

        private async void BtnInstallOrUpdatePack_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string packId) return;
            await EngineInstallHelper.RunInstallWithProgressAsync(new[] { packId }, this);
            PythonPipelineService.ClearCachedPythonExecutable();
            RefreshEnginePacksUi();
        }

        private async void BtnRemovePack_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string packId) return;
            if (MessageBox.Show(this, $"Remove the '{packId}' engine pack?", "Remove Engine Pack",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            await EnginePackageManager.RemovePackAsync(packId);
            PythonPipelineService.ClearCachedPythonExecutable();
            RefreshEnginePacksUi();
        }

        private async void BtnImportOfflinePack_Click(object sender, RoutedEventArgs e)
        {
            if (CmbOfflinePack.SelectedItem is not ComboBoxItem item || item.Tag is not string packId) return;
            var dlg = new OpenFileDialog
            {
                Title = "Select Offline Engine Archive (.zip)",
                Filter = "ZIP Archive (*.zip)|*.zip|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                await EnginePackageManager.ImportOfflinePackAsync(packId, dlg.FileName);
                PythonPipelineService.ClearCachedPythonExecutable();
                RefreshEnginePacksUi();
                MessageBox.Show(this, "Offline engine pack imported successfully.", "Import Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Import Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnBrowseCustomPython_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Custom python.exe",
                Filter = "Python Executable (python.exe)|python.exe|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) == true)
            {
                PythonPipelineService.SetCustomPythonExecutable(dlg.FileName);
                TxtCustomPython.Text = dlg.FileName;
            }
        }

        private void BtnClearCustomPython_Click(object sender, RoutedEventArgs e)
        {
            PythonPipelineService.SetCustomPythonExecutable(null);
            TxtCustomPython.Text = "";
        }
    }
}
