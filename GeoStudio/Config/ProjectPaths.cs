using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace GeoStudio.Config
{
    /// <summary>
    /// Centralized global configuration for all project paths, virtual hosts, external tool executables, and URLs.
    /// Reads from Config/paths.json with built-in defaults as fallback.
    /// </summary>
    public static class ProjectPaths
    {
        private static readonly Lazy<PathsConfig> _config = new(LoadConfig);

        private static PathsConfig Config => _config.Value;

        public static string BaseDir => AppDomain.CurrentDomain.BaseDirectory;

        public static class Hosts
        {
            public static string MapEngine => Config.Hosts.MapEngine;
            public static string Cache => Config.Hosts.Cache;
            public static string Tiles => Config.Hosts.Tiles;
            public static string Viewer3D => Config.Hosts.Viewer3D;
            public static string LocalServerIp => Config.Hosts.LocalServerIp;
        }

        public static class Urls
        {
            public static string MapEngineIndex => Config.Urls.MapEngineIndex;
            public static string MapEngineViewer => Config.Urls.MapEngineViewer;
            public static string MapEngineLayoutViewer => Config.Urls.MapEngineLayoutViewer;
            public static string Viewer3DIndex => Config.Urls.Viewer3DIndex;
            public static string CacheBase => Config.Urls.CacheBase;
            public static string TilesBase => Config.Urls.TilesBase;
            public static string OsrmRoutingBase => Config.Urls.OsrmRoutingBase;
            public static string NominatimSearchBase => Config.Urls.NominatimSearchBase;

            public static string CacheResource(string fileName) =>
                $"{CacheBase.TrimEnd('/')}/{fileName.TrimStart('/')}";

            public static string Viewer3DServerBase(int port) =>
                $"http://{Hosts.LocalServerIp}:{port}";

            public static string Viewer3DServerPrefix(int port) =>
                $"http://{Hosts.LocalServerIp}:{port}/";

            public static string OsrmDrivingRoute(double startLng, double startLat, double endLng, double endLat) =>
                string.Create(CultureInfo.InvariantCulture,
                    $"{OsrmRoutingBase.TrimEnd('/')}/{startLng:F6},{startLat:F6};{endLng:F6},{endLat:F6}?overview=full&geometries=geojson");

            public static string NominatimSearch(string query, int limit = 8) =>
                $"{NominatimSearchBase}?q={Uri.EscapeDataString(query)}&format=json&limit={limit}";
        }

        public static class Qgis
        {
            public static IReadOnlyList<string> Roots => Config.Qgis.Roots;
            public static string DefaultRoot => Config.Qgis.DefaultRoot;
            public static string DefaultPythonBat => Path.Combine(DefaultRoot, Config.Qgis.PythonBatRelative);
            public static string DefaultShareProj => Path.Combine(DefaultRoot, Config.Qgis.ShareProjRelative);
            public static string DefaultShareGdal => Path.Combine(DefaultRoot, Config.Qgis.ShareGdalRelative);

            public static IEnumerable<string> GetPdalCandidates()
            {
                foreach (var root in Roots)
                    yield return Path.Combine(root, Config.Qgis.PdalExeRelative);
            }

            public static IEnumerable<string> GetLasZipCandidates()
            {
                foreach (var root in Roots)
                    yield return Path.Combine(root, Config.Qgis.LasZipDllRelative);
            }
        }

        public static class ExternalTools
        {
            public static string GlobalMapperExe => Config.ExternalTools.GlobalMapperExe;
        }

        public static class Python
        {
            public static string LocalVenvExe => Path.Combine(BaseDir, Config.Python.LocalVenvRelative);
            public static string DuplicacyVenvExe => Config.Python.DuplicacyVenvExe;
            public static string DuplicacyAppDir => Config.Python.DuplicacyAppDir;
            public static string FallbackEngineDir => Config.Python.FallbackEngineDir;
            public static string EngineDir => Path.Combine(BaseDir, Config.Directories.PythonEngineRelative);
            public static string LazStreamChunkScript => Path.Combine(BaseDir, Config.Python.LazStreamChunkScriptRelative);

            public static IEnumerable<string> GetBridgeScriptCandidates()
            {
                string cwd = Directory.GetCurrentDirectory();
                foreach (var rel in Config.Python.BridgeScriptRelatives)
                {
                    yield return Path.Combine(BaseDir, rel);
                    yield return Path.Combine(cwd, rel);
                }
            }
        }

        public static class Directories
        {
            public static string UserDataRoot => Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GeoStudio");
            public static string Viewer3D => Path.Combine(BaseDir, Config.Directories.Viewer3DRelative);
            public static string Cache => Path.Combine(BaseDir, Config.Directories.CacheRelative);
            public static string Plugins => Path.Combine(UserDataRoot, Config.Directories.PluginsRelative);
            public static string InstalledPluginsFile => Path.Combine(UserDataRoot, Config.Directories.InstalledPluginsRelative);

            public static IEnumerable<string> GetMapEngineCandidates()
            {
                foreach (var rel in Config.Directories.MapEngineRelatives)
                    yield return Path.Combine(BaseDir, rel);

                foreach (var rel in Config.Directories.MapEngineRelatives)
                    yield return Path.GetFullPath(Path.Combine(BaseDir, "..", "..", "..", rel));
            }
        }

        private static string? FindPathsJsonFile()
        {
            string candidate = Path.Combine(BaseDir, "Config", "paths.json");
            if (File.Exists(candidate)) return candidate;

            string cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), "Config", "paths.json");
            if (File.Exists(cwdCandidate)) return cwdCandidate;

            string devCandidate = Path.GetFullPath(Path.Combine(BaseDir, "..", "..", "..", "Config", "paths.json"));
            if (File.Exists(devCandidate)) return devCandidate;

            return null;
        }

        private static PathsConfig LoadConfig()
        {
            var defaults = new PathsConfig();
            try
            {
                string? path = FindPathsJsonFile();
                if (string.IsNullOrEmpty(path)) return defaults;

                string json = File.ReadAllText(path);
                var parsed = JsonSerializer.Deserialize<PathsConfig>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
                return parsed ?? defaults;
            }
            catch
            {
                return defaults;
            }
        }

        private sealed class PathsConfig
        {
            public HostsSection Hosts { get; set; } = new();
            public UrlsSection Urls { get; set; } = new();
            public QgisSection Qgis { get; set; } = new();
            public ExternalToolsSection ExternalTools { get; set; } = new();
            public PythonSection Python { get; set; } = new();
            public DirectoriesSection Directories { get; set; } = new();
        }

        private sealed class HostsSection
        {
            public string MapEngine { get; set; } = "geostudio.local";
            public string Cache { get; set; } = "cache.geostudio.local";
            public string Tiles { get; set; } = "tiles.geostudio.local";
            public string Viewer3D { get; set; } = "geostudio3d.local";
            public string LocalServerIp { get; set; } = "127.0.0.1";
        }

        private sealed class UrlsSection
        {
            public string MapEngineIndex { get; set; } = "http://geostudio.local/index.html";
            public string MapEngineViewer { get; set; } = "http://geostudio.local/index.html?viewerMode=1";
            public string MapEngineLayoutViewer { get; set; } = "http://geostudio.local/index.html?viewerMode=1&layoutMode=1";
            public string Viewer3DIndex { get; set; } = "https://geostudio3d.local/index.html";
            public string CacheBase { get; set; } = "http://cache.geostudio.local";
            public string TilesBase { get; set; } = "http://tiles.geostudio.local";
            public string OsrmRoutingBase { get; set; } = "https://router.project-osrm.org/route/v1/driving";
            public string NominatimSearchBase { get; set; } = "https://nominatim.openstreetmap.org/search";
        }

        private sealed class QgisSection
        {
            public List<string> Roots { get; set; } = new()
            {
                @"C:\Program Files\QGIS 3.40.14",
                @"C:\Program Files\QGIS 3.38",
                @"C:\Program Files\QGIS 3.36",
                @"C:\Program Files\QGIS 3.34",
                @"C:\Program Files\QGIS 3.28",
                @"C:\OSGeo4W"
            };
            public string DefaultRoot { get; set; } = @"C:\Program Files\QGIS 3.40.14";
            public string PythonBatRelative { get; set; } = @"bin\python-qgis-ltr.bat";
            public string ShareProjRelative { get; set; } = @"share\proj";
            public string ShareGdalRelative { get; set; } = @"share\gdal";
            public string PdalExeRelative { get; set; } = @"bin\pdal.exe";
            public string LasZipDllRelative { get; set; } = @"bin\laszip3.dll";
            public string GrassRelative { get; set; } = @"apps\grass\grass84";
            public List<string> GrassGlobPatterns { get; set; } = new()
            {
                @"C:\Program Files\QGIS *\apps\grass\grass*",
                @"C:\OSGeo4W*\apps\grass\grass*"
            };
        }

        private sealed class ExternalToolsSection
        {
            public string GlobalMapperExe { get; set; } = @"C:\Program Files\GlobalMapper23.0_64bit\global_mapper.exe";
            public List<string> WhiteboxCandidates { get; set; } = new()
            {
                @"~\AppData\Local\Programs\Python\Python311\Lib\site-packages\whitebox\whitebox_tools.exe",
                @"C:\Users\pc\AppData\Local\Programs\Python\Python311\Lib\site-packages\whitebox\whitebox_tools.exe"
            };
        }

        private sealed class PythonSection
        {
            public string LocalVenvRelative { get; set; } = @"PythonEngine\.venv\Scripts\python.exe";
            public string DuplicacyVenvExe { get; set; } = @"D:\DUPLICACY\GeoStudio\.venv\Scripts\python.exe";
            public string DuplicacyAppDir { get; set; } = @"D:\DUPLICACY\GeoStudio\app";
            public string FallbackEngineDir { get; set; } = @"D:\GEO MAP\GeoStudio\PythonEngine";
            public List<string> BridgeScriptRelatives { get; set; } = new()
            {
                @"Python\PythonPipeline\pipeline_bridge.py",
                @"Loading\PythonPipeline\pipeline_bridge.py"
            };
            public string LazStreamChunkScriptRelative { get; set; } = @"Python\PythonPipeline\tasks\laz_stream_chunk.py";
        }

        private sealed class DirectoriesSection
        {
            public List<string> MapEngineRelatives { get; set; } = new()
            {
                @"WebView\MapEngine",
                @"Resources\MapEngine"
            };
            public string Viewer3DRelative { get; set; } = @"WebView\Viewer3D";
            public string PythonEngineRelative { get; set; } = "PythonEngine";
            public string CacheRelative { get; set; } = "cache";
            public string PluginsRelative { get; set; } = "Plugins";
            public string InstalledPluginsRelative { get; set; } = @"Config\installed_plugins.json";
        }
    }
}
