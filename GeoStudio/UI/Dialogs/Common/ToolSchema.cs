using System;
using System.Collections.Generic;
using GeoStudio.Models;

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
        Bool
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
        public List<ToolParamField> Fields { get; init; } = new();
        public Func<Dictionary<string, string?>, string?>? Validate { get; init; }
        public Func<Dictionary<string, string?>, ToolPipelineArgs>? BuildArgs { get; init; }
    }
}
