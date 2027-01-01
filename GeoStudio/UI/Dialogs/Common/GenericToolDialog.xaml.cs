using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.UI.Components;
using GeoStudio.UI.Helpers;

namespace GeoStudio.UI.Dialogs.Common
{
    public partial class GenericToolDialog : Window
    {
        private readonly MainWindow _main;
        private readonly ToolSchema _schema;
        private readonly Dictionary<string, FrameworkElement> _controls = new();
        private readonly Dictionary<string, FrameworkElement> _containers = new();
        private readonly ToolFieldContext _context;
        private bool _suppressCallbacks;

        public GenericToolDialog(MainWindow main, ToolSchema schema)
        {
            InitializeComponent();
            _main = main ?? throw new ArgumentNullException(nameof(main));
            _schema = schema ?? throw new ArgumentNullException(nameof(schema));

            Owner = main;
            Title = schema.Title;
            Width = schema.Width;
            ActionBar.ActionText = schema.ActionText;
            ActionBar.StatusText = $"Ready to run {schema.Title}.";

            if (!string.IsNullOrWhiteSpace(schema.Description))
            {
                Width = Math.Max(schema.Width, 780);
                HelpColumn.Width = new GridLength(250);
                HelpPanel.Visibility = Visibility.Visible;
                TxtHelpTitle.Text = schema.Title;
                TxtHelpBody.Text = schema.Description;
            }

            if (schema.ShowReportPanel)
            {
                ReportCard.Visibility = Visibility.Visible;
                if (!string.IsNullOrEmpty(schema.InitialReportText))
                {
                    TxtReport.Text = schema.InitialReportText;
                }
            }

            _context = new ToolFieldContext(
                getValue: key => CollectValues().GetValueOrDefault(key),
                setValue: SetFieldValue,
                setOutputAutoPath: (key, src, suffix) =>
                {
                    if (_controls.TryGetValue(key, out var ctrl) && ctrl is OutputPathPicker op && !string.IsNullOrEmpty(src))
                    {
                        op.SetAutoPath(src, suffix);
                    }
                },
                setOutputFileOptions: (key, filter, ext) =>
                {
                    if (_controls.TryGetValue(key, out var ctrl) && ctrl is OutputPathPicker op)
                    {
                        if (!string.IsNullOrEmpty(filter)) op.FileFilter = filter;
                        if (!string.IsNullOrEmpty(ext)) op.DefaultExtension = ext;
                    }
                },
                setReport: text =>
                {
                    ReportCard.Visibility = Visibility.Visible;
                    TxtReport.Text = text;
                },
                setStatus: text => ActionBar.StatusText = text);

            BuildFields();
            UpdateFieldStates();
            _schema.OnInit?.Invoke(_context);
            UpdateFieldStates();
        }

        private void BuildFields()
        {
            var outputPickers = new List<(ToolParamField Field, OutputPathPicker Picker)>();

            void AddFieldElement(ToolParamField field, FrameworkElement element)
            {
                if (field.IsAdvanced)
                {
                    AdvancedExpander.Visibility = Visibility.Visible;
                    AdvancedFieldsPanel.Children.Add(element);
                }
                else
                {
                    FieldsPanel.Children.Add(element);
                }
            }

            foreach (var field in _schema.Fields)
            {
                switch (field.Type)
                {
                    case ToolParamType.Layer:
                    {
                        var picker = new LayerPicker
                        {
                            Label = field.Label,
                            BrowseFilter = field.Filter,
                            BrowseTitle = field.DialogTitle ?? field.Label
                        };
                        picker.Populate(_main.Layers, field.LayerFilter);
                        if (!string.IsNullOrEmpty(field.InitialLayerPath))
                        {
                            picker.SelectedPath = field.InitialLayerPath;
                        }
                        picker.SelectionChanged += (_, _) => HandleFieldChanged(field);
                        _controls[field.Key] = picker;
                        _containers[field.Key] = picker;
                        AddFieldElement(field, picker);
                        break;
                    }
                    case ToolParamType.InputFile:
                    {
                        var picker = new FilePickerRow
                        {
                            Label = field.Label,
                            Filter = field.Filter,
                            DialogTitle = field.DialogTitle ?? field.Label,
                            IsSaveDialog = false,
                            PathText = field.DefaultValue ?? string.Empty,
                            HelperText = field.HelperText ?? string.Empty
                        };
                        picker.PathChanged += (_, _) => HandleFieldChanged(field);
                        _controls[field.Key] = picker;
                        _containers[field.Key] = picker;
                        AddFieldElement(field, picker);
                        break;
                    }
                    case ToolParamType.OutputFile:
                    {
                        var picker = new OutputPathPicker
                        {
                            Label = field.Label,
                            FileFilter = field.Filter,
                            DialogTitle = field.DialogTitle ?? field.Label,
                            HelperText = field.HelperText ?? string.Empty
                        };
                        if (!string.IsNullOrEmpty(field.DefaultValue))
                        {
                            picker.PathText = field.DefaultValue;
                        }
                        _controls[field.Key] = picker;
                        _containers[field.Key] = picker;
                        AddFieldElement(field, picker);
                        outputPickers.Add((field, picker));
                        break;
                    }
                    case ToolParamType.Text:
                    case ToolParamType.Number:
                    {
                        var container = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                        container.Children.Add(new TextBlock
                        {
                            Text = field.Label,
                            Style = (Style)FindResource("DialogParamLabel")
                        });

                        var tb = new TextBox
                        {
                            Text = field.DefaultValue ?? string.Empty,
                            Style = (Style)FindResource("DialogTextBox")
                        };
                        tb.TextChanged += (_, _) => HandleFieldChanged(field);

                        if (!string.IsNullOrEmpty(field.UnitSuffix))
                        {
                            var grid = new Grid();
                            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                            Grid.SetColumn(tb, 0);
                            grid.Children.Add(tb);

                            var unitBadge = new Border
                            {
                                Style = (Style)FindResource("DialogSubtlePanel"),
                                Padding = new Thickness(8, 0, 8, 0),
                                Margin = new Thickness(6, 0, 0, 0),
                                Height = 26,
                                Child = new TextBlock
                                {
                                    Text = field.UnitSuffix,
                                    Style = (Style)FindResource("DialogHelperText"),
                                    VerticalAlignment = VerticalAlignment.Center
                                }
                            };
                            Grid.SetColumn(unitBadge, 1);
                            grid.Children.Add(unitBadge);
                            container.Children.Add(grid);
                        }
                        else
                        {
                            container.Children.Add(tb);
                        }

                        if (!string.IsNullOrEmpty(field.HelperText))
                        {
                            container.Children.Add(new TextBlock
                            {
                                Text = field.HelperText,
                                Style = (Style)FindResource("DialogHelperText"),
                                Margin = new Thickness(0, 3, 0, 0)
                            });
                        }

                        _controls[field.Key] = tb;
                        _containers[field.Key] = container;
                        AddFieldElement(field, container);
                        break;
                    }
                    case ToolParamType.Choice:
                    {
                        var container = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                        container.Children.Add(new TextBlock
                        {
                            Text = field.Label,
                            Style = (Style)FindResource("DialogParamLabel")
                        });

                        var combo = new ComboBox
                        {
                            Style = (Style)FindResource("DialogComboBox")
                        };
                        if (field.Choices != null)
                        {
                            foreach (var choice in field.Choices)
                            {
                                combo.Items.Add(choice);
                            }
                        }
                        if (!string.IsNullOrEmpty(field.DefaultValue) && combo.Items.Contains(field.DefaultValue))
                        {
                            combo.SelectedItem = field.DefaultValue;
                        }
                        else if (combo.Items.Count > 0)
                        {
                            combo.SelectedIndex = 0;
                        }

                        container.Children.Add(combo);
                        if (!string.IsNullOrEmpty(field.HelperText))
                        {
                            container.Children.Add(new TextBlock
                            {
                                Text = field.HelperText,
                                Style = (Style)FindResource("DialogHelperText"),
                                Margin = new Thickness(0, 3, 0, 0)
                            });
                        }

                        combo.SelectionChanged += (_, _) => HandleFieldChanged(field);
                        _controls[field.Key] = combo;
                        _containers[field.Key] = container;
                        AddFieldElement(field, container);
                        break;
                    }
                    case ToolParamType.Bool:
                    {
                        var chk = new CheckBox
                        {
                            Content = field.Label,
                            IsChecked = field.DefaultChecked,
                            Style = (Style)FindResource("DialogCheckBox"),
                            Margin = new Thickness(0, 2, 0, 8)
                        };
                        chk.Checked += (_, _) => HandleFieldChanged(field);
                        chk.Unchecked += (_, _) => HandleFieldChanged(field);
                        _controls[field.Key] = chk;
                        _containers[field.Key] = chk;
                        AddFieldElement(field, chk);
                        break;
                    }
                    case ToolParamType.Crs:
                    {
                        var container = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                        container.Children.Add(new TextBlock
                        {
                            Text = field.Label,
                            Style = (Style)FindResource("DialogParamLabel")
                        });

                        var row = new Grid();
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                        var tb = new TextBox
                        {
                            Text = field.DefaultValue ?? "EPSG:4326",
                            Style = (Style)FindResource("DialogTextBox")
                        };
                        tb.TextChanged += (_, _) => HandleFieldChanged(field);
                        Grid.SetColumn(tb, 0);
                        row.Children.Add(tb);

                        var btnSelect = new Button
                        {
                            Content = "Select CRS...",
                            Height = 26,
                            Style = (Style)FindResource("DialogSecondaryButton"),
                            Margin = new Thickness(6, 0, 0, 0),
                            Padding = new Thickness(10, 0, 10, 0)
                        };
                        btnSelect.Click += (_, _) =>
                        {
                            var dlg = new UI.Dialogs.Layers.SetLayerCrsWindow(null, tb.Text, isProjectCrs: false)
                            {
                                Owner = this
                            };
                            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.SelectedCrs))
                            {
                                tb.Text = dlg.SelectedCrs;
                            }
                            Activate();
                        };
                        Grid.SetColumn(btnSelect, 1);
                        row.Children.Add(btnSelect);

                        container.Children.Add(row);
                        _controls[field.Key] = tb;
                        _containers[field.Key] = container;
                        AddFieldElement(field, container);
                        break;
                    }
                }
            }

            // Wire auto-output path updates from source Layer/InputFile fields
            foreach (var (outField, outPicker) in outputPickers)
            {
                if (string.IsNullOrEmpty(outField.AutoOutputSuffix) || string.IsNullOrEmpty(outField.SourceFieldKey))
                    continue;

                if (!_controls.TryGetValue(outField.SourceFieldKey, out var srcControl))
                    continue;

                if (srcControl is LayerPicker lp)
                {
                    outPicker.SetAutoPath(lp.SelectedPath, outField.AutoOutputSuffix);
                    lp.SelectionChanged += (_, _) => outPicker.SetAutoPath(lp.SelectedPath, outField.AutoOutputSuffix);
                }
                else if (srcControl is FilePickerRow fp)
                {
                    outPicker.SetAutoPath(fp.PathText, outField.AutoOutputSuffix);
                    fp.PathChanged += (_, _) => outPicker.SetAutoPath(fp.PathText, outField.AutoOutputSuffix);
                }
            }
        }

        private void HandleFieldChanged(ToolParamField field)
        {
            if (_suppressCallbacks) return;
            UpdateFieldStates();
            field.OnChanged?.Invoke(_context);
            UpdateFieldStates();
        }

        private void UpdateFieldStates()
        {
            var values = CollectValues();
            foreach (var field in _schema.Fields)
            {
                if (field.VisibleWhen != null && _containers.TryGetValue(field.Key, out var container))
                {
                    container.Visibility = field.VisibleWhen(values) ? Visibility.Visible : Visibility.Collapsed;
                }
                if (field.EnabledWhen != null && _controls.TryGetValue(field.Key, out var ctrl))
                {
                    ctrl.IsEnabled = field.EnabledWhen(values);
                }
            }
        }

        private void SetFieldValue(string key, string? value)
        {
            if (!_controls.TryGetValue(key, out var ctrl)) return;
            _suppressCallbacks = true;
            try
            {
                switch (ctrl)
                {
                    case LayerPicker lp:
                        lp.SelectedPath = value ?? string.Empty;
                        break;
                    case FilePickerRow fp:
                        fp.PathText = value ?? string.Empty;
                        break;
                    case OutputPathPicker op:
                        op.PathText = value ?? string.Empty;
                        break;
                    case TextBox tb:
                        tb.Text = value ?? string.Empty;
                        break;
                    case ComboBox cb when value != null && cb.Items.Contains(value):
                        cb.SelectedItem = value;
                        break;
                    case CheckBox chk when bool.TryParse(value, out bool b):
                        chk.IsChecked = b;
                        break;
                }
            }
            finally
            {
                _suppressCallbacks = false;
            }
        }

        private Dictionary<string, string?> CollectValues()
        {
            var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in _schema.Fields)
            {
                if (!_controls.TryGetValue(field.Key, out var ctrl))
                    continue;

                values[field.Key] = ctrl switch
                {
                    LayerPicker lp => lp.SelectedPath,
                    FilePickerRow fp => fp.PathText.Trim(),
                    OutputPathPicker op => op.PathText,
                    TextBox tb => tb.Text.Trim(),
                    ComboBox cb => cb.SelectedItem?.ToString(),
                    CheckBox chk => (chk.IsChecked == true).ToString().ToLowerInvariant(),
                    _ => null
                };
            }
            return values;
        }

        private async void ActionBar_RunClick(object? sender, RoutedEventArgs e)
        {
            var values = CollectValues();

            foreach (var field in _schema.Fields)
            {
                if (field.VisibleWhen != null && !field.VisibleWhen(values))
                    continue;
                if (field.EnabledWhen != null && !field.EnabledWhen(values))
                    continue;

                values.TryGetValue(field.Key, out var val);

                if (field.Required && string.IsNullOrWhiteSpace(val))
                {
                    MessageBox.Show(this, $"Please provide a value for \"{field.Label.TrimEnd(':')}\".", _schema.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if ((field.Type == ToolParamType.Layer || field.Type == ToolParamType.InputFile) &&
                    !string.IsNullOrWhiteSpace(val) && !File.Exists(val))
                {
                    MessageBox.Show(this, $"Input file not found:\n{val}", _schema.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (field.Type == ToolParamType.Number && !string.IsNullOrWhiteSpace(val) &&
                    !double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                {
                    MessageBox.Show(this, $"\"{field.Label.TrimEnd(':')}\" must be a valid number.", _schema.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            if (_schema.Validate != null)
            {
                var customErr = _schema.Validate(values);
                if (!string.IsNullOrEmpty(customErr))
                {
                    MessageBox.Show(this, customErr, _schema.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            var args = _schema.BuildArgs != null
                ? _schema.BuildArgs(values)
                : new ToolPipelineArgs(
                    Task: _schema.TaskName,
                    InputFile: values.GetValueOrDefault("input"),
                    OutputFile: values.GetValueOrDefault("output"),
                    Mode: _schema.Mode ?? values.GetValueOrDefault("mode"),
                    Param1: values.GetValueOrDefault("param1"),
                    Param2: values.GetValueOrDefault("param2"));

            await ToolExecutionHelper.RunPipelineAsync(
                owner: this,
                main: _main,
                actionBar: ActionBar,
                task: args.Task,
                inputFile: args.InputFile,
                outputFile: args.OutputFile,
                mode: args.Mode,
                param1: args.Param1,
                param2: args.Param2,
                runningStatus: _schema.RunningStatus,
                loadOutputToMap: _schema.LoadOutputToMap,
                closeOnSuccess: _schema.CloseOnSuccess,
                onSuccessAsync: _schema.OnSuccessAsync != null
                    ? res => _schema.OnSuccessAsync(res, values, _context)
                    : null);
        }

        private void ActionBar_CancelClick(object? sender, RoutedEventArgs e) => Close();
    }
}
