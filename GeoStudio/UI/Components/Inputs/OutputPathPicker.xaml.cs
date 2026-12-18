using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Components
{
    public partial class OutputPathPicker : UserControl
    {
        private string? _suggestedFileName;
        private string? _suggestedDirectory;
        private string? _tempOutputPath;
        public static readonly DependencyProperty LabelProperty =
            DependencyProperty.Register(nameof(Label), typeof(string), typeof(OutputPathPicker),
                new PropertyMetadata("Output Path:", (d, e) => ((OutputPathPicker)d).TxtLabel.Text = (string)e.NewValue));

        public static readonly DependencyProperty HelperTextProperty =
            DependencyProperty.Register(nameof(HelperText), typeof(string), typeof(OutputPathPicker),
                new PropertyMetadata(string.Empty, (d, e) =>
                {
                    var self = (OutputPathPicker)d;
                    var text = (string)e.NewValue;
                    self.TxtHelper.Text = text;
                    self.TxtHelper.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
                }));

        public static readonly DependencyProperty DialogTitleProperty =
            DependencyProperty.Register(nameof(DialogTitle), typeof(string), typeof(OutputPathPicker),
                new PropertyMetadata("Save Output File"));

        public static readonly DependencyProperty FileFilterProperty =
            DependencyProperty.Register(nameof(FileFilter), typeof(string), typeof(OutputPathPicker),
                new PropertyMetadata("GeoTIFF (*.tif)|*.tif|All Files (*.*)|*.*"));

        public static readonly DependencyProperty DefaultExtensionProperty =
            DependencyProperty.Register(nameof(DefaultExtension), typeof(string), typeof(OutputPathPicker),
                new PropertyMetadata(".tif"));

        public string Label
        {
            get => (string)GetValue(LabelProperty);
            set => SetValue(LabelProperty, value);
        }

        public string HelperText
        {
            get => (string)GetValue(HelperTextProperty);
            set => SetValue(HelperTextProperty, value);
        }

        public string DialogTitle
        {
            get => (string)GetValue(DialogTitleProperty);
            set => SetValue(DialogTitleProperty, value);
        }

        public string FileFilter
        {
            get => (string)GetValue(FileFilterProperty);
            set => SetValue(FileFilterProperty, value);
        }

        public string DefaultExtension
        {
            get => (string)GetValue(DefaultExtensionProperty);
            set => SetValue(DefaultExtensionProperty, value);
        }

        public bool IsTemporary => string.IsNullOrWhiteSpace(TxtPath.Text);

        public string PathText
        {
            get
            {
                string explicitPath = TxtPath.Text.Trim();
                if (!string.IsNullOrEmpty(explicitPath))
                    return explicitPath;

                if (string.IsNullOrEmpty(_tempOutputPath))
                {
                    string? ext = Path.GetExtension(_suggestedFileName);
                    if (string.IsNullOrEmpty(ext)) ext = DefaultExtension;
                    if (string.IsNullOrEmpty(ext)) ext = ".tif";
                    if (!ext.StartsWith('.')) ext = "." + ext;

                    string? baseName = Path.GetFileNameWithoutExtension(_suggestedFileName);
                    if (string.IsNullOrWhiteSpace(baseName)) baseName = "output";

                    string tempDir = Path.Combine(Path.GetTempPath(), "GeoStudio", Guid.NewGuid().ToString("N")[..8]);
                    Directory.CreateDirectory(tempDir);
                    _tempOutputPath = Path.Combine(tempDir, $"{baseName}{ext}");
                }
                return _tempOutputPath;
            }
            set
            {
                _tempOutputPath = null;
                TxtPath.Text = value;
            }
        }

        public event EventHandler<TextChangedEventArgs>? PathChanged;

        public OutputPathPicker()
        {
            InitializeComponent();
        }

        public void SetAutoPath(string? inputPath, string suffix = "_output.tif")
        {
            if (string.IsNullOrWhiteSpace(inputPath)) return;

            try
            {
                _suggestedDirectory = Path.GetDirectoryName(inputPath) ?? AppDomain.CurrentDomain.BaseDirectory;
                string baseName = Path.GetFileNameWithoutExtension(inputPath);
                _suggestedFileName = $"{baseName}{suffix}";
                _tempOutputPath = null;
            }
            catch
            {
                // Fallback
            }
        }

        private void TxtPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TxtTempPlaceholder != null)
            {
                TxtTempPlaceholder.Visibility = string.IsNullOrWhiteSpace(TxtPath.Text)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
            _tempOutputPath = null;
            PathChanged?.Invoke(this, e);
        }

        private void BtnOptions_Click(object sender, RoutedEventArgs e)
        {
            if (BtnOptions.ContextMenu != null)
            {
                BtnOptions.ContextMenu.PlacementTarget = BtnOptions;
                BtnOptions.ContextMenu.Placement = PlacementMode.Bottom;
                BtnOptions.ContextMenu.IsOpen = true;
            }
        }

        private void MenuSaveTemp_Click(object sender, RoutedEventArgs e)
        {
            _tempOutputPath = null;
            TxtPath.Text = string.Empty;
        }

        private void MenuSaveToFile_Click(object sender, RoutedEventArgs e)
        {
            string explicitPath = TxtPath.Text.Trim();
            string defaultName = !string.IsNullOrEmpty(explicitPath)
                ? Path.GetFileName(explicitPath)
                : (!string.IsNullOrEmpty(_suggestedFileName) ? _suggestedFileName : $"output{DefaultExtension}");
            string? initialDir = !string.IsNullOrEmpty(explicitPath)
                ? Path.GetDirectoryName(explicitPath)
                : _suggestedDirectory;

            if (FileDialogHelper.PromptSave(FileFilter, defaultName, DialogTitle, initialDir) is { } path)
            {
                PathText = path;
            }
        }
    }
}
