using System;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;
using GeoStudio.Python;
using GeoStudio.UI.Components;

namespace GeoStudio.UI.Services;

/// <summary>
/// Shared helper for executing PythonPipeline tasks from tool dialogs, handling Base64-JSON encoding,
/// ToolActionBar progress/busy state, and JSON output parsing.
/// </summary>
public static class PipelineToolRunner
{
    /// <summary>
    /// Serialize an options object to a 'b64:'-prefixed Base64 UTF-8 JSON string so Windows CLI quoting never corrupts paths.
    /// </summary>
    public static string EncodeJsonParam(object options)
    {
        string json = JsonSerializer.Serialize(options);
        return "b64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    /// <summary>
    /// Execute a PythonPipeline task while automatically managing ToolActionBar busy/progress state.
    /// </summary>
    public static async Task<PipelineResult> RunAsync(
        ToolActionBar actionBar,
        Dispatcher dispatcher,
        string task,
        string? inputFile = null,
        string? outputFile = null,
        string? mode = null,
        string? param1 = null,
        string? param2 = null,
        string initialStatus = "Processing...")
    {
        actionBar.IsBusy = true;
        actionBar.Progress = 5;
        actionBar.StatusText = initialStatus;

        try
        {
            return await PythonPipelineService.ExecuteTaskAsync(
                task: task,
                inputFile: inputFile,
                outputFile: outputFile,
                mode: mode,
                param1: param1,
                param2: param2,
                onProgress: (pct, msg) =>
                {
                    dispatcher.Invoke(() =>
                    {
                        actionBar.Progress = pct;
                        actionBar.StatusText = $"{msg} ({pct}%)";
                    });
                });
        }
        finally
        {
            actionBar.IsBusy = false;
        }
    }

    /// <summary>
    /// Safely parse JSON OutputData returned by PythonPipelineService; returns null if empty or invalid.
    /// </summary>
    public static JsonDocument? TryParseOutput(string? outputData)
    {
        if (string.IsNullOrWhiteSpace(outputData)) return null;
        try
        {
            return JsonDocument.Parse(outputData);
        }
        catch
        {
            return null;
        }
    }
}
