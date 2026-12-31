using System;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using ICSharpCode.SharpZipLib.BZip2;

namespace GeoStudio.Services
{
    /// <summary>
    /// Handles micromamba bootstrap, package environment creation, archive extraction,
    /// checksum verification, and atomic directory swaps with rollback.
    /// </summary>
    internal static class EnginePackageInstaller
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(20) };

        public static async Task EnsureMicromambaAsync(
            IProgress<(int Percent, string Message)>? progress,
            CancellationToken cancellationToken)
        {
            EnginePackageManager.Initialize();
            if (File.Exists(EnginePackageManager.MicromambaExePath))
                return;

            var manifest = EnginePackageManager.LoadManifest();
            progress?.Report((5, "Downloading micromamba package manager..."));

            string tmpTar = Path.Combine(EnginePackageManager.CacheDir, "micromamba.tar.bz2");
            using (var resp = await Http.GetAsync(manifest.MicromambaUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = new FileStream(tmpTar, FileMode.Create, FileAccess.Write, FileShare.None);
                await resp.Content.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
            }

            progress?.Report((12, "Extracting micromamba.exe..."));
            string tmpExe = EnginePackageManager.MicromambaExePath + ".tmp";
            if (File.Exists(tmpExe)) File.Delete(tmpExe);

            await ExtractMicromambaExeAsync(tmpTar, tmpExe, cancellationToken).ConfigureAwait(false);
            File.Move(tmpExe, EnginePackageManager.MicromambaExePath, overwrite: true);
            try { File.Delete(tmpTar); } catch { }
        }

        private static async Task ExtractMicromambaExeAsync(string archivePath, string destExePath, CancellationToken cancellationToken)
        {
            byte[] header = new byte[3];
            await using (var probe = File.OpenRead(archivePath))
            {
                int read = await probe.ReadAsync(header.AsMemory(0, 3), cancellationToken).ConfigureAwait(false);
                if (read < 2)
                    throw new InvalidDataException("Downloaded micromamba archive is empty or truncated.");
            }

            // Direct PE executable ("MZ")
            if (header[0] == 0x4D && header[1] == 0x5A)
            {
                File.Copy(archivePath, destExePath, overwrite: true);
                return;
            }

            // Zip archive ("PK")
            if (header[0] == 0x50 && header[1] == 0x4B)
            {
                using var zip = ZipFile.OpenRead(archivePath);
                var entry = zip.Entries.FirstOrDefault(e =>
                    string.Equals(Path.GetFileName(e.FullName), "micromamba.exe", StringComparison.OrdinalIgnoreCase))
                    ?? throw new FileNotFoundException("micromamba.exe was not found inside downloaded zip archive.");
                await using var inStream = entry.Open();
                await using var outFs = new FileStream(destExePath, FileMode.Create, FileAccess.Write, FileShare.None);
                await inStream.CopyToAsync(outFs, cancellationToken).ConfigureAwait(false);
                return;
            }

            // .tar.bz2 ("BZh") or .tar.gz (0x1F 0x8B) or plain .tar
            await using var fs = File.OpenRead(archivePath);
            Stream tarStream = (header[0] == 0x42 && header[1] == 0x5A && header[2] == 0x68)
                ? new BZip2InputStream(fs)
                : (header[0] == 0x1F && header[1] == 0x8B)
                    ? new GZipStream(fs, CompressionMode.Decompress)
                    : fs;

            await using (tarStream)
            {
                using var tarReader = new TarReader(tarStream);
                while (await tarReader.GetNextEntryAsync(copyData: false, cancellationToken).ConfigureAwait(false) is { } entry)
                {
                    if ((entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile) &&
                        string.Equals(Path.GetFileName(entry.Name), "micromamba.exe", StringComparison.OrdinalIgnoreCase) &&
                        entry.DataStream != null)
                    {
                        await using var outFs = new FileStream(destExePath, FileMode.Create, FileAccess.Write, FileShare.None);
                        await entry.DataStream.CopyToAsync(outFs, cancellationToken).ConfigureAwait(false);
                        return;
                    }
                }
            }

            throw new FileNotFoundException("micromamba.exe was not found inside downloaded archive.");
        }

        public static async Task InstallMicromambaPackAsync(
            string packId,
            EnginePackDefinition def,
            EnginePacksManifest manifest,
            IProgress<(int Percent, string Message)>? progress,
            CancellationToken cancellationToken)
        {
            await EnsureMicromambaAsync(progress, cancellationToken).ConfigureAwait(false);

            string targetDir = EnginePackageManager.GetPackInstallPath(packId);
            string stagingDir = targetDir + ".staging";
            string backupDir = targetDir + ".bak";
            if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true);

            var channels = (def.Channels != null && def.Channels.Count > 0) ? def.Channels : manifest.Channels;
            string channelsArgs = string.Join(" ", channels.Select(c => $"-c {c}"));
            string packagesArgs = string.Join(" ", def.Packages.Select(p => $"\"{p}\""));
            string args = $"create -y -p \"{stagingDir}\" {channelsArgs} {packagesArgs}";

            progress?.Report((18, $"Installing {def.DisplayName} packages..."));
            var psi = new ProcessStartInfo
            {
                FileName = EnginePackageManager.MicromambaExePath,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.EnvironmentVariables["MAMBA_ROOT_PREFIX"] = EnginePackageManager.RootDir;
            psi.EnvironmentVariables["CONDA_PKGS_DIRS"] = EnginePackageManager.PackagesDir;

            string logFile = Path.Combine(EnginePackageManager.LogsDir, $"install_{packId}_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            using var logWriter = new StreamWriter(logFile);
            using var proc = new Process { StartInfo = psi };
            int pct = 20;
            bool inTransaction = false;
            proc.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                lock (logWriter) { logWriter.WriteLine(e.Data); }
                pct = Math.Min(85, pct + 1);
                string msg = e.Data.Length > 80 ? e.Data[..80] : e.Data;
                if (e.Data.Contains("Transaction starting", StringComparison.OrdinalIgnoreCase))
                {
                    inTransaction = true;
                    msg = "Extracting & linking packages (this may take 1-2 minutes)...";
                }
                else if (e.Data.Contains("Transaction finished", StringComparison.OrdinalIgnoreCase))
                {
                    inTransaction = false;
                }
                progress?.Report((pct, msg));
            };
            var errTail = new System.Collections.Generic.List<string>();
            proc.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                lock (logWriter) { logWriter.WriteLine("[ERR] " + e.Data); }
                lock (errTail)
                {
                    if (errTail.Count >= 6) errTail.RemoveAt(0);
                    errTail.Add(e.Data);
                }
            };

            if (!proc.Start()) throw new InvalidOperationException("Failed to start micromamba.exe.");
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            using var reg = cancellationToken.Register(() =>
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            });

            var sw = Stopwatch.StartNew();
            while (!proc.HasExited)
            {
                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                if (inTransaction)
                    progress?.Report((Math.Min(88, pct + (int)(sw.Elapsed.TotalSeconds / 5)), $"Extracting & linking packages ({(int)sw.Elapsed.TotalSeconds}s)..."));
            }
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            if (proc.ExitCode != 0)
            {
                if (Directory.Exists(stagingDir)) try { Directory.Delete(stagingDir, true); } catch { }
                string detail = errTail.Count > 0 ? " " + string.Join(" | ", errTail) : "";
                throw new InvalidOperationException($"micromamba failed for '{def.DisplayName}' (exit code {proc.ExitCode}).{detail} See log: {logFile}");
            }

            progress?.Report((90, $"Activating {def.DisplayName}..."));
            SwapDirectoriesWithRollback(stagingDir, targetDir, backupDir);

            progress?.Report((95, $"Verifying {def.DisplayName}..."));
            if (!await EnginePackageManager.VerifyPackIntegrityAsync(packId, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException($"{def.DisplayName} failed post-install verification.");

            EnginePackageManager.RecordInstalledPack(packId, manifest.EngineVersion, targetDir, verified: true);
            progress?.Report((100, $"{def.DisplayName} installed."));
        }

        public static async Task InstallArchivePackAsync(
            string packId,
            EnginePackDefinition def,
            IProgress<(int Percent, string Message)>? progress,
            CancellationToken cancellationToken)
        {
            string localArchive = Path.Combine(EnginePackageManager.PackagesDir, def.ArchiveName);
            if (!File.Exists(localArchive))
            {
                string[] extraCandidates =
                {
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "packages", def.ArchiveName),
                    Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "packages", def.ArchiveName)),
                    Path.Combine(Directory.GetCurrentDirectory(), "packages", def.ArchiveName)
                };
                string? found = extraCandidates.FirstOrDefault(File.Exists);
                if (!string.IsNullOrEmpty(found))
                    localArchive = found;
            }

            if (!File.Exists(localArchive))
            {
                if (string.IsNullOrWhiteSpace(def.DownloadUrl))
                {
                    throw new InvalidOperationException(
                        $"{def.DisplayName} has no download URL configured. Place '{def.ArchiveName}' in '{EnginePackageManager.PackagesDir}' or import it via Settings -> Engine & Tool Packs -> Offline Installation.");
                }

                progress?.Report((10, $"Downloading {def.ArchiveName}..."));
                string tmpFile = localArchive + ".part";
                using (var resp = await Http.GetAsync(def.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var fs = new FileStream(tmpFile, FileMode.Create, FileAccess.Write, FileShare.None);
                    await resp.Content.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
                }
                File.Move(tmpFile, localArchive, overwrite: true);
            }

            if (!string.IsNullOrWhiteSpace(def.Sha256))
            {
                progress?.Report((40, "Verifying SHA-256 checksum..."));
                string actual = ComputeSha256(localArchive);
                if (!string.Equals(actual, def.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Checksum mismatch for {def.ArchiveName}. Expected {def.Sha256}, got {actual}.");
            }

            await ExtractAndActivateZipAsync(packId, def, localArchive, progress, cancellationToken).ConfigureAwait(false);
        }

        public static async Task ExtractAndActivateZipAsync(
            string packId,
            EnginePackDefinition def,
            string archivePath,
            IProgress<(int Percent, string Message)>? progress,
            CancellationToken cancellationToken)
        {
            string targetDir = EnginePackageManager.GetPackInstallPath(packId);
            string stagingDir = targetDir + ".staging";
            string backupDir = targetDir + ".bak";

            if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true);
            Directory.CreateDirectory(stagingDir);

            progress?.Report((55, $"Extracting {Path.GetFileName(archivePath)}..."));
            await Task.Run(() => ZipFile.ExtractToDirectory(archivePath, stagingDir, overwriteFiles: true), cancellationToken).ConfigureAwait(false);

            string[] subDirs = Directory.GetDirectories(stagingDir);
            string[] topFiles = Directory.GetFiles(stagingDir);
            string sourceRoot = (topFiles.Length == 0 && subDirs.Length == 1) ? subDirs[0] : stagingDir;

            progress?.Report((85, $"Activating {def.DisplayName}..."));
            SwapDirectoriesWithRollback(sourceRoot, targetDir, backupDir);
            if (Directory.Exists(stagingDir)) try { Directory.Delete(stagingDir, true); } catch { }

            if (!await EnginePackageManager.VerifyPackIntegrityAsync(packId, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException($"{def.DisplayName} failed post-install verification.");

            EnginePackageManager.RecordInstalledPack(packId, EnginePackageManager.LoadManifest().EngineVersion, targetDir, verified: true);
            progress?.Report((100, $"{def.DisplayName} installed."));
        }

        private static void SwapDirectoriesWithRollback(string sourceDir, string targetDir, string backupDir)
        {
            if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true);
            bool hadTarget = Directory.Exists(targetDir);
            if (hadTarget) Directory.Move(targetDir, backupDir);

            try
            {
                Directory.Move(sourceDir, targetDir);
                if (hadTarget && Directory.Exists(backupDir))
                    try { Directory.Delete(backupDir, true); } catch { }
            }
            catch
            {
                if (hadTarget && Directory.Exists(backupDir) && !Directory.Exists(targetDir))
                    try { Directory.Move(backupDir, targetDir); } catch { }
                throw;
            }
        }

        private static string ComputeSha256(string filePath)
        {
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(filePath);
            return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
        }
    }
}
