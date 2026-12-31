using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GeoStudio.Services
{
    public sealed class EnginePackDefinition
    {
        [JsonPropertyName("display_name")]
        public string DisplayName { get; set; } = "";

        [JsonPropertyName("description")]
        public string Description { get; set; } = "";

        [JsonPropertyName("environment")]
        public string Environment { get; set; } = "";

        [JsonPropertyName("kind")]
        public string Kind { get; set; } = "micromamba";

        [JsonPropertyName("required")]
        public bool Required { get; set; }

        [JsonPropertyName("estimated_download_mb")]
        public int EstimatedDownloadMb { get; set; }

        [JsonPropertyName("verify_executable")]
        public string VerifyExecutable { get; set; } = "";

        [JsonPropertyName("verify_imports")]
        public List<string> VerifyImports { get; set; } = new();

        [JsonPropertyName("verify_files")]
        public List<string> VerifyFiles { get; set; } = new();

        [JsonPropertyName("packages")]
        public List<string> Packages { get; set; } = new();

        [JsonPropertyName("channels")]
        public List<string> Channels { get; set; } = new();

        [JsonPropertyName("archive_name")]
        public string ArchiveName { get; set; } = "";

        [JsonPropertyName("download_url")]
        public string DownloadUrl { get; set; } = "";

        [JsonPropertyName("sha256")]
        public string Sha256 { get; set; } = "";
    }

    public sealed class EnginePacksManifest
    {
        [JsonPropertyName("engine_version")]
        public string EngineVersion { get; set; } = "1.0.0";

        [JsonPropertyName("platform")]
        public string Platform { get; set; } = "win-x64";

        [JsonPropertyName("micromamba_url")]
        public string MicromambaUrl { get; set; } = "https://micro.mamba.pm/api/micromamba/win-64/latest";

        [JsonPropertyName("channels")]
        public List<string> Channels { get; set; } = new() { "conda-forge" };

        [JsonPropertyName("packs")]
        public Dictionary<string, EnginePackDefinition> Packs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("task_pack_map")]
        public Dictionary<string, List<string>> TaskPackMap { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class InstalledPackRecord
    {
        [JsonPropertyName("pack_id")]
        public string PackId { get; set; } = "";

        [JsonPropertyName("engine_version")]
        public string EngineVersion { get; set; } = "1.0.0";

        [JsonPropertyName("installed_utc")]
        public DateTime InstalledUtc { get; set; }

        [JsonPropertyName("install_path")]
        public string InstallPath { get; set; } = "";

        [JsonPropertyName("verified")]
        public bool Verified { get; set; }
    }

    public sealed class InstalledPacksState
    {
        [JsonPropertyName("packs")]
        public Dictionary<string, InstalledPackRecord> Packs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class EnginePackStatus
    {
        public string PackId { get; init; } = "";
        public EnginePackDefinition Definition { get; init; } = new();
        public bool IsInstalled { get; init; }
        public string InstallPath { get; init; } = "";
        public long DiskSizeBytes { get; init; }
        public DateTime? InstalledUtc { get; init; }
    }
}
