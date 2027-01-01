using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using GeoStudio.Python;
using GeoStudio.UI.Components;

namespace GeoStudio.UI.Helpers
{
    /// <summary>
    /// Shared runner for tool dialogs that invoke <see cref="PythonPipelineService.ExecuteTaskAsync"/>,
    /// report progress through <see cref="ToolActionBar"/>, and load generated outputs into <see cref="MainWindow"/>.
    /// </summary>
    public static class ToolExecutionHelper
    {
        public static string EncodeJsonParam(object options)
        {
            string json = JsonSerializer.Serialize(options);
            return "b64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        }

        public static JsonDocument? TryParseOutput(string? outputData)
        {
            if (string.IsNullOrWhiteSpace(outputData)) return null;
            try { return JsonDocument.Parse(outputData); }
            catch { return null; }
        }

        public static async Task<PipelineResult> RunPipelineAsync(
            Window owner,
            MainWindow main,
            ToolActionBar actionBar,
            string task,
            string? inputFile = null,
            string? outputFile = null,
            string? mode = null,
            string? param1 = null,
            string? param2 = null,
            string? runningStatus = null,
            bool loadOutputToMap = true,
            bool closeOnSuccess = true,
            Func<PipelineResult, Task>? onSuccessAsync = null,
            CancellationToken cancellationToken = default)
        {
            actionBar.IsBusy = true;
            actionBar.Progress = 15;
            actionBar.StatusText = runningStatus ?? $"Running {task}...";

            var result = await PythonPipelineService.ExecuteTaskAsync(
                task: task,
                inputFile: inputFile,
                outputFile: outputFile,
                mode: mode,
                param1: param1,
                param2: param2,
                onProgress: (pct, msg) => owner.Dispatcher.Invoke(() =>
                {
                    actionBar.Progress = pct;
                    actionBar.StatusText = msg;
                }),
                cancellationToken: cancellationToken);

            if (result.Success)
            {
                if (loadOutputToMap && !string.IsNullOrEmpty(result.OutputFilePath) && File.Exists(result.OutputFilePath))
                {
                    await main.OpenDroppedFilesAsync(new[] { result.OutputFilePath });
                }

                if (onSuccessAsync != null)
                {
                    await onSuccessAsync(result);
                }

                if (closeOnSuccess)
                {
                    owner.Close();
                    if (main.WindowState == WindowState.Minimized)
                        main.WindowState = WindowState.Normal;
                    main.Activate();
                }
                else
                {
                    actionBar.IsBusy = false;
                    actionBar.Progress = 100;
                    actionBar.StatusText = "Completed.";
                }
            }
            else
            {
                actionBar.IsBusy = false;
                actionBar.StatusText = $"Failed: {result.ErrorMessage}";
                MessageBox.Show(
                    owner,
                    $"Operation failed:\n{result.ErrorMessage}",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            return result;
        }
    }
}
