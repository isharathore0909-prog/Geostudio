using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace GeoStudio.UI.Toolbox
{
    public partial class ProcessingToolboxView : UserControl
    {
        private readonly ObservableCollection<ToolboxAlgorithm> _recentAlgorithms = new();

        public event EventHandler? CloseRequested;

        public ProcessingToolboxView()
        {
            InitializeComponent();
            RecentToolsList.ItemsSource = _recentAlgorithms;
            RefreshToolboxTree();
        }

        private MainWindow? GetMainWindow() => Window.GetWindow(this) as MainWindow;

        public void RefreshToolboxTree(string? filter = null)
        {
            var groups = ToolboxRegistry.GetGroupedAlgorithms(filter);
            ToolboxTree.ItemsSource = groups;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string q = SearchBox.Text ?? string.Empty;
            BtnClearSearch.Visibility = string.IsNullOrEmpty(q) ? Visibility.Collapsed : Visibility.Visible;
            RefreshToolboxTree(q);
        }

        private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Text = string.Empty;
            SearchBox.Focus();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        private void AlgorithmItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Double-click opens GeoStudio's existing dialog/tool for this algorithm
            if (e.ClickCount == 2 && sender is FrameworkElement fe && fe.DataContext is ToolboxAlgorithm algo)
            {
                LaunchAlgorithm(algo);
                e.Handled = true;
            }
        }

        private void RecentTool_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is ToolboxAlgorithm algo)
            {
                LaunchAlgorithm(algo);
            }
        }

        private void LaunchAlgorithm(ToolboxAlgorithm algo)
        {
            var mainWindow = GetMainWindow();
            if (mainWindow == null) return;

            var existingRecent = _recentAlgorithms.FirstOrDefault(a => a.Id == algo.Id);
            if (existingRecent != null) _recentAlgorithms.Remove(existingRecent);
            _recentAlgorithms.Insert(0, algo);
            while (_recentAlgorithms.Count > 6) _recentAlgorithms.RemoveAt(_recentAlgorithms.Count - 1);
            RecentToolsBorder.Visibility = Visibility.Visible;

            try
            {
                algo.Launch(mainWindow);
            }
            catch (Exception ex)
            {
                MessageBox.Show(mainWindow, $"Failed to open {algo.Name}:\n{ex.Message}",
                    "Processing Toolbox", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
