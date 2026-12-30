using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace GeoStudio.UI.Console
{
    public partial class ConsoleWorkspacePanel : UserControl
    {
        private static readonly string ConsoleStateDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoStudio", "Console");
        private static readonly string LastScriptPath = Path.Combine(ConsoleStateDir, "last_script.py");
        private static readonly string HistoryPath = Path.Combine(ConsoleStateDir, "repl_history.json");
        private const int MaxHistoryCount = 200;

        private readonly List<string> _history = new();
        private int _historyIndex = -1;
        private bool _isOutputCollapsed;
        private bool _isInitializing = true;
        private Func<string, Task<string[]>>? _completionProvider;

        public bool IsDirty { get; private set; }
        public string? CurrentFilePath { get; set; }

        public event Action<string, string>? ExecuteRequested;

        public string ScriptText
        {
            get => CodeEditor.Text;
            set { CodeEditor.Text = value; CodeEditor.Focus(); }
        }

        public void MarkClean(string? filePath = null)
        {
            if (filePath != null) CurrentFilePath = filePath;
            IsDirty = false;
        }

        public ConsoleWorkspacePanel()
        {
            InitializeComponent();
            LoadSavedState();
            _isInitializing = false;
            UpdateLineNumbers();
            PythonSyntaxHighlighter.Apply(CodeHighlightOverlay, CodeEditor.Text);
        }

        private void LoadSavedState()
        {
            try
            {
                if (File.Exists(LastScriptPath))
                {
                    CodeEditor.Text = File.ReadAllText(LastScriptPath);
                }
                else
                {
                    CodeEditor.Text =
                        "# GeoStudio Python Console — easier than QGIS!\n" +
                        "# Press Ctrl+Enter to run, or use >>> below for quick commands.\n\n" +
                        "print('Loaded layers:', gs.layers)\n" +
                        "if gs.active:\n" +
                        "    print('Active layer:', gs.active.name, '| CRS:', gs.active.crs)\n";
                }

                if (File.Exists(HistoryPath))
                {
                    var saved = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(HistoryPath));
                    if (saved != null)
                    {
                        _history.AddRange(saved.Where(s => !string.IsNullOrWhiteSpace(s)));
                        _historyIndex = _history.Count;
                    }
                }
            }
            catch { }
        }

        public void SaveState()
        {
            try
            {
                Directory.CreateDirectory(ConsoleStateDir);
                File.WriteAllText(LastScriptPath, CodeEditor.Text ?? "");
                var trimmed = _history.Count > MaxHistoryCount
                    ? _history.Skip(_history.Count - MaxHistoryCount).ToList()
                    : _history;
                File.WriteAllText(HistoryPath, JsonSerializer.Serialize(trimmed));
            }
            catch { }
        }

        public void SetCompletionProvider(Func<string, Task<string[]>> provider) => _completionProvider = provider;

        public void RunAll()
        {
            AppendOutput("system", ">>> [Running script]\n");
            ExecuteRequested?.Invoke(CodeEditor.Text, "script");
        }

        public void RunSelection()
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
                ExecuteRequested?.Invoke(code, "repl");
            }
        }

        public void ClearOutput() => OutputBox.Document.Blocks.Clear();

        public void AppendOutput(string kind, string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            Brush brush = kind switch
            {
                "stderr" => new SolidColorBrush(Color.FromRgb(220, 38, 38)),
                "system" => new SolidColorBrush(Color.FromRgb(107, 114, 128)),
                "echo" => new SolidColorBrush(Color.FromRgb(55, 65, 81)),
                _ => new SolidColorBrush(Color.FromRgb(17, 24, 39))
            };

            if (kind == "result" && !text.EndsWith("\n")) text += "\n";

            if (OutputBox.Document.Blocks.LastBlock is not Paragraph para)
            {
                para = new Paragraph();
                OutputBox.Document.Blocks.Add(para);
            }

            var run = new Run(text) { Foreground = brush };
            if (kind == "echo" || kind == "result") run.FontWeight = FontWeights.SemiBold;
            para.Inlines.Add(run);
            OutputBox.ScrollToEnd();
        }

        private void UpdateLineNumbers()
        {
            int count = Math.Max(1, CodeEditor.Text.Split('\n').Length);
            TxtLineNumbers.Text = string.Join("\n", Enumerable.Range(1, count));
        }

        private void CodeEditor_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateLineNumbers();
            PythonSyntaxHighlighter.Apply(CodeHighlightOverlay, CodeEditor.Text);
            if (!_isInitializing)
            {
                IsDirty = true;
                SaveState();
            }
        }

        private async void CodeEditor_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                e.Handled = true;
                EditorAutocompletePopup.IsOpen = false;
                RunAll();
            }
            else if (e.Key == Key.F9)
            {
                e.Handled = true;
                EditorAutocompletePopup.IsOpen = false;
                RunSelection();
            }
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (EditorAutocompletePopup.IsOpen && EditorAutocompleteList.SelectedItem is string chosen)
                {
                    e.Handled = true;
                    ApplyCompletion(CodeEditor, EditorAutocompletePopup, ExtractLastToken(CodeEditor.Text, CodeEditor.CaretIndex), chosen);
                    return;
                }

                e.Handled = true;
                int caret = CodeEditor.CaretIndex;
                int lineIdx = CodeEditor.GetLineIndexFromCharacterIndex(caret);
                string lineText = lineIdx >= 0 && lineIdx < CodeEditor.LineCount ? CodeEditor.GetLineText(lineIdx).TrimEnd('\r', '\n') : "";
                int indentLen = lineText.TakeWhile(c => c == ' ').Count();
                string indent = new string(' ', indentLen);
                int lineStart = CodeEditor.GetCharacterIndexFromLineIndex(lineIdx);
                if (lineText.Substring(0, Math.Clamp(caret - lineStart, 0, lineText.Length)).TrimEnd().EndsWith(":"))
                    indent += "    ";

                string insert = "\n" + indent;
                CodeEditor.SelectedText = "";
                CodeEditor.Text = CodeEditor.Text.Insert(caret, insert);
                CodeEditor.CaretIndex = caret + insert.Length;
            }
            else if (e.Key == Key.Tab)
            {
                e.Handled = true;
                if (CodeEditor.SelectionLength == 0 && _completionProvider != null)
                {
                    string token = ExtractLastToken(CodeEditor.Text, CodeEditor.CaretIndex);
                    if (!string.IsNullOrEmpty(token))
                    {
                        var items = await _completionProvider(token);
                        if (items.Length == 1) { ApplyCompletion(CodeEditor, EditorAutocompletePopup, token, items[0]); return; }
                        if (items.Length > 1)
                        {
                            var rect = CodeEditor.GetRectFromCharacterIndex(CodeEditor.CaretIndex);
                            EditorAutocompletePopup.HorizontalOffset = rect.Left;
                            EditorAutocompletePopup.VerticalOffset = rect.Bottom + 2;
                            EditorAutocompleteList.ItemsSource = items;
                            EditorAutocompleteList.SelectedIndex = 0;
                            EditorAutocompletePopup.IsOpen = true;
                            return;
                        }
                    }
                }
                int caret = CodeEditor.CaretIndex;
                CodeEditor.Text = CodeEditor.Text.Insert(caret, "    ");
                CodeEditor.CaretIndex = caret + 4;
            }
            else if (e.Key == Key.Down && EditorAutocompletePopup.IsOpen) { e.Handled = true; EditorAutocompleteList.Focus(); }
            else if (e.Key == Key.Escape && EditorAutocompletePopup.IsOpen) { e.Handled = true; EditorAutocompletePopup.IsOpen = false; }
        }

        private void BtnToggleOutput_Click(object sender, RoutedEventArgs e)
        {
            _isOutputCollapsed = !_isOutputCollapsed;
            var chevron = BtnToggleOutput.Template?.FindName("ChevronRotate", BtnToggleOutput) as RotateTransform;
            OutputSplitterRow.Height = new GridLength(_isOutputCollapsed ? 0 : 5);
            OutputRow.Height = _isOutputCollapsed ? new GridLength(0) : new GridLength(48, GridUnitType.Star);
            if (!_isOutputCollapsed) CodeRow.Height = new GridLength(52, GridUnitType.Star);
            OutputSplitter.Visibility = _isOutputCollapsed ? Visibility.Collapsed : Visibility.Visible;
            OutputBox.Visibility = _isOutputCollapsed ? Visibility.Collapsed : Visibility.Visible;
            if (chevron != null) chevron.Angle = _isOutputCollapsed ? -90 : 0;
        }

        private void BtnClearOutput_Click(object sender, RoutedEventArgs e) => ClearOutput();
        private void BtnRunRepl_Click(object sender, RoutedEventArgs e) => ExecuteReplLine();

        private void ExecuteReplLine()
        {
            string cmd = ReplInput.Text;
            if (string.IsNullOrWhiteSpace(cmd)) return;
            _history.Add(cmd);
            _historyIndex = _history.Count;
            SaveState();
            ReplInput.Clear();
            AppendOutput("echo", $">>> {cmd}\n");
            ExecuteRequested?.Invoke(cmd, "repl");
        }

        private async void ReplInput_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { e.Handled = true; AutocompletePopup.IsOpen = false; ExecuteReplLine(); }
            else if (e.Key == Key.Up && _history.Count > 0 && _historyIndex > 0) { ReplInput.Text = _history[--_historyIndex]; ReplInput.CaretIndex = ReplInput.Text.Length; e.Handled = true; }
            else if (e.Key == Key.Down)
            {
                if (_historyIndex < _history.Count - 1) { ReplInput.Text = _history[++_historyIndex]; ReplInput.CaretIndex = ReplInput.Text.Length; }
                else { _historyIndex = _history.Count; ReplInput.Clear(); }
                e.Handled = true;
            }
            else if (e.Key == Key.Tab && _completionProvider != null)
            {
                e.Handled = true;
                string token = ExtractLastToken(ReplInput.Text, ReplInput.CaretIndex);
                if (string.IsNullOrEmpty(token)) return;
                var items = await _completionProvider(token);
                if (items.Length == 1) ApplyCompletion(ReplInput, AutocompletePopup, token, items[0]);
                else if (items.Length > 1) { AutocompleteList.ItemsSource = items; AutocompleteList.SelectedIndex = 0; AutocompletePopup.IsOpen = true; }
            }
            else if (e.Key == Key.Escape) AutocompletePopup.IsOpen = false;
        }

        private static string ExtractLastToken(string text, int caret)
        {
            if (string.IsNullOrEmpty(text) || caret <= 0) return "";
            int start = caret - 1;
            while (start >= 0 && (char.IsLetterOrDigit(text[start]) || text[start] == '_' || text[start] == '.')) start--;
            return text.Substring(start + 1, caret - (start + 1));
        }

        private static void ApplyCompletion(TextBox box, System.Windows.Controls.Primitives.Popup popup, string token, string completion)
        {
            int start = box.CaretIndex - token.Length;
            if (start < 0) return;
            box.Text = box.Text.Remove(start, token.Length).Insert(start, completion);
            box.CaretIndex = start + completion.Length;
            popup.IsOpen = false;
            box.Focus();
        }

        private void EditorAutocompleteList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (EditorAutocompleteList.SelectedItem is string s) ApplyCompletion(CodeEditor, EditorAutocompletePopup, ExtractLastToken(CodeEditor.Text, CodeEditor.CaretIndex), s);
        }

        private void EditorAutocompleteList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && EditorAutocompleteList.SelectedItem is string s) { e.Handled = true; ApplyCompletion(CodeEditor, EditorAutocompletePopup, ExtractLastToken(CodeEditor.Text, CodeEditor.CaretIndex), s); }
            else if (e.Key == Key.Escape) { EditorAutocompletePopup.IsOpen = false; CodeEditor.Focus(); }
        }

        private void AutocompleteList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (AutocompleteList.SelectedItem is string s) ApplyCompletion(ReplInput, AutocompletePopup, ExtractLastToken(ReplInput.Text, ReplInput.CaretIndex), s);
        }

        private void AutocompleteList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && AutocompleteList.SelectedItem is string s) { e.Handled = true; ApplyCompletion(ReplInput, AutocompletePopup, ExtractLastToken(ReplInput.Text, ReplInput.CaretIndex), s); }
            else if (e.Key == Key.Escape) { AutocompletePopup.IsOpen = false; ReplInput.Focus(); }
        }
    }
}
