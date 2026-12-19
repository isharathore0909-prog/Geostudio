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

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class SaveRasterLayerWindow : Window
    {
        private readonly LayerItem _layer;
        private readonly string _projectCrs;
        private readonly Func<double[]?>? _getMapExtent4326;
        private readonly RasterSourceMetadata _meta;
        private readonly ObservableCollection<RasterCreateOptionItem> _createOptions = new();
        private readonly ObservableCollection<RasterNoDataRange> _noDataRanges = new();

        public string ExportedFilePath { get; private set; } = string.Empty;
        public bool AddSavedFileToMap { get; private set; }

        public SaveRasterLayerWindow(
            LayerItem layer,
            string projectCrs,
            Func<double[]?>? getMapExtent4326 = null)
        {
            InitializeComponent();

            _layer = layer ?? throw new ArgumentNullException(nameof(layer));
            _projectCrs = string.IsNullOrWhiteSpace(projectCrs) ? "EPSG:4326" : projectCrs;
            _getMapExtent4326 = getMapExtent4326;

            _meta = RasterExportService.InspectRaster(layer.FilePath, layer.Crs);

            TxtLayerName.Text = SanitizeLayerName(layer.Name);
            GridCreateOptions.ItemsSource = _createOptions;
            GridNoData.ItemsSource = _noDataRanges;

            if (_meta.NoDataValue.HasValue)
            {
                string ndv = _meta.NoDataValue.Value.ToString(CultureInfo.InvariantCulture);
                _noDataRanges.Add(new RasterNoDataRange { From = ndv, To = ndv });
            }

            PopulateFormats();
            PopulateCrsList();
            PopulateLayerExtent();
            PopulateLayerResolution();
        }

        private void PopulateFormats()
        {
            var formats = RasterExportFormats.GetSupportedFormats();
            CmbFormat.ItemsSource = formats;

            var defaultFmt = formats.FirstOrDefault(f => f.GdalDriverName == "GTiff" && f.IsAvailable)
                             ?? formats.FirstOrDefault(f => f.IsAvailable)
                             ?? formats.FirstOrDefault();

            if (defaultFmt != null) CmbFormat.SelectedItem = defaultFmt;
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

            AddUnique(_meta.SourceCrs);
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

        private void PopulateLayerExtent()
        {
            if (_meta.HasGeoTransform)
            {
                TxtExtentWest.Text = _meta.West.ToString("F4", CultureInfo.InvariantCulture);
                TxtExtentSouth.Text = _meta.South.ToString("F4", CultureInfo.InvariantCulture);
                TxtExtentEast.Text = _meta.East.ToString("F4", CultureInfo.InvariantCulture);
                TxtExtentNorth.Text = _meta.North.ToString("F4", CultureInfo.InvariantCulture);
            }
            else if (_layer.BoundingBox is { Length: >= 4 })
            {
                TxtExtentWest.Text = _layer.BoundingBox[0].ToString("F6", CultureInfo.InvariantCulture);
                TxtExtentSouth.Text = _layer.BoundingBox[1].ToString("F6", CultureInfo.InvariantCulture);
                TxtExtentEast.Text = _layer.BoundingBox[2].ToString("F6", CultureInfo.InvariantCulture);
                TxtExtentNorth.Text = _layer.BoundingBox[3].ToString("F6", CultureInfo.InvariantCulture);
            }
        }

        private void PopulateLayerResolution()
        {
            if (_meta.PixelSizeX > 0 && _meta.PixelSizeY > 0)
            {
                TxtResX.Text = _meta.PixelSizeX.ToString("G8", CultureInfo.InvariantCulture);
                TxtResY.Text = _meta.PixelSizeY.ToString("G8", CultureInfo.InvariantCulture);
            }
            if (_meta.Width > 0 && _meta.Height > 0)
            {
                TxtCols.Text = _meta.Width.ToString(CultureInfo.InvariantCulture);
                TxtRows.Text = _meta.Height.ToString(CultureInfo.InvariantCulture);
            }
        }

        private void CmbFormat_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbFormat.SelectedItem is not RasterExportFormat fmt) return;
            TxtLayerName.IsEnabled = fmt.SupportsLayerName;

            if (!string.IsNullOrWhiteSpace(TxtFileName.Text))
            {
                string ext = ChkCreateVrt.IsChecked == true ? ".vrt" : fmt.Extension;
                try { TxtFileName.Text = Path.ChangeExtension(TxtFileName.Text.Trim(), ext); }
                catch { }
            }
        }

        private void ChkCreateVrt_Changed(object sender, RoutedEventArgs e)
        {
            bool vrt = ChkCreateVrt.IsChecked == true;
            CmbFormat.IsEnabled = !vrt;
            if (!string.IsNullOrWhiteSpace(TxtFileName.Text))
            {
                string ext = vrt ? ".vrt" : ((CmbFormat.SelectedItem as RasterExportFormat)?.Extension ?? ".tif");
                try { TxtFileName.Text = Path.ChangeExtension(TxtFileName.Text.Trim(), ext); }
                catch { }
            }
        }

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            var fmt = CmbFormat.SelectedItem as RasterExportFormat;
            bool vrt = ChkCreateVrt.IsChecked == true;
            string ext = vrt ? ".vrt" : (fmt?.Extension ?? ".tif");
            string filterName = vrt ? "GDAL Virtual Raster" : (fmt?.DisplayName ?? "GeoTIFF");

            var dlg = new SaveFileDialog
            {
                Title = "Save Raster Layer As...",
                Filter = $"{filterName} (*{ext})|*{ext}|All Files (*.*)|*.*",
                DefaultExt = ext,
                AddExtension = true,
                FileName = SanitizeLayerName(_layer.Name) + ext
            };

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

        private void ResolutionMode_Changed(object sender, RoutedEventArgs e)
        {
            if (TxtResX == null || TxtCols == null) return;
            bool pixelMode = RadPixelSize.IsChecked == true;
            TxtResX.IsEnabled = pixelMode;
            TxtResY.IsEnabled = pixelMode;
            TxtCols.IsEnabled = !pixelMode;
            TxtRows.IsEnabled = !pixelMode;
        }

        private void BtnLayerResolution_Click(object sender, RoutedEventArgs e)
        {
            RadPixelSize.IsChecked = true;
            PopulateLayerResolution();
        }

        private void BtnLayerSize_Click(object sender, RoutedEventArgs e)
        {
            RadDimensions.IsChecked = true;
            PopulateLayerResolution();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
