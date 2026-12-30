using System;
using System.Windows;
using System.Windows.Controls;

namespace GeoStudio.UI.Console
{
    public partial class ConsoleSidebarPanel : UserControl
    {
        public event EventHandler? RunRequested;
        public event EventHandler? RunSelectionRequested;
        public event EventHandler? StopRequested;
        public event EventHandler? ClearOutputRequested;
        public event EventHandler? OpenScriptRequested;
        public event EventHandler? SaveScriptRequested;
        public event EventHandler? ResetRequested;
        public event Action<string>? SnippetSelected;
        public event EventHandler? HelpRequested;

        public ConsoleSidebarPanel()
        {
            InitializeComponent();
        }

        public void SetRunningState(bool running)
        {
            BtnRun.IsEnabled = !running;
            BtnRunSelection.IsEnabled = !running;
            BtnStop.IsEnabled = running;
        }

        private void BtnRun_Click(object sender, RoutedEventArgs e) => RunRequested?.Invoke(this, EventArgs.Empty);
        private void BtnRunSelection_Click(object sender, RoutedEventArgs e) => RunSelectionRequested?.Invoke(this, EventArgs.Empty);
        private void BtnStop_Click(object sender, RoutedEventArgs e) => StopRequested?.Invoke(this, EventArgs.Empty);
        private void BtnClearOutput_Click(object sender, RoutedEventArgs e) => ClearOutputRequested?.Invoke(this, EventArgs.Empty);
        private void BtnOpenScript_Click(object sender, RoutedEventArgs e) => OpenScriptRequested?.Invoke(this, EventArgs.Empty);
        private void BtnSaveScript_Click(object sender, RoutedEventArgs e) => SaveScriptRequested?.Invoke(this, EventArgs.Empty);
        private void BtnReset_Click(object sender, RoutedEventArgs e) => ResetRequested?.Invoke(this, EventArgs.Empty);

        private void BtnSnippets_Click(object sender, RoutedEventArgs e)
        {
            if (BtnSnippets.ContextMenu != null)
            {
                BtnSnippets.ContextMenu.PlacementTarget = BtnSnippets;
                BtnSnippets.ContextMenu.IsOpen = true;
            }
        }

        private void Snippet_ListLayers_Click(object sender, RoutedEventArgs e) => SnippetSelected?.Invoke(
            "for i, lyr in enumerate(gs.layers):\n    print(f'{i}: {lyr.name} | {lyr.type} | {lyr.crs} | {lyr.path}')\n");

        private void Snippet_Buffer_Click(object sender, RoutedEventArgs e) => SnippetSelected?.Invoke(
            "import os\nsrc = gs.active  # or gs.layer('roads')\nout = os.path.splitext(src.path)[0] + '_buffer.geojson'\ngs.run('vector_geoprocessing', input=src, output=out, mode='buffer', distance=50)\n");

        private void Snippet_Slope_Click(object sender, RoutedEventArgs e) => SnippetSelected?.Invoke(
            "import os\ndem = gs.active  # select a DEM raster layer\nout = os.path.splitext(dem.path)[0] + '_slope.tif'\ngs.run('terrain', input=dem, output=out, mode='slope')\n");

        private void Snippet_ClipRaster_Click(object sender, RoutedEventArgs e) => SnippetSelected?.Invoke(
            "raster_layer = gs.layer('dem')\nmask_layer = gs.layer('boundary')\ngs.run('clip_raster', input=raster_layer, output='clipped.tif', param1={'mask': mask_layer.path})\n");

        private void Snippet_BatchFolder_Click(object sender, RoutedEventArgs e) => SnippetSelected?.Invoke(
            "import glob, os\nfolder = r'C:\\data\\dems'\nfor tif in glob.glob(os.path.join(folder, '*.tif')):\n    out = tif.replace('.tif', '_hillshade.tif')\n    gs.run('terrain', input=tif, output=out, mode='hillshade', auto_add=False)\nprint('Batch complete!')\n");

        private void Snippet_Help_Click(object sender, RoutedEventArgs e) => HelpRequested?.Invoke(this, EventArgs.Empty);
    }
}
