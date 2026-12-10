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

            BuildFields();
        }

        private void BuildFields()
        {
            var outputPickers = new List<(ToolParamField Field, OutputPathPicker Picker)>();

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
                        _controls[field.Key] = picker;
                        FieldsPanel.Children.Add(picker);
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
                        _controls[field.Key] = picker;
                        FieldsPanel.Children.Add(picker);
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
                        FieldsPanel.Children.Add(picker);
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
                        FieldsPanel.Children.Add(container);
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

                        _controls[field.Key] = combo;
                        FieldsPanel.Children.Add(container);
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
                        _controls[field.Key] = chk;
                        FieldsPanel.Children.Add(chk);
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
                closeOnSuccess: _schema.CloseOnSuccess);
        }

        private void ActionBar_CancelClick(object? sender, RoutedEventArgs e) => Close();
    }
}
