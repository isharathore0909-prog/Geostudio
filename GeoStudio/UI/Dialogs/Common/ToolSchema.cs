using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GeoStudio.Models;
using GeoStudio.Python;

namespace GeoStudio.UI.Dialogs.Common
{
    public enum ToolParamType
    {
        Layer,
        InputFile,
        OutputFile,
        Text,
        Number,
        Choice,
        Bool,
        Crs
    }

    public sealed class ToolParamField
    {
        public string Key { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public ToolParamType Type { get; init; }
        public bool Required { get; init; } = true;
        public string? DefaultValue { get; init; }
        public bool DefaultChecked { get; init; } = true;
        public string Filter { get; init; } = "All Files (*.*)|*.*";
        public string? DialogTitle { get; init; }
        public Func<LayerItem, bool>? LayerFilter { get; init; }
        public IReadOnlyList<string>? Choices { get; init; }
        public string? HelperText { get; init; }
        public string? UnitSuffix { get; init; }
        public string? AutoOutputSuffix { get; init; }
        public string? SourceFieldKey { get; init; }
        public string? InitialLayerPath { get; init; }
        public string? Section { get; init; }
        public bool IsAdvanced { get; init; }
        public Func<Dictionary<string, string?>, bool>? VisibleWhen { get; init; }
        public Func<Dictionary<string, string?>, bool>? EnabledWhen { get; init; }
        public Action<ToolFieldContext>? OnChanged { get; init; }
    }

    public sealed class ToolFieldContext
    {
        private readonly Func<string, string?> _getValue;
        private readonly Action<string, string?> _setValue;
        private readonly Action<string, string?, string> _setOutputAutoPath;
        private readonly Action<string, string?, string?> _setOutputFileOptions;
        private readonly Action<string> _setReport;
        private readonly Action<string> _setStatus;

        public ToolFieldContext(
            Func<string, string?> getValue,
            Action<string, string?> setValue,
            Action<string, string?, string> setOutputAutoPath,
            Action<string, string?, string?> setOutputFileOptions,
            Action<string> setReport,
            Action<string> setStatus)
        {
            _getValue = getValue;
            _setValue = setValue;
            _setOutputAutoPath = setOutputAutoPath;
            _setOutputFileOptions = setOutputFileOptions;
            _setReport = setReport;
            _setStatus = setStatus;
        }

        public string? GetValue(string key) => _getValue(key);
        public void SetValue(string key, string? value) => _setValue(key, value);
        public void SetOutputAutoPath(string key, string? sourcePath, string suffix) => _setOutputAutoPath(key, sourcePath, suffix);
        public void SetOutputFileOptions(string key, string? filter, string? defaultExtension) => _setOutputFileOptions(key, filter, defaultExtension);
        public void SetReport(string text) => _setReport(text);
        public void SetStatus(string text) => _setStatus(text);
    }

    public sealed record ToolPipelineArgs(
        string Task,
        string? InputFile = null,
        string? OutputFile = null,
        string? Mode = null,
        string? Param1 = null,
        string? Param2 = null);

    public sealed class ToolSchema
    {
        public string Title { get; init; } = "GeoStudio Tool";
        public string TaskName { get; init; } = string.Empty;
        public string? Mode { get; init; }
        public string ActionText { get; init; } = "Run";
        public string? RunningStatus { get; init; }
        public double Width { get; init; } = 560;
        public bool LoadOutputToMap { get; init; } = true;
        public bool CloseOnSuccess { get; init; } = true;
        public bool ShowReportPanel { get; init; }
        public string? InitialReportText { get; init; }
        public string? Description { get; init; }
        public List<ToolParamField> Fields { get; init; } = new();
        public Action<ToolFieldContext>? OnInit { get; init; }
        public Func<Dictionary<string, string?>, string?>? Validate { get; init; }
        public Func<Dictionary<string, string?>, ToolPipelineArgs>? BuildArgs { get; init; }
        public Func<PipelineResult, Dictionary<string, string?>, ToolFieldContext, Task>? OnSuccessAsync { get; init; }
    }
}
