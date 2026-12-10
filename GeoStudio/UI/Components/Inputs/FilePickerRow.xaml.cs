using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace GeoStudio.UI.Components
{
    public partial class FilePickerRow : UserControl
    {
        public static readonly DependencyProperty LabelProperty =
            DependencyProperty.Register(nameof(Label), typeof(string), typeof(FilePickerRow),
                new PropertyMetadata("File Path:", (d, e) => ((FilePickerRow)d).TxtLabel.Text = (string)e.NewValue));

        public static readonly DependencyProperty PathTextProperty =
            DependencyProperty.Register(nameof(PathText), typeof(string), typeof(FilePickerRow),
                new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                    (d, e) =>
                    {
                        var self = (FilePickerRow)d;
                        var val = (string?)e.NewValue ?? string.Empty;
                        if (self.TxtPath.Text != val)
                        {
                            self.TxtPath.Text = val;
                        }
                        self.UpdatePlaceholderVisibility();
                    }));

        public static readonly DependencyProperty FilterProperty =
            DependencyProperty.Register(nameof(Filter), typeof(string), typeof(FilePickerRow),
                new PropertyMetadata("All Files (*.*)|*.*"));

        public static readonly DependencyProperty DialogTitleProperty =
            DependencyProperty.Register(nameof(DialogTitle), typeof(string), typeof(FilePickerRow),
                new PropertyMetadata("Select File"));

        public static readonly DependencyProperty IsSaveDialogProperty =
            DependencyProperty.Register(nameof(IsSaveDialog), typeof(bool), typeof(FilePickerRow),
                new PropertyMetadata(false));

        public static readonly DependencyProperty PlaceholderProperty =
            DependencyProperty.Register(nameof(Placeholder), typeof(string), typeof(FilePickerRow),
                new PropertyMetadata(string.Empty, (d, e) =>
                {
                    var self = (FilePickerRow)d;
                    self.TxtPlaceholder.Text = (string?)e.NewValue ?? string.Empty;
                    self.UpdatePlaceholderVisibility();
                }));

        public static readonly DependencyProperty HelperTextProperty =
            DependencyProperty.Register(nameof(HelperText), typeof(string), typeof(FilePickerRow),
                new PropertyMetadata(string.Empty, (d, e) =>
                {
                    var self = (FilePickerRow)d;
                    var text = (string?)e.NewValue ?? string.Empty;
                    self.TxtHelper.Text = text;
                    self.TxtHelper.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
                }));

        public string Label
        {
            get => (string)GetValue(LabelProperty);
            set => SetValue(LabelProperty, value);
        }

        public string PathText
        {
            get => (string)GetValue(PathTextProperty);
            set => SetValue(PathTextProperty, value);
        }

        public string Filter
        {
            get => (string)GetValue(FilterProperty);
            set => SetValue(FilterProperty, value);
        }

        public string DialogTitle
        {
            get => (string)GetValue(DialogTitleProperty);
            set => SetValue(DialogTitleProperty, value);
        }

        public bool IsSaveDialog
        {
            get => (bool)GetValue(IsSaveDialogProperty);
            set => SetValue(IsSaveDialogProperty, value);
        }

        public string Placeholder
        {
            get => (string)GetValue(PlaceholderProperty);
            set => SetValue(PlaceholderProperty, value);
        }

        public string HelperText
        {
            get => (string)GetValue(HelperTextProperty);
            set => SetValue(HelperTextProperty, value);
        }

        public event EventHandler<TextChangedEventArgs>? PathChanged;

        public FilePickerRow()
        {
            InitializeComponent();
        }

        private void TxtPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (PathText != TxtPath.Text)
            {
                PathText = TxtPath.Text;
            }
            UpdatePlaceholderVisibility();
            PathChanged?.Invoke(this, e);
        }

        private void UpdatePlaceholderVisibility()
        {
            bool show = string.IsNullOrEmpty(TxtPath.Text) && !string.IsNullOrEmpty(TxtPlaceholder.Text);
            TxtPlaceholder.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            string? initialDir = null;
            string? initialFile = null;
            if (!string.IsNullOrWhiteSpace(TxtPath.Text))
            {
                try
                {
                    initialDir = Path.GetDirectoryName(TxtPath.Text);
                    initialFile = Path.GetFileName(TxtPath.Text);
                }
                catch
                {
                    // Ignore malformed path when seeding file dialog
                }
            }

            if (IsSaveDialog)
            {
                var dlg = new SaveFileDialog
                {
                    Title = DialogTitle,
                    Filter = Filter,
                    FileName = initialFile ?? string.Empty
                };
                if (!string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir))
                {
                    dlg.InitialDirectory = initialDir;
                }
                if (dlg.ShowDialog() == true)
                {
                    PathText = dlg.FileName;
                }
            }
            else
            {
                var dlg = new OpenFileDialog
                {
                    Title = DialogTitle,
                    Filter = Filter,
                    FileName = initialFile ?? string.Empty
                };
                if (!string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir))
                {
                    dlg.InitialDirectory = initialDir;
                }
                if (dlg.ShowDialog() == true)
                {
                    PathText = dlg.FileName;
                }
            }
        }
    }
}
