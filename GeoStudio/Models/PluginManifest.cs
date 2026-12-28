using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace GeoStudio.Models
{
    public enum PluginStatus
    {
        NotInstalled,
        Installing,
        Installed,
        Disabled
    }

    public class PluginManifest : INotifyPropertyChanged
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Version { get; set; } = "1.0.0";
        public string Author { get; set; } = "GeoStudio Community";
        public string Category { get; set; } = "General";
        public string Description { get; set; } = string.Empty;
        public string IconEmoji { get; set; } = "🧩";
        public string IconPath { get; set; } = string.Empty;
        public double DownloadSizeMb { get; set; } = 0.0;
        public string EngineType { get; set; } = "Python";
        public List<string> Dependencies { get; set; } = new();
        public List<string> AssociatedRibbonPanels { get; set; } = new();
        public List<string> Tasks { get; set; } = new();
        public string PackagePath { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public bool IsBuiltIn { get; set; } = false;
        public bool IsInCatalog { get; set; } = false;
        public string? InstallPath { get; set; }

        private PluginStatus _status = PluginStatus.NotInstalled;
        public PluginStatus Status
        {
            get => _status;
            set
            {
                if (_status != value)
                {
                    _status = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsInstalled));
                    OnPropertyChanged(nameof(IsInstalledOnDisk));
                    OnPropertyChanged(nameof(IsEnabled));
                    OnPropertyChanged(nameof(ActionButtonText));
                    OnPropertyChanged(nameof(StatusBadgeText));
                    OnPropertyChanged(nameof(StatusBadgeColor));
                }
            }
        }

        private string _statusMessage = string.Empty;
        public string StatusMessage
        {
            get => _statusMessage;
            set
            {
                if (_statusMessage != value)
                {
                    _statusMessage = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ActionButtonText));
                }
            }
        }

        public bool IsInstalled => Status == PluginStatus.Installed || Status == PluginStatus.Disabled;
        public bool IsEnabled => Status == PluginStatus.Installed;
        public bool IsInstalledOnDisk => !string.IsNullOrEmpty(InstallPath) && Directory.Exists(InstallPath);

        public string ActionButtonText => Status switch
        {
            PluginStatus.Installed or PluginStatus.Disabled => "Uninstall",
            PluginStatus.Installing => string.IsNullOrWhiteSpace(StatusMessage) ? "Installing..." : StatusMessage,
            _ => "Install"
        };

        public string StatusBadgeText => Status switch
        {
            PluginStatus.Installed => "ACTIVE",
            PluginStatus.Disabled => "DISABLED",
            PluginStatus.Installing => "INSTALLING",
            _ => "AVAILABLE"
        };

        public string StatusBadgeColor => Status switch
        {
            PluginStatus.Installed => "#10B981",
            PluginStatus.Disabled => "#94A3B8",
            PluginStatus.Installing => "#F59E0B",
            _ => "#64748B"
        };

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }
}
