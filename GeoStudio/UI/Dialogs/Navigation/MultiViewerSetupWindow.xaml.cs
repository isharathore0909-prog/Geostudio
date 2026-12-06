using System;
using System.Windows;
using System.Windows.Controls;

namespace GeoStudio.UI.Dialogs.Navigation
{
    public partial class MultiViewerSetupWindow : Window
    {
        public int ViewerCount { get; private set; } = 2;
        public bool TileWindows => ChkTileWindows.IsChecked == true;
        public bool SyncViews => ChkSyncViews.IsChecked == true;

        public MultiViewerSetupWindow(int initialCount = 2)
        {
            InitializeComponent();
            TxtViewerCount.Text = Math.Max(1, initialCount).ToString();
            TxtViewerCount.Focus();
            TxtViewerCount.SelectAll();
        }

        private void BtnPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                TxtViewerCount.Text = tag;
            }
        }

        private void BtnOpen_Click(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(TxtViewerCount.Text.Trim(), out int count) || count < 1 || count > 25)
            {
                MessageBox.Show("Please enter a valid number of viewer windows (between 1 and 25).",
                    "Multi-Viewer", MessageBoxButton.OK, MessageBoxImage.Warning);
                TxtViewerCount.Focus();
                TxtViewerCount.SelectAll();
                return;
            }

            ViewerCount = count;
            DialogResult = true;
            Close();
        }
    }
}
