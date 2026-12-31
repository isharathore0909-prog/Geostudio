using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Services;

namespace GeoStudio.UI.Dialogs.Settings
{
    /// <summary>
    /// Prompts the user to install missing engine packs on demand and displays live progress.
    /// </summary>
    public static class EngineInstallHelper
    {
        public static async Task<bool> EnsurePacksInteractiveAsync(
            IEnumerable<string> packIds,
            Window? owner = null,
            CancellationToken cancellationToken = default)
        {
            var manifest = EnginePackageManager.LoadManifest();
            var missing = new List<string>();
            foreach (string id in packIds.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!manifest.Packs.ContainsKey(id)) continue;
                bool ok = EnginePackageManager.CheckInstalledPack(id) &&
                          await EnginePackageManager.VerifyPackIntegrityAsync(id, cancellationToken).ConfigureAwait(false);
                if (!ok)
                    missing.Add(id);
            }

            if (missing.Count == 0)
                return true;

            if (Application.Current == null)
                return false;

            int totalMb = missing.Sum(id => manifest.Packs[id].EstimatedDownloadMb);
            string names = string.Join(", ", missing.Select(id => manifest.Packs[id].DisplayName));

            bool confirmed = false;
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var win = owner ?? Application.Current.MainWindow;
                string msg = $"This operation requires the following GeoStudio engine pack(s):\n\n" +
                             $"• {names}\n\n" +
                             $"Estimated download: ~{totalMb} MB\n\n" +
                             $"Download and install now?";
                var res = win != null
                    ? MessageBox.Show(win, msg, "Install Required Engine Pack", MessageBoxButton.YesNo, MessageBoxImage.Question)
                    : MessageBox.Show(msg, "Install Required Engine Pack", MessageBoxButton.YesNo, MessageBoxImage.Question);
                confirmed = res == MessageBoxResult.Yes;
            });

            if (!confirmed)
                return false;

            return await RunInstallWithProgressAsync(missing, owner, cancellationToken).ConfigureAwait(false);
        }

        public static async Task<bool> RunInstallWithProgressAsync(
            IReadOnlyList<string> packIds,
            Window? owner = null,
            CancellationToken cancellationToken = default)
        {
            if (Application.Current == null)
                return false;

            Window? dlg = null;
            ProgressBar? bar = null;
            TextBlock? statusText = null;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                bar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 18, Margin = new Thickness(0, 10, 0, 8) };
                statusText = new TextBlock { Text = "Preparing installation...", TextWrapping = TextWrapping.Wrap };
                var cancelBtn = new Button { Content = "Cancel", Width = 84, Height = 26, HorizontalAlignment = HorizontalAlignment.Right };
                cancelBtn.Click += (_, _) => cts.Cancel();

                var stack = new StackPanel { Margin = new Thickness(16) };
                stack.Children.Add(new TextBlock
                {
                    Text = "Installing GeoStudio Engine Packs",
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold
                });
                stack.Children.Add(bar);
                stack.Children.Add(statusText);
                stack.Children.Add(cancelBtn);

                dlg = new Window
                {
                    Title = "Engine Package Manager",
                    Width = 440,
                    SizeToContent = SizeToContent.Height,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    ResizeMode = ResizeMode.NoResize,
                    Owner = owner ?? Application.Current.MainWindow,
                    Content = stack
                };
                dlg.Show();
            });

            try
            {
                var manifest = EnginePackageManager.LoadManifest();
                for (int i = 0; i < packIds.Count; i++)
                {
                    string id = packIds[i];
                    string title = manifest.Packs.TryGetValue(id, out var def) ? def.DisplayName : id;
                    var progress = new Progress<(int Percent, string Message)>(p =>
                    {
                        Application.Current?.Dispatcher.InvokeAsync(() =>
                        {
                            if (bar != null) bar.Value = p.Percent;
                            if (statusText != null) statusText.Text = $"[{i + 1}/{packIds.Count}] {title}: {p.Message}";
                        });
                    });

                    await EnginePackageManager.InstallPackAsync(id, progress, cts.Token).ConfigureAwait(false);
                }
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    var win = owner ?? Application.Current.MainWindow;
                    if (win != null)
                        MessageBox.Show(win, ex.Message, "Engine Installation Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                    else
                        MessageBox.Show(ex.Message, "Engine Installation Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                });
                return false;
            }
            finally
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    try { dlg?.Close(); } catch { }
                });
            }
        }
    }
}
