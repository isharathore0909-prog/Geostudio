using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Project
{
    public enum MissingLayerResolution
    {
        Skip,
        Locate,
        Remove
    }

    public class MissingLayerItem : INotifyPropertyChanged
    {
        private string _statusText = "Skip";
        private string? _resolvedPath;
        private MissingLayerResolution _resolution = MissingLayerResolution.Skip;

        public ProjectLayerDto LayerDto { get; }
        public string Name => LayerDto.Name;
        public string Type => LayerDto.Type.ToString();
        public string OriginalPath => LayerDto.FilePath;

        public string? ResolvedPath
        {
            get => _resolvedPath;
            set { _resolvedPath = value; OnPropertyChanged(); }
        }

        public MissingLayerResolution Resolution
        {
            get => _resolution;
            set { _resolution = value; OnPropertyChanged(); }
        }

        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; OnPropertyChanged(); }
        }

        public MissingLayerItem(ProjectLayerDto dto)
        {
            LayerDto = dto;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    public partial class MissingLayersDialog : Window
    {
        public ObservableCollection<MissingLayerItem> Items { get; } = new();

        public MissingLayersDialog(IEnumerable<ProjectLayerDto> missingLayers)
        {
            InitializeComponent();
            foreach (var dto in missingLayers)
            {
                Items.Add(new MissingLayerItem(dto));
            }
            GridMissingLayers.ItemsSource = Items;
        }

        private void BtnLocate_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not MissingLayerItem item) return;

            var dlg = new OpenFileDialog
            {
                Title = $"Locate {item.Name}",
                FileName = Path.GetFileName(item.OriginalPath),
                Filter = item.LayerDto.Type switch
                {
                    LayerType.Vector => "Vector Files (*.geojson;*.json;*.shp;*.gpkg;*.kml)|*.geojson;*.json;*.shp;*.gpkg;*.kml|All Files (*.*)|*.*",
                    LayerType.PointCloud => "Point Clouds (*.las;*.laz)|*.las;*.laz|All Files (*.*)|*.*",
                    _ => "Raster Files (*.tif;*.tiff;*.img;*.vrt;*.png;*.jpg)|*.tif;*.tiff;*.img;*.vrt;*.png;*.jpg|All Files (*.*)|*.*"
                }
            };

            if (dlg.ShowDialog() == true && File.Exists(dlg.FileName))
            {
                item.ResolvedPath = dlg.FileName;
                item.Resolution = MissingLayerResolution.Locate;
                item.StatusText = "Located";
            }
        }

        private void BtnSkip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is MissingLayerItem item)
            {
                item.ResolvedPath = null;
                item.Resolution = MissingLayerResolution.Skip;
                item.StatusText = "Skip";
            }
        }

        private void BtnRemove_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is MissingLayerItem item)
            {
                item.ResolvedPath = null;
                item.Resolution = MissingLayerResolution.Remove;
                item.StatusText = "Remove";
            }
        }

        private void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
