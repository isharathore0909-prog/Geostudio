using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace GeoStudio.Viewer3D
{
    public partial class Viewer3DWindow : Window
    {
        private readonly string _filePath;
        private readonly Viewer3DServer _server;
        private readonly Window? _caller;

        public Viewer3DWindow(string filePath, Window? caller = null)
        {
            InitializeComponent();
            _filePath = filePath;
            _caller = caller;
            _server = Viewer3DServer.EnsureStarted();
            Title = $"GeoStudio 3D Workstation — {Path.GetFileName(filePath)}";
            Loaded += Viewer3DWindow_Loaded;
            Closed += Viewer3DWindow_Closed;
        }

        private void Viewer3DWindow_Closed(object? sender, EventArgs e)
        {
            try { WebView3D?.Dispose(); } catch { }
            if (_caller != null)
            {
                _caller.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_caller.WindowState == WindowState.Minimized)
                        _caller.WindowState = WindowState.Normal;
                    _caller.Activate();
                }));
            }
        }

        private async void Viewer3DWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                await WebView3D.EnsureCoreWebView2Async();
                string viewerDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebView", "Viewer3D");
                WebView3D.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "geostudio3d.local",
                    viewerDir,
                    CoreWebView2HostResourceAccessKind.Allow);

                WebView3D.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
                WebView3D.CoreWebView2.NavigationCompleted += async (_, args) =>
                {
                    if (!args.IsSuccess) return;
                    string srv = JsonSerializer.Serialize(_server.BaseUrl);
                    string fp = JsonSerializer.Serialize(_filePath);
                    await WebView3D.CoreWebView2.ExecuteScriptAsync($"window.loadDataset({srv}, {fp});");
                };

                WebView3D.CoreWebView2.Navigate("https://geostudio3d.local/index.html");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not initialize 3D WebView2:\n{ex.Message}", "3D Viewer Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                string raw = doc.RootElement.ValueKind == JsonValueKind.String
                    ? doc.RootElement.GetString() ?? "{}"
                    : e.WebMessageAsJson;

                using var msg = JsonDocument.Parse(raw);
                if (msg.RootElement.TryGetProperty("type", out var t) && t.GetString() == "snapshot")
                {
                    string dataUrl = msg.RootElement.GetProperty("dataUrl").GetString() ?? "";
                    SaveSnapshot(dataUrl);
                }
            }
            catch { }
        }

        private void SaveSnapshot(string dataUrl)
        {
            const string prefix = "data:image/png;base64,";
            if (!dataUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;

            var dlg = new SaveFileDialog
            {
                Title = "Save 3D Snapshot",
                Filter = "PNG Image (*.png)|*.png",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_3d.png"
            };
            if (dlg.ShowDialog(this) != true) return;

            byte[] bytes = Convert.FromBase64String(dataUrl[prefix.Length..]);
            File.WriteAllBytes(dlg.FileName, bytes);
            MessageBox.Show(this, $"Saved 3D snapshot to:\n{dlg.FileName}", "Snapshot Saved",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
