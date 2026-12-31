using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace GeoStudio.UI.Services
{
    /// <summary>
    /// Manages runtime switching between Light, Dark, and System application themes.
    /// </summary>
    public static class ThemeService
    {
        private const string LightThemeUri = "/UI/Styles/ThemeColors.xaml";
        private const string DarkThemeUri = "/UI/Styles/ThemeColorsDark.xaml";
        private const int DwmwaUseImmersiveDarkMode = 20;

        public static string CurrentTheme { get; private set; } = "Light";

        public static bool IsDarkActive => ResolveIsDark(CurrentTheme);

        public static event Action<bool>? ThemeChanged;

        /// <summary>
        /// Applies the requested theme ("Light", "Dark", or "System") to the running WPF application.
        /// </summary>
        public static void ApplyTheme(string? theme)
        {
            string normalized = string.IsNullOrWhiteSpace(theme) ? "Light" : theme.Trim();
            CurrentTheme = normalized;

            bool useDark = ResolveIsDark(normalized);
            string targetUriString = useDark ? DarkThemeUri : LightThemeUri;

            var app = Application.Current;
            if (app == null) return;

            var merged = app.Resources.MergedDictionaries;
            int existingIndex = -1;
            for (int i = 0; i < merged.Count; i++)
            {
                string src = merged[i].Source?.OriginalString ?? string.Empty;
                if (src.EndsWith("ThemeColors.xaml", StringComparison.OrdinalIgnoreCase) ||
                    src.EndsWith("ThemeColorsDark.xaml", StringComparison.OrdinalIgnoreCase))
                {
                    existingIndex = i;
                    break;
                }
            }

            var newDict = new ResourceDictionary
            {
                Source = new Uri(targetUriString, UriKind.Relative)
            };

            if (existingIndex >= 0)
            {
                merged[existingIndex] = newDict;
            }
            else
            {
                merged.Insert(0, newDict);
            }

            foreach (Window win in app.Windows)
            {
                ApplyTitleBarTheme(win, useDark);
            }

            ThemeChanged?.Invoke(useDark);
        }

        /// <summary>
        /// Applies dark or light native window title bar styling on Windows 10/11.
        /// </summary>
        public static void ApplyTitleBarTheme(Window? window, bool? isDark = null)
        {
            if (window == null) return;
            bool useDark = isDark ?? IsDarkActive;

            try
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;

                int darkValue = useDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkValue, sizeof(int));
            }
            catch
            {
                // Ignore on unsupported OS versions.
            }
        }

        private static bool ResolveIsDark(string theme)
        {
            if (string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase))
                return true;

            if (string.Equals(theme, "System", StringComparison.OrdinalIgnoreCase))
                return IsWindowsDarkModeEnabled();

            return false;
        }

        private static bool IsWindowsDarkModeEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                object? val = key?.GetValue("AppsUseLightTheme");
                if (val is int intVal)
                    return intVal == 0;
            }
            catch
            {
                // Fallback to light if registry cannot be read.
            }
            return false;
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    }
}
