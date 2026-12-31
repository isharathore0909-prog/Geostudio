using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using GeoStudio.Models;
using GeoStudio.Python;
using GeoStudio.Services;

namespace GeoStudio.UI.Services
{
    public class PluginManagerService
    {
        private static PluginManagerService? _instance;
        public static PluginManagerService Instance => _instance ??= new PluginManagerService();

        private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromMinutes(3) };
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        public ObservableCollection<PluginManifest> AvailablePlugins { get; } = new();
        public event Action<PluginManifest>? PluginStatusChanged;
        public string? LastError { get; private set; }

        private readonly string _baseDir;
        private readonly string _userDataDir;
        private readonly string _pluginsDirectory;
        private readonly string _repoDirectory;
        private readonly string _catalogFile;
        private readonly string _configFile;
        private readonly HashSet<string> _activePluginIds = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, PluginManifest> _catalogPlugins = new(StringComparer.OrdinalIgnoreCase);

        private PluginManagerService()
        {
            _baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GeoStudio");
            _pluginsDirectory = Path.Combine(_userDataDir, "Plugins");
            Directory.CreateDirectory(_pluginsDirectory);

            _repoDirectory = ResolveDirectory("PluginRepo", createIfMissing: false);
            _catalogFile = ResolveFile(Path.Combine("Config", "plugin_catalog.json"));
            _configFile = Path.Combine(_userDataDir, "Config", "installed_plugins.json");

            MigrateLegacyPluginStateIfNeeded();
            LoadConfiguration();
            DiscoverPlugins();
        }

        private void MigrateLegacyPluginStateIfNeeded()
        {
            try
            {
                if (!File.Exists(_configFile))
                {
                    string legacyConfig = ResolveFile(Path.Combine("Config", "installed_plugins.json"));
                    if (File.Exists(legacyConfig))
                    {
                        string? configDir = Path.GetDirectoryName(_configFile);
                        if (!string.IsNullOrEmpty(configDir)) Directory.CreateDirectory(configDir);
                        File.Copy(legacyConfig, _configFile, overwrite: false);
                    }
                }

                string[] legacyPluginDirs =
                {
                    Path.Combine(_baseDir, "Plugins"),
                    Path.GetFullPath(Path.Combine(_baseDir, "..", "..", "..", "Plugins"))
                };

                foreach (string legacyRoot in legacyPluginDirs.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!Directory.Exists(legacyRoot)) continue;
                    foreach (string dir in Directory.GetDirectories(legacyRoot))
                    {
                        string manifestPath = Path.Combine(dir, "plugin.json");
                        if (!File.Exists(manifestPath)) continue;

                        string folderName = Path.GetFileName(dir);
                        string destDir = Path.Combine(_pluginsDirectory, folderName);
                        if (!Directory.Exists(destDir))
                        {
                            CopyDirectory(dir, destDir);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[PluginManagerService] Legacy migration warning: {ex.Message}");
            }
        }

        private static void CopyDirectory(string sourceDir, string destinationDir)
        {
            Directory.CreateDirectory(destinationDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
            }
            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                CopyDirectory(subDir, Path.Combine(destinationDir, Path.GetFileName(subDir)));
            }
        }

        private string ResolveDirectory(string relativeName, bool createIfMissing)
        {
            string primary = Path.Combine(_baseDir, relativeName);
            if (Directory.Exists(primary)) return primary;

            string devFallback = Path.GetFullPath(Path.Combine(_baseDir, "..", "..", "..", relativeName));
            if (Directory.Exists(devFallback)) return devFallback;

            if (createIfMissing) Directory.CreateDirectory(primary);
            return primary;
        }

        private string ResolveFile(string relativePath)
        {
            string primary = Path.Combine(_baseDir, relativePath);
            if (File.Exists(primary)) return primary;

            string devFallback = Path.GetFullPath(Path.Combine(_baseDir, "..", "..", "..", relativePath));
            if (File.Exists(devFallback)) return devFallback;

            return primary;
        }

        private void LoadConfiguration()
        {
            _activePluginIds.Clear();
            if (!File.Exists(_configFile)) return;

            try
            {
                string json = File.ReadAllText(_configFile);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("active_plugins", out var activeArr) && activeArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var elem in activeArr.EnumerateArray())
                    {
                        string? id = elem.GetString();
                        if (!string.IsNullOrEmpty(id)) _activePluginIds.Add(id);
                    }
                }
            }
            catch { }
        }

        private void SaveConfiguration()
        {
            try
            {
                string? dir = Path.GetDirectoryName(_configFile);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                var data = new
                {
                    active_plugins = new List<string>(_activePluginIds),
                    last_updated = DateTime.UtcNow.ToString("o")
                };
                string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
                string tempFile = _configFile + ".tmp";
                File.WriteAllText(tempFile, json);
                File.Move(tempFile, _configFile, overwrite: true);
            }
            catch (Exception ex)
            {
                LastError = $"Failed to save plugin configuration: {ex.Message}";
                Debug.WriteLine($"[PluginManagerService] SaveConfiguration failed: {ex}");
            }
        }

        private void LoadCatalog()
        {
            _catalogPlugins.Clear();
            if (!File.Exists(_catalogFile)) return;

            try
            {
                string json = File.ReadAllText(_catalogFile);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("plugins", out var pluginsArr) && pluginsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var elem in pluginsArr.EnumerateArray())
                    {
                        var manifest = JsonSerializer.Deserialize<PluginManifest>(elem.GetRawText(), JsonOptions);
                        if (manifest != null && !string.IsNullOrWhiteSpace(manifest.Id))
                        {
                            manifest.IsInCatalog = true;
                            manifest.IsBuiltIn = false;
                            _catalogPlugins[manifest.Id] = manifest;
                        }
                    }
                }
            }
            catch { }
        }

        public void DiscoverPlugins()
        {
            AvailablePlugins.Clear();
            LoadCatalog();

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Discover physically installed plugins on disk in Plugins/<id>/
            if (Directory.Exists(_pluginsDirectory))
            {
                foreach (string dir in Directory.GetDirectories(_pluginsDirectory))
                {
                    string manifestPath = Path.Combine(dir, "plugin.json");
                    if (!File.Exists(manifestPath)) continue;

                    try
                    {
                        string json = File.ReadAllText(manifestPath);
                        var manifest = JsonSerializer.Deserialize<PluginManifest>(json, JsonOptions);
                        if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id)) continue;

                        manifest.InstallPath = dir;
                        manifest.IsBuiltIn = false;
                        if (_catalogPlugins.TryGetValue(manifest.Id, out var cat))
                        {
                            manifest.IsInCatalog = true;
                            if (string.IsNullOrWhiteSpace(manifest.PackagePath)) manifest.PackagePath = cat.PackagePath;
                            if (string.IsNullOrWhiteSpace(manifest.DownloadUrl)) manifest.DownloadUrl = cat.DownloadUrl;
                            if (string.IsNullOrWhiteSpace(manifest.Sha256)) manifest.Sha256 = cat.Sha256;
                            if (manifest.Tasks.Count == 0 && cat.Tasks.Count > 0) manifest.Tasks = new List<string>(cat.Tasks);
                        }

                        manifest.Status = _activePluginIds.Contains(manifest.Id)
                            ? PluginStatus.Installed
                            : PluginStatus.Disabled;

                        AvailablePlugins.Add(manifest);
                        seenIds.Add(manifest.Id);
                    }
                    catch { }
                }
            }

            // 2. Add uninstalled catalog plugins (available to download/install, not on disk)
            foreach (var cat in _catalogPlugins.Values)
            {
                if (seenIds.Contains(cat.Id)) continue;

                cat.InstallPath = null;
                cat.Status = PluginStatus.NotInstalled;
                AvailablePlugins.Add(cat);
            }
        }

        public PluginManifest? GetPlugin(string pluginId)
        {
            return AvailablePlugins.FirstOrDefault(p => p.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase));
        }

        public bool IsPluginActive(string pluginId) => _activePluginIds.Contains(pluginId);

        public async Task<bool> TogglePluginAsync(PluginManifest plugin)
        {
            if (plugin.IsInstalled)
            {
                return await UninstallPluginAsync(plugin);
            }
            return await InstallPluginAsync(plugin);
        }

        public async Task<bool> SetPluginEnabledAsync(PluginManifest plugin, bool enabled)
        {
            if (!plugin.IsInstalledOnDisk) return false;

            if (enabled)
            {
                _activePluginIds.Add(plugin.Id);
                plugin.Status = PluginStatus.Installed;
            }
            else
            {
                _activePluginIds.Remove(plugin.Id);
                plugin.Status = PluginStatus.Disabled;
            }

            SaveConfiguration();
            PluginStatusChanged?.Invoke(plugin);
            await Task.CompletedTask;
            return true;
        }

        public async Task<bool> InstallPluginAsync(PluginManifest plugin)
        {
            LastError = null;
            plugin.Status = PluginStatus.Installing;
            plugin.StatusMessage = "Resolving package...";

            string? tempDownloadPath = null;
            try
            {
                string? packageFile = await ResolveOrDownloadPackageAsync(plugin, msg => plugin.StatusMessage = msg);
                if (string.IsNullOrEmpty(packageFile) || !File.Exists(packageFile))
                {
                    LastError = $"Plugin package not found for '{plugin.Id}'.";
                    plugin.StatusMessage = string.Empty;
                    plugin.Status = PluginStatus.NotInstalled;
                    return false;
                }

                if (!string.IsNullOrEmpty(plugin.DownloadUrl) &&
                    (plugin.DownloadUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                     plugin.DownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                {
                    tempDownloadPath = packageFile;
                }

                if (!string.IsNullOrWhiteSpace(plugin.Sha256) && !VerifySha256(packageFile, plugin.Sha256))
                {
                    LastError = $"Package checksum verification failed for '{plugin.Name}'.";
                    plugin.StatusMessage = string.Empty;
                    plugin.Status = PluginStatus.NotInstalled;
                    return false;
                }

                plugin.StatusMessage = "Extracting files...";
                var (ok, message, extractedManifest) = await Task.Run(() => ExtractPackageToPluginsDir(packageFile, plugin.Id));
                if (!ok || extractedManifest == null)
                {
                    LastError = message;
                    plugin.StatusMessage = string.Empty;
                    plugin.Status = PluginStatus.NotInstalled;
                    return false;
                }

                var (engineOk, engineErr) = await EnsureRequiredEnginePacksForPluginAsync(extractedManifest, msg => plugin.StatusMessage = msg);
                if (!engineOk)
                {
                    TryDeleteDirectory(extractedManifest.InstallPath);
                    LastError = engineErr;
                    plugin.InstallPath = null;
                    plugin.StatusMessage = string.Empty;
                    plugin.Status = PluginStatus.NotInstalled;
                    return false;
                }

                if (plugin.Dependencies.Count > 0 &&
                    plugin.EngineType.Contains("Python", StringComparison.OrdinalIgnoreCase))
                {
                    plugin.StatusMessage = "Checking Python deps...";
                    var (depsOk, depsErr) = await EnsurePythonDependenciesAsync(plugin.Dependencies, msg => plugin.StatusMessage = msg);
                    if (!depsOk)
                    {
                        // Roll back physical files if dependency installation failed
                        TryDeleteDirectory(extractedManifest.InstallPath);
                        LastError = depsErr;
                        plugin.InstallPath = null;
                        plugin.StatusMessage = string.Empty;
                        plugin.Status = PluginStatus.NotInstalled;
                        return false;
                    }
                }

                plugin.InstallPath = extractedManifest.InstallPath;
                plugin.IsBuiltIn = false;
                _activePluginIds.Add(plugin.Id);
                SaveConfiguration();

                plugin.StatusMessage = string.Empty;
                plugin.Status = PluginStatus.Installed;
                PluginStatusChanged?.Invoke(plugin);
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                plugin.StatusMessage = string.Empty;
                plugin.Status = PluginStatus.NotInstalled;
                return false;
            }
            finally
            {
                if (!string.IsNullOrEmpty(tempDownloadPath) && File.Exists(tempDownloadPath))
                {
                    try { File.Delete(tempDownloadPath); } catch { }
                }
            }
        }

        public async Task<bool> UninstallPluginAsync(PluginManifest plugin)
        {
            LastError = null;
            plugin.Status = PluginStatus.Installing;
            plugin.StatusMessage = "Uninstalling...";

            await Task.Run(() =>
            {
                _activePluginIds.Remove(plugin.Id);
                SaveConfiguration();

                string targetDir = !string.IsNullOrEmpty(plugin.InstallPath)
                    ? plugin.InstallPath
                    : Path.Combine(_pluginsDirectory, plugin.Id);

                TryDeleteDirectory(targetDir);
            });

            plugin.InstallPath = null;
            plugin.StatusMessage = string.Empty;
            plugin.Status = PluginStatus.NotInstalled;
            PluginStatusChanged?.Invoke(plugin);

            if (!plugin.IsInCatalog)
            {
                AvailablePlugins.Remove(plugin);
            }

            return true;
        }

        /// <summary>
        /// Physically installs an external plugin from a .zip or .geoplugin archive.
        /// Extracts to Plugins folder, validates plugin.json, installs Python deps if needed, and activates it.
        /// </summary>
        public async Task<(bool Success, string Message, PluginManifest? Plugin)> InstallFromZipAsync(string zipFilePath)
        {
            if (!File.Exists(zipFilePath))
            {
                return (false, "Plugin package file not found.", null);
            }

            var (ok, message, manifest) = await Task.Run(() => ExtractPackageToPluginsDir(zipFilePath, expectedId: null));
            if (!ok || manifest == null)
            {
                return (false, message, null);
            }

            var (engineOk, engineErr) = await EnsureRequiredEnginePacksForPluginAsync(manifest, null);
            if (!engineOk)
            {
                TryDeleteDirectory(manifest.InstallPath);
                return (false, $"Extracted plugin, but engine pack installation failed: {engineErr}", null);
            }

            if (manifest.Dependencies.Count > 0 &&
                manifest.EngineType.Contains("Python", StringComparison.OrdinalIgnoreCase))
            {
                var (depsOk, depsErr) = await EnsurePythonDependenciesAsync(manifest.Dependencies, null);
                if (!depsOk)
                {
                    TryDeleteDirectory(manifest.InstallPath);
                    return (false, $"Extracted plugin, but dependency installation failed: {depsErr}", null);
                }
            }

            manifest.IsInCatalog = _catalogPlugins.ContainsKey(manifest.Id);
            manifest.IsBuiltIn = false;
            manifest.Status = PluginStatus.Installed;

            _activePluginIds.Add(manifest.Id);
            SaveConfiguration();

            var existing = AvailablePlugins.FirstOrDefault(p => p.Id.Equals(manifest.Id, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                AvailablePlugins.Remove(existing);
            }
            AvailablePlugins.Add(manifest);

            PluginStatusChanged?.Invoke(manifest);
            return (true, $"Successfully installed '{manifest.Name}' (v{manifest.Version})!", manifest);
        }

        private async Task<string?> ResolveOrDownloadPackageAsync(PluginManifest plugin, Action<string>? reportStatus)
        {
            if (!string.IsNullOrWhiteSpace(plugin.DownloadUrl) &&
                (plugin.DownloadUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 plugin.DownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                reportStatus?.Invoke("Downloading...");
                string tempPath = Path.Combine(Path.GetTempPath(), $"{plugin.Id}_{Guid.NewGuid():N}.geoplugin");
                using var response = await SharedHttpClient.GetAsync(plugin.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                await using var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await response.Content.CopyToAsync(fs);
                return tempPath;
            }

            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(plugin.PackagePath))
            {
                candidates.Add(Path.IsPathRooted(plugin.PackagePath)
                    ? plugin.PackagePath
                    : Path.Combine(_baseDir, plugin.PackagePath));
                candidates.Add(Path.GetFullPath(Path.Combine(_baseDir, "..", "..", "..", plugin.PackagePath)));
            }
            candidates.Add(Path.Combine(_repoDirectory, $"{plugin.Id}.geoplugin"));
            candidates.Add(Path.Combine(_repoDirectory, $"{plugin.Id}.zip"));

            return candidates.FirstOrDefault(File.Exists);
        }

        private (bool Success, string Message, PluginManifest? Manifest) ExtractPackageToPluginsDir(string zipFilePath, string? expectedId)
        {
            try
            {
                using var archive = ZipFile.OpenRead(zipFilePath);
                var manifestEntry = archive.Entries.FirstOrDefault(e =>
                    e.Name.Equals("plugin.json", StringComparison.OrdinalIgnoreCase));

                if (manifestEntry == null)
                {
                    return (false, "Invalid plugin package: missing 'plugin.json' manifest.", null);
                }

                PluginManifest? manifest;
                using (var stream = manifestEntry.Open())
                using (var reader = new StreamReader(stream))
                {
                    manifest = JsonSerializer.Deserialize<PluginManifest>(reader.ReadToEnd(), JsonOptions);
                }

                if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id))
                {
                    return (false, "Failed to parse plugin.json manifest or missing plugin 'id'.", null);
                }

                string targetId = string.IsNullOrWhiteSpace(expectedId) ? manifest.Id : expectedId;
                string targetDir = Path.GetFullPath(Path.Combine(_pluginsDirectory, targetId));
                TryDeleteDirectory(targetDir);
                Directory.CreateDirectory(targetDir);

                string entryFullName = manifestEntry.FullName;
                string prefix = string.Empty;
                int lastSlash = entryFullName.LastIndexOfAny(new[] { '/', '\\' });
                if (lastSlash >= 0)
                {
                    prefix = entryFullName.Substring(0, lastSlash + 1);
                }

                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;

                    string relativePath = entry.FullName;
                    if (!string.IsNullOrEmpty(prefix) && relativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        relativePath = relativePath.Substring(prefix.Length);
                    }

                    string destinationPath = Path.GetFullPath(Path.Combine(targetDir, relativePath));
                    if (!destinationPath.StartsWith(targetDir, StringComparison.OrdinalIgnoreCase))
                    {
                        continue; // Prevent Zip Slip
                    }

                    string? fileDir = Path.GetDirectoryName(destinationPath);
                    if (!string.IsNullOrEmpty(fileDir) && !Directory.Exists(fileDir))
                    {
                        Directory.CreateDirectory(fileDir);
                    }

                    entry.ExtractToFile(destinationPath, overwrite: true);
                }

                manifest.InstallPath = targetDir;
                return (true, "Extracted successfully.", manifest);
            }
            catch (Exception ex)
            {
                return (false, $"Error extracting plugin package: {ex.Message}", null);
            }
        }

        private static async Task<(bool Success, string Error)> EnsureRequiredEnginePacksForPluginAsync(
            PluginManifest plugin,
            Action<string>? reportStatus)
        {
            var packs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (plugin.EngineType.Contains("Python", StringComparison.OrdinalIgnoreCase))
                packs.Add("core");

            foreach (string task in plugin.Tasks)
            {
                foreach (string pack in EnginePackageManager.GetRequiredPacksForTask(task))
                    packs.Add(pack);

                if (string.Equals(task, "watershed", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(task, "hydrology", StringComparison.OrdinalIgnoreCase))
                {
                    packs.Add("hydrology");
                }
            }

            if (packs.Count == 0 || !string.IsNullOrEmpty(PythonPipelineService.GetCustomPythonExecutable()))
                packs.Remove("core");

            foreach (string packId in packs)
            {
                try
                {
                    bool ok = EnginePackageManager.CheckInstalledPack(packId) &&
                              await EnginePackageManager.VerifyPackIntegrityAsync(packId).ConfigureAwait(false);
                    if (ok) continue;

                    reportStatus?.Invoke($"Installing {packId} engine pack...");
                    var progress = new Progress<(int Percent, string Message)>(p =>
                        reportStatus?.Invoke($"{packId}: {p.Message}"));
                    await EnginePackageManager.InstallPackAsync(packId, progress).ConfigureAwait(false);
                    PythonPipelineService.ClearCachedPythonExecutable();
                }
                catch (Exception ex)
                {
                    return (false, $"Failed to install '{packId}' engine pack: {ex.Message}");
                }
            }

            return (true, string.Empty);
        }

        private static async Task<(bool Success, string Error)> EnsurePythonDependenciesAsync(List<string> dependencies, Action<string>? reportStatus)
        {
            string pythonExe = PythonPipelineService.ResolvePythonExecutable();
            var missing = new List<string>();

            foreach (string dep in dependencies.Where(d => !string.IsNullOrWhiteSpace(d)))
            {
                // Map common pip names to importable Python modules for fast offline verification
                string importName = dep.Trim().ToLowerInvariant() switch
                {
                    "gdal" => "osgeo.gdal",
                    "scikit-learn" => "sklearn",
                    "pillow" => "PIL",
                    _ => dep.Trim().Replace('-', '_')
                };

                var (checkExit, _, _) = await RunProcessAsync(pythonExe, $"-c \"import {importName}\"");
                if (checkExit != 0)
                {
                    missing.Add(dep.Trim());
                }
            }

            if (missing.Count == 0)
            {
                return (true, string.Empty);
            }

            reportStatus?.Invoke($"Installing {string.Join(", ", missing)}...");
            string args = $"-m pip install --no-input --disable-pip-version-check {string.Join(" ", missing)}";
            var (exitCode, _, stderr) = await RunProcessAsync(pythonExe, args, timeoutSeconds: 90);
            if (exitCode != 0)
            {
                return (false, $"pip install failed for [{string.Join(", ", missing)}]: {stderr.Trim()}");
            }

            return (true, string.Empty);
        }

        private static async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(string fileName, string arguments, int timeoutSeconds = 30)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = new Process { StartInfo = psi };
            proc.Start();

            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync();

            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (-1, string.Empty, $"Command timed out after {timeoutSeconds}s: {fileName} {arguments}");
            }

            await Task.WhenAll(stdoutTask, stderrTask);
            return (proc.ExitCode, stdoutTask.Result, stderrTask.Result);
        }

        private static bool VerifySha256(string filePath, string expectedHash)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(filePath);
            byte[] hash = sha.ComputeHash(stream);
            string actual = BitConverter.ToString(hash).Replace("-", string.Empty);
            return actual.Equals(expectedHash.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static void TryDeleteDirectory(string? path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch { }
        }
    }
}
