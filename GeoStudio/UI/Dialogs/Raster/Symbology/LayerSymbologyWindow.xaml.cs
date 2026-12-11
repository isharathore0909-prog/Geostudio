using System.Collections.ObjectModel;
using System.Windows;
using GeoStudio.Models;
using GeoStudio.Raster.Services;

namespace GeoStudio.UI.Dialogs.Raster
{
    public partial class LayerSymbologyWindow : Window
    {
        private readonly MainWindow _main;
        private readonly LayerItem _layer;
        private readonly ObservableCollection<RasterClassItem> _classes = new();
        private int _bandCount = 1;
        private bool _isInitializing = true;
        private bool _hasAppliedChanges = false;
        private string _singleColorHex = "#3B82F6";
        private string _contourColorHex = "#334155";

        public LayerSymbologyWindow(MainWindow main, LayerItem layer)
        {
            _isInitializing = true;
            _main = main;
            _layer = layer;

            CaptureSnapshot(layer);
            InitializeComponent();
            Owner = main;

            Title = $"{layer.Name} — Symbology";
            if (GridClasses != null) GridClasses.ItemsSource = _classes;

            if (_layer.Type == LayerType.Vector)
            {
                VectorPanel.Visibility = Visibility.Visible;
                ExpanderBandRendering.Visibility = Visibility.Collapsed;
                ExpanderLayerRendering.Visibility = Visibility.Collapsed;
                ExpanderResampling.Visibility = Visibility.Collapsed;
                VectorPanel.Initialize(_main, _layer);
            }
            else
            {
                InspectBandsAndPopulate();
                LoadLayerInitialSymbology();
            }

            _isInitializing = false;
        }

        private void ApplySymbology()
        {
            _hasAppliedChanges = true;
            if (_layer.Type == LayerType.Vector)
            {
                VectorPanel.ApplySymbology();
                return;
            }
            ApplyRasterSymbology();
        }

        private void BtnApply_Click(object sender, RoutedEventArgs e) => ApplySymbology();
        private void BtnShuffle_Click(object sender, RoutedEventArgs e) => ShuffleRandomColors();
        private void BtnSingleColor_Click(object sender, RoutedEventArgs e) => PickSingleColor();

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            ApplySymbology();
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_hasAppliedChanges)
                RestoreSnapshotAndClose();
            else
                Close();
        }
    }
}
