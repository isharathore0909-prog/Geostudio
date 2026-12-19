using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Models;
using GeoStudio.Services;
using GeoStudio.UI.Dialogs.Layers;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Vector
{
    public partial class SaveVectorLayerWindow : Window
    {
        private readonly LayerItem _layer;
        private readonly string _projectCrs;
        private readonly string? _inlineLayerGeoJson;
        private readonly string? _selectedFeaturesGeoJson;
        private readonly Func<double[]?>? _getMapExtent4326;
        private readonly ObservableCollection<ExportFieldOption> _fields = new();
        private readonly Dictionary<string, FrameworkElement> _layerOptionControls = new();

        public string ExportedFilePath { get; private set; } = string.Empty;
        public bool AddSavedFileToMap { get; private set; }

        public SaveVectorLayerWindow(
            LayerItem layer,
            string projectCrs,
            bool saveOnlySelectedDefault = false,
            string? selectedFeaturesGeoJson = null,
            string? inlineLayerGeoJson = null,
            Func<double[]?>? getMapExtent4326 = null)
        {
            InitializeComponent();

            _layer = layer ?? throw new ArgumentNullException(nameof(layer));
            _projectCrs = string.IsNullOrWhiteSpace(projectCrs) ? "EPSG:4326" : projectCrs;
            _selectedFeaturesGeoJson = selectedFeaturesGeoJson;
            _inlineLayerGeoJson = inlineLayerGeoJson;
            _getMapExtent4326 = getMapExtent4326;

            TxtLayerName.Text = SanitizeLayerName(layer.Name);

            bool hasSelected = !string.IsNullOrWhiteSpace(_selectedFeaturesGeoJson);
            ChkOnlySelected.IsEnabled = hasSelected;
            ChkOnlySelected.IsChecked = saveOnlySelectedDefault && hasSelected;

            PopulateFormats();
            PopulateCrsList();
            LoadSourceFields();
            PopulateLayerExtent();
        }

        private void PopulateFormats()
        {
            var formats = VectorExportService.GetSupportedFormats();
            CmbFormat.ItemsSource = formats;

            var defaultFmt = formats.FirstOrDefault(f => f.OgrDriverName == "GPKG" && f.IsAvailable)
                             ?? formats.FirstOrDefault(f => f.OgrDriverName == "GeoJSON" && f.IsAvailable)
                             ?? formats.FirstOrDefault(f => f.IsAvailable)
                             ?? formats.FirstOrDefault();

            if (defaultFmt != null)
            {
                CmbFormat.SelectedItem = defaultFmt;
            }
        }

        private void PopulateCrsList()
        {
            var items = new List<string>();
            void AddUnique(string? crs)
            {
                if (string.IsNullOrWhiteSpace(crs) || crs.Equals("Unknown", StringComparison.OrdinalIgnoreCase)) return;
                string norm = CrsService.NormalizeAuthorityId(crs);
                string name = CrsService.ResolveCrsName(norm);
                string label = string.IsNullOrWhiteSpace(name) ? norm : $"{norm} - {name}";
                if (!items.Any(i => i.StartsWith(norm + " ", StringComparison.OrdinalIgnoreCase) ||
                                    i.Equals(norm, StringComparison.OrdinalIgnoreCase)))
                {
                    items.Add(label);
                }
            }

            AddUnique(_layer.Crs);
            AddUnique(_projectCrs);
            AddUnique("EPSG:4326");
            AddUnique("EPSG:3857");

            foreach (var recent in CrsService.GetRecentCrsList().Take(6))
            {
                AddUnique(recent.AuthorityId);
            }

            CmbCrs.ItemsSource = items;
            if (items.Count > 0) CmbCrs.SelectedIndex = 0;
        }

        private void LoadSourceFields()
        {
            _fields.Clear();
            string? geoJsonForInspect = !string.IsNullOrWhiteSpace(_inlineLayerGeoJson) ? _inlineLayerGeoJson : null;
            string? pathForInspect = !string.IsNullOrWhiteSpace(_layer.FilePath) && File.Exists(_layer.FilePath)
                ? _layer.FilePath
                : _layer.GeoJsonCachePath;

            var sourceFields = VectorExportService.ReadSourceFields(pathForInspect, geoJsonForInspect);
            if (sourceFields.Count == 0 && _layer.AttributeFields != null)
            {
                foreach (var f in _layer.AttributeFields)
                {
                    sourceFields.Add(new ExportFieldOption
                    {
                        IsSelected = true,
                        SourceName = f,
                        ExportName = f,
                        FieldType = "String"
                    });
                }
            }

            foreach (var f in sourceFields) _fields.Add(f);
            GridFields.ItemsSource = _fields;
        }

        private void PopulateLayerExtent()
        {
            if (_layer.BoundingBox is { Length: >= 4 })
            {
                TxtExtentWest.Text = _layer.BoundingBox[0].ToString("F6", CultureInfo.InvariantCulture);
                TxtExtentSouth.Text = _layer.BoundingBox[1].ToString("F6", CultureInfo.InvariantCulture);
                TxtExtentEast.Text = _layer.BoundingBox[2].ToString("F6", CultureInfo.InvariantCulture);
                TxtExtentNorth.Text = _layer.BoundingBox[3].ToString("F6", CultureInfo.InvariantCulture);
            }
        }

        private void CmbFormat_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbFormat.SelectedItem is not VectorExportFormat fmt) return;

            TxtLayerName.IsEnabled = fmt.SupportsLayerName;
            CmbEncoding.IsEnabled = fmt.SupportsEncoding;

            if (!string.IsNullOrWhiteSpace(TxtFileName.Text))
            {
                try { TxtFileName.Text = Path.ChangeExtension(TxtFileName.Text.Trim(), fmt.Extension); }
                catch { }
            }

            BuildLayerOptionsUi(fmt);
        }

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            var fmt = CmbFormat.SelectedItem as VectorExportFormat;
            string ext = fmt?.Extension ?? ".gpkg";
            string filterName = fmt?.DisplayName ?? "GeoPackage";

            var dlg = new SaveFileDialog
            {
                Title = "Save Layer As...",
                Filter = $"{filterName} (*{ext})|*{ext}|All Files (*.*)|*.*",
                DefaultExt = ext,
                AddExtension = true,
                FileName = SanitizeLayerName(_layer.Name) + ext
            };

            if (!string.IsNullOrWhiteSpace(TxtFileName.Text))
            {
                try
                {
                    string dir = Path.GetDirectoryName(TxtFileName.Text.Trim()) ?? "";
                    if (Directory.Exists(dir)) dlg.InitialDirectory = dir;
                    dlg.FileName = Path.GetFileName(TxtFileName.Text.Trim());
                }
                catch { }
            }

            if (dlg.ShowDialog(this) == true) TxtFileName.Text = dlg.FileName;
        }

        private void TxtFileName_TextChanged(object sender, TextChangedEventArgs e)
        {
            BtnOk.IsEnabled = !string.IsNullOrWhiteSpace(TxtFileName.Text);
        }

        private void BtnSelectCrs_Click(object sender, RoutedEventArgs e)
        {
            string current = ExtractCrsCode(CmbCrs.Text);
            var dlg = new SetLayerCrsWindow(_layer.Name, current) { Owner = this };
            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.SelectedCrs))
            {
                CmbCrs.Text = string.IsNullOrWhiteSpace(dlg.SelectedCrsName)
                    ? dlg.SelectedCrs
                    : $"{dlg.SelectedCrs} - {dlg.SelectedCrsName}";
            }
        }

        private void BtnSelectAllFields_Click(object sender, RoutedEventArgs e)
        {
            foreach (var f in _fields) f.IsSelected = true;
            GridFields.Items.Refresh();
        }

        private void BtnDeselectAllFields_Click(object sender, RoutedEventArgs e)
        {
            foreach (var f in _fields) f.IsSelected = false;
            GridFields.Items.Refresh();
        }

        private void ChkUseExtent_Changed(object sender, RoutedEventArgs e)
        {
            if (PanelExtentInputs != null)
            {
                PanelExtentInputs.IsEnabled = ChkUseExtent.IsChecked == true;
                ChkUseExtent.Content = ChkUseExtent.IsChecked == true
                    ? "Extent (custom WGS84 filter)"
                    : "Extent (current: none)";
            }
        }

        private void BtnExtentFromLayer_Click(object sender, RoutedEventArgs e) => PopulateLayerExtent();

        private void BtnExtentFromMap_Click(object sender, RoutedEventArgs e)
        {
            var ext = _getMapExtent4326?.Invoke();
            if (ext is { Length: >= 4 })
            {
                TxtExtentWest.Text = ext[0].ToString("F6", CultureInfo.InvariantCulture);
                TxtExtentSouth.Text = ext[1].ToString("F6", CultureInfo.InvariantCulture);
                TxtExtentEast.Text = ext[2].ToString("F6", CultureInfo.InvariantCulture);
                TxtExtentNorth.Text = ext[3].ToString("F6", CultureInfo.InvariantCulture);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
