using System;
using System.IO;

namespace GeoStudio.PointCloud
{
    internal static class LasDecompressor
    {
        public static string EnsureUncompressedLas(string filePath, Action<int, string>? progress = null)
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext != ".laz")
            {
                return filePath;
            }

            string? pdalExe = GeoStudio.Services.EnginePackageManager.GetEngineExecutable("lidar");
            if (string.IsNullOrEmpty(pdalExe))
            {
                bool installed = GeoStudio.UI.Dialogs.Settings.EngineInstallHelper
                    .EnsurePacksInteractiveAsync(new[] { "lidar" }).GetAwaiter().GetResult();
                if (installed)
                    pdalExe = GeoStudio.Services.EnginePackageManager.GetEngineExecutable("lidar");
            }
            if (string.IsNullOrEmpty(pdalExe))
            {
                string localPdal = Path.Combine(AppContext.BaseDirectory, "pdal.exe");
                if (File.Exists(localPdal)) pdalExe = localPdal;
            }

            if (pdalExe == null)
            {
                throw new NotSupportedException("LAZ (compressed point cloud) decompression requires the LiDAR Processing Engine (PDAL). Install the LiDAR pack in Settings -> Engine & Tool Packs.");
            }

            progress?.Invoke(15, "Decompressing LAZ with high-speed PDAL engine...");
            string tmpDir = Path.Combine(Path.GetTempPath(), "GeoStudio", "LasCache");
            Directory.CreateDirectory(tmpDir);
            string baseName = Path.GetFileNameWithoutExtension(filePath);
            long inputLen = new FileInfo(filePath).Length;
            string tmpLas = Path.Combine(tmpDir, $"{baseName}_{inputLen}.las");

            if (File.Exists(tmpLas))
            {
                if (IsValidLasCacheFile(tmpLas))
                {
                    return tmpLas;
                }

                try { File.Delete(tmpLas); } catch { }
            }

            string partLas = Path.Combine(tmpDir, $"{baseName}_{inputLen}.partial.las");
            try { if (File.Exists(partLas)) File.Delete(partLas); } catch { }

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = pdalExe,
                Arguments = $"translate \"{filePath}\" \"{partLas}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            string? libRoot = Path.GetDirectoryName(Path.GetDirectoryName(pdalExe));
            if (!string.IsNullOrEmpty(libRoot))
            {
                string projDir = Path.Combine(libRoot, "share", "proj");
                if (Directory.Exists(projDir))
                {
                    psi.EnvironmentVariables["PROJ_LIB"] = projDir;
                    psi.EnvironmentVariables["PROJ_DATA"] = projDir;
                }
                string gdalDir = Path.Combine(libRoot, "share", "gdal");
                if (Directory.Exists(gdalDir))
                {
                    psi.EnvironmentVariables["GDAL_DATA"] = gdalDir;
                }
            }

            using var proc = System.Diagnostics.Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start PDAL process for LAZ decompression.");

            var stderr = new System.Text.StringBuilder();
            proc.OutputDataReceived += (_, _) => { };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data) && stderr.Length < 4096)
                    stderr.AppendLine(e.Data);
            };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            long estOutBytes = Math.Max(1, inputLen * 3L);
            while (!proc.WaitForExit(1000))
            {
                try
                {
                    if (File.Exists(partLas))
                    {
                        long curBytes = new FileInfo(partLas).Length;
                        int pct = 15 + (int)Math.Clamp((curBytes * 70.0) / estOutBytes, 0, 70);
                        progress?.Invoke(pct, "Decompressing LAZ with high-speed PDAL engine...");
                    }
                }
                catch { }
            }
            proc.WaitForExit();

            if (proc.ExitCode == 0 && IsValidLasCacheFile(partLas))
            {
                File.Move(partLas, tmpLas, overwrite: true);
                progress?.Invoke(90, "Decompressed LAZ successfully.");
                return tmpLas;
            }

            try { if (File.Exists(partLas)) File.Delete(partLas); } catch { }
            string errDetail = stderr.ToString().Trim();
            throw new InvalidOperationException(
                string.IsNullOrEmpty(errDetail)
                    ? $"Failed to decompress LAZ point cloud with PDAL (exit code {proc.ExitCode})."
                    : $"Failed to decompress LAZ point cloud with PDAL: {errDetail}");
        }

        private static bool IsValidLasCacheFile(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length < 227) return false;

                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var br = new BinaryReader(fs);
                var sig = br.ReadBytes(4);
                if (sig.Length < 4 || sig[0] != 'L' || sig[1] != 'A' || sig[2] != 'S' || sig[3] != 'F')
                    return false;

                fs.Seek(94, SeekOrigin.Begin);
                ushort headerSize = br.ReadUInt16();
                uint offsetToPointData = br.ReadUInt32();
                fs.Seek(105, SeekOrigin.Begin);
                ushort recLen = br.ReadUInt16();

                if (headerSize < 227 || offsetToPointData < headerSize || offsetToPointData > fi.Length || recLen < 20)
                    return false;

                fs.Seek(179, SeekOrigin.Begin);
                double maxX = br.ReadDouble();
                double minX = br.ReadDouble();
                double maxY = br.ReadDouble();
                double minY = br.ReadDouble();

                if (!double.IsFinite(minX) || !double.IsFinite(maxX) || !double.IsFinite(minY) || !double.IsFinite(maxY))
                    return false;
                if (Math.Abs(minX) > 1e100 || Math.Abs(maxX) > 1e100 || Math.Abs(minY) > 1e100 || Math.Abs(maxY) > 1e100)
                    return false;
                if (minX > maxX || minY > maxY)
                    return false;

                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
