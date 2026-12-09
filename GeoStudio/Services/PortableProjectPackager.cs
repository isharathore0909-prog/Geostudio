using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using GeoStudio.Models;

namespace GeoStudio.Services
{
    internal static class PortableProjectPackager
    {
        private static readonly string[] ShapefileSidecarExts = { ".dbf", ".shx", ".prj", ".cpg", ".qpj", ".sbn", ".sbx" };
        private static readonly string[] RasterSidecarExts = { ".tfw", ".jgw", ".jpgw", ".pgw", ".pngw", ".bpw", ".wld", ".ovr", ".aux.xml" };

        public static bool IsPortableArchive(string filePath) =>
            string.Equals(Path.GetExtension(filePath), ".geoproz", StringComparison.OrdinalIgnoreCase);

        public static async Task SavePortableAsync(string filePath, GeoProject project, JsonSerializerOptions jsonOptions)
        {
            string fullPath = Path.GetFullPath(filePath);
            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string tempZipPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await Task.Run(() =>
                {
                    using var archive = ZipFile.Open(tempZipPath, ZipArchiveMode.Create);

                    foreach (var layer in project.Layers)
                    {
                        if (string.IsNullOrWhiteSpace(layer.FilePath) || !File.Exists(layer.FilePath))
                            continue;

                        string safeId = string.IsNullOrWhiteSpace(layer.Id) ? Guid.NewGuid().ToString("N") : layer.Id;
                        string fileName = Path.GetFileName(layer.FilePath);
                        string entryRelPath = $"data/{safeId}_{fileName}";

                        archive.CreateEntryFromFile(layer.FilePath, entryRelPath, CompressionLevel.Optimal);
                        PackageSidecarFiles(archive, layer.FilePath, safeId);

                        layer.RelativePath = entryRelPath;
                    }

                    string json = JsonSerializer.Serialize(project, jsonOptions);
                    var manifestEntry = archive.CreateEntry("project.json", CompressionLevel.Optimal);
                    using var writer = new StreamWriter(manifestEntry.Open(), Encoding.UTF8);
                    writer.Write(json);
                });

                File.Move(tempZipPath, fullPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempZipPath))
                {
                    try { File.Delete(tempZipPath); } catch { }
                }
            }
        }

        public static async Task<(GeoProject Project, string ExtractedDir)> ExtractPortableAsync(string filePath, JsonSerializerOptions jsonOptions)
        {
            string fullPath = Path.GetFullPath(filePath);
            string hash = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(fullPath)))[..10].ToLowerInvariant();
            string extractDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GeoStudio",
                "PortableProjects",
                hash);

            await Task.Run(() =>
            {
                if (Directory.Exists(extractDir))
                    Directory.Delete(extractDir, recursive: true);

                Directory.CreateDirectory(extractDir);
                ZipFile.ExtractToDirectory(fullPath, extractDir, overwriteFiles: true);
            });

            string manifestPath = Path.Combine(extractDir, "project.json");
            if (!File.Exists(manifestPath))
                throw new InvalidDataException("Portable project archive is missing project.json.");

            string json = await File.ReadAllTextAsync(manifestPath);
            var project = JsonSerializer.Deserialize<GeoProject>(json, jsonOptions)
                ?? throw new InvalidDataException("The portable project manifest is empty or invalid.");

            return (project, extractDir);
        }

        private static void PackageSidecarFiles(ZipArchive archive, string primaryFilePath, string safeId)
        {
            string dir = Path.GetDirectoryName(primaryFilePath) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(primaryFilePath);
            string ext = Path.GetExtension(primaryFilePath).ToLowerInvariant();

            IEnumerable<string> sidecars = ext == ".shp" ? ShapefileSidecarExts : RasterSidecarExts;
            foreach (string sidecarExt in sidecars)
            {
                string candidate = sidecarExt == ".aux.xml"
                    ? $"{primaryFilePath}.aux.xml"
                    : Path.Combine(dir, stem + sidecarExt);

                if (File.Exists(candidate))
                {
                    string entryName = $"data/{safeId}_{Path.GetFileName(candidate)}";
                    archive.CreateEntryFromFile(candidate, entryName, CompressionLevel.Optimal);
                }
            }
        }
    }
}
