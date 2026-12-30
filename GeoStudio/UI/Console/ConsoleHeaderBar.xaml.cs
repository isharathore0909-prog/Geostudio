using System;
using System.Windows;
using System.Windows.Controls;

namespace GeoStudio.UI.Console
{
    public partial class ConsoleHeaderBar : UserControl
    {
        public event EventHandler? PopOutRequested;
        public event EventHandler? CloseRequested;

        public ConsoleHeaderBar()
        {
            InitializeComponent();
        }

        public void SetPopOutState(bool poppedOut)
        {
            BtnPopOut.Content = poppedOut ? "↙ Dock" : "↗ Pop Out";
            BtnPopOut.ToolTip = poppedOut ? "Dock console back into main window" : "Undock console into a separate window";
            BtnClose.Visibility = poppedOut ? Visibility.Collapsed : Visibility.Visible;
        }

        private void BtnPopOut_Click(object sender, RoutedEventArgs e) => PopOutRequested?.Invoke(this, EventArgs.Empty);
        private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
