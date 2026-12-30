using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoStudio.Config;
using GeoStudio.Models;

namespace GeoStudio.Python
{
    /// <summary>
    /// Manages a persistent Python interpreter process for the interactive GeoStudio Python Console.
    /// </summary>
    public sealed class PythonConsoleService : IDisposable
    {
        private Process? _process;
        private StreamWriter? _stdin;
        private readonly SemaphoreSlim _startLock = new(1, 1);
        private readonly object _writeLock = new();
        private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _pendingExecs = new();
        private readonly ConcurrentDictionary<string, TaskCompletionSource<string[]>> _pendingCompletions = new();
        private bool _isRunningCode;
        private bool _disposed;

        public bool IsAlive => _process != null && !_process.HasExited;
        public bool IsRunningCode => _isRunningCode;
        public string? PythonVersion { get; private set; }

        public event Action<string, string>? ReadyReceived;
        public event Action<string, string>? OutputReceived; // (kind: "stdout"|"stderr"|"result"|"system", text)
        public event Action<int, string>? ProgressReceived;
        public event Action<JsonElement>? UiActionReceived;
        public event Action<bool>? ExecutionStateChanged;

        public static string ResolveConsoleHostScriptPath()
        {
            string bridgePath = PythonPipelineService.ResolveBridgeScriptPath();
            string? dir = Path.GetDirectoryName(bridgePath);
            if (!string.IsNullOrEmpty(dir))
            {
                string candidate = Path.Combine(dir, "python_console_host.py");
                if (File.Exists(candidate)) return candidate;
            }
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Python", "PythonPipeline", "python_console_host.py");
        }

        public async Task<bool> EnsureStartedAsync(IEnumerable<LayerItem>? currentLayers = null)
        {
            if (IsAlive) return true;

            await _startLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (IsAlive) return true;

                string pythonExe = PythonPipelineService.ResolvePythonExecutable();
                string hostScript = ResolveConsoleHostScriptPath();

                if (!File.Exists(hostScript))
                {
                    OutputReceived?.Invoke("stderr", $"Python console host script not found: {hostScript}\n");
                    return false;
                }

                string args = $"-u \"{hostScript}\"";
                var startInfo = new ProcessStartInfo
                {
                    FileName = pythonExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? "cmd.exe" : pythonExe,
                    Arguments = pythonExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                        ? $"/c \"\"{pythonExe}\" {args}\""
                        : args,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(hostScript) ?? AppDomain.CurrentDomain.BaseDirectory
                };

                startInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
                startInfo.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

                string pythonEnginePath = ProjectPaths.Python.EngineDir;
                if (Directory.Exists(pythonEnginePath))
                {
                    string existingPath = Environment.GetEnvironmentVariable("PYTHONPATH") ?? "";
                    startInfo.EnvironmentVariables["PYTHONPATH"] = $"{pythonEnginePath};{existingPath}";
                }

                string qgisShareProj = ProjectPaths.Qgis.DefaultShareProj;
                if (Directory.Exists(qgisShareProj))
                {
                    startInfo.EnvironmentVariables["PROJ_LIB"] = qgisShareProj;
                    startInfo.EnvironmentVariables["PROJ_DATA"] = qgisShareProj;
                }

                string qgisShareGdal = ProjectPaths.Qgis.DefaultShareGdal;
                if (Directory.Exists(qgisShareGdal))
                {
                    startInfo.EnvironmentVariables["GDAL_DATA"] = qgisShareGdal;
                }

                var proc = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
                proc.OutputDataReceived += OnProcessStdout;
                proc.ErrorDataReceived += OnProcessStderr;
                proc.Exited += (_, _) =>
                {
                    SetRunningState(false);
                    foreach (var kv in _pendingExecs)
                        kv.Value.TrySetResult(false);
                    _pendingExecs.Clear();
                    OutputReceived?.Invoke("system", "\n[Python session ended]\n");
                };

                if (!proc.Start())
                {
                    OutputReceived?.Invoke("stderr", "Failed to start Python console process.\n");
                    return false;
                }

                _process = proc;
                _stdin = new StreamWriter(proc.StandardInput.BaseStream, new UTF8Encoding(false))
                {
                    AutoFlush = true
                };

                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                if (currentLayers != null)
                {
                    SyncLayers(currentLayers);
                }

                return true;
            }
            catch (Exception ex)
            {
                OutputReceived?.Invoke("stderr", $"Error starting Python console: {ex.Message}\n");
                return false;
            }
            finally
            {
                _startLock.Release();
            }
        }

        private void OnProcessStdout(object sender, DataReceivedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;

            try
            {
                using var doc = JsonDocument.Parse(e.Data);
                var root = doc.RootElement;
                string type = root.TryGetProperty("type", out var tProp) ? tProp.GetString() ?? "" : "";

                switch (type)
                {
                    case "ready":
                        PythonVersion = root.TryGetProperty("pythonVersion", out var vProp) ? vProp.GetString() : null;
                        string exe = root.TryGetProperty("executable", out var eProp) ? eProp.GetString() ?? "" : "";
                        ReadyReceived?.Invoke(PythonVersion ?? "3.x", exe);
                        break;

                    case "stdout":
                    case "stderr":
                    case "result":
                        string text = root.TryGetProperty("text", out var txtProp) ? txtProp.GetString() ?? "" : "";
                        OutputReceived?.Invoke(type, text);
                        break;

                    case "progress":
                        int pct = root.TryGetProperty("percent", out var pProp) ? pProp.GetInt32() : 0;
                        string msg = root.TryGetProperty("message", out var mProp) ? mProp.GetString() ?? "" : "";
                        ProgressReceived?.Invoke(pct, msg);
                        break;

                    case "ui_action":
                        if (root.TryGetProperty("payload", out var payload))
                        {
                            UiActionReceived?.Invoke(payload.Clone());
                        }
                        break;

                    case "completions":
                        if (root.TryGetProperty("id", out var cidProp))
                        {
                            string cid = cidProp.GetString() ?? "";
                            if (_pendingCompletions.TryRemove(cid, out var tcs))
                            {
                                var items = root.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array
                                    ? arr.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => !string.IsNullOrEmpty(x)).ToArray()
                                    : Array.Empty<string>();
                                tcs.TrySetResult(items);
                            }
                        }
                        break;

                    case "done":
                        SetRunningState(false);
                        if (root.TryGetProperty("id", out var idProp))
                        {
                            string id = idProp.GetString() ?? "";
                            if (_pendingExecs.TryRemove(id, out var tcs))
                            {
                                tcs.TrySetResult(true);
                            }
                        }
                        break;
                }
            }
            catch
            {
                // Fallback if non-JSON line is emitted by a native C extension
                OutputReceived?.Invoke("stdout", e.Data + "\n");
            }
        }

        private void OnProcessStderr(object sender, DataReceivedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.Data)) return;
            OutputReceived?.Invoke("stderr", e.Data + "\n");
        }

        private void SetRunningState(bool running)
        {
            _isRunningCode = running;
            ExecutionStateChanged?.Invoke(running);
        }

        private void SendCommand(object payload)
        {
            if (_stdin == null || !IsAlive) return;
            string json = JsonSerializer.Serialize(payload);
            lock (_writeLock)
            {
                _stdin.WriteLine(json);
            }
        }

        public async Task ExecuteAsync(string code, string mode = "script", IEnumerable<LayerItem>? layers = null)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            if (!await EnsureStartedAsync(layers).ConfigureAwait(false)) return;

            if (layers != null)
            {
                SyncLayers(layers);
            }

            string reqId = Guid.NewGuid().ToString("N");
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingExecs[reqId] = tcs;

            SetRunningState(true);
            SendCommand(new { cmd = "exec", id = reqId, code, mode });

            await tcs.Task.ConfigureAwait(false);
        }

        public void SyncLayers(IEnumerable<LayerItem> layers)
        {
            if (!IsAlive) return;

            var payload = layers.Select(l => new
            {
                id = l.Id,
                name = l.Name,
                path = l.FilePath,
                type = l.Type.ToString(),
                crs = l.Crs,
                bounds = l.BoundingBox,
                featureCount = l.FeatureCount,
                fields = l.AttributeFields,
                visible = l.IsVisible
            }).ToArray();

            SendCommand(new { cmd = "sync_layers", layers = payload });
        }

        public async Task<string[]> RequestCompletionsAsync(string prefix)
        {
            if (string.IsNullOrWhiteSpace(prefix) || !IsAlive)
                return Array.Empty<string>();

            string reqId = Guid.NewGuid().ToString("N");
            var tcs = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingCompletions[reqId] = tcs;

            SendCommand(new { cmd = "complete", id = reqId, prefix });

            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            cts.Token.Register(() =>
            {
                if (_pendingCompletions.TryRemove(reqId, out var removed))
                    removed.TrySetResult(Array.Empty<string>());
            });

            return await tcs.Task.ConfigureAwait(false);
        }

        public async Task ResetSessionAsync(IEnumerable<LayerItem>? layers = null)
        {
            if (!IsAlive)
            {
                await EnsureStartedAsync(layers).ConfigureAwait(false);
                return;
            }
            string reqId = Guid.NewGuid().ToString("N");
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingExecs[reqId] = tcs;
            SendCommand(new { cmd = "reset", id = reqId });
            await tcs.Task.ConfigureAwait(false);
        }

        public async Task StopAndRestartAsync(IEnumerable<LayerItem>? layers = null)
        {
            KillProcess();
            OutputReceived?.Invoke("system", "\n[Python session restarted]\n");
            await EnsureStartedAsync(layers).ConfigureAwait(false);
        }

        public void KillProcess()
        {
            try
            {
                if (_process != null && !_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
            catch { }
            finally
            {
                _stdin = null;
                _process?.Dispose();
                _process = null;
                SetRunningState(false);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            KillProcess();
            _startLock.Dispose();
        }
    }
}
