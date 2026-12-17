using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Hydrology.Models;
using GeoStudio.Hydrology.Services;
using GeoStudio.Models;
using GeoStudio.Python;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs.Hydrology
{
    public partial class RechargeBoqWindow : Window
    {
        private StructureEstimate? _lastEstimate;

        private sealed class LayerOption
        {
            public string Name { get; set; } = string.Empty;
            public string FilePath { get; set; } = string.Empty;
        }

        public RechargeBoqWindow()
        {
            InitializeComponent();
            Loaded += (_, _) => PopulateLayerDropdowns();
            ComputeCurrentBoq();
        }

        private void PopulateLayerDropdowns()
        {
            var mainWin = Owner as MainWindow ?? Application.Current.MainWindow as MainWindow;
            var allLayers = mainWin?.Layers?.Where(l => !string.IsNullOrEmpty(l.FilePath)).ToList() ?? new List<LayerItem>();

            var rasterLayers = allLayers.Where(l => l.Type == LayerType.Raster || l.Type == LayerType.Elevation).ToList();
            var vectorLayers = allLayers.Where(l => l.Type == LayerType.Vector).ToList();

            FillCombo(CmbDemLayer, rasterLayers);
            FillCombo(CmbSlopeLayer, rasterLayers);
            FillCombo(CmbStreamsLayer, vectorLayers);
            FillCombo(CmbCatchmentLayer, vectorLayers);
            FillCombo(CmbLulcLayer, allLayers);
            FillCombo(CmbExistingLayer, vectorLayers);
            FillCombo(CmbAquiferLayer, vectorLayers);
            FillCombo(CmbCanalsLayer, vectorLayers);
            FillCombo(CmbKhasaraLayer, vectorLayers);

            AutoSelectByKeyword(CmbSlopeLayer, "slope");
            AutoSelectByKeyword(CmbDemLayer, "dem");
            AutoSelectByKeyword(CmbStreamsLayer, "drainage", "stream");
            AutoSelectByKeyword(CmbCatchmentLayer, "watershed", "catchment", "basin");
            AutoSelectByKeyword(CmbLulcLayer, "lulc");
        }

        private static void AutoSelectByKeyword(ComboBox combo, params string[] keywords)
        {
            for (int i = 1; i < combo.Items.Count; i++)
            {
                if (combo.Items[i] is LayerOption opt && keywords.Any(k => opt.Name.Contains(k, StringComparison.OrdinalIgnoreCase)))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
        }

        private static void FillCombo(ComboBox combo, List<LayerItem> layers)
        {
            combo.Items.Clear();
            combo.Items.Add(new LayerOption { Name = "(None)", FilePath = string.Empty });
            foreach (var l in layers)
            {
                combo.Items.Add(new LayerOption { Name = l.Name, FilePath = l.FilePath });
            }
            combo.SelectedIndex = 0;
        }

        private static void BrowseAndSelect(ComboBox combo, string filter)
        {
            if (FileDialogHelper.PromptOpen(filter) is not { } path) return;
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (combo.Items[i] is LayerOption opt && string.Equals(opt.FilePath, path, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            var added = new LayerOption { Name = Path.GetFileName(path), FilePath = path };
            combo.Items.Add(added);
            combo.SelectedItem = added;
        }

        private static string GetSelectedPath(ComboBox combo) =>
            (combo.SelectedItem as LayerOption)?.FilePath ?? string.Empty;

        private void BtnBrowseDem_Click(object sender, RoutedEventArgs e) =>
            BrowseAndSelect(CmbDemLayer, "GeoTIFF Raster (*.tif;*.tiff)|*.tif;*.tiff|All Files (*.*)|*.*");

        private void BtnBrowseSlope_Click(object sender, RoutedEventArgs e) =>
            BrowseAndSelect(CmbSlopeLayer, "GeoTIFF Raster (*.tif;*.tiff)|*.tif;*.tiff|All Files (*.*)|*.*");

        private void BtnBrowseStreams_Click(object sender, RoutedEventArgs e) =>
            BrowseAndSelect(CmbStreamsLayer, "Vector Layers (*.geojson;*.json;*.shp;*.gpkg)|*.geojson;*.json;*.shp;*.gpkg|All Files (*.*)|*.*");

        private void BtnBrowseCatchment_Click(object sender, RoutedEventArgs e) =>
            BrowseAndSelect(CmbCatchmentLayer, "Vector Layers (*.geojson;*.json;*.shp;*.gpkg)|*.geojson;*.json;*.shp;*.gpkg|All Files (*.*)|*.*");

        private void BtnBrowseLulc_Click(object sender, RoutedEventArgs e) =>
            BrowseAndSelect(CmbLulcLayer, "GIS Layers (*.geojson;*.json;*.shp;*.gpkg;*.tif;*.tiff)|*.geojson;*.json;*.shp;*.gpkg;*.tif;*.tiff|All Files (*.*)|*.*");

        private void BtnBrowseExisting_Click(object sender, RoutedEventArgs e) =>
            BrowseAndSelect(CmbExistingLayer, "Vector Layers (*.geojson;*.json;*.shp;*.gpkg)|*.geojson;*.json;*.shp;*.gpkg|All Files (*.*)|*.*");

        private void BtnBrowseKhasara_Click(object sender, RoutedEventArgs e) =>
            BrowseAndSelect(CmbKhasaraLayer, "Vector Layers (*.geojson;*.json;*.shp;*.gpkg)|*.geojson;*.json;*.shp;*.gpkg|All Files (*.*)|*.*");

        private void BtnBrowseAquifer_Click(object sender, RoutedEventArgs e) =>
            BrowseAndSelect(CmbAquiferLayer, "Vector Layers (*.geojson;*.json;*.shp;*.gpkg)|*.geojson;*.json;*.shp;*.gpkg|All Files (*.*)|*.*");

        private void BtnBrowseCanals_Click(object sender, RoutedEventArgs e) =>
            BrowseAndSelect(CmbCanalsLayer, "Vector Layers (*.geojson;*.json;*.shp;*.gpkg)|*.geojson;*.json;*.shp;*.gpkg|All Files (*.*)|*.*");

        private async void BtnRunRecommend_Click(object sender, RoutedEventArgs e)
        {
            string demPath = GetSelectedPath(CmbDemLayer);
            string slopePath = GetSelectedPath(CmbSlopeLayer);
            string streamsPath = GetSelectedPath(CmbStreamsLayer);
            string catchmentPath = GetSelectedPath(CmbCatchmentLayer);
            string lulcPath = GetSelectedPath(CmbLulcLayer);
            string existingPath = GetSelectedPath(CmbExistingLayer);
            string aquiferPath = GetSelectedPath(CmbAquiferLayer);
            string canalsPath = GetSelectedPath(CmbCanalsLayer);
            string khasaraPath = GetSelectedPath(CmbKhasaraLayer);

            if (string.IsNullOrWhiteSpace(demPath) &&
                string.IsNullOrWhiteSpace(streamsPath) &&
                string.IsNullOrWhiteSpace(lulcPath) &&
                string.IsNullOrWhiteSpace(catchmentPath))
            {
                MessageBox.Show("Please select at least one input GIS layer (Stream Network, LULC, Catchment, or DEM).", "Missing Input Layers", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            BtnRunRecommend.IsEnabled = false;
            BtnRunRecommend.Content = "Running...";

            try
            {
                string outDir = Path.Combine(Path.GetTempPath(), "GeoStudio", Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(outDir);

                var req = new LayerRecommendationRequest
                {
                    DemPath = demPath,
                    SlopePath = slopePath,
                    StreamsPath = streamsPath,
                    CatchmentPath = catchmentPath,
                    LulcPath = lulcPath,
                    ExistingStructuresPath = string.IsNullOrWhiteSpace(existingPath) ? null : existingPath,
                    AquiferPath = string.IsNullOrWhiteSpace(aquiferPath) ? null : aquiferPath,
                    CanalsPath = string.IsNullOrWhiteSpace(canalsPath) ? null : canalsPath,
                    KhasaraPath = string.IsNullOrWhiteSpace(khasaraPath) ? null : khasaraPath,
                    ActivityFilter = ChkWhsOnly.IsChecked == true ? "whs_only" : "all",
                    IsUavProject = ChkUavProject.IsChecked == true,
                    OutputGeoJsonPath = Path.Combine(outDir, "recommended_recharge_structures.geojson")
                };

                var res = await PythonPipelineService.RecommendRechargeFromLayersAsync(req, (pct, msg) =>
                {
                    Dispatcher.Invoke(() => BtnRunRecommend.Content = $"Running ({pct}%)...");
                });

                if (!res.Success)
                {
                    MessageBox.Show($"Recommendation failed:\n{res.ErrorMessage}", "Recommendation Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (!string.IsNullOrWhiteSpace(res.OutputData))
                {
                    using var doc = JsonDocument.Parse(res.OutputData);
                    var root = doc.RootElement;
                    string outPath = root.TryGetProperty("output_path", out var op) ? (op.GetString() ?? "") : "";
                    int total = root.TryGetProperty("total_features", out var tf) ? tf.GetInt32() : 0;

                    if (!string.IsNullOrEmpty(outPath) && File.Exists(outPath))
                    {
                        var mainWin = Owner as MainWindow ?? Application.Current.MainWindow as MainWindow;
                        mainWin?.LoadVectorFile(outPath, zoomTo: true);
                    }
                    else
                    {
                        MessageBox.Show($"Completed ({total} features), but output layer file was not found.", "Recommendation Complete", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnRunRecommend.Content = "⚡ Recommend";
                BtnRunRecommend.IsEnabled = true;
            }
        }

        private void ComboStructureType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TxtLength == null || TxtHeight == null || TxtWidth == null || TxtFoundation == null) return;

            switch (ComboStructureType.SelectedIndex)
            {
                case 0: // Check Dam
                    LblLength.Text = "Length / Span (m):"; LblHeight.Text = "Weir Height (m):"; LblWidth.Text = "Top Width (m):"; LblFoundation.Text = "Foundation Depth (m):";
                    TxtLength.Text = "25.0"; TxtHeight.Text = "2.5"; TxtWidth.Text = "1.8"; TxtFoundation.Text = "1.2";
                    break;
                case 1: // Percolation Tank
                    LblLength.Text = "Bund Length (m):"; LblHeight.Text = "Bund Height (m):"; LblWidth.Text = "Crest Width (m):"; LblFoundation.Text = "Cut-off Depth (m):";
                    TxtLength.Text = "80.0"; TxtHeight.Text = "3.5"; TxtWidth.Text = "2.5"; TxtFoundation.Text = "1.2";
                    break;
                case 2: // Farm Pond
                    LblLength.Text = "Pond Side (m):"; LblHeight.Text = "Excav. Depth (m):"; LblWidth.Text = "Berm Width (m):"; LblFoundation.Text = "Liner Thick (m):";
                    TxtLength.Text = "20.0"; TxtHeight.Text = "3.0"; TxtWidth.Text = "1.5"; TxtFoundation.Text = "0.0";
                    break;
                case 3: // Mini Percolation Tank
                    LblLength.Text = "Pit Side (m):"; LblHeight.Text = "Depth (m):"; LblWidth.Text = "Berm Width (m):"; LblFoundation.Text = "Trench Depth (m):";
                    TxtLength.Text = "15.0"; TxtHeight.Text = "2.0"; TxtWidth.Text = "2.0"; TxtFoundation.Text = "0.8";
                    break;
                case 4: // Anicut
                    LblLength.Text = "Anicut Span (m):"; LblHeight.Text = "Spillway Ht (m):"; LblWidth.Text = "Top Width (m):"; LblFoundation.Text = "Cutoff Depth (m):";
                    TxtLength.Text = "35.0"; TxtHeight.Text = "3.0"; TxtWidth.Text = "2.2"; TxtFoundation.Text = "1.5";
                    break;
                case 5: // Recharge Shaft
                    LblLength.Text = "Filter Pit Side (m):"; LblHeight.Text = "Bore Depth (m):"; LblWidth.Text = "Bore Dia (m):"; LblFoundation.Text = "Pit Depth (m):";
                    TxtLength.Text = "3.5"; TxtHeight.Text = "30.0"; TxtWidth.Text = "0.45"; TxtFoundation.Text = "1.5";
                    break;
                case 6: // Tanka
                    LblLength.Text = "Dia / Side (m):"; LblHeight.Text = "Tank Depth (m):"; LblWidth.Text = "Agor Radius (m):"; LblFoundation.Text = "Floor Bed (m):";
                    TxtLength.Text = "4.0"; TxtHeight.Text = "3.5"; TxtWidth.Text = "4.0"; TxtFoundation.Text = "0.5";
                    break;
                case 7: // Macro Storage Tank
                    LblLength.Text = "Dam Length (m):"; LblHeight.Text = "Dam Height (m):"; LblWidth.Text = "Crest Width (m):"; LblFoundation.Text = "Key Trench (m):";
                    TxtLength.Text = "150.0"; TxtHeight.Text = "5.0"; TxtWidth.Text = "3.5"; TxtFoundation.Text = "1.8";
                    break;
            }
            ComputeCurrentBoq();
        }

        private void BtnCompute_Click(object sender, RoutedEventArgs e) => ComputeCurrentBoq();

        private void ComputeCurrentBoq()
        {
            if (GridBoq == null || TxtLength == null) return;
            try
            {
                var type = ComboStructureType.SelectedIndex switch
                {
                    0 => RechargeStructureType.CheckDam,
                    1 => RechargeStructureType.PercolationPond,
                    2 => RechargeStructureType.FarmPond,
                    3 => RechargeStructureType.MiniPercolationTank,
                    4 => RechargeStructureType.Anicut,
                    5 => RechargeStructureType.RechargeShaft,
                    6 => RechargeStructureType.Tanka,
                    7 => RechargeStructureType.MacroStorageTank,
                    _ => RechargeStructureType.CheckDam
                };

                double.TryParse(TxtLength.Text, out double L);
                double.TryParse(TxtHeight.Text, out double H);
                double.TryParse(TxtWidth.Text, out double W);
                double.TryParse(TxtFoundation.Text, out double F);

                if (L <= 0) L = 10.0;
                if (H <= 0) H = 2.0;
                if (W <= 0) W = 1.0;

                _lastEstimate = RechargeBoqService.Instance.CalculateBoq(type, L, H, W, F);
                GridBoq.ItemsSource = _lastEstimate.Items;
                TxtStorageCapacity.Text = $"Est. Storage Capacity: {_lastEstimate.StorageCapacityTcm:F2} TCM (Thousand m³)";
                TxtTotalCost.Text = $"Total Cost: ₹ {_lastEstimate.TotalEstimatedCostInr:N0}";
            }
            catch { }
        }

        private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (_lastEstimate == null) return;
            if (FileDialogHelper.PromptSave("CSV Spreadsheet (*.csv)|*.csv", $"BOQ_{_lastEstimate.Type}.csv") is not { } savePath)
                return;

            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"GeoStudio Artificial Recharge BOQ Estimate - {_lastEstimate.StructureName}");
                sb.AppendLine($"Dimensions: L={_lastEstimate.LengthMeters}m, H={_lastEstimate.HeightMeters}m, W={_lastEstimate.TopWidthMeters}m, F={_lastEstimate.FoundationDepthMeters}m");
                sb.AppendLine($"Estimated Storage Capacity: {_lastEstimate.StorageCapacityTcm:F2} TCM");
                sb.AppendLine();
                sb.AppendLine("ItemNo,Description,Quantity,Unit,UnitRate_INR,TotalCost_INR");

                foreach (var item in _lastEstimate.Items)
                {
                    sb.AppendLine($"{item.ItemNo},\"{item.ItemDescription}\",{item.Quantity:F2},{item.Unit},{item.UnitRateInr:F2},{item.TotalCostInr:F2}");
                }

                sb.AppendLine($",,,,SubTotal,{_lastEstimate.SubTotalInr:F2}");
                sb.AppendLine($",,,,Total (incl. 5% Contingencies & QC),{_lastEstimate.TotalEstimatedCostInr:F2}");

                File.WriteAllText(savePath, sb.ToString(), Encoding.UTF8);
                MessageBox.Show($"BOQ successfully exported to:\n{savePath}", "Export Successful", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to export CSV: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
    }
}
