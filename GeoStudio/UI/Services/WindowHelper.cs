using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GeoStudio.UI.Services;

/// <summary>
/// Helper to reduce repetitive window management and lifecycle boilerplate across dialogs.
/// </summary>
public static class WindowHelper
{
    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>
    /// Restores the main window from minimized state and focuses it after a tool or dialog finishes closing.
    /// </summary>
    public static void RestoreAndFocusMainWindow(Window? currentWindow = null)
    {
        var main = currentWindow as MainWindow
            ?? currentWindow?.Owner as MainWindow
            ?? Application.Current?.MainWindow as MainWindow;
        if (main == null) return;

        // Defer until after Win32 finishes destroying the closing child HWND and processing activation messages.
        main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (!main.IsLoaded) return;

            if (main.WindowState == WindowState.Minimized)
            {
                var hwnd = new WindowInteropHelper(main).Handle;
                if (hwnd != IntPtr.Zero)
                    ShowWindow(hwnd, SW_RESTORE);
                else
                    main.WindowState = WindowState.Normal;
            }

            main.Activate();
            main.Focus();
        }));
    }
}
