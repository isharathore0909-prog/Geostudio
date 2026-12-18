using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using GeoStudio.Models;
using GeoStudio.Raster;

namespace GeoStudio
{
    public partial class MainWindow
    {
        internal async void BtnAddRaster_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Open Raster, DEM, or Image",
                Filter = GeoStudio.Raster.RasterCompressionService.AllRasterOpenFilter
            };

            if (dlg.ShowDialog() == true)
            {
                await LoadRasterFile(dlg.FileName);
            }
        }

        private static bool IsStandardImageFile(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp";
        }

        private static bool HasImageGeoreferencing(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path) ?? string.Empty;
                string stem = Path.GetFileNameWithoutExtension(path);
                string[] worldExts = { ".jgw", ".jpgw", ".pgw", ".pngw", ".bpw", ".bmpw", ".wld" };
                foreach (var wext in worldExts)
                {
                    if (File.Exists(Path.Combine(dir, stem + wext)))
                        return true;
                }

                GeoStudio.Raster.GdalCacheManager.Initialize();
                using var ds = OSGeo.GDAL.Gdal.Open(path, OSGeo.GDAL.Access.GA_ReadOnly);
                if (ds == null) return false;

                if (!string.IsNullOrWhiteSpace(ds.GetProjectionRef())) return true;
                if (ds.GetGCPCount() > 0) return true;

                double[] gt = new double[6];
                ds.GetGeoTransform(gt);
                bool isIdentity = Math.Abs(gt[0]) < 1e-9 && Math.Abs(gt[1] - 1.0) < 1e-9 &&
                                  Math.Abs(gt[2]) < 1e-9 && Math.Abs(gt[3]) < 1e-9 &&
                                  Math.Abs(gt[4]) < 1e-9 && (Math.Abs(gt[5] - 1.0) < 1e-9 || Math.Abs(gt[5] + 1.0) < 1e-9);
                return !isIdentity;
            }
            catch
            {
                return false;
            }
        }

        public async System.Threading.Tasks.Task LoadRasterFile(string selectedFile, string? existingLayerId = null, bool zoomTo = true, bool initialVisible = true, double initialOpacity = 1.0)
        {
            bool viewImageOnly = false;
            if (IsStandardImageFile(selectedFile) && !HasImageGeoreferencing(selectedFile))
            {
                var choiceDlg = new GeoStudio.UI.Dialogs.Raster.ImageLoadChoiceDialog(selectedFile)
                {
                    Owner = this
                };
                if (choiceDlg.ShowDialog() != true || choiceDlg.SelectedAction == GeoStudio.UI.Dialogs.Raster.ImageLoadAction.Cancel)
                {
                    return;
                }

                if (choiceDlg.SelectedAction == GeoStudio.UI.Dialogs.Raster.ImageLoadAction.Rectify)
                {
                    var rectifier = new GeoStudio.UI.Dialogs.Raster.ToposheetGeoreferenceWindow(this, selectedFile);
                    rectifier.Show();
                    return;
                }

                viewImageOnly = true;
            }

            try
            {
                var sw = Stopwatch.StartNew();
                    if (CardBenchmark != null) CardBenchmark.Visibility = Visibility.Visible;
                    if (TxtBenchmarkFileName != null) TxtBenchmarkFileName.Text = Path.GetFileName(selectedFile);
                    if (TxtBenchmarkTotalTime != null) TxtBenchmarkTotalTime.Text = "Loading...";
                    if (TxtBenchmarkBreakdown != null) TxtBenchmarkBreakdown.Text = "Reading GDAL metadata & streaming viewport...";
                    if (ProgressBarFileLoad != null) ProgressBarFileLoad.Visibility = Visibility.Visible;
                    if (TxtBenchmarkStatusIcon != null) TxtBenchmarkStatusIcon.Text = "⏳";
                    if (TxtBenchmarkStatus != null) TxtBenchmarkStatus.Text = "Streaming to GPU Canvas...";

                    TxtStatus.Text = $"Opening BigTIFF via GDAL: {Path.GetFileName(selectedFile)}...";

                    var meta = await System.Threading.Tasks.Task.Run(() => GdalRasterService.InspectMetadata(selectedFile));

                    if (viewImageOnly)
                    {
                        double aspect = meta.Height / Math.Max(1.0, (double)meta.Width);
                        double halfW = 0.5;
                        double halfH = 0.5 * aspect;
                        meta.BoundingBox = new[] { 78.0 - halfW, 22.0 - halfH, 78.0 + halfW, 22.0 + halfH };
                        meta.Projection = "Unreferenced (Image Only)";
                        meta.IsElevation = false;
                    }

                    long fileLoadMs = sw.ElapsedMilliseconds;
                    _activeRasterFilePath = selectedFile;

                    long fileLen = new FileInfo(selectedFile).Length;
                    string displaySize = fileLen >= 1024L * 1024 * 1024
                        ? $"{fileLen / (1024.0 * 1024 * 1024):F2} GB"
                        : $"{fileLen / (1024.0 * 1024):F1} MB";

                    bool isThermal = meta.IsThermal ||
                                     selectedFile.Contains("LST", StringComparison.OrdinalIgnoreCase) ||
                                     selectedFile.Contains("Thermal", StringComparison.OrdinalIgnoreCase) ||
                                     selectedFile.Contains("SplitWindow", StringComparison.OrdinalIgnoreCase);

                    string? spectralType = meta.SpectralMode ?? ElevationShadedRelief.DetectSpectralIndex(selectedFile);
                    bool isSpectral = meta.IsSpectral || spectralType != null;

                    bool isClassified = meta.IsClassified ||
                                        selectedFile.Contains("LULC", StringComparison.OrdinalIgnoreCase) ||
                                        selectedFile.Contains("LandCover", StringComparison.OrdinalIgnoreCase) ||
                                        selectedFile.Contains("Classification", StringComparison.OrdinalIgnoreCase);

                    string details;
                    if (isThermal)
                    {
                        details = $"LST Thermal | {meta.Width:N0}x{meta.Height:N0} px | Temp: {meta.MinElevation:F1}°C - {meta.MaxElevation:F1}°C | {displaySize} | {meta.Projection}";
                        _activeRasterShaderMode = "thermal";
                        _activeRasterPalette = "INFERNO";
                    }
                    else if (isClassified)
                    {
                        details = $"LULC Classified | {meta.Width:N0}x{meta.Height:N0} px | Discrete 22 Classes | {displaySize} | {meta.Projection}";
                        _activeRasterShaderMode = "paletted";
                        _activeRasterPalette = "LULC";
                    }
                    else if (isSpectral)
                    {
                        string sMode = (spectralType ?? "ndwi").ToLowerInvariant();
                        string sTitle = sMode.ToUpperInvariant();
                        details = $"{sTitle} Index | {meta.Width:N0}x{meta.Height:N0} px | Range: {meta.MinElevation:F2} to {meta.MaxElevation:F2} | {displaySize} | {meta.Projection}";
                        _activeRasterShaderMode = sMode;
                        _activeRasterPalette = sTitle;
                    }
                    else if (meta.IsElevation)
                    {
                        details = $"DEM/DSM | {meta.Width:N0}x{meta.Height:N0} px | Elev: {meta.MinElevation:F1}m - {meta.MaxElevation:F1}m | {displaySize} | {meta.Projection}";
                        _activeRasterShaderMode = "atlas";
                        _activeRasterPalette = "GLOBAL_MAPPER_ATLAS";
                    }
                    else
                    {
                        details = $"GDAL BigTIFF | {meta.Width:N0}x{meta.Height:N0} px | {displaySize} | {meta.Projection}";
                        _activeRasterShaderMode = null;
                        _activeRasterPalette = null;
                    }

                    var layer = new LayerItem
                    {
                        Id = !string.IsNullOrEmpty(existingLayerId) ? existingLayerId : Guid.NewGuid().ToString(),
                        Name = Path.GetFileName(selectedFile),
                        Type = LayerType.Raster,
                        FilePath = selectedFile,
                        FileSizeBytes = fileLen,
                        BoundingBox = meta.BoundingBox,
                        Details = details,
                        IsVisible = initialVisible,
                        Opacity = initialOpacity,
                        ColorHex = isThermal ? "#F97316" : (isClassified ? "#10B981" : (isSpectral ? "#0284C7" : (meta.IsElevation ? "#10B981" : "#D97706"))),
                        IsElevation = meta.IsElevation && !isThermal && !isSpectral && !isClassified,
                        MinElevation = meta.MinElevation,
                        MaxElevation = meta.MaxElevation,
                        ShaderMode = _activeRasterShaderMode,
                        Palette = _activeRasterPalette,
                        Crs = meta.SourceCrs,
                        CrsName = meta.SourceCrsName
                    };

                    _activeRasterLayerId = layer.Id;
                    AddLayerToTop(layer);

                    if (isClassified)
                    {
                        string fileForScan = selectedFile;
                        _ = System.Threading.Tasks.Task.Run(() =>
                        {
                            try
                            {
                                var extractedClasses = GeoStudio.Raster.Services.RasterSymbologyService.ExtractOrScanClasses(fileForScan);
                                var visibleList = System.Linq.Enumerable.ToList(
                                    System.Linq.Enumerable.Where(extractedClasses, c => c.Value != 0 && c.A > 0));
                                if (visibleList.Count > 0)
                                {
                                    Dispatcher.InvokeAsync(() =>
                                    {
                                        layer.LulcClasses = new System.Collections.ObjectModel.ObservableCollection<GeoStudio.Raster.Services.RasterClassItem>(visibleList);
                                        layer.IsLulcTreeExpanded = true;
                                    });
                                }
                            }
                            catch { }
                        });
                    }

                    PostMessageToMap(new
                    {
                        action = "addRasterLayer",
                        id = layer.Id,
                        name = layer.Name,
                        filePath = selectedFile,
                        bounds = meta.BoundingBox,
                        width = meta.Width,
                        height = meta.Height,
                        imageUri = meta.PreviewUrl,
                        imageUrl = meta.PreviewUrl,
                        details = layer.Details,
                        fileLoadMs = fileLoadMs,
                        shaderMode = layer.ShaderMode,
                        palette = layer.Palette,
                        minElev = meta.MinElevation,
                        maxElev = meta.MaxElevation,
                        isElevation = layer.IsElevation,
                        isThermal = isThermal,
                        isSpectral = isSpectral,
                        opacity = layer.Opacity,
                        visible = layer.IsVisible,
                        zoomTo = zoomTo
                    });
                    SyncLayerOrderToMap();

                    if (string.IsNullOrEmpty(meta.PreviewUrl))
                    {
                        TxtStatus.Text = isThermal
                            ? $"Loaded {layer.Name} ({meta.Width:N0}x{meta.Height:N0} px) • Generating scientific LST thermal overview..."
                            : (isSpectral
                                ? $"Loaded {layer.Name} ({meta.Width:N0}x{meta.Height:N0} px) • Generating {_activeRasterPalette} spectral index overview..."
                                : (meta.IsElevation
                                    ? $"Loaded {layer.Name} ({meta.Width:N0}x{meta.Height:N0} px) • Generating Global Mapper 3D Shaded Relief in background..."
                                    : $"Loaded {layer.Name} ({meta.Width:N0}x{meta.Height:N0} px) • Generating overview in background..."));
                        if (ProgressBarFileLoad != null) ProgressBarFileLoad.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        TxtStatus.Text = isThermal
                            ? $"Rendered: {layer.Name} (Split-Window LST Inferno | {meta.MinElevation:F1}°C - {meta.MaxElevation:F1}°C | {layer.DisplaySize})"
                            : (isSpectral
                                ? $"Rendered: {layer.Name} ({_activeRasterPalette} Index | {meta.MinElevation:F2} to {meta.MaxElevation:F2} | {layer.DisplaySize})"
                                : (meta.IsElevation
                                    ? $"Rendered: {layer.Name} (3D Shaded Relief | {meta.MinElevation:F1}m - {meta.MaxElevation:F1}m | {layer.DisplaySize})"
                                    : $"Rendered: {layer.Name} ({meta.Width:N0}x{meta.Height:N0} px | {layer.DisplaySize})"));
                    }
                    TxtCrs.Text = "CRS: " + meta.Projection;

                    if (WindowState == WindowState.Minimized)
                    {
                        WindowState = WindowState.Normal;
                    }
                    Activate();
                }
                catch (Exception ex)
                {
                    if (ProgressBarFileLoad != null) ProgressBarFileLoad.Visibility = Visibility.Collapsed;
                    TxtStatus.Text = $"GDAL reader warning: {ex.Message}";
                }
        }
    }
}
