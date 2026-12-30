using System;
using System.IO;
using System.Text.Json;
using GeoStudio.Config;

namespace GeoStudio.Services
{
    public sealed class GeoStudioSettings
    {
        // System Settings
        public int MaxWorkerThreads { get; set; } = 0; // 0 = Auto (ProcessorCount)
        public int RamCacheLimitMb { get; set; } = 2048;
        public bool DebugLoggingEnabled { get; set; } = false;

        // Map & Offline
        public string DefaultCrs { get; set; } = "EPSG:4326";
        public string DistanceUnit { get; set; } = "Meters";
        public string AreaUnit { get; set; } = "SquareMeters";
        public int CoordinateDecimals { get; set; } = 5;
        public string BasemapCacheDirectory { get; set; } =
            Path.Combine(ProjectPaths.Directories.UserDataRoot, "BasemapCache");
        public int BasemapCacheLimitMb { get; set; } = 2048;

        // Raster & Display
        public string DefaultResampling { get; set; } = "nearest"; // nearest, bilinear, cubic
        public string DefaultStretchType { get; set; } = "minmax"; // minmax, percent_clip, stddev
        public string DefaultNoDataColorHex { get; set; } = "#00000000";
        public bool AutoBuildPyramids { get; set; } = true;
        public string PyramidCompression { get; set; } = "LZW"; // LZW, JPEG, DEFLATE
        public string DefaultSensorPreset { get; set; } = "StandardRGB";
        public int DefaultRedBand { get; set; } = 1;
        public int DefaultGreenBand { get; set; } = 2;
        public int DefaultBlueBand { get; set; } = 3;

        // Environment & UI
        public string Theme { get; set; } = "Light"; // Light, Dark, System
    }

    public static class GeoStudioSettingsService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private static readonly object _lock = new();
        private static GeoStudioSettings? _current;

        public static string SettingsFilePath =>
            Path.Combine(ProjectPaths.Directories.UserDataRoot, "settings.json");

        public static string LogsDirectory =>
            Path.Combine(ProjectPaths.Directories.UserDataRoot, "Logs");

        public static GeoStudioSettings Current
        {
            get
            {
                lock (_lock)
                {
                    return _current ??= Load();
                }
            }
        }

        public static GeoStudioSettings Load()
        {
            lock (_lock)
            {
                try
                {
                    if (File.Exists(SettingsFilePath))
                    {
                        string json = File.ReadAllText(SettingsFilePath);
                        var loaded = JsonSerializer.Deserialize<GeoStudioSettings>(json, JsonOptions);
                        if (loaded != null)
                        {
                            Normalize(loaded);
                            _current = loaded;
                            return _current;
                        }
                    }
                }
                catch
                {
                    // Fall back to defaults if settings file is unreadable.
                }

                _current = new GeoStudioSettings();
                Normalize(_current);
                return _current;
            }
        }

        public static void Save(GeoStudioSettings? settings = null)
        {
            lock (_lock)
            {
                var target = settings ?? _current ?? new GeoStudioSettings();
                Normalize(target);
                _current = target;

                string? dir = Path.GetDirectoryName(SettingsFilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);

                string json = JsonSerializer.Serialize(target, JsonOptions);
                File.WriteAllText(SettingsFilePath, json);
            }
        }

        public static GeoStudioSettings ResetToDefaults()
        {
            lock (_lock)
            {
                _current = new GeoStudioSettings();
                Save(_current);
                return _current;
            }
        }

        public static string EnsureLogsDirectory()
        {
            Directory.CreateDirectory(LogsDirectory);
            return LogsDirectory;
        }

        public static void AppendLog(string message)
        {
            if (!Current.DebugLoggingEnabled) return;
            try
            {
                string dir = EnsureLogsDirectory();
                string logFile = Path.Combine(dir, $"geostudio_{DateTime.UtcNow:yyyyMMdd}.log");
                File.AppendAllText(logFile, $"[{DateTime.UtcNow:O}] {message}{Environment.NewLine}");
            }
            catch
            {
                // Ignore logging errors.
            }
        }

        private static void Normalize(GeoStudioSettings s)
        {
            if (s.MaxWorkerThreads < 0) s.MaxWorkerThreads = 0;
            if (s.RamCacheLimitMb < 256) s.RamCacheLimitMb = 256;
            if (string.IsNullOrWhiteSpace(s.DefaultCrs)) s.DefaultCrs = "EPSG:4326";
            if (string.IsNullOrWhiteSpace(s.DistanceUnit)) s.DistanceUnit = "Meters";
            if (string.IsNullOrWhiteSpace(s.AreaUnit)) s.AreaUnit = "SquareMeters";
            if (s.CoordinateDecimals < 0 || s.CoordinateDecimals > 10) s.CoordinateDecimals = 5;
            if (string.IsNullOrWhiteSpace(s.BasemapCacheDirectory))
                s.BasemapCacheDirectory = Path.Combine(ProjectPaths.Directories.UserDataRoot, "BasemapCache");
            if (s.BasemapCacheLimitMb < 128) s.BasemapCacheLimitMb = 128;
            if (string.IsNullOrWhiteSpace(s.DefaultResampling)) s.DefaultResampling = "nearest";
            if (string.IsNullOrWhiteSpace(s.DefaultStretchType)) s.DefaultStretchType = "minmax";
            if (string.IsNullOrWhiteSpace(s.DefaultNoDataColorHex)) s.DefaultNoDataColorHex = "#00000000";
            if (string.IsNullOrWhiteSpace(s.PyramidCompression)) s.PyramidCompression = "LZW";
            if (string.IsNullOrWhiteSpace(s.DefaultSensorPreset)) s.DefaultSensorPreset = "StandardRGB";
            if (s.DefaultRedBand < 1) s.DefaultRedBand = 1;
            if (s.DefaultGreenBand < 1) s.DefaultGreenBand = 2;
            if (s.DefaultBlueBand < 1) s.DefaultBlueBand = 3;
            if (string.IsNullOrWhiteSpace(s.Theme)) s.Theme = "Light";
        }
    }
}
