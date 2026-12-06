using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using GeoStudio.Models;
using GeoStudio.Python;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class SarScatterPlotWindow : Window
    {
        private readonly MainWindow? _main;

        // Sampled data & regression stats
        private double[] _xVals = Array.Empty<double>();
        private double[] _yVals = Array.Empty<double>();
        private double _dataXMin, _dataXMax, _dataYMin, _dataYMax;
        private double _viewXMin, _viewXMax, _viewYMin, _viewYMax;
        private double _slope, _intercept;
        private string _xLabel = "X";
        private string _yLabel = "Y";

        // Plot layout margins inside PlotContainer
        private const double PadLeft = 72;
        private const double PadRight = 76;
        private const double PadTop = 24;
        private const double PadBottom = 48;

        // Density grid & interaction state (used by .Rendering.cs and .Interactions.cs)
        private int[,]? _densityGrid;
        private int _gridW, _gridH;
        private bool _isZoomDragging;
        private Point _zoomStart;
        private Rectangle? _zoomRect;
        private bool _isPanning;
        private Point _panStart;
        private double _panViewXMin, _panViewXMax, _panViewYMin, _panViewYMax;
        private bool _hasData;

        public SarScatterPlotWindow() : this(Application.Current.MainWindow as MainWindow) { }

        public SarScatterPlotWindow(MainWindow? main)
        {
            InitializeComponent();
            _main = main;
            if (main != null) Owner = main;
            Closed += (_, _) =>
            {
                if (_main != null)
                {
                    if (_main.WindowState == WindowState.Minimized)
                        _main.WindowState = WindowState.Normal;
                    _main.Activate();
                }
            };
            PopulateLayers();
        }

        private void PopulateLayers()
        {
            if (_main == null) return;

            var rasterLayers = _main.Layers
                .Where(l => l.Type == LayerType.Raster || l.Type == LayerType.Elevation)
                .ToList();

            PickerX.Populate(rasterLayers);
            PickerY.Populate(rasterLayers);

            if (!string.IsNullOrEmpty(_main.ActiveRasterFilePath))
                PickerX.SelectedPath = _main.ActiveRasterFilePath;
            else if (rasterLayers.Count > 0)
                PickerX.SelectedPath = rasterLayers[0].FilePath;

            var other = rasterLayers.FirstOrDefault(l => !string.Equals(l.FilePath, PickerX.SelectedPath, StringComparison.OrdinalIgnoreCase));
            if (other != null)
            {
                PickerY.SelectedPath = other.FilePath;
            }
            else if (rasterLayers.Count > 0)
            {
                PickerY.SelectedPath = PickerX.SelectedPath;
                if (CmbBandY.Items.Count > 1) CmbBandY.SelectedIndex = 1;
            }
        }

        private void PickerX_SelectionChanged(object sender, SelectionChangedEventArgs e) { }
        private void PickerY_SelectionChanged(object sender, SelectionChangedEventArgs e) { }

        private void BtnSwap_Click(object sender, RoutedEventArgs e)
        {
            (PickerX.SelectedPath, PickerY.SelectedPath) = (PickerY.SelectedPath, PickerX.SelectedPath);
            (CmbBandX.SelectedIndex, CmbBandY.SelectedIndex) = (CmbBandY.SelectedIndex, CmbBandX.SelectedIndex);
            (ChkXDb.IsChecked, ChkYDb.IsChecked) = (ChkYDb.IsChecked, ChkXDb.IsChecked);
        }

        private int ParseMaxPoints()
        {
            string raw = (TxtMaxPoints.Text ?? "").Replace(",", "").Trim();
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val) && val >= 100)
                return Math.Min(val, 500000);
            TxtMaxPoints.Text = "15000";
            return 15000;
        }

        private static int GetComboIntTag(ComboBox cmb, int fallback) =>
            cmb.SelectedItem is ComboBoxItem item && item.Tag != null &&
            int.TryParse(item.Tag.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int val)
                ? val : fallback;

        private static double GetComboDoubleTag(ComboBox cmb, double fallback) =>
            cmb.SelectedItem is ComboBoxItem item && item.Tag != null &&
            double.TryParse(item.Tag.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double val)
                ? val : fallback;

        private async void BtnPlot_Click(object sender, RoutedEventArgs e)
        {
            string? xPath = PickerX.SelectedPath;
            string? yPath = PickerY.SelectedPath;
            if (string.IsNullOrEmpty(xPath) || !File.Exists(xPath) || string.IsNullOrEmpty(yPath) || !File.Exists(yPath))
            {
                MessageBox.Show("Please select valid X and Y SAR rasters.", "SAR Scatter Plot", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            int xBand = GetComboIntTag(CmbBandX, 1);
            int yBand = GetComboIntTag(CmbBandY, 1);
            bool xDb = ChkXDb.IsChecked == true;
            bool yDb = ChkYDb.IsChecked == true;

            var cfg = new
            {
                y_file = yPath,
                x_band = xBand,
                y_band = yBand,
                x_db = xDb,
                y_db = yDb,
                max_points = ParseMaxPoints(),
                clip_pct = GetComboDoubleTag(CmbClipPct, 0.5)
            };
            string b64Cfg = "b64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(cfg)));

            BtnPlot.IsEnabled = false;
            ProgressPlot.Visibility = Visibility.Visible;
            ProgressPlot.Value = 0;
            TxtStatus.Text = "Sampling SAR data...";

            try
            {
                var result = await PythonPipelineService.ExecuteTaskAsync(
                    task: "sar_scatter",
                    inputFile: xPath,
                    param1: b64Cfg,
                    onProgress: (pct, msg) => Dispatcher.Invoke(() =>
                    {
                        ProgressPlot.Value = pct;
                        TxtStatus.Text = msg;
                    }));

                if (!result.Success || string.IsNullOrEmpty(result.OutputData))
                {
                    TxtStatus.Text = "Failed";
                    MessageBox.Show($"SAR scatter analysis failed:\n{result.ErrorMessage}", "SAR Scatter Plot Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                ApplyScatterResult(result.OutputData, xPath, yPath, xBand, yBand, xDb, yDb);
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Error";
                MessageBox.Show($"Error running SAR scatter plot:\n{ex.Message}", "SAR Scatter Plot Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnPlot.IsEnabled = true;
                ProgressPlot.Visibility = Visibility.Collapsed;
            }
        }

        private void ApplyScatterResult(string json, string xPath, string yPath, int xBand, int yBand, bool xDb, bool yDb)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var xArr = root.GetProperty("x").EnumerateArray().Select(v => v.GetDouble()).ToArray();
            var yArr = root.GetProperty("y").EnumerateArray().Select(v => v.GetDouble()).ToArray();
            if (xArr.Length < 2 || yArr.Length < 2)
            {
                TxtStatus.Text = "Insufficient valid points.";
                return;
            }

            _xVals = xArr;
            _yVals = yArr;
            _dataXMin = root.GetProperty("x_min").GetDouble();
            _dataXMax = root.GetProperty("x_max").GetDouble();
            _dataYMin = root.GetProperty("y_min").GetDouble();
            _dataYMax = root.GetProperty("y_max").GetDouble();
            _slope = root.GetProperty("slope").GetDouble();
            _intercept = root.GetProperty("intercept").GetDouble();

            _xLabel = $"{System.IO.Path.GetFileNameWithoutExtension(xPath)} (B{xBand})" + (xDb ? " [dB]" : "");
            _yLabel = $"{System.IO.Path.GetFileNameWithoutExtension(yPath)} (B{yBand})" + (yDb ? " [dB]" : "");

            int count = root.GetProperty("count").GetInt32();
            TxtCount.Text = $"{count:N0}";
            TxtPearsonR.Text = $"{root.GetProperty("r").GetDouble():F4}";
            TxtR2.Text = $"{root.GetProperty("r2").GetDouble():F4}";
            string sign = _intercept >= 0 ? "+" : "-";
            TxtRegression.Text = $"y = {_slope:F3}x {sign} {Math.Abs(_intercept):F3}";
            TxtRmse.Text = $"{root.GetProperty("rmse").GetDouble():F4}";
            TxtXStats.Text = $"{root.GetProperty("x_mean").GetDouble():F3} ± {root.GetProperty("x_std").GetDouble():F3}";
            TxtYStats.Text = $"{root.GetProperty("y_mean").GetDouble():F3} ± {root.GetProperty("y_std").GetDouble():F3}";

            _hasData = true;
            TxtEmptyPrompt.Visibility = Visibility.Collapsed;
            ResetViewBounds();
            RenderPlot();
            TxtStatus.Text = $"Plotted {count:N0} points";
        }

        private void ResetViewBounds()
        {
            double xr = Math.Max(1e-6, _dataXMax - _dataXMin);
            double yr = Math.Max(1e-6, _dataYMax - _dataYMin);
            _viewXMin = _dataXMin - xr * 0.04;
            _viewXMax = _dataXMax + xr * 0.04;
            _viewYMin = _dataYMin - yr * 0.04;
            _viewYMax = _dataYMax + yr * 0.04;
        }

        private void PlotOption_Changed(object sender, RoutedEventArgs e)
        {
            if (_hasData) RenderPlot();
        }

        private void PlotContainer_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_hasData) RenderPlot();
        }

        private void BtnResetZoom_Click(object sender, RoutedEventArgs e)
        {
            if (!_hasData) return;
            ResetViewBounds();
            RenderPlot();
        }

        private bool TryGetPlotRect(out double left, out double top, out double width, out double height)
        {
            left = PadLeft;
            top = PadTop;
            width = PlotContainer.ActualWidth - PadLeft - PadRight;
            height = PlotContainer.ActualHeight - PadTop - PadBottom;
            return width >= 40 && height >= 40;
        }
    }
}
