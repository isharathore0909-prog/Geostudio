using System;
using System.IO;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OSGeo.GDAL;
using OSGeo.OSR;

namespace GeoStudio.Raster
{
    public static partial class GdalOverviewGenerator
    {
        public static GdalRasterMetadata InspectAndGeneratePreview(string filePath, int previewWidth = 2048, string shaderMode = "atlas", string palette = "GLOBAL_MAPPER_ATLAS")
        {
            GdalCacheManager.Initialize();

            if (!File.Exists(filePath))
                throw new FileNotFoundException("Raster file not found", filePath);

            using var ds = Gdal.Open(filePath, Access.GA_ReadOnly);
            if (ds == null)
                throw new Exception($"GDAL failed to open file: {Gdal.GetLastErrorMsg()}");

            int width = ds.RasterXSize;
            int height = ds.RasterYSize;
            int bands = ds.RasterCount;

            var meta = GdalMetadataReader.InspectMetadata(filePath);

            string? spectralFromPath = ElevationShadedRelief.DetectSpectralIndex(filePath);
            bool isSpectral = meta.IsSpectral ||
                              spectralFromPath != null ||
                              (!string.IsNullOrEmpty(shaderMode) &&
                               (shaderMode.Contains("ndwi") || shaderMode.Contains("ndvi") || shaderMode.Contains("evi") ||
                                shaderMode.Contains("ndbi") || shaderMode.Contains("nbr")));

            ColorTable? ctInitial = null;
            if (bands == 1)
            {
                try { ctInitial = ds.GetRasterBand(1)?.GetRasterColorTable(); } catch { }
            }

            GeoStudio.Raster.Services.RasterSymbologyService.LayerRenderOptions.TryGetValue(filePath, out var renderOpts);
            bool hasCustomMultiband = renderOpts != null && string.Equals(renderOpts.RenderType, "multiband", StringComparison.OrdinalIgnoreCase);
            bool hasCustomSingleBandMode = renderOpts != null && (
                string.Equals(renderOpts.RenderType, "pseudocolor", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(renderOpts.RenderType, "gray", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(renderOpts.RenderType, "hillshade", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(renderOpts.RenderType, "contours", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(renderOpts.RenderType, "singlecolor", StringComparison.OrdinalIgnoreCase));

            bool isClassified = !hasCustomMultiband && !hasCustomSingleBandMode && (
                                meta.IsClassified ||
                                (ctInitial != null && ctInitial.GetCount() > 0) ||
                                (!string.IsNullOrEmpty(shaderMode) && shaderMode.Contains("paletted", StringComparison.OrdinalIgnoreCase)) ||
                                (!string.IsNullOrEmpty(palette) && palette.Contains("LULC", StringComparison.OrdinalIgnoreCase)) ||
                                filePath.Contains("LULC", StringComparison.OrdinalIgnoreCase) ||
                                filePath.Contains("LandCover", StringComparison.OrdinalIgnoreCase));

            string effectiveShader = isClassified
                ? "paletted"
                : (hasCustomSingleBandMode
                    ? renderOpts!.RenderType
                    : (isSpectral && (string.IsNullOrEmpty(shaderMode) || shaderMode == "atlas")
                        ? (meta.SpectralMode ?? spectralFromPath?.ToLowerInvariant() ?? "ndwi")
                        : shaderMode));

            string effectivePalette = isClassified
                ? (!string.IsNullOrEmpty(palette) ? palette : "LULC")
                : (hasCustomSingleBandMode
                    ? (renderOpts!.ColorRamp ?? palette)
                    : (isSpectral && (string.IsNullOrEmpty(palette) || palette == "GLOBAL_MAPPER_ATLAS")
                        ? effectiveShader.ToUpperInvariant()
                        : palette));

            string cacheDir = GdalCacheManager.GetCacheDirectory();
            string cachePngName = GdalCacheManager.GetOverviewCacheFileName(filePath, meta.IsElevation || meta.IsThermal || isSpectral || isClassified, effectiveShader, effectivePalette);
            string outPngPath = Path.Combine(cacheDir, cachePngName);

            // Instant cache hit: If overview already generated with valid size, return in < 1ms
            if (File.Exists(outPngPath) && new FileInfo(outPngPath).Length > 1000)
            {
                meta.PreviewImagePath = outPngPath;
                meta.PreviewUrl = $"http://cache.geostudio.local/{cachePngName}";
                return meta;
            }

            bool shouldRenderShader = !isClassified && !hasCustomMultiband && (hasCustomSingleBandMode || meta.IsElevation || isSpectral || (!string.IsNullOrEmpty(effectiveShader) && effectiveShader != "none" && ds.RasterCount == 1));

            if (shouldRenderShader)
            {
                try
                {
                    int pW = previewWidth;
                    int pH = (int)Math.Max(1, Math.Round((double)height / width * pW));

                    var band = ds.GetRasterBand(1);
                    band.GetNoDataValue(out double noDataVal, out int hasNoData);

                    float[] floatBuf = new float[pW * pH];
                    band.ReadRaster(0, 0, width, height, floatBuf, pW, pH, 0, 0);

                    double[] gt = new double[6];
                    ds.GetGeoTransform(gt);

                    string projWkt = ds.GetProjectionRef();
                    bool isGeographic = false;
                    if (!string.IsNullOrWhiteSpace(projWkt))
                    {
                        using var srs = new SpatialReference(projWkt);
                        isGeographic = (srs.IsGeographic() == 1) && (srs.IsProjected() == 0);
                    }
                    else
                    {
                        isGeographic = Math.Abs(gt[1]) < 0.005;
                    }

                    double cellX = Math.Abs(gt[1]) * ((double)width / pW);
                    double cellY = Math.Abs(gt[5]) * ((double)height / pH);
                    if (isGeographic)
                    {
                        double midLat = gt[3] + (height / 2.0) * gt[5];
                        double latRad = midLat * Math.PI / 180.0;
                        cellX *= 111320.0 * Math.Max(0.1, Math.Cos(latRad));
                        cellY *= 111320.0;
                    }

                    double minElev = renderOpts?.StretchMin ?? meta.MinElevation;
                    double maxElev = renderOpts?.StretchMax ?? meta.MaxElevation;
                    if (minElev >= maxElev)
                    {
                        var stats = ElevationShadedRelief.GetElevationStats(ds);
                        minElev = stats.minElev;
                        maxElev = stats.maxElev;
                    }
                    if (isSpectral && renderOpts?.StretchMin == null && (minElev >= maxElev || minElev < -100 || maxElev > 100))
                    {
                        minElev = -1.0;
                        maxElev = 1.0;
                    }

                    byte[] bgra = ElevationShadedRelief.Render3DShadedReliefBgra(
                        floatBuf, pW, pH,
                        minElev, maxElev,
                        cellX, cellY,
                        hasNoData != 0 ? noDataVal : null,
                        effectivePalette,
                        effectiveShader,
                        renderOpts);

                    int stride = pW * 4;
                    var bmpSource = BitmapSource.Create(pW, pH, 96, 96, PixelFormats.Bgra32, null, bgra, stride);
                    bmpSource.Freeze();

                    string tmpPath = Path.Combine(cacheDir, $"tmp_{Guid.NewGuid():N}.png");
                    using (var fileStream = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 65536))
                    {
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bmpSource));
                        encoder.Save(fileStream);
                        fileStream.Flush(true);
                    }
                    try { File.Move(tmpPath, outPngPath, overwrite: true); } catch { }
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }

                    GdalCacheManager.PruneCache();

                    meta.PreviewImagePath = outPngPath;
                    meta.PreviewUrl = $"http://cache.geostudio.local/{cachePngName}";
                    return meta;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"ELEVATION_EX: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                }
            }

            try
            {
                int pW = previewWidth;
                int pH = (int)Math.Max(1, Math.Round((double)height / width * pW));

                byte[] rData;
                byte[] gData;
                byte[] bData;
                byte[]? aData = bands >= 4 ? new byte[pW * pH] : null;

                int rBand = Math.Clamp(renderOpts?.RedBand ?? 1, 1, bands);
                int gBand = Math.Clamp(renderOpts?.GreenBand ?? Math.Min(2, bands), 1, bands);
                int bBand = Math.Clamp(renderOpts?.BlueBand ?? Math.Min(3, bands), 1, bands);

                var b1 = ds.GetRasterBand(1);
                int ovrCount = b1 != null ? b1.GetOverviewCount() : 0;
                int bestIdx = -1;
                if (ovrCount > 0)
                {
                    for (int o = 0; o < ovrCount; o++)
                    {
                        var ovr = b1!.GetOverview(o);
                        if (ovr != null && ovr.XSize >= pW)
                        {
                            bestIdx = o;
                        }
                    }
                    if (bestIdx == -1) bestIdx = 0;
                }

                if (hasCustomMultiband && renderOpts != null)
                {
                    float[] rF = new float[pW * pH];
                    float[] gF = new float[pW * pH];
                    float[] bF = new float[pW * pH];
                    if (bestIdx >= 0)
                    {
                        var ovrR = ds.GetRasterBand(rBand).GetOverview(bestIdx);
                        var ovrG = ds.GetRasterBand(gBand).GetOverview(bestIdx);
                        var ovrB = ds.GetRasterBand(bBand).GetOverview(bestIdx);
                        ovrR.ReadRaster(0, 0, ovrR.XSize, ovrR.YSize, rF, pW, pH, 0, 0);
                        ovrG.ReadRaster(0, 0, ovrG.XSize, ovrG.YSize, gF, pW, pH, 0, 0);
                        ovrB.ReadRaster(0, 0, ovrB.XSize, ovrB.YSize, bF, pW, pH, 0, 0);
                        if (aData != null && bands >= 4)
                        {
                            var ovrA = ds.GetRasterBand(4).GetOverview(bestIdx);
                            ovrA.ReadRaster(0, 0, ovrA.XSize, ovrA.YSize, aData, pW, pH, 0, 0);
                        }
                    }
                    else
                    {
                        ds.GetRasterBand(rBand).ReadRaster(0, 0, width, height, rF, pW, pH, 0, 0);
                        ds.GetRasterBand(gBand).ReadRaster(0, 0, width, height, gF, pW, pH, 0, 0);
                        ds.GetRasterBand(bBand).ReadRaster(0, 0, width, height, bF, pW, pH, 0, 0);
                        if (aData != null && bands >= 4)
                            ds.GetRasterBand(4).ReadRaster(0, 0, width, height, aData, pW, pH, 0, 0);
                    }
                    rData = GdalBgraHelper.StretchFloatToByte(rF, renderOpts.RedMin, renderOpts.RedMax);
                    gData = GdalBgraHelper.StretchFloatToByte(gF, renderOpts.GreenMin, renderOpts.GreenMax);
                    bData = GdalBgraHelper.StretchFloatToByte(bF, renderOpts.BlueMin, renderOpts.BlueMax);
                }
                else if (bestIdx >= 0)
                {
                    rData = new byte[pW * pH];
                    gData = new byte[pW * pH];
                    bData = new byte[pW * pH];
                    if (aData != null) aData = new byte[pW * pH];

                    var ovrR = ds.GetRasterBand(rBand).GetOverview(bestIdx);
                    var ovrG = ds.GetRasterBand(gBand).GetOverview(bestIdx);
                    var ovrB = ds.GetRasterBand(bBand).GetOverview(bestIdx);
                    var ovrA = aData != null && bands >= 4 ? ds.GetRasterBand(4).GetOverview(bestIdx) : null;

                    ovrR.ReadRaster(0, 0, ovrR.XSize, ovrR.YSize, rData, pW, pH, 0, 0);
                    ovrG.ReadRaster(0, 0, ovrG.XSize, ovrG.YSize, gData, pW, pH, 0, 0);
                    ovrB.ReadRaster(0, 0, ovrB.XSize, ovrB.YSize, bData, pW, pH, 0, 0);
                    if (ovrA != null && aData != null)
                        ovrA.ReadRaster(0, 0, ovrA.XSize, ovrA.YSize, aData, pW, pH, 0, 0);
                }
                else
                {
                    rData = new byte[pW * pH];
                    gData = new byte[pW * pH];
                    bData = new byte[pW * pH];
                    if (aData != null) aData = new byte[pW * pH];

                    Parallel.Invoke(
                        () =>
                        {
                            using var ds1 = Gdal.Open(filePath, Access.GA_ReadOnly);
                            ds1.GetRasterBand(rBand).ReadRaster(0, 0, width, height, rData, pW, pH, 0, 0);
                        },
                        () =>
                        {
                            using var ds2 = Gdal.Open(filePath, Access.GA_ReadOnly);
                            ds2.GetRasterBand(gBand).ReadRaster(0, 0, width, height, gData, pW, pH, 0, 0);
                        },
                        () =>
                        {
                            using var ds3 = Gdal.Open(filePath, Access.GA_ReadOnly);
                            ds3.GetRasterBand(bBand).ReadRaster(0, 0, width, height, bData, pW, pH, 0, 0);
                        },
                        () =>
                        {
                            if (aData != null && bands >= 4)
                            {
                                using var ds4 = Gdal.Open(filePath, Access.GA_ReadOnly);
                                ds4.GetRasterBand(4).ReadRaster(0, 0, width, height, aData, pW, pH, 0, 0);
                            }
                        }
                    );
                }

                byte[] bgra = new byte[pW * pH * 4];

                ColorTable? ct = null;
                try { ct = b1?.GetRasterColorTable(); } catch { }
                isClassified = !hasCustomMultiband && !hasCustomSingleBandMode && (
                                isClassified || meta.IsClassified || (ct != null && ct.GetCount() > 0) ||
                                (!string.IsNullOrEmpty(shaderMode) && shaderMode.Contains("paletted", StringComparison.OrdinalIgnoreCase)) ||
                                (!string.IsNullOrEmpty(palette) && palette.Contains("LULC", StringComparison.OrdinalIgnoreCase)) ||
                                filePath.Contains("LULC", StringComparison.OrdinalIgnoreCase) ||
                                filePath.Contains("LandCover", StringComparison.OrdinalIgnoreCase));

                if (isClassified && bands == 1 && GeoStudio.Raster.Services.RasterSymbologyService.LayerCustomIntLuts.TryGetValue(filePath, out var intLut) && System.Linq.Enumerable.Any(intLut.Keys, k => k < 0 || k >= 256))
                {
                    int[] intData = new int[pW * pH];
                    if (bestIdx >= 0 && b1 != null)
                    {
                        var ovrR = b1.GetOverview(bestIdx);
                        ovrR.ReadRaster(0, 0, ovrR.XSize, ovrR.YSize, intData, pW, pH, 0, 0);
                    }
                    else if (b1 != null)
                    {
                        b1.ReadRaster(0, 0, width, height, intData, pW, pH, 0, 0);
                    }
                    GdalBgraHelper.PackBgraClassifiedInt(bgra, pW, pH, intData, intLut);
                }
                else
                {
                    uint[]? colorLut = (isClassified && bands == 1) ? GdalBgraHelper.BuildColorLut(filePath, ct) : null;
                    GdalBgraHelper.PackBgra(bgra, pW, pH, bands, isClassified, colorLut, rData, gData, bData, aData);
                }

                int stride = pW * 4;
                var bmpSource = BitmapSource.Create(pW, pH, 96, 96, PixelFormats.Bgra32, null, bgra, stride);
                bmpSource.Freeze();

                string tmpPathRgb = Path.Combine(cacheDir, $"tmp_{Guid.NewGuid():N}.png");
                using (var fileStream = new FileStream(tmpPathRgb, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 65536))
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bmpSource));
                    encoder.Save(fileStream);
                    fileStream.Flush(true);
                }
                try { File.Move(tmpPathRgb, outPngPath, overwrite: true); } catch { }
                try { if (File.Exists(tmpPathRgb)) File.Delete(tmpPathRgb); } catch { }

                GdalCacheManager.PruneCache();

                meta.PreviewImagePath = outPngPath;
                meta.PreviewUrl = $"http://cache.geostudio.local/{cachePngName}";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Overview extraction warning: {ex.Message}");
            }

            return meta;
        }
    }
}
