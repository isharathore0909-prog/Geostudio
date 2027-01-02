using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
            public override string ToString() => Name;
        }

        public RechargeBoqWindow()
        {
            InitializeComponent();
            Loaded += (_, _) => PopulateLayerDropdowns();
            ComputeCurrentBoq();
            InitializeStructureExplorers();
            UpdateRuleExplorer();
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

        private sealed class StructureExplorerItem : INotifyPropertyChanged
        {
            public static string[] AllLandCategories { get; } =
            {
                "Non Arable", "Arable", "Forest", "Pasture", "Existing Water Body", "Junction"
            };

            public string[] LandCategories => AllLandCategories;

            public string Source { get; init; } = string.Empty;
            public string Key { get; init; } = string.Empty;
            public string DisplayName { get; init; } = string.Empty;
            public string Category { get; init; } = string.Empty;
            public string Representation { get; init; } = string.Empty;
            public string RuleNote { get; init; } = string.Empty;
            public double DefaultCatchmentHa { get; init; }
            public double DefaultSlopePct { get; init; }
            public int DefaultStreamOrder { get; init; }
            public double DefaultFlowLenM { get; init; }
            public string DefaultLandCategory { get; init; } = "Non Arable";
            public Func<double, double, int, double, string, bool, (bool Match, string Hint)> Evaluator { get; init; } =
                (_, _, _, _, _, _) => (false, string.Empty);

            private double _catchmentHa;
            private double _slopePct;
            private int _streamOrder;
            private double _flowLenM;
            private string _landCategory = "Non Arable";
            private bool _whsOnly;

            public double CatchmentHa
            {
                get => _catchmentHa;
                set { if (Math.Abs(_catchmentHa - value) > 1e-6) { _catchmentHa = value; OnPropertyChanged(nameof(CatchmentHa)); OnPropertyChanged(nameof(CatchmentLabel)); RefreshEvaluation(); } }
            }

            public double SlopePct
            {
                get => _slopePct;
                set { if (Math.Abs(_slopePct - value) > 1e-6) { _slopePct = value; OnPropertyChanged(nameof(SlopePct)); OnPropertyChanged(nameof(SlopeLabel)); RefreshEvaluation(); } }
            }

            public int StreamOrder
            {
                get => _streamOrder;
                set { if (_streamOrder != value) { _streamOrder = value; OnPropertyChanged(nameof(StreamOrder)); OnPropertyChanged(nameof(StreamOrderLabel)); RefreshEvaluation(); } }
            }

            public double FlowLenM
            {
                get => _flowLenM;
                set { if (Math.Abs(_flowLenM - value) > 1e-6) { _flowLenM = value; OnPropertyChanged(nameof(FlowLenM)); OnPropertyChanged(nameof(FlowLenLabel)); RefreshEvaluation(); } }
            }

            public string LandCategory
            {
                get => _landCategory;
                set { if (_landCategory != value && value != null) { _landCategory = value; OnPropertyChanged(nameof(LandCategory)); RefreshEvaluation(); } }
            }

            public bool IsMatch { get; private set; }
            public double Score { get; private set; }
            public string AnalysisHint { get; private set; } = string.Empty;

            public string CatchmentLabel => $"{Math.Round(_catchmentHa, 1):F1} Ha";
            public string SlopeLabel => $"{Math.Round(_slopePct, 1):F1} %";
            public string StreamOrderLabel => _streamOrder == 0 ? "0 (None)" : $"Order {_streamOrder}";
            public string FlowLenLabel => $"{Math.Round(_flowLenM, 0):F0} m";

            public string StatusText => IsMatch ? $"✓ Match · {Score:F1}" : "✗ Outside Rule";
            public Brush StatusBackground => IsMatch ? new SolidColorBrush(Color.FromRgb(220, 252, 231)) : new SolidColorBrush(Color.FromRgb(241, 245, 249));
            public Brush StatusBorderBrush => IsMatch ? new SolidColorBrush(Color.FromRgb(134, 239, 172)) : new SolidColorBrush(Color.FromRgb(203, 213, 225));
            public Brush StatusForeground => IsMatch ? new SolidColorBrush(Color.FromRgb(22, 101, 52)) : new SolidColorBrush(Color.FromRgb(100, 116, 139));
            public Brush CardBorderBrush => IsMatch ? new SolidColorBrush(Color.FromRgb(187, 247, 208)) : new SolidColorBrush(Color.FromRgb(226, 232, 240));
            public Brush HintForeground => IsMatch ? new SolidColorBrush(Color.FromRgb(21, 128, 61)) : new SolidColorBrush(Color.FromRgb(185, 28, 28));

            public Action? OnEvaluated { get; set; }

            public void ResetToDefaults(bool whsOnly)
            {
                _catchmentHa = DefaultCatchmentHa;
                _slopePct = DefaultSlopePct;
                _streamOrder = DefaultStreamOrder;
                _flowLenM = DefaultFlowLenM;
                _landCategory = DefaultLandCategory;
                _whsOnly = whsOnly;
                NotifyAllValues();
                RefreshEvaluation(notifySummary: false);
            }

            public void ApplyValues(double catchHa, double slopePct, int order, double flowLen, string landCat, bool whsOnly)
            {
                _catchmentHa = catchHa;
                _slopePct = slopePct;
                _streamOrder = order;
                _flowLenM = flowLen;
                _landCategory = landCat;
                _whsOnly = whsOnly;
                NotifyAllValues();
                RefreshEvaluation(notifySummary: false);
            }

            public void SetWhsOnly(bool whsOnly)
            {
                _whsOnly = whsOnly;
                RefreshEvaluation(notifySummary: false);
            }

            private void NotifyAllValues()
            {
                OnPropertyChanged(nameof(CatchmentHa));
                OnPropertyChanged(nameof(CatchmentLabel));
                OnPropertyChanged(nameof(SlopePct));
                OnPropertyChanged(nameof(SlopeLabel));
                OnPropertyChanged(nameof(StreamOrder));
                OnPropertyChanged(nameof(StreamOrderLabel));
                OnPropertyChanged(nameof(FlowLenM));
                OnPropertyChanged(nameof(FlowLenLabel));
                OnPropertyChanged(nameof(LandCategory));
            }

            private void RefreshEvaluation(bool notifySummary = true)
            {
                double c = Math.Round(_catchmentHa, 1);
                double s = Math.Round(_slopePct, 1);
                double f = Math.Round(_flowLenM, 0);
                var (ok, hint) = Evaluator(c, s, _streamOrder, f, _landCategory, _whsOnly);
                IsMatch = ok;
                Score = ScoreRuleCandidate(Key, s, c, Math.Max(_streamOrder, 1), f);
                AnalysisHint = ok ? "Qualifies under MJSY rules" : hint;

                OnPropertyChanged(nameof(IsMatch));
                OnPropertyChanged(nameof(Score));
                OnPropertyChanged(nameof(AnalysisHint));
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusBackground));
                OnPropertyChanged(nameof(StatusBorderBrush));
                OnPropertyChanged(nameof(StatusForeground));
                OnPropertyChanged(nameof(CardBorderBrush));
                OnPropertyChanged(nameof(HintForeground));

                if (notifySummary) OnEvaluated?.Invoke();
            }

            public event PropertyChangedEventHandler? PropertyChanged;
            private void OnPropertyChanged(string prop) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
        }

        private List<StructureExplorerItem> _structureExplorers = new();

        private static readonly Dictionary<string, (double IdealCatch, double Lo, double Hi, double Wc, double Ws, double Wo)> _priorityPrefs = new()
        {
            ["Percolation Tank"]              = (500.0, 0.0, 6.0, 0.50, 0.35, 0.15),
            ["Mini Percolation Tank"]         = (20.0,  0.0, 6.0, 0.50, 0.35, 0.15),
            ["Gabion Structure"]              = (50.0,  2.0, 5.0, 0.50, 0.35, 0.15),
            ["LSCD"]                          = (100.0, 6.0, 25.0, 0.20, 0.65, 0.15),
            ["Sub Surface Barrier"]           = (100.0, 0.0, 2.0, 0.50, 0.30, 0.20),
            ["Pakka Checkdam"]                = (100.0, 2.0, 3.0, 0.50, 0.30, 0.20),
            ["Anicut"]                        = (500.0, 2.0, 3.0, 0.50, 0.30, 0.20),
            ["Micro Storage Tank"]            = (2000.0, 2.0, 3.0, 0.60, 0.20, 0.20),
            ["Water Harvesting Structure"]    = (100.0, 2.0, 5.0, 0.50, 0.30, 0.20),
            ["Nadi/WHS Deepening/De-Silting"] = (5.0,   0.0, 3.0, 0.85, 0.05, 0.10),
            ["Sunken Pond"]                   = (10.0,  0.0, 3.0, 0.70, 0.30, 0.00),
            ["Johad"]                         = (50.0,  0.0, 3.0, 0.70, 0.30, 0.00),
            ["Farm Pond / Khet Talai"]        = (5.0,   0.0, 3.0, 0.70, 0.30, 0.00),
            ["Khadin"]                        = (10.0,  0.0, 2.0, 0.70, 0.30, 0.00),
            ["Staggered Trench"]              = (5.0,   6.0, 20.0, 0.40, 0.60, 0.00),
            ["Contour Continuous Trench (CCT)"] = (5.0, 0.0, 6.0, 0.60, 0.40, 0.00),
            ["Deep CCT"]                      = (5.0,   0.0, 3.0, 0.60, 0.40, 0.00),
            ["Field Bunding"]                 = (5.0,   0.0, 6.0, 0.60, 0.40, 0.00),
            ["PRT"]                           = (5.0,   1.0, 3.0, 0.60, 0.40, 0.00),
            ["Bank Stabilisation"]            = (500.0, 0.0, 5.0, 0.50, 0.20, 0.30),
            ["Afforestation"]                 = (20.0,  0.0, 20.0, 1.00, 0.00, 0.00),
            ["Pasture Development"]           = (20.0,  0.0, 20.0, 1.00, 0.00, 0.00),
        };

        private static double ScoreRuleCandidate(string activity, double slopePct, double catchHa, int order, double flowLen)
        {
            var (idealC, lo, hi, wc, ws, wo) = _priorityPrefs.TryGetValue(activity, out var p)
                ? p
                : (100.0, 0.0, 6.0, 0.5, 0.35, 0.15);
            double cScore = Math.Min(1.0, Math.Log(1.0 + Math.Max(0.0, catchHa)) / Math.Log(1.0 + Math.Max(idealC, 1e-6)));
            double span = Math.Max(hi - lo, 1e-6);
            double sScore = Math.Min(1.0, Math.Max(0.0, (slopePct - lo) / span));
            double oScore = Math.Min(Math.Max(order, 1), 4.0) / 4.0 * 0.8 + Math.Min(Math.Max(flowLen, 0.0) / 1000.0, 1.0) * 0.2;
            return Math.Round(100.0 * (wc * cScore + ws * sScore + wo * oScore), 2);
        }

        private void InitializeStructureExplorers()
        {
            bool whsOnly = ChkWhsOnly?.IsChecked == true;
            static bool TankLand(string lc) => lc != "Arable" && lc != "Existing Water Body";

            _structureExplorers = new List<StructureExplorerItem>
            {
                new()
                {
                    Source = "Stream", Key = "Bank Stabilisation", DisplayName = "Bank Stabilisation",
                    Category = "DLT / Conservation-DLT", Representation = "Line & 01 Pt / 600 m",
                    RuleNote = "(Order ≥ 3 or Flow ≥ 500 m), Slope ≤ 5%",
                    DefaultCatchmentHa = 100, DefaultSlopePct = 2.5, DefaultStreamOrder = 3, DefaultFlowLenM = 600, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => w ? (false, "Hidden by WHS Only") : o < 1 ? (false, "Needs Stream Order ≥ 1") : s > 5.0 ? (false, "Needs Slope ≤ 5%") : (o < 3 && f < 500.0) ? (false, "Needs Order ≥ 3 or Flow ≥ 500 m") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "Sub Surface Barrier", DisplayName = "Sub Surface Barrier",
                    Category = "DLT / Conservation-DLT", Representation = "Point",
                    RuleNote = "Order 1–2, Slope ≤ 2%",
                    DefaultCatchmentHa = 40, DefaultSlopePct = 1.5, DefaultStreamOrder = 2, DefaultFlowLenM = 400, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => o is < 1 or > 2 ? (false, "Needs Stream Order 1–2") : s > 2.0 ? (false, "Needs Slope ≤ 2%") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "Gabion Structure", DisplayName = "Gabion Structure",
                    Category = "DLT / Conservation-DLT", Representation = "Point",
                    RuleNote = "Order 1–2, Slope 2–5%, Catch 20–50 Ha",
                    DefaultCatchmentHa = 35, DefaultSlopePct = 3.5, DefaultStreamOrder = 2, DefaultFlowLenM = 400, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => o is < 1 or > 2 ? (false, "Needs Stream Order 1–2") : (s < 2.0 || s > 5.0) ? (false, "Needs Slope 2–5%") : (c <= 20.0 || c > 50.0) ? (false, "Needs Catch > 20–50 Ha") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "Mini Percolation Tank", DisplayName = "Mini Percolation Tank (MPT)",
                    Category = "Non Arable / Water Harvesting", Representation = "Point",
                    RuleNote = "Order 1 (≤5 Ha) or 2 (10–20 Ha), Slope ≤ 6%, Non-Arable",
                    DefaultCatchmentHa = 15, DefaultSlopePct = 3.0, DefaultStreamOrder = 2, DefaultFlowLenM = 300, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => !TankLand(lc) ? (false, "Needs Non-Arable/Forest/Pasture") : s > 6.0 ? (false, "Needs Slope ≤ 6%") : !((o == 1 && c <= 5.0) || (o == 2 && c is >= 10.0 and <= 20.0)) ? (false, "Needs Order 1 (≤5 Ha) or 2 (10–20 Ha)") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "LSCD", DisplayName = "LSCD",
                    Category = "DLT / Conservation-DLT", Representation = "Point",
                    RuleNote = "Order 1–2, Slope > 6%",
                    DefaultCatchmentHa = 25, DefaultSlopePct = 8.5, DefaultStreamOrder = 2, DefaultFlowLenM = 350, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => o is < 1 or > 2 ? (false, "Needs Stream Order 1–2") : s <= 6.0 ? (false, "Needs Slope > 6%") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "Pakka Checkdam", DisplayName = "Pakka Checkdam (PCD)",
                    Category = "DLT / WHS", Representation = "Point",
                    RuleNote = "Order 3–4, Slope 2–3%, Catch ≤ 100 Ha",
                    DefaultCatchmentHa = 75, DefaultSlopePct = 2.5, DefaultStreamOrder = 3, DefaultFlowLenM = 600, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => o is < 3 or > 4 ? (false, "Needs Stream Order 3–4") : (s < 2.0 || s > 3.0) ? (false, "Needs Slope 2–3%") : c > 100.0 ? (false, "Needs Catch ≤ 100 Ha") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "Anicut", DisplayName = "Anicut (PCD)",
                    Category = "DLT / WHS", Representation = "Point",
                    RuleNote = "Order ≥ 4, Slope 2–3%, Catch > 100 Ha",
                    DefaultCatchmentHa = 250, DefaultSlopePct = 2.5, DefaultStreamOrder = 4, DefaultFlowLenM = 900, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => o < 4 ? (false, "Needs Stream Order ≥ 4") : (s < 2.0 || s > 3.0) ? (false, "Needs Slope 2–3%") : c <= 100.0 ? (false, "Needs Catch > 100 Ha") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "Dry Stone Masonry Pond", DisplayName = "Dry Stone Masonry Pond (DSMP)",
                    Category = "Non Arable / Water Harvesting", Representation = "Point",
                    RuleNote = "Order 1 (≤5 Ha) or 2 (10–20 Ha), Slope ≤ 6%, Hilly/Rocky Non-Arable",
                    DefaultCatchmentHa = 15, DefaultSlopePct = 4.0, DefaultStreamOrder = 2, DefaultFlowLenM = 300, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => !TankLand(lc) ? (false, "Needs Non-Arable/Forest/Pasture") : s > 6.0 ? (false, "Needs Slope ≤ 6%") : !((o == 1 && c <= 5.0) || (o == 2 && c is >= 10.0 and <= 20.0)) ? (false, "Needs Order 1 (≤5 Ha) or 2 (10–20 Ha)") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "Earthen Checkdam (ECD)", DisplayName = "Earthen Checkdam (ECD)",
                    Category = "Arable / Moisture Conservation", Representation = "Point",
                    RuleNote = "Order 1–2, Arable valley, Slope ≤ 5%, Length ≤ 30 m",
                    DefaultCatchmentHa = 25, DefaultSlopePct = 2.5, DefaultStreamOrder = 1, DefaultFlowLenM = 250, DefaultLandCategory = "Arable",
                    Evaluator = (c, s, o, f, lc, w) => lc != "Arable" ? (false, "Needs Arable land") : o is < 1 or > 2 ? (false, "Needs Stream Order 1–2") : s > 5.0 ? (false, "Needs Slope ≤ 5%") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "Micro Storage Tank", DisplayName = "Micro Storage Tank (MST)",
                    Category = "DLT / WHS", Representation = "Point",
                    RuleNote = "Order 2–3, Slope ≤ 6%, Catch ≥ 500 Ha, Non-Arable",
                    DefaultCatchmentHa = 520, DefaultSlopePct = 2.5, DefaultStreamOrder = 3, DefaultFlowLenM = 1000, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => !TankLand(lc) ? (false, "Needs Non-Arable/Forest/Pasture") : o is < 2 or > 3 ? (false, "Needs Stream Order 2–3") : s > 6.0 ? (false, "Needs Slope ≤ 6%") : c < 500.0 ? (false, "Needs Catch ≥ 500 Ha") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "Percolation Tank", DisplayName = "Percolation Tank (PT)",
                    Category = "DLT / WHS", Representation = "Point",
                    RuleNote = "Order ≥ 1, Catch > 20 Ha, Slope ≤ 6%, Non-Arable (Avoid Rocky)",
                    DefaultCatchmentHa = 120, DefaultSlopePct = 3.5, DefaultStreamOrder = 2, DefaultFlowLenM = 500, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => !TankLand(lc) ? (false, "Needs Non-Arable/Forest/Pasture") : o < 1 ? (false, "Needs Stream Order ≥ 1") : c <= 20.0 ? (false, "Needs Catch > 20 Ha") : s > 6.0 ? (false, "Needs Slope ≤ 6%") : (true, "")
                },
                new()
                {
                    Source = "Stream", Key = "Water Harvesting Structure", DisplayName = "Water Harvesting Structure (WHS)",
                    Category = "Non Arable / Water Harvesting", Representation = "Point",
                    RuleNote = "Order 2–3, Non-Arable",
                    DefaultCatchmentHa = 60, DefaultSlopePct = 3.0, DefaultStreamOrder = 2, DefaultFlowLenM = 500, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => !TankLand(lc) ? (false, "Needs Non-Arable/Forest/Pasture") : o is < 2 or > 3 ? (false, "Needs Stream Order 2–3") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Nadi/WHS Deepening/De-Silting", DisplayName = "Nadi/WHS Deepening/De-Silting",
                    Category = "Non Arable / Water Harvesting", Representation = "Point",
                    RuleNote = "Existing Water Body, Area ≥ 0.5 Ha",
                    DefaultCatchmentHa = 5, DefaultSlopePct = 1.0, DefaultStreamOrder = 0, DefaultFlowLenM = 200, DefaultLandCategory = "Existing Water Body",
                    Evaluator = (c, s, o, f, lc, w) => lc != "Existing Water Body" ? (false, "Needs Existing Water Body") : c < 0.5 ? (false, "Needs Area ≥ 0.5 Ha") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Staggered Trench", DisplayName = "Staggered Trench (SGT)",
                    Category = "Non Arable / Conservation", Representation = "Polygon 1–5 Ha & Pt",
                    RuleNote = "Non Arable / Forest, Slope 6–20%",
                    DefaultCatchmentHa = 5, DefaultSlopePct = 10.0, DefaultStreamOrder = 0, DefaultFlowLenM = 250, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => w ? (false, "Hidden by WHS Only") : lc is not ("Non Arable" or "Forest") ? (false, "Needs Non Arable or Forest") : (s < 6.0 || s > 20.0) ? (false, "Needs Slope 6–20%") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Contour Continuous Trench (CCT)", DisplayName = "Contour Continuous Trench (CCT)",
                    Category = "Non Arable / Conservation", Representation = "Polygon 1–5 Ha & Pt",
                    RuleNote = "Non Arable, Slope ≤ 6%, Area ≤ 20 Ha",
                    DefaultCatchmentHa = 10, DefaultSlopePct = 4.0, DefaultStreamOrder = 0, DefaultFlowLenM = 300, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => w ? (false, "Hidden by WHS Only") : lc != "Non Arable" ? (false, "Needs Non Arable") : s > 6.0 ? (false, "Needs Slope ≤ 6%") : c > 20.0 ? (false, "Needs Area ≤ 20 Ha") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Sunken Pond", DisplayName = "Sunken Pond",
                    Category = "Non Arable / Conservation", Representation = "Point",
                    RuleNote = "Non Arable, No Stream (Order 0), Slope ≤ 3%, Area 2–20 Ha",
                    DefaultCatchmentHa = 10, DefaultSlopePct = 2.0, DefaultStreamOrder = 0, DefaultFlowLenM = 150, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => lc != "Non Arable" ? (false, "Needs Non Arable") : o != 0 ? (false, "Needs Stream Order 0 (No Stream)") : s > 3.0 ? (false, "Needs Slope ≤ 3%") : (c < 2.0 || c > 20.0) ? (false, "Needs Area 2–20 Ha") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Johad", DisplayName = "Johad",
                    Category = "Non Arable / Water Harvesting", Representation = "Point",
                    RuleNote = "Non Arable, Slope ≤ 3%, Area > 20 Ha",
                    DefaultCatchmentHa = 45, DefaultSlopePct = 2.0, DefaultStreamOrder = 0, DefaultFlowLenM = 400, DefaultLandCategory = "Non Arable",
                    Evaluator = (c, s, o, f, lc, w) => lc != "Non Arable" ? (false, "Needs Non Arable") : s > 3.0 ? (false, "Needs Slope ≤ 3%") : c <= 20.0 ? (false, "Needs Area > 20 Ha") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Deep CCT", DisplayName = "Deep CCT (DCCT)",
                    Category = "Non Arable / Conservation", Representation = "Line & 01 Pt / 1100 m",
                    RuleNote = "Junction, Slope ≤ 3%",
                    DefaultCatchmentHa = 15, DefaultSlopePct = 2.0, DefaultStreamOrder = 0, DefaultFlowLenM = 500, DefaultLandCategory = "Junction",
                    Evaluator = (c, s, o, f, lc, w) => w ? (false, "Hidden by WHS Only") : lc != "Junction" ? (false, "Needs Junction") : s > 3.0 ? (false, "Needs Slope ≤ 3%") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Field Bunding", DisplayName = "Field Bunding (FB)",
                    Category = "Arable / Moisture Conservation", Representation = "Line & 01 Pt / 500 m",
                    RuleNote = "Arable, Slope ≤ 6%",
                    DefaultCatchmentHa = 10, DefaultSlopePct = 2.5, DefaultStreamOrder = 0, DefaultFlowLenM = 500, DefaultLandCategory = "Arable",
                    Evaluator = (c, s, o, f, lc, w) => w ? (false, "Hidden by WHS Only") : lc != "Arable" ? (false, "Needs Arable") : s > 6.0 ? (false, "Needs Slope ≤ 6%") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "PRT", DisplayName = "PRT",
                    Category = "Arable / Moisture Conservation", Representation = "Line & 01 Pt / 600 m",
                    RuleNote = "Arable, Slope 1–3%",
                    DefaultCatchmentHa = 10, DefaultSlopePct = 2.0, DefaultStreamOrder = 0, DefaultFlowLenM = 600, DefaultLandCategory = "Arable",
                    Evaluator = (c, s, o, f, lc, w) => w ? (false, "Hidden by WHS Only") : lc != "Arable" ? (false, "Needs Arable") : (s < 1.0 || s > 3.0) ? (false, "Needs Slope 1–3%") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Farm Pond / Khet Talai", DisplayName = "Farm Pond / Khet Talai (FP)",
                    Category = "Arable / Water Harvesting", Representation = "Point",
                    RuleNote = "Arable, Slope ≤ 3%",
                    DefaultCatchmentHa = 5, DefaultSlopePct = 2.0, DefaultStreamOrder = 0, DefaultFlowLenM = 200, DefaultLandCategory = "Arable",
                    Evaluator = (c, s, o, f, lc, w) => lc != "Arable" ? (false, "Needs Arable") : s > 3.0 ? (false, "Needs Slope ≤ 3%") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Khadin", DisplayName = "Khadin",
                    Category = "Arable / Water Harvesting", Representation = "Point",
                    RuleNote = "Arable, Slope ≤ 2% (extent ≥ 200 m)",
                    DefaultCatchmentHa = 10, DefaultSlopePct = 1.5, DefaultStreamOrder = 0, DefaultFlowLenM = 300, DefaultLandCategory = "Arable",
                    Evaluator = (c, s, o, f, lc, w) => lc != "Arable" ? (false, "Needs Arable") : s > 2.0 ? (false, "Needs Slope ≤ 2%") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Afforestation", DisplayName = "Afforestation",
                    Category = "Non Arable / Production Activity", Representation = "01 Pt Max. 5 Ha",
                    RuleNote = "Forest, Area ≥ 5 Ha",
                    DefaultCatchmentHa = 20, DefaultSlopePct = 5.0, DefaultStreamOrder = 0, DefaultFlowLenM = 300, DefaultLandCategory = "Forest",
                    Evaluator = (c, s, o, f, lc, w) => w ? (false, "Hidden by WHS Only") : lc != "Forest" ? (false, "Needs Forest") : c < 5.0 ? (false, "Needs Area ≥ 5 Ha") : (true, "")
                },
                new()
                {
                    Source = "LULC", Key = "Pasture Development", DisplayName = "Pasture Development",
                    Category = "Non Arable / Production Activity", Representation = "01 Pt Max. 5 Ha",
                    RuleNote = "Pasture, Area ≥ 5 Ha",
                    DefaultCatchmentHa = 20, DefaultSlopePct = 5.0, DefaultStreamOrder = 0, DefaultFlowLenM = 300, DefaultLandCategory = "Pasture",
                    Evaluator = (c, s, o, f, lc, w) => w ? (false, "Hidden by WHS Only") : lc != "Pasture" ? (false, "Needs Pasture") : c < 5.0 ? (false, "Needs Area ≥ 5 Ha") : (true, "")
                },
            };

            foreach (var item in _structureExplorers)
            {
                item.OnEvaluated = UpdateMatchCountText;
                item.ResetToDefaults(whsOnly);
            }

            if (ListStructureExplorers != null)
                ListStructureExplorers.ItemsSource = _structureExplorers;
        }

        private void UpdateMatchCountText()
        {
            if (TxtRuleMatchCount == null) return;
            int matchCount = _structureExplorers.Count(x => x.IsMatch);
            TxtRuleMatchCount.Text = $"{matchCount} / {_structureExplorers.Count} structures match";

            if (ListStructureExplorers != null)
            {
                bool matchingOnly = ChkShowMatchingOnly?.IsChecked == true;
                var view = matchingOnly
                    ? _structureExplorers.Where(x => x.IsMatch).OrderByDescending(x => x.Score).ToList()
                    : _structureExplorers.OrderByDescending(x => x.IsMatch).ThenByDescending(x => x.Score).ToList();
                ListStructureExplorers.ItemsSource = view;
            }
        }

        private void ChkShowMatchingOnly_Changed(object sender, RoutedEventArgs e) => UpdateMatchCountText();

        private void BtnApplyTopToAll_Click(object sender, RoutedEventArgs e)
        {
            if (SldCatchmentHa == null || SldSlopePct == null || SldStreamOrder == null || SldFlowLenM == null || CmbRuleLandCat == null)
                return;

            double catchHa = Math.Round(SldCatchmentHa.Value, 1);
            double slopePct = Math.Round(SldSlopePct.Value, 1);
            int order = (int)Math.Round(SldStreamOrder.Value);
            double flowLen = Math.Round(SldFlowLenM.Value, 0);
            string landCat = (CmbRuleLandCat.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Non Arable";
            bool whsOnly = ChkWhsOnly?.IsChecked == true;

            foreach (var item in _structureExplorers)
                item.ApplyValues(catchHa, slopePct, order, flowLen, landCat, whsOnly);

            UpdateMatchCountText();
        }

        private void BtnResetRuleDefaults_Click(object sender, RoutedEventArgs e)
        {
            bool whsOnly = ChkWhsOnly?.IsChecked == true;
            foreach (var item in _structureExplorers)
                item.ResetToDefaults(whsOnly);

            UpdateMatchCountText();
        }

        private void RuleExplorer_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateRuleExplorer();

        private void RuleExplorer_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateRuleExplorer();

        private void RuleExplorer_CheckChanged(object sender, RoutedEventArgs e) => UpdateRuleExplorer();

        private void RuleExplorerScrollViewer_RequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
        {
            // Prevent clicking or dragging a Slider/ComboBox inside a card from auto-scrolling the ScrollViewer
            e.Handled = true;
        }

        private void UpdateRuleExplorer()
        {
            if (SldCatchmentHa == null || SldSlopePct == null ||
                SldStreamOrder == null || SldFlowLenM == null || CmbRuleLandCat == null)
                return;

            double catchHa = Math.Round(SldCatchmentHa.Value, 1);
            double slopePct = Math.Round(SldSlopePct.Value, 1);
            int order = (int)Math.Round(SldStreamOrder.Value);
            double flowLen = Math.Round(SldFlowLenM.Value, 0);
            bool whsOnly = ChkWhsOnly?.IsChecked == true;

            TxtCatchmentVal.Text = $"{catchHa:F1} Ha";
            TxtSlopeVal.Text = $"{slopePct:F1} %";
            TxtStreamOrderVal.Text = order == 0 ? "0 (None)" : $"Order {order}";
            TxtFlowLenVal.Text = $"{flowLen:F0} m";

            foreach (var item in _structureExplorers)
                item.SetWhsOnly(whsOnly);

            UpdateMatchCountText();
        }
    }
}
