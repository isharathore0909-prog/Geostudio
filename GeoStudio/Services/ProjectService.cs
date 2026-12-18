using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GeoStudio.Models;

namespace GeoStudio.Services
{
    public class ProjectLoadResult
    {
        public GeoProject Project { get; init; } = new();
        public List<ProjectLayerDto> MissingLayers { get; init; } = new();
    }

    public static class ProjectService
    {
        public const string CurrentSchemaVersion = "1.0";
        public const string CurrentAppVersion = "1.0.0";
        private const int MaxRecentProjects = 10;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private static string RecentProjectsFilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GeoStudio",
            "recent_projects.json");

        public static GeoProject CreateSnapshot(
            string? currentProjectPath,
            DateTime createdAt,
            (double lon, double lat, double zoom)? viewport,
            IReadOnlyList<LayerItem> layers)
        {
            var project = new GeoProject
            {
                Name = string.IsNullOrEmpty(currentProjectPath)
                    ? "Untitled Project"
                    : Path.GetFileNameWithoutExtension(currentProjectPath),
                CreatedAt = createdAt,
                ModifiedAt = DateTime.UtcNow,
                Crs = "EPSG:4326",
                Viewport = viewport.HasValue
                    ? new ProjectViewport
                    {
                        Lon = viewport.Value.lon,
                        Lat = viewport.Value.lat,
                        Zoom = viewport.Value.zoom
                    }
                    : null
            };

            for (int i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                var dto = new ProjectLayerDto
                {
                    Id = layer.Id,
                    Name = layer.Name,
                    Type = layer.Type,
                    Order = i,
                    FilePath = layer.FilePath,
                    IsVisible = layer.IsVisible,
                    Opacity = layer.Opacity,
                    Crs = layer.Crs,
                    CrsName = layer.CrsName,
                    ColorHex = layer.ColorHex,
                    FillColorHex = layer.FillColorHex,
                    StrokeWidth = layer.StrokeWidth,
                    FillOpacity = layer.FillOpacity,
                    DashPattern = layer.DashPattern,
                    PointRadius = layer.PointRadius,
                    VectorRenderType = layer.VectorRenderType,
                    VectorSymbology = layer.VectorSymbology?.Clone(),
                    ShaderMode = layer.ShaderMode,
                    Palette = layer.Palette,
                    IsElevation = layer.IsElevation,
                    MinElevation = layer.MinElevation,
                    MaxElevation = layer.MaxElevation,
                    UseGpuAcceleration = layer.UseGpuAcceleration,
                    RasterSymbology = layer.RasterSymbology?.Clone(),
                    IsClassificationActive = layer.IsClassificationActive
                };

                if (layer.Type == LayerType.PointCloud && layer.LidarClasses != null && layer.LidarClasses.Count > 0)
                {
                    dto.LidarClassVisibility = layer.LidarClasses.ToDictionary(c => c.ClassId, c => c.IsSelected);
                }

                project.Layers.Add(dto);
            }

            return project;
        }

        public static async Task SaveProjectAsync(string filePath, GeoProject project)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("Project file path cannot be empty.", nameof(filePath));

            string fullPath = Path.GetFullPath(filePath);
            string projectDir = Path.GetDirectoryName(fullPath) ?? string.Empty;
            if (!string.IsNullOrEmpty(projectDir))
                Directory.CreateDirectory(projectDir);

            project.Version = CurrentSchemaVersion;
            project.MinimumGeoStudioVersion = CurrentAppVersion;
            project.Name = Path.GetFileNameWithoutExtension(fullPath);
            project.ModifiedAt = DateTime.UtcNow;

            if (PortableProjectPackager.IsPortableArchive(fullPath))
            {
                await PortableProjectPackager.SavePortableAsync(fullPath, project, JsonOptions);
                AddRecentProject(fullPath);
                return;
            }

            foreach (var layer in project.Layers)
            {
                if (!string.IsNullOrWhiteSpace(layer.FilePath) && !string.IsNullOrEmpty(projectDir))
                {
                    try
                    {
                        string layerFullPath = Path.GetFullPath(layer.FilePath);
                        if (string.Equals(Path.GetPathRoot(projectDir), Path.GetPathRoot(layerFullPath), StringComparison.OrdinalIgnoreCase))
                        {
                            layer.RelativePath = Path.GetRelativePath(projectDir, layerFullPath);
                        }
                        else
                        {
                            layer.RelativePath = null;
                        }
                    }
                    catch
                    {
                        layer.RelativePath = null;
                    }
                }
            }

            string json = JsonSerializer.Serialize(project, JsonOptions);
            string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllTextAsync(tempPath, json);
                File.Move(tempPath, fullPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { }
                }
            }

            AddRecentProject(fullPath);
        }

        public static async Task<ProjectLoadResult> LoadProjectAsync(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException("Project file not found.", filePath);

            string fullPath = Path.GetFullPath(filePath);
            string projectDir = Path.GetDirectoryName(fullPath) ?? string.Empty;

            GeoProject project;
            if (PortableProjectPackager.IsPortableArchive(fullPath))
            {
                var extracted = await PortableProjectPackager.ExtractPortableAsync(fullPath, JsonOptions);
                project = extracted.Project;
                projectDir = extracted.ExtractedDir;
            }
            else
            {
                string json = await File.ReadAllTextAsync(fullPath);
                project = JsonSerializer.Deserialize<GeoProject>(json, JsonOptions)
                    ?? throw new InvalidDataException("The project file is empty or invalid.");
            }

            if (!string.IsNullOrWhiteSpace(project.MinimumGeoStudioVersion) &&
                Version.TryParse(project.MinimumGeoStudioVersion, out var minVer) &&
                Version.TryParse(CurrentAppVersion, out var appVer) &&
                minVer > appVer)
            {
                throw new NotSupportedException(
                    $"This project requires GeoStudio v{project.MinimumGeoStudioVersion} or newer (current: v{CurrentAppVersion}).");
            }

            var missingLayers = new List<ProjectLayerDto>();
            foreach (var layer in project.Layers)
            {
                string? resolved = ResolveLayerPath(layer, projectDir);
                if (resolved != null)
                {
                    layer.FilePath = resolved;
                }
                else
                {
                    missingLayers.Add(layer);
                }
            }

            return new ProjectLoadResult
            {
                Project = project,
                MissingLayers = missingLayers
            };
        }

        public static string? ResolveLayerPath(ProjectLayerDto layer, string projectDir)
        {
            if (!string.IsNullOrWhiteSpace(layer.RelativePath) && !string.IsNullOrEmpty(projectDir))
            {
                try
                {
                    string candidate = Path.GetFullPath(Path.Combine(projectDir, layer.RelativePath));
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(layer.FilePath) && File.Exists(layer.FilePath))
            {
                return Path.GetFullPath(layer.FilePath);
            }

            return null;
        }

        public static List<RecentProjectEntry> GetRecentProjects()
        {
            try
            {
                if (!File.Exists(RecentProjectsFilePath))
                    return new List<RecentProjectEntry>();

                string json = File.ReadAllText(RecentProjectsFilePath);
                var list = JsonSerializer.Deserialize<List<RecentProjectEntry>>(json, JsonOptions)
                    ?? new List<RecentProjectEntry>();

                return list
                    .Where(e => !string.IsNullOrWhiteSpace(e.FilePath) && File.Exists(e.FilePath))
                    .OrderByDescending(e => e.LastOpened)
                    .Take(MaxRecentProjects)
                    .ToList();
            }
            catch
            {
                return new List<RecentProjectEntry>();
            }
        }

        public static void AddRecentProject(string filePath)
        {
            try
            {
                string fullPath = Path.GetFullPath(filePath);
                var list = GetRecentProjects();
                list.RemoveAll(e => string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
                list.Insert(0, new RecentProjectEntry
                {
                    Name = Path.GetFileNameWithoutExtension(fullPath),
                    FilePath = fullPath,
                    LastOpened = DateTime.UtcNow
                });

                if (list.Count > MaxRecentProjects)
                    list = list.Take(MaxRecentProjects).ToList();

                SaveRecentProjectsList(list);
            }
            catch { }
        }

        public static void RemoveRecentProject(string filePath)
        {
            try
            {
                var list = GetRecentProjects();
                list.RemoveAll(e => string.Equals(e.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
                SaveRecentProjectsList(list);
            }
            catch { }
        }

        private static void SaveRecentProjectsList(List<RecentProjectEntry> list)
        {
            string? dir = Path.GetDirectoryName(RecentProjectsFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(list, JsonOptions);
            File.WriteAllText(RecentProjectsFilePath, json);
        }
    }
}
