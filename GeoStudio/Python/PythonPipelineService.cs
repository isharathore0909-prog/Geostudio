using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GeoStudio.Python
{
    /// <summary>
    /// Self-contained, offline-safe Python processing pipeline service.
    /// Bridges high-throughput C# GIS operations with deep scientific geospatial & LiDAR algorithms.
    /// </summary>
    public static class PythonPipelineService
    {
        private static string? _cachedPythonExe;
        private static string? _bridgeScriptPath;

        private static readonly string CustomConfigPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoStudio", "Config", "python_engine.json");

        public static string? GetCustomPythonExecutable()
        {
            try
            {
                if (!File.Exists(CustomConfigPath)) return null;
                using var doc = JsonDocument.Parse(File.ReadAllText(CustomConfigPath));
                if (doc.RootElement.TryGetProperty("pythonExe", out var prop))
                {
                    string? p = prop.GetString();
                    if (!string.IsNullOrWhiteSpace(p) && File.Exists(p)) return p;
                }
            }
            catch { }
            return null;
        }

        public static void SetCustomPythonExecutable(string? pythonExePath)
        {
            _cachedPythonExe = null;
            try
            {
                if (string.IsNullOrWhiteSpace(pythonExePath))
                {
                    if (File.Exists(CustomConfigPath)) File.Delete(CustomConfigPath);
                    return;
                }

                string? dir = Path.GetDirectoryName(CustomConfigPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(CustomConfigPath, JsonSerializer.Serialize(new { pythonExe = pythonExePath }));
                _cachedPythonExe = pythonExePath;
            }
            catch { }
        }

        public static string ResolvePythonExecutable()
        {
            if (!string.IsNullOrEmpty(_cachedPythonExe) && File.Exists(_cachedPythonExe))
                return _cachedPythonExe;

            // Priority 0: User-selected custom Python executable
            string? custom = GetCustomPythonExecutable();
            if (!string.IsNullOrEmpty(custom)) return _cachedPythonExe = custom;

            // Priority 1: Project's local virtual environment / runtime
            string localVenv = ProjectPaths.Python.LocalVenvExe;
            if (File.Exists(localVenv)) return _cachedPythonExe = localVenv;

            // Priority 2: Duplicacy standalone environment
            string duplicacyVenv = ProjectPaths.Python.DuplicacyVenvExe;
            if (File.Exists(duplicacyVenv)) return _cachedPythonExe = duplicacyVenv;

            // Priority 3: Offline QGIS standalone Python runtime if installed
            string qgisBat = ProjectPaths.Qgis.DefaultPythonBat;
            if (File.Exists(qgisBat)) return _cachedPythonExe = qgisBat;

            // Priority 4: Standard system Python
            return _cachedPythonExe = "python.exe";
        }

        public static string ResolveBridgeScriptPath()
        {
            if (!string.IsNullOrEmpty(_cachedPythonExe) && !string.IsNullOrEmpty(_bridgeScriptPath) && File.Exists(_bridgeScriptPath))
                return _bridgeScriptPath;
            if (!string.IsNullOrEmpty(_bridgeScriptPath) && File.Exists(_bridgeScriptPath))
                return _bridgeScriptPath;

            string? firstCandidate = null;
            foreach (var candidate in ProjectPaths.Python.GetBridgeScriptCandidates())
            {
                firstCandidate ??= candidate;
                if (File.Exists(candidate))
                    return _bridgeScriptPath = candidate;
            }

            return _bridgeScriptPath = firstCandidate ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Python", "PythonPipeline", "pipeline_bridge.py");
        }

        /// <summary>
        /// Executes an algorithm task asynchronously with live progress reporting.
        /// </summary>
        public static async Task<PipelineResult> ExecuteTaskAsync(
            string task,
            string? inputFile = null,
            string? outputFile = null,
            string? mode = null,
            string? param1 = null,
            string? param2 = null,
            Action<int, string>? onProgress = null,
            CancellationToken cancellationToken = default)
        {
            string pythonExe = ResolvePythonExecutable();
            string bridgeScript = ResolveBridgeScriptPath();

            if (!File.Exists(bridgeScript))
            {
                return new PipelineResult { Success = false, ErrorMessage = $"Bridge script not found: {bridgeScript}" };
            }

            static string EscapeArg(string value) => value.Replace("\"", "\\\"");

            var args = $"\"{bridgeScript}\" --task {task}";
            if (!string.IsNullOrEmpty(inputFile)) args += $" --input \"{inputFile}\"";
            if (!string.IsNullOrEmpty(outputFile)) args += $" --output \"{outputFile}\"";
            if (!string.IsNullOrEmpty(mode)) args += $" --mode {mode}";
            if (!string.IsNullOrEmpty(param1)) args += $" --param1 \"{EscapeArg(param1)}\"";
            if (!string.IsNullOrEmpty(param2)) args += $" --param2 \"{EscapeArg(param2)}\"";

            var startInfo = new ProcessStartInfo
            {
                FileName = pythonExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? "cmd.exe" : pythonExe,
                Arguments = pythonExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? $"/c \"\"{pythonExe}\" {args}\"" : args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(bridgeScript) ?? AppDomain.CurrentDomain.BaseDirectory
            };

            // Inject PythonEngine path into PYTHONPATH
            string pythonEnginePath = ProjectPaths.Python.EngineDir;
            if (Directory.Exists(pythonEnginePath))
            {
                string existingPath = Environment.GetEnvironmentVariable("PYTHONPATH") ?? "";
                startInfo.EnvironmentVariables["PYTHONPATH"] = $"{pythonEnginePath};{existingPath}";
            }

            // Ensure stable PROJ & GDAL data paths overriding any conflicting system software (e.g. PostGIS)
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

            var result = new PipelineResult();

            return await Task.Run(() =>
            {
                try
                {
                    using var proc = new Process { StartInfo = startInfo };
                    proc.OutputDataReceived += (s, e) =>
                    {
                        if (string.IsNullOrWhiteSpace(e.Data)) return;

                        if (e.Data.StartsWith("PROGRESS:"))
                        {
                            var parts = e.Data.Split(':', 3);
                            if (parts.Length >= 2 && int.TryParse(parts[1], out int pct))
                            {
                                string msg = parts.Length > 2 ? parts[2] : "";
                                onProgress?.Invoke(pct, msg);
                            }
                        }
                        else if (e.Data.StartsWith("RESULT:"))
                        {
                            string json = e.Data.Substring(7);
                            try
                            {
                                using var doc = JsonDocument.Parse(json);
                                var root = doc.RootElement;
                                result.Success = root.GetProperty("status").GetString() == "ok";
                                if (root.TryGetProperty("error", out var err))
                                    result.ErrorMessage = err.GetString();
                                if (root.TryGetProperty("data", out var data))
                                {
                                    result.OutputData = data.ToString();
                                    if (data.ValueKind == JsonValueKind.Object)
                                    {
                                        if (data.TryGetProperty("output_file", out var ofProp))
                                            result.OutputFilePath = ofProp.GetString();
                                        else if (data.TryGetProperty("output_geotiff", out var ogProp))
                                            result.OutputFilePath = ogProp.GetString();
                                    }
                                }
                            }
                            catch
                            {
                                result.OutputData = json;
                            }
                        }
                    };

                    proc.ErrorDataReceived += (s, e) =>
                    {
                        if (!string.IsNullOrWhiteSpace(e.Data))
                        {
                            result.StandardError += e.Data + "\n";
                        }
                    };

                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    using var reg = cancellationToken.Register(() =>
                    {
                        try
                        {
                            if (!proc.HasExited)
                                proc.Kill(entireProcessTree: true);
                        }
                        catch { }
                    });

                    proc.WaitForExit();

                    if (cancellationToken.IsCancellationRequested)
                    {
                        result.Success = false;
                        result.ErrorMessage = "Operation cancelled by user.";
                        return result;
                    }

                    if (proc.ExitCode != 0 && string.IsNullOrEmpty(result.ErrorMessage))
                    {
                        result.Success = false;
                        result.ErrorMessage = string.IsNullOrEmpty(result.StandardError)
                            ? $"Process exited with code {proc.ExitCode}"
                            : result.StandardError;
                    }

                    return result;
                }
                catch (Exception ex)
                {
                    return new PipelineResult { Success = false, ErrorMessage = ex.Message };
                }
            });
        }

        /// <summary>
        /// Generates full-resolution 3D Shaded Relief GeoTIFF using Python GDAL engine.
        /// </summary>
        public static async Task<PipelineResult> GenerateElevationReliefAsync(
            string demPath,
            string presetKey = "GLOBAL_MAPPER_ATLAS",
            Action<int, string>? onProgress = null)
        {
            return await ExecuteTaskAsync(
                task: "elevation_relief",
                inputFile: demPath,
                param1: presetKey,
                onProgress: onProgress);
        }

        /// <summary>
        /// Evaluates Artificial Recharge Rules and Annexure-1 output representations
        /// (Point, Line + spaced Point, Polygon 1-5 Ha + Point) from input GIS layers.
        /// </summary>
        public static async Task<PipelineResult> RecommendRechargeFromLayersAsync(
            GeoStudio.Hydrology.Models.LayerRecommendationRequest request,
            Action<int, string>? onProgress = null,
            CancellationToken cancellationToken = default)
        {
            var payload = JsonSerializer.Serialize(new
            {
                dem_path = request.DemPath,
                slope_path = request.SlopePath,
                streams_path = request.StreamsPath,
                catchment_path = request.CatchmentPath,
                lulc_path = request.LulcPath,
                rocky_strata_path = request.RockyStrataPath,
                existing_structures_path = request.ExistingStructuresPath,
                khasara_path = request.KhasaraPath,
                aquifer_path = request.AquiferPath,
                canals_path = request.CanalsPath,
                filled_dem_path = request.FilledDemPath,
                activity_filter = request.ActivityFilter,
                is_uav_project = request.IsUavProject
            });

            string primaryInput = !string.IsNullOrEmpty(request.DemPath)
                ? request.DemPath
                : (!string.IsNullOrEmpty(request.StreamsPath) ? request.StreamsPath : request.LulcPath);

            return await ExecuteTaskAsync(
                task: "recommend_recharge",
                inputFile: primaryInput,
                outputFile: string.IsNullOrWhiteSpace(request.OutputGeoJsonPath) ? null : request.OutputGeoJsonPath,
                param1: payload,
                onProgress: onProgress,
                cancellationToken: cancellationToken);
        }
    }

    public class PipelineResult
    {
        public bool Success { get; set; } = true;
        public string? OutputData { get; set; }
        public string? OutputFilePath { get; set; }
        public string? ErrorMessage { get; set; }
        public string StandardError { get; set; } = "";
    }
}
