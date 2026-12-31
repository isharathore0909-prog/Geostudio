using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoStudio.Config;

namespace GeoStudio.Services
{
    /// <summary>
    /// Manages GeoStudio's on-demand, isolated processing engines (Core, LiDAR, AI, GRASS GIS)
    /// under %LOCALAPPDATA%\GeoStudio.
    /// </summary>
    public static class EnginePackageManager
    {
        private static readonly SemaphoreSlim _installLock = new(1, 1);
        private static EnginePacksManifest? _cachedManifest;

        public static string RootDir => ProjectPaths.Directories.UserDataRoot;
        public static string BinDir => Path.Combine(RootDir, "bin");
        public static string MicromambaExePath => Path.Combine(BinDir, "micromamba.exe");
        public static string EnvRootDir => Path.Combine(RootDir, "env");
        public static string PackagesDir => Path.Combine(RootDir, "packages");
        public static string CacheDir => Path.Combine(RootDir, "cache");
        public static string ManifestsDir => Path.Combine(RootDir, "manifests");
        public static string InstalledManifestPath => Path.Combine(ManifestsDir, "installed_packs.json");
        public static string LogsDir => Path.Combine(RootDir, "logs");

        public static void Initialize()
        {
            Directory.CreateDirectory(RootDir);
            Directory.CreateDirectory(BinDir);
            Directory.CreateDirectory(EnvRootDir);
            Directory.CreateDirectory(PackagesDir);
            Directory.CreateDirectory(CacheDir);
            Directory.CreateDirectory(ManifestsDir);
            Directory.CreateDirectory(LogsDir);
        }

        public static Task InitializeAsync()
        {
            Initialize();
            LoadManifest();
            return Task.CompletedTask;
        }

        public static EnginePacksManifest LoadManifest()
        {
            if (_cachedManifest != null) return _cachedManifest;

            string[] candidates =
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Config", "engine_packs.json"),
                Path.Combine(Directory.GetCurrentDirectory(), "Config", "engine_packs.json"),
                Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "Config", "engine_packs.json"))
            };
            string? path = candidates.FirstOrDefault(File.Exists);
            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<EnginePacksManifest>(
                        File.ReadAllText(path),
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                    if (parsed != null && parsed.Packs.Count > 0)
                        return _cachedManifest = parsed;
                }
                catch { }
            }
            return _cachedManifest = new EnginePacksManifest();
        }

        public static string GetPackInstallPath(string packId)
        {
            var manifest = LoadManifest();
            if (!manifest.Packs.TryGetValue(packId, out var def))
                return Path.Combine(EnvRootDir, packId);

            if (string.Equals(def.Kind, "archive", StringComparison.OrdinalIgnoreCase))
                return Path.Combine(RootDir, string.IsNullOrWhiteSpace(def.Environment) ? "grass84" : def.Environment);

            return Path.Combine(EnvRootDir, string.IsNullOrWhiteSpace(def.Environment) ? packId : def.Environment);
        }

        public static string? GetEngineExecutable(string packId)
        {
            if (!LoadManifest().Packs.TryGetValue(packId, out var def) || string.IsNullOrWhiteSpace(def.VerifyExecutable))
                return null;

            string exe = Path.Combine(GetPackInstallPath(packId), def.VerifyExecutable);
            return File.Exists(exe) ? exe : null;
        }

        public static bool CheckInstalledPack(string packId)
        {
            if (!LoadManifest().Packs.TryGetValue(packId, out var def))
                return false;

            string installPath = GetPackInstallPath(packId);
            if (!Directory.Exists(installPath))
                return false;

            if (!string.IsNullOrWhiteSpace(def.VerifyExecutable) &&
                !File.Exists(Path.Combine(installPath, def.VerifyExecutable)))
                return false;

            return def.VerifyFiles.All(rel => File.Exists(Path.Combine(installPath, rel)));
        }

        public static IReadOnlyList<string> GetRequiredPacksForTask(string taskName) =>
            LoadManifest().TaskPackMap.TryGetValue(taskName, out var packs) && packs.Count > 0
                ? packs
                : new[] { "core" };

        public static IReadOnlyList<EnginePackStatus> GetAllPackStatuses()
        {
            var manifest = LoadManifest();
            var state = LoadInstalledState();
            return manifest.Packs.Select(kv =>
            {
                string installPath = GetPackInstallPath(kv.Key);
                bool installed = CheckInstalledPack(kv.Key);
                state.Packs.TryGetValue(kv.Key, out var rec);
                return new EnginePackStatus
                {
                    PackId = kv.Key,
                    Definition = kv.Value,
                    IsInstalled = installed,
                    InstallPath = installPath,
                    DiskSizeBytes = installed ? GetDirectorySizeSafe(installPath) : 0,
                    InstalledUtc = rec?.InstalledUtc
                };
            }).ToList();
        }

        public static async Task<bool> VerifyPackIntegrityAsync(string packId, CancellationToken cancellationToken = default)
        {
            if (!CheckInstalledPack(packId)) return false;
            if (!LoadManifest().Packs.TryGetValue(packId, out var def) || def.VerifyImports.Count == 0)
                return true;

            string? pyExe = GetEngineExecutable(packId);
            if (string.IsNullOrEmpty(pyExe) || !pyExe.EndsWith("python.exe", StringComparison.OrdinalIgnoreCase))
                return true;

            var psi = new ProcessStartInfo
            {
                FileName = pyExe,
                Arguments = $"-c \"{string.Join("; ", def.VerifyImports.Select(m => $"import {m}"))}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            string installPath = GetPackInstallPath(packId);
            string libBin = Path.Combine(installPath, "Library", "bin");
            if (Directory.Exists(libBin))
                psi.EnvironmentVariables["PATH"] = libBin + ";" + Environment.GetEnvironmentVariable("PATH");

            string projDir = Path.Combine(installPath, "Library", "share", "proj");
            if (Directory.Exists(projDir))
            {
                psi.EnvironmentVariables["PROJ_DATA"] = projDir;
                psi.EnvironmentVariables["PROJ_LIB"] = projDir;
            }

            using var proc = Process.Start(psi);
            if (proc == null) return false;
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return proc.ExitCode == 0;
        }

        public static async Task InstallPackAsync(
            string packId,
            IProgress<(int Percent, string Message)>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var manifest = LoadManifest();
            if (!manifest.Packs.TryGetValue(packId, out var def))
                throw new ArgumentException($"Unknown engine pack: {packId}");

            await _installLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Initialize();
                if (string.Equals(def.Kind, "archive", StringComparison.OrdinalIgnoreCase))
                    await EnginePackageInstaller.InstallArchivePackAsync(packId, def, progress, cancellationToken).ConfigureAwait(false);
                else
                    await EnginePackageInstaller.InstallMicromambaPackAsync(packId, def, manifest, progress, cancellationToken).ConfigureAwait(false);
            }
            finally { _installLock.Release(); }
        }

        public static Task UpdatePackAsync(
            string packId,
            IProgress<(int Percent, string Message)>? progress = null,
            CancellationToken cancellationToken = default)
            => InstallPackAsync(packId, progress, cancellationToken);

        public static async Task RemovePackAsync(string packId)
        {
            await _installLock.WaitAsync().ConfigureAwait(false);
            try
            {
                string installPath = GetPackInstallPath(packId);
                if (Directory.Exists(installPath))
                    Directory.Delete(installPath, recursive: true);

                var state = LoadInstalledState();
                state.Packs.Remove(packId);
                SaveInstalledState(state);
            }
            finally { _installLock.Release(); }
        }

        public static async Task ImportOfflinePackAsync(
            string packId,
            string archivePath,
            IProgress<(int Percent, string Message)>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (!File.Exists(archivePath))
                throw new FileNotFoundException("Offline pack archive not found.", archivePath);

            if (!LoadManifest().Packs.TryGetValue(packId, out var def))
                throw new ArgumentException($"Unknown engine pack: {packId}");

            await _installLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Initialize();
                await EnginePackageInstaller.ExtractAndActivateZipAsync(packId, def, archivePath, progress, cancellationToken).ConfigureAwait(false);
            }
            finally { _installLock.Release(); }
        }

        internal static void RecordInstalledPack(string packId, string engineVersion, string installPath, bool verified)
        {
            var state = LoadInstalledState();
            state.Packs[packId] = new InstalledPackRecord
            {
                PackId = packId,
                EngineVersion = engineVersion,
                InstalledUtc = DateTime.UtcNow,
                InstallPath = installPath,
                Verified = verified
            };
            SaveInstalledState(state);
        }

        private static InstalledPacksState LoadInstalledState()
        {
            try
            {
                if (File.Exists(InstalledManifestPath))
                    return JsonSerializer.Deserialize<InstalledPacksState>(File.ReadAllText(InstalledManifestPath)) ?? new();
            }
            catch { }
            return new InstalledPacksState();
        }

        private static void SaveInstalledState(InstalledPacksState state)
        {
            Directory.CreateDirectory(ManifestsDir);
            File.WriteAllText(InstalledManifestPath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static long GetDirectorySizeSafe(string path)
        {
            try
            {
                return Directory.Exists(path)
                    ? new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
                    : 0;
            }
            catch { return 0; }
        }
    }
}
