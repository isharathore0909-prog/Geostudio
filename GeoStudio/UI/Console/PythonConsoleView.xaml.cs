using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using GeoStudio.Models;
using GeoStudio.Python;
using Microsoft.Win32;

namespace GeoStudio.UI.Console
{
    public partial class PythonConsoleView : UserControl
    {
        private readonly PythonConsoleService _service = new();
        private readonly List<string> _history = new();
        private int _historyIndex = -1;
        private bool _isPoppedOut;

        public event EventHandler? CloseRequested;
        public event EventHandler? PopOutRequested;
        public event Action<JsonElement>? UiActionRequested;

        private Func<IEnumerable<LayerItem>>? _layersProvider;

        public PythonConsoleView()
        {
            InitializeComponent();
            HookServiceEvents();
            LoadStarterScript();
            UpdateLineNumbers();
        }

        public void BindLayersProvider(Func<IEnumerable<LayerItem>> layersProvider)
        {
            _layersProvider = layersProvider;
        }

        public async void EnsureSessionStarted()
        {
            var layers = _layersProvider?.Invoke();
            await _service.EnsureStartedAsync(layers);
        }

        public void SyncLayers(IEnumerable<LayerItem> layers)
        {
            _service.SyncLayers(layers);
        }

        public void SetPopOutState(bool poppedOut)
        {
            _isPoppedOut = poppedOut;
            BtnPopOut.Content = poppedOut ? "↙ Dock" : "↗ Pop Out";
            BtnPopOut.ToolTip = poppedOut ? "Dock console back into main window" : "Undock console into a separate window";
            BtnClose.Visibility = poppedOut ? Visibility.Collapsed : Visibility.Visible;
        }

        public void Shutdown()
        {
            _service.Dispose();
        }

        private void HookServiceEvents()
        {
            _service.ReadyReceived += (version, exe) =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    AppendOutput("system", $"GeoStudio Python {version} Console ready. Type gs.help() or press Ctrl+Enter to run.\n");
                });
            };

            _service.OutputReceived += (kind, text) =>
            {
                Dispatcher.InvokeAsync(() => AppendOutput(kind, text));
            };

            _service.ProgressReceived += (pct, msg) =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    if (pct >= 100 && string.IsNullOrEmpty(msg))
                    {
                        ProgressBorder.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        ProgressBorder.Visibility = Visibility.Visible;
                        TaskProgressBar.Value = Math.Clamp(pct, 0, 100);
                        TxtProgressMessage.Text = string.IsNullOrEmpty(msg) ? $"{pct}%" : $"{pct}% — {msg}";
                    }
                });
            };

            _service.ExecutionStateChanged += running =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    BtnRun.IsEnabled = !running;
                    BtnRunSelection.IsEnabled = !running;
                    BtnStop.IsEnabled = running;
                    if (!running) ProgressBorder.Visibility = Visibility.Collapsed;
                });
            };

            _service.UiActionReceived += action =>
            {
                Dispatcher.InvokeAsync(() => UiActionRequested?.Invoke(action));
            };
        }

        private void LoadStarterScript()
        {
            CodeEditor.Text =
                "# GeoStudio Python Console — easier than QGIS!\n" +
                "# Press Ctrl+Enter to run, or use >>> below for quick commands.\n\n" +
                "print('Loaded layers:', gs.layers)\n" +
                "if gs.active:\n" +
                "    print('Active layer:', gs.active.name, '| CRS:', gs.active.crs)\n";
        }

        private void AppendOutput(string kind, string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            Brush brush = kind switch
            {
                "stderr" => new SolidColorBrush(Color.FromRgb(220, 38, 38)),
                "result" => new SolidColorBrush(Color.FromRgb(17, 24, 39)),
                "system" => new SolidColorBrush(Color.FromRgb(107, 114, 128)),
                "echo" => new SolidColorBrush(Color.FromRgb(55, 65, 81)),
                _ => new SolidColorBrush(Color.FromRgb(17, 24, 39))
            };

            if (kind == "result" && !text.EndsWith("\n"))
            {
                text += "\n";
            }

            if (OutputBox.Document.Blocks.LastBlock is not Paragraph para)
            {
                para = new Paragraph();
                OutputBox.Document.Blocks.Add(para);
            }

            var run = new Run(text) { Foreground = brush };
            if (kind == "echo" || kind == "result")
                run.FontWeight = FontWeights.SemiBold;

            para.Inlines.Add(run);
            OutputBox.ScrollToEnd();
        }

        private async void RunCode(string code, string mode)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            var layers = _layersProvider?.Invoke();
            await _service.ExecuteAsync(code, mode, layers);
        }

        private void UpdateLineNumbers()
        {
            int lineCount = Math.Max(1, CodeEditor.Text.Split('\n').Length);
            TxtLineNumbers.Text = string.Join("\n", Enumerable.Range(1, lineCount));
        }

        // =========================================================
        // TOOLBAR & EDITOR HANDLERS
        // =========================================================

        private void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            AppendOutput("system", ">>> [Running script]\n");
            RunCode(CodeEditor.Text, "script");
        }

        private void BtnRunSelection_Click(object sender, RoutedEventArgs e)
        {
            string code = CodeEditor.SelectedText;
            if (string.IsNullOrWhiteSpace(code))
            {
                int lineIdx = CodeEditor.GetLineIndexFromCharacterIndex(CodeEditor.CaretIndex);
                if (lineIdx >= 0 && lineIdx < CodeEditor.LineCount)
                    code = CodeEditor.GetLineText(lineIdx);
            }

            if (!string.IsNullOrWhiteSpace(code))
            {
                AppendOutput("echo", $">>> {code.Trim()}\n");
                RunCode(code, "repl");
            }
        }

        private async void BtnStop_Click(object sender, RoutedEventArgs e)
        {
            await _service.StopAndRestartAsync(_layersProvider?.Invoke());
        }

        private void BtnClearOutput_Click(object sender, RoutedEventArgs e)
        {
            OutputBox.Document.Blocks.Clear();
        }

        private async void BtnReset_Click(object sender, RoutedEventArgs e)
        {
            await _service.ResetSessionAsync(_layersProvider?.Invoke());
        }

        private void BtnOpenScript_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Open Python Script",
                Filter = "Python Scripts (*.py)|*.py|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                CodeEditor.Text = File.ReadAllText(dlg.FileName);
                AppendOutput("system", $"Loaded script: {dlg.FileName}\n");
            }
        }

        private void BtnSaveScript_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Title = "Save Python Script",
                Filter = "Python Scripts (*.py)|*.py",
                DefaultExt = ".py",
                FileName = "geostudio_script.py"
            };
            if (dlg.ShowDialog() == true)
            {
                File.WriteAllText(dlg.FileName, CodeEditor.Text);
                AppendOutput("system", $"Saved script: {dlg.FileName}\n");
            }
        }

        private void BtnSnippets_Click(object sender, RoutedEventArgs e)
        {
            if (BtnSnippets.ContextMenu != null)
            {
                BtnSnippets.ContextMenu.PlacementTarget = BtnSnippets;
                BtnSnippets.ContextMenu.IsOpen = true;
            }
        }

        private void BtnPopOut_Click(object sender, RoutedEventArgs e) => PopOutRequested?.Invoke(this, EventArgs.Empty);
        private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

        private bool _isOutputCollapsed;

        private void BtnToggleOutput_Click(object sender, RoutedEventArgs e)
        {
            _isOutputCollapsed = !_isOutputCollapsed;
            var chevron = BtnToggleOutput.Template?.FindName("ChevronRotate", BtnToggleOutput) as RotateTransform;

            if (_isOutputCollapsed)
            {
                OutputSplitterRow.Height = new GridLength(0);
                OutputRow.Height = new GridLength(0);
                OutputSplitter.Visibility = Visibility.Collapsed;
                OutputBox.Visibility = Visibility.Collapsed;
                if (chevron != null) chevron.Angle = -90;
            }
            else
            {
                CodeRow.Height = new GridLength(52, GridUnitType.Star);
                OutputSplitterRow.Height = new GridLength(5);
                OutputRow.Height = new GridLength(48, GridUnitType.Star);
                OutputSplitter.Visibility = Visibility.Visible;
                OutputBox.Visibility = Visibility.Visible;
                if (chevron != null) chevron.Angle = 0;
            }
        }

        private void CodeEditor_TextChanged(object sender, TextChangedEventArgs e) => UpdateLineNumbers();

        private void CodeEditor_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                e.Handled = true;
                BtnRun_Click(sender, e);
            }
            else if (e.Key == Key.F9)
            {
                e.Handled = true;
                BtnRunSelection_Click(sender, e);
            }
            else if (e.Key == Key.Tab)
            {
                e.Handled = true;
                int caret = CodeEditor.CaretIndex;
                CodeEditor.Text = CodeEditor.Text.Insert(caret, "    ");
                CodeEditor.CaretIndex = caret + 4;
            }
        }

        // =========================================================
        // INTERACTIVE REPL & AUTOCOMPLETE
        // =========================================================

        private void BtnRunRepl_Click(object sender, RoutedEventArgs e) => ExecuteReplLine();

        private void ExecuteReplLine()
        {
            string cmd = ReplInput.Text;
            if (string.IsNullOrWhiteSpace(cmd)) return;

            _history.Add(cmd);
            _historyIndex = _history.Count;
            ReplInput.Clear();

            AppendOutput("echo", $">>> {cmd}\n");
            RunCode(cmd, "repl");
        }

        private async void ReplInput_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                AutocompletePopup.IsOpen = false;
                ExecuteReplLine();
            }
            else if (e.Key == Key.Up)
            {
                if (_history.Count > 0 && _historyIndex > 0)
                {
                    _historyIndex--;
                    ReplInput.Text = _history[_historyIndex];
                    ReplInput.CaretIndex = ReplInput.Text.Length;
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Down)
            {
                if (_historyIndex < _history.Count - 1)
                {
                    _historyIndex++;
                    ReplInput.Text = _history[_historyIndex];
                    ReplInput.CaretIndex = ReplInput.Text.Length;
                }
                else
                {
                    _historyIndex = _history.Count;
                    ReplInput.Clear();
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Tab)
            {
                e.Handled = true;
                string token = ExtractLastToken(ReplInput.Text, ReplInput.CaretIndex);
                if (string.IsNullOrEmpty(token)) return;

                var items = await _service.RequestCompletionsAsync(token);
                if (items.Length == 1)
                {
                    ApplyCompletion(token, items[0]);
                }
                else if (items.Length > 1)
                {
                    AutocompleteList.ItemsSource = items;
                    AutocompleteList.SelectedIndex = 0;
                    AutocompletePopup.IsOpen = true;
                }
            }
            else if (e.Key == Key.Escape)
            {
                AutocompletePopup.IsOpen = false;
            }
        }

        private static string ExtractLastToken(string text, int caret)
        {
            if (string.IsNullOrEmpty(text) || caret <= 0) return "";
            int start = caret - 1;
            while (start >= 0 && (char.IsLetterOrDigit(text[start]) || text[start] == '_' || text[start] == '.'))
            {
                start--;
            }
            start++;
            return text.Substring(start, caret - start);
        }

        private void ApplyCompletion(string token, string completion)
        {
            int caret = ReplInput.CaretIndex;
            int start = caret - token.Length;
            if (start < 0) return;
            ReplInput.Text = ReplInput.Text.Remove(start, token.Length).Insert(start, completion);
            ReplInput.CaretIndex = start + completion.Length;
            AutocompletePopup.IsOpen = false;
            ReplInput.Focus();
        }

        private void AutocompleteList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (AutocompleteList.SelectedItem is string chosen)
            {
                string token = ExtractLastToken(ReplInput.Text, ReplInput.CaretIndex);
                ApplyCompletion(token, chosen);
            }
        }

        private void AutocompleteList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && AutocompleteList.SelectedItem is string chosen)
            {
                e.Handled = true;
                string token = ExtractLastToken(ReplInput.Text, ReplInput.CaretIndex);
                ApplyCompletion(token, chosen);
            }
            else if (e.Key == Key.Escape)
            {
                AutocompletePopup.IsOpen = false;
                ReplInput.Focus();
            }
        }

        // =========================================================
        // SNIPPETS
        // =========================================================

        private void SetSnippet(string code)
        {
            CodeEditor.Text = code;
            CodeEditor.Focus();
        }

        private void Snippet_ListLayers_Click(object sender, RoutedEventArgs e) => SetSnippet(
            "for i, lyr in enumerate(gs.layers):\n" +
            "    print(f'{i}: {lyr.name} | {lyr.type} | {lyr.crs} | {lyr.path}')\n");

        private void Snippet_Buffer_Click(object sender, RoutedEventArgs e) => SetSnippet(
            "import os\n" +
            "src = gs.active  # or gs.layer('roads')\n" +
            "out = os.path.splitext(src.path)[0] + '_buffer.geojson'\n" +
            "gs.run('vector_geoprocessing', input=src, output=out, mode='buffer', distance=50)\n");

        private void Snippet_Slope_Click(object sender, RoutedEventArgs e) => SetSnippet(
            "import os\n" +
            "dem = gs.active  # select a DEM raster layer\n" +
            "out = os.path.splitext(dem.path)[0] + '_slope.tif'\n" +
            "gs.run('terrain', input=dem, output=out, mode='slope')\n");

        private void Snippet_ClipRaster_Click(object sender, RoutedEventArgs e) => SetSnippet(
            "raster_layer = gs.layer('dem')\n" +
            "mask_layer = gs.layer('boundary')\n" +
            "gs.run('clip_raster', input=raster_layer, output='clipped.tif', param1={'mask': mask_layer.path})\n");

        private void Snippet_BatchFolder_Click(object sender, RoutedEventArgs e) => SetSnippet(
            "import glob, os\n" +
            "folder = r'C:\\data\\dems'\n" +
            "for tif in glob.glob(os.path.join(folder, '*.tif')):\n" +
            "    out = tif.replace('.tif', '_hillshade.tif')\n" +
            "    gs.run('terrain', input=tif, output=out, mode='hillshade', auto_add=False)\n" +
            "print('Batch complete!')\n");

        private void Snippet_Help_Click(object sender, RoutedEventArgs e)
        {
            AppendOutput("echo", ">>> gs.help()\n");
            RunCode("gs.help()", "repl");
        }
    }
}
