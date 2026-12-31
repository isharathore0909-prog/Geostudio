using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using GeoStudio.Config;
using GeoStudio.Services;

namespace GeoStudio.Python
{
    /// <summary>
    /// Shared Python executable resolution, custom config persistence, and
    /// managed PROJ/GDAL/AI environment variable injection.
    /// </summary>
    internal static class PythonEnvHelper
    {
        private static string? _cachedPythonExe;

        private static readonly string CustomConfigPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoStudio", "Config", "python_engine.json");

        public static void ClearCache() => _cachedPythonExe = null;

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

            string? custom = GetCustomPythonExecutable();
            if (!string.IsNullOrEmpty(custom)) return _cachedPythonExe = custom;

            string? managedCore = EnginePackageManager.GetEngineExecutable("core");
            if (!string.IsNullOrEmpty(managedCore)) return _cachedPythonExe = managedCore;

            if (File.Exists(ProjectPaths.Python.LocalVenvExe)) return _cachedPythonExe = ProjectPaths.Python.LocalVenvExe;
            if (File.Exists(ProjectPaths.Python.DuplicacyVenvExe)) return _cachedPythonExe = ProjectPaths.Python.DuplicacyVenvExe;

            return _cachedPythonExe = "python.exe";
        }

        public static void ConfigureProcessEnvironment(ProcessStartInfo startInfo, string pythonExe)
        {
            string pythonEnginePath = ProjectPaths.Python.EngineDir;
            if (Directory.Exists(pythonEnginePath))
            {
                string existingPath = Environment.GetEnvironmentVariable("PYTHONPATH") ?? "";
                startInfo.EnvironmentVariables["PYTHONPATH"] = $"{pythonEnginePath};{existingPath}";
            }

            string? envRoot = Path.GetDirectoryName(pythonExe);
            string managedBin = !string.IsNullOrEmpty(envRoot) ? Path.Combine(envRoot, "Library", "bin") : "";
            string managedProj = !string.IsNullOrEmpty(envRoot) ? Path.Combine(envRoot, "Library", "share", "proj") : "";
            string managedGdal = !string.IsNullOrEmpty(envRoot) ? Path.Combine(envRoot, "Library", "share", "gdal") : "";

            if (Directory.Exists(managedBin))
                startInfo.EnvironmentVariables["PATH"] = $"{managedBin};{Environment.GetEnvironmentVariable("PATH") ?? ""}";

            string maxrevProj = Path.Combine(ProjectPaths.BaseDir, "runtimes", "win-x64", "native", "maxrev.gdal.core.libshared");
            string maxrevGdal = Path.Combine(ProjectPaths.BaseDir, "runtimes", "any", "native", "gdal-data");

            if (Directory.Exists(managedProj))
            {
                startInfo.EnvironmentVariables["PROJ_LIB"] = managedProj;
                startInfo.EnvironmentVariables["PROJ_DATA"] = managedProj;
            }
            else if (File.Exists(Path.Combine(maxrevProj, "proj.db")))
            {
                startInfo.EnvironmentVariables["PROJ_LIB"] = maxrevProj;
                startInfo.EnvironmentVariables["PROJ_DATA"] = maxrevProj;
            }

            if (Directory.Exists(managedGdal))
                startInfo.EnvironmentVariables["GDAL_DATA"] = managedGdal;
            else if (Directory.Exists(maxrevGdal))
                startInfo.EnvironmentVariables["GDAL_DATA"] = maxrevGdal;

            string? aiPython = EnginePackageManager.GetEngineExecutable("ai");
            if (!string.IsNullOrEmpty(aiPython))
                startInfo.EnvironmentVariables["GEOSTUDIO_TORCH_PYTHON"] = aiPython;
        }
    }
}
