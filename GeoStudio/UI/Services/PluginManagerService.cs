using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GeoStudio.Models;

namespace GeoStudio.UI.Services
{
    public class PluginManagerService
    {
        private static PluginManagerService? _instance;
        public static PluginManagerService Instance => _instance ??= new PluginManagerService();

        public ObservableCollection<PluginManifest> AvailablePlugins { get; } = new();
        public event Action<PluginManifest>? PluginStatusChanged;

        private static readonly HashSet<string> BuiltInCatalogIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "geostudio.hydrology_recharge",
            "geostudio.landsat_lst",
            "geostudio.lulc_intelligence",
            "geostudio.mapping3d",
            "geostudio.routing_network",
            "geostudio.satellite_offline"
        };

        private readonly string _pluginsDirectory;
        private readonly string _configFile;
        private readonly HashSet<string> _activePluginIds = new(StringComparer.OrdinalIgnoreCase);

        private PluginManagerService()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _pluginsDirectory = Path.Combine(baseDir, "Plugins");
            _configFile = Path.Combine(baseDir, "Config", "installed_plugins.json");

            // Ensure directories exist
            if (!Directory.Exists(_pluginsDirectory))
            {
                // Also check project-relative path if running in debug
                string altPath = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "Plugins"));
                if (Directory.Exists(altPath)) _pluginsDirectory = altPath;
                else Directory.CreateDirectory(_pluginsDirectory);
            }

            if (!File.Exists(_configFile))
            {
                string altConfig = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "Config", "installed_plugins.json"));
                if (File.Exists(altConfig)) _configFile = altConfig;
            }

            LoadConfiguration();
            DiscoverPlugins();
        }

        private void LoadConfiguration()
        {
            _activePluginIds.Clear();
            if (File.Exists(_configFile))
            {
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
                File.WriteAllText(_configFile, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        public void DiscoverPlugins()
        {
            AvailablePlugins.Clear();
            if (!Directory.Exists(_pluginsDirectory)) return;

            foreach (string dir in Directory.GetDirectories(_pluginsDirectory))
            {
                string manifestPath = Path.Combine(dir, "plugin.json");
                if (File.Exists(manifestPath))
                {
                    try
                    {
                        string json = File.ReadAllText(manifestPath);
                        var manifest = JsonSerializer.Deserialize<PluginManifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (manifest != null && !string.IsNullOrEmpty(manifest.Id))
                        {
                            manifest.InstallPath = dir;
                            manifest.IsBuiltIn = BuiltInCatalogIds.Contains(manifest.Id);
                            manifest.Status = _activePluginIds.Contains(manifest.Id) ? PluginStatus.Installed : PluginStatus.NotInstalled;
                            AvailablePlugins.Add(manifest);
                        }
                    }
                    catch { }
                }
            }
        }

        public PluginManifest? GetPlugin(string pluginId)
        {
            return AvailablePlugins.FirstOrDefault(p => p.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase));
        }

        public bool IsPluginActive(string pluginId) => _activePluginIds.Contains(pluginId);

        public async Task<bool> TogglePluginAsync(PluginManifest plugin)
        {
            if (plugin.Status == PluginStatus.Installed)
            {
                return await UninstallPluginAsync(plugin);
            }
            else
            {
                return await InstallPluginAsync(plugin);
            }
        }

        public async Task<bool> InstallPluginAsync(PluginManifest plugin)
        {
            plugin.Status = PluginStatus.Installing;
            await Task.Delay(250);

            _activePluginIds.Add(plugin.Id);
            SaveConfiguration();

            plugin.Status = PluginStatus.Installed;
            PluginStatusChanged?.Invoke(plugin);
            return true;
        }

        public async Task<bool> UninstallPluginAsync(PluginManifest plugin)
        {
            plugin.Status = PluginStatus.Installing;
            await Task.Delay(200);

            _activePluginIds.Remove(plugin.Id);
            SaveConfiguration();

            plugin.Status = PluginStatus.NotInstalled;

            // If this is a user-installed external plugin package, physically delete its folder on uninstall
            if (!plugin.IsBuiltIn && !string.IsNullOrEmpty(plugin.InstallPath) && Directory.Exists(plugin.InstallPath))
            {
                try
                {
                    Directory.Delete(plugin.InstallPath, recursive: true);
                    AvailablePlugins.Remove(plugin);
                }
                catch { }
            }

            PluginStatusChanged?.Invoke(plugin);
            return true;
        }

        /// <summary>
        /// Physically installs an external plugin from a .zip or .geoplugin archive.
        /// Extracts to Plugins folder, validates plugin.json, and registers the plugin.
        /// </summary>
        public async Task<(bool Success, string Message, PluginManifest? Plugin)> InstallFromZipAsync(string zipFilePath)
        {
            if (!File.Exists(zipFilePath))
            {
                return (false, "Plugin package file not found.", null);
            }

            return await Task.Run<(bool Success, string Message, PluginManifest? Plugin)>(() =>
            {
                try
                {
                    using var archive = ZipFile.OpenRead(zipFilePath);
                    
                    // Look for plugin.json in the archive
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
                        string json = reader.ReadToEnd();
                        manifest = JsonSerializer.Deserialize<PluginManifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    }

                    if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id))
                    {
                        return (false, "Failed to parse plugin.json manifest or missing plugin 'id'.", null);
                    }

                    string targetDir = Path.Combine(_pluginsDirectory, manifest.Id);
                    if (Directory.Exists(targetDir))
                    {
                        try { Directory.Delete(targetDir, true); } catch { }
                    }
                    Directory.CreateDirectory(targetDir);

                    // Determine prefix if plugin files are inside a root folder inside the zip
                    string entryFullName = manifestEntry.FullName;
                    string prefix = "";
                    int lastSlash = entryFullName.LastIndexOfAny(new[] { '/', '\\' });
                    if (lastSlash >= 0)
                    {
                        prefix = entryFullName.Substring(0, lastSlash + 1);
                    }

                    foreach (var entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue; // skip directories

                        string relativePath = entry.FullName;
                        if (!string.IsNullOrEmpty(prefix) && relativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            relativePath = relativePath.Substring(prefix.Length);
                        }

                        string destinationPath = Path.GetFullPath(Path.Combine(targetDir, relativePath));
                        if (!destinationPath.StartsWith(targetDir, StringComparison.OrdinalIgnoreCase))
                        {
                            continue; // Prevent Zip Slip vulnerability
                        }

                        string? fileDir = Path.GetDirectoryName(destinationPath);
                        if (!string.IsNullOrEmpty(fileDir) && !Directory.Exists(fileDir))
                        {
                            Directory.CreateDirectory(fileDir);
                        }

                        entry.ExtractToFile(destinationPath, overwrite: true);
                    }

                    manifest.InstallPath = targetDir;
                    manifest.IsBuiltIn = BuiltInCatalogIds.Contains(manifest.Id);
                    manifest.Status = PluginStatus.Installed;

                    _activePluginIds.Add(manifest.Id);
                    SaveConfiguration();

                    // Refresh in-memory list
                    var existing = AvailablePlugins.FirstOrDefault(p => p.Id.Equals(manifest.Id, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                    {
                        AvailablePlugins.Remove(existing);
                    }
                    AvailablePlugins.Add(manifest);

                    PluginStatusChanged?.Invoke(manifest);

                    return (true, $"Successfully installed '{manifest.Name}' (v{manifest.Version})!", manifest);
                }
                catch (Exception ex)
                {
                    return (false, $"Error extracting plugin package: {ex.Message}", null);
                }
            });
        }
    }
}
