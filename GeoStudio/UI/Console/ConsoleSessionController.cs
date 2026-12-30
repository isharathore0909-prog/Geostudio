using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GeoStudio.Models;
using GeoStudio.Python;
using Microsoft.Win32;

namespace GeoStudio.UI.Console
{
    internal sealed class ConsoleSessionController
    {
        private readonly PythonConsoleService _service = new();
        private readonly Dispatcher _dispatcher;
        private readonly ConsoleSidebarPanel _sidebar;
        private readonly ConsoleWorkspacePanel _workspace;
        private readonly Border _progressBorder;
        private readonly ProgressBar _progressBar;
        private readonly TextBlock _progressText;
        private Func<IEnumerable<LayerItem>>? _layersProvider;

        public event Action<JsonElement>? UiActionRequested;

        public ConsoleSessionController(
            Dispatcher dispatcher,
            ConsoleSidebarPanel sidebar,
            ConsoleWorkspacePanel workspace,
            Border progressBorder,
            ProgressBar progressBar,
            TextBlock progressText)
        {
            _dispatcher = dispatcher;
            _sidebar = sidebar;
            _workspace = workspace;
            _progressBorder = progressBorder;
            _progressBar = progressBar;
            _progressText = progressText;

            BindService();
            BindUi();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => _workspace.SaveState();
        }

        private void BindService()
        {
            _service.ReadyReceived += (ver, _) => _dispatcher.InvokeAsync(() =>
                _workspace.AppendOutput("system", $"GeoStudio Python {ver} Console ready. Type gs.help() or press Ctrl+Enter to run.\n"));

            _service.OutputReceived += (kind, text) => _dispatcher.InvokeAsync(() =>
                _workspace.AppendOutput(kind, text));

            _service.ProgressReceived += (pct, msg) => _dispatcher.InvokeAsync(() =>
            {
                if (pct >= 100 && string.IsNullOrEmpty(msg))
                {
                    _progressBorder.Visibility = Visibility.Collapsed;
                }
                else
                {
                    _progressBorder.Visibility = Visibility.Visible;
                    _progressBar.Value = Math.Clamp(pct, 0, 100);
                    _progressText.Text = string.IsNullOrEmpty(msg) ? $"{pct}%" : $"{pct}% — {msg}";
                }
            });

            _service.ExecutionStateChanged += running => _dispatcher.InvokeAsync(() =>
            {
                _sidebar.SetRunningState(running);
                if (!running) _progressBorder.Visibility = Visibility.Collapsed;
            });

            _service.UiActionReceived += action => _dispatcher.InvokeAsync(() => UiActionRequested?.Invoke(action));
        }

        private void BindUi()
        {
            _workspace.SetCompletionProvider(prefix => _service.RequestCompletionsAsync(prefix));
            _workspace.ExecuteRequested += async (code, mode) =>
            {
                if (!string.IsNullOrWhiteSpace(code))
                    await _service.ExecuteAsync(code, mode, _layersProvider?.Invoke());
            };

            _sidebar.RunRequested += (_, _) => _workspace.RunAll();
            _sidebar.RunSelectionRequested += (_, _) => _workspace.RunSelection();
            _sidebar.StopRequested += async (_, _) => await _service.StopAndRestartAsync(_layersProvider?.Invoke());
            _sidebar.ClearOutputRequested += (_, _) => _workspace.ClearOutput();
            _sidebar.ResetRequested += async (_, _) => await _service.ResetSessionAsync(_layersProvider?.Invoke());
            _sidebar.SnippetSelected += code => _workspace.ScriptText = code;
            _sidebar.HelpRequested += async (_, _) =>
            {
                _workspace.AppendOutput("echo", ">>> gs.help()\n");
                await _service.ExecuteAsync("gs.help()", "repl", _layersProvider?.Invoke());
            };

            _sidebar.OpenScriptRequested += (_, _) =>
            {
                var dlg = new OpenFileDialog { Title = "Open Python Script", Filter = "Python Scripts (*.py)|*.py|All Files (*.*)|*.*" };
                if (dlg.ShowDialog() == true)
                {
                    _workspace.ScriptText = File.ReadAllText(dlg.FileName);
                    _workspace.MarkClean(dlg.FileName);
                    _workspace.AppendOutput("system", $"Loaded script: {dlg.FileName}\n");
                }
            };

            _sidebar.SaveScriptRequested += (_, _) => SaveScript();
        }

        public bool SaveScript()
        {
            string? target = _workspace.CurrentFilePath;
            if (string.IsNullOrEmpty(target))
            {
                var dlg = new SaveFileDialog { Title = "Save Python Script", Filter = "Python Scripts (*.py)|*.py", DefaultExt = ".py", FileName = "geostudio_script.py" };
                if (dlg.ShowDialog() != true) return false;
                target = dlg.FileName;
            }

            File.WriteAllText(target, _workspace.ScriptText);
            _workspace.MarkClean(target);
            _workspace.SaveState();
            _workspace.AppendOutput("system", $"Saved script: {target}\n");
            return true;
        }

        public bool ConfirmCanClose()
        {
            _workspace.SaveState();
            if (!_workspace.IsDirty) return true;

            var choice = MessageBox.Show(
                "Do you want to save changes to your Python script before closing?",
                "Python Console",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            if (choice == MessageBoxResult.Cancel) return false;
            if (choice == MessageBoxResult.Yes) return SaveScript();

            _workspace.MarkClean();
            return true;
        }

        public void BindLayersProvider(Func<IEnumerable<LayerItem>> provider) => _layersProvider = provider;
        public async void EnsureSessionStarted() => await _service.EnsureStartedAsync(_layersProvider?.Invoke());
        public void SyncLayers(IEnumerable<LayerItem> layers) => _service.SyncLayers(layers);
        public void Shutdown()
        {
            _workspace.SaveState();
            _service.Dispose();
        }
    }
}
