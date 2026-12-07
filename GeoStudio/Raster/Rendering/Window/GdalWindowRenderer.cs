using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OSGeo.GDAL;
using OSGeo.OSR;

namespace GeoStudio.Raster
{
    public static class GdalWindowRenderer
    {
        public static WindowRenderResult RenderWindow(
            string filePath,
            double reqMinLon, double reqMinLat, double reqMaxLon, double reqMaxLat,
            int screenW, int screenH,
            string? shaderMode = null,
            string? palette = null)
        {
            GdalCacheManager.Initialize();
            if (!File.Exists(filePath)) return new WindowRenderResult { Success = false };

            try
            {
                lock (GdalCacheManager.DatasetLock)
                {
                var ds = GdalCacheManager.GetOpenDataset(filePath);
                if (ds == null) return new WindowRenderResult { Success = false };

                double[] gt = new double[6];
                ds.GetGeoTransform(gt);
                if (gt[1] == 0 || gt[5] == 0) return new WindowRenderResult { Success = false };

                int fullW = ds.RasterXSize;
                int fullH = ds.RasterYSize;
                int bands = ds.RasterCount;

                double minX = reqMinLon;
                double minY = reqMinLat;
                double maxX = reqMaxLon;
                double maxY = reqMaxLat;

                CoordinateTransformation? ctTo4326 = null;
                string projWkt = ds.GetProjectionRef();
                if (!string.IsNullOrWhiteSpace(projWkt))
                {
                    using var srsRaster = new SpatialReference(projWkt);
                    srsRaster.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);
                    using var srs4326 = new SpatialReference("");
                    srs4326.ImportFromEPSG(4326);
                    srs4326.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);

                    if (srsRaster.IsSame(srs4326, null) == 0 && srsRaster.IsProjected() == 1)
                    {
                        using var ctToRaster = new CoordinateTransformation(srs4326, srsRaster);
                        ctTo4326 = new CoordinateTransformation(srsRaster, srs4326);

                        double[] pMin = new double[] { reqMinLon, reqMinLat, 0 };
                        double[] pMax = new double[] { reqMaxLon, reqMaxLat, 0 };
                        ctToRaster.TransformPoint(pMin);
                        ctToRaster.TransformPoint(pMax);

                        minX = Math.Min(pMin[0], pMax[0]);
                        maxX = Math.Max(pMin[0], pMax[0]);
                        minY = Math.Min(pMin[1], pMax[1]);
                        maxY = Math.Max(pMin[1], pMax[1]);
                    }
                }

                bool flipPositiveY = ctTo4326 == null && gt[5] > 0;
                double pxMinX = (minX - gt[0]) / gt[1];
                double pxMaxX = (maxX - gt[0]) / gt[1];
                double pxMinY = flipPositiveY
                    ? fullH - (maxY - gt[3]) / gt[5]
                    : (maxY - gt[3]) / gt[5];
                double pxMaxY = flipPositiveY
                    ? fullH - (minY - gt[3]) / gt[5]
                    : (minY - gt[3]) / gt[5];

                int x1 = (int)Math.Floor(Math.Min(pxMinX, pxMaxX));
                int x2 = (int)Math.Ceiling(Math.Max(pxMinX, pxMaxX));
                int y1 = (int)Math.Floor(Math.Min(pxMinY, pxMaxY));
                int y2 = (int)Math.Ceiling(Math.Max(pxMinY, pxMaxY));

                int xOff = Math.Max(0, x1);
                int yOff = Math.Max(0, y1);
                int xEnd = Math.Min(fullW, x2);
                int yEnd = Math.Min(fullH, y2);

                int winW = xEnd - xOff;
                int winH = yEnd - yOff;

                if (winW <= 0 || winH <= 0)
                    return new WindowRenderResult { Success = false };

                int targetMaxW = 4096;
                int targetMaxH = 4096;

                int targetW = winW <= targetMaxW ? winW : targetMaxW;
                int targetH = (int)Math.Max(1, Math.Round((double)winH / winW * targetW));
                if (targetH > targetMaxH)
                {
                    targetH = targetMaxH;
                    targetW = Math.Max(1, (int)Math.Round((double)winW / winH * targetH));
                }

                byte[] bgra;
                string? spectralFromPath = ElevationShadedRelief.DetectSpectralIndex(filePath);
                bool isSpectral = spectralFromPath != null ||
                                  (!string.IsNullOrEmpty(shaderMode) &&
                                   (shaderMode.Contains("ndwi") || shaderMode.Contains("ndvi") || shaderMode.Contains("evi") ||
                                    shaderMode.Contains("ndbi") || shaderMode.Contains("nbr")));

                ColorTable? ctObj = null;
                if (bands == 1)
                {
                    try { ctObj = ds.GetRasterBand(1)?.GetRasterColorTable(); } catch { }
                }
                bool isClassified = (ctObj != null && ctObj.GetCount() > 0) ||
                                    (!string.IsNullOrEmpty(shaderMode) && shaderMode.Contains("paletted", StringComparison.OrdinalIgnoreCase)) ||
                                    (!string.IsNullOrEmpty(palette) && palette.Contains("LULC", StringComparison.OrdinalIgnoreCase)) ||
                                    filePath.Contains("LULC", StringComparison.OrdinalIgnoreCase) ||
                                    filePath.Contains("LandCover", StringComparison.OrdinalIgnoreCase);

                bool isElevation = !isClassified && (ElevationShadedRelief.IsElevationRaster(ds, filePath) ||
                                   isSpectral ||
                                   (!string.IsNullOrEmpty(shaderMode) && shaderMode != "none" && !shaderMode.Contains("paletted", StringComparison.OrdinalIgnoreCase) && ds.RasterCount == 1));

                if (isElevation)
                {
                    float[] floatBuf = new float[targetW * targetH];
                    {
                        var b1 = ds.GetRasterBand(1);
                        int safeWinW = Math.Min(winW, fullW - xOff);
                        int safeWinH = Math.Min(winH, fullH - yOff);
                        b1.ReadRaster(xOff, yOff, safeWinW, safeWinH, floatBuf, targetW, targetH, 0, 0);
                        b1.GetNoDataValue(out double noDataVal, out int hasNoData);

                        var (minElev, maxElev) = ElevationShadedRelief.GetElevationStats(ds);
                        if (isSpectral && (minElev >= maxElev || minElev < -100 || maxElev > 100))
                        {
                            minElev = -1.0;
                            maxElev = 1.0;
                        }

                        double cellX = Math.Abs(gt[1]) * ((double)winW / targetW);
                        double cellY = Math.Abs(gt[5]) * ((double)winH / targetH);
                        if (ctTo4326 == null && Math.Abs(gt[1]) < 0.005)
                        {
                            double midLat = (reqMinLat + reqMaxLat) / 2.0;
                            double latRad = midLat * Math.PI / 180.0;
                            cellX *= 111320.0 * Math.Max(0.1, Math.Cos(latRad));
                            cellY *= 111320.0;
                        }

                        string effectiveShader = isSpectral && (string.IsNullOrEmpty(shaderMode) || shaderMode == "atlas")
                            ? (spectralFromPath?.ToLowerInvariant() ?? "ndwi")
                            : (string.IsNullOrEmpty(shaderMode) ? "atlas" : shaderMode);
                        string effectivePalette = isSpectral && (string.IsNullOrEmpty(palette) || palette == "GLOBAL_MAPPER_ATLAS")
                            ? effectiveShader.ToUpperInvariant()
                            : (string.IsNullOrEmpty(palette) ? "GLOBAL_MAPPER_ATLAS" : palette);

                        bgra = ElevationShadedRelief.Render3DShadedReliefBgra(
                            floatBuf, targetW, targetH,
                            minElev, maxElev,
                            cellX, cellY,
                            hasNoData != 0 ? noDataVal : null,
                            effectivePalette,
                            effectiveShader);
                    }
                }
                else
                {
                    byte[] rData = new byte[targetW * targetH];
                    byte[] gData = new byte[targetW * targetH];
                    byte[] bData = new byte[targetW * targetH];
                    byte[]? aData = bands >= 4 ? new byte[targetW * targetH] : null;

                    int rBand = 1;
                    int gBand = Math.Min(2, bands);
                    int bBand = Math.Min(3, bands);

                    {
                        var b1 = ds.GetRasterBand(rBand);
                        int ovrCount = b1 != null ? b1.GetOverviewCount() : 0;
                        Band rBandObj = ds.GetRasterBand(rBand);
                        Band gBandObj = ds.GetRasterBand(gBand);
                        Band bBandObj = ds.GetRasterBand(bBand);
                        Band? aBandObj = aData != null && bands >= 4 ? ds.GetRasterBand(4) : null;

                        if (ovrCount > 0 && winW > targetW * 2)
                        {
                            int bestIdx = -1;
                            for (int o = 0; o < ovrCount; o++)
                            {
                                var ovr = b1!.GetOverview(o);
                                if (ovr != null && (ovr.XSize * ((double)winW / fullW)) >= targetW)
                                {
                                    bestIdx = o;
                                }
                            }
                            if (bestIdx == -1) bestIdx = 0;

                            if (bestIdx >= 0)
                            {
                                rBandObj = ds.GetRasterBand(rBand).GetOverview(bestIdx);
                                gBandObj = ds.GetRasterBand(gBand).GetOverview(bestIdx);
                                bBandObj = ds.GetRasterBand(bBand).GetOverview(bestIdx);
                                if (aBandObj != null) aBandObj = ds.GetRasterBand(4).GetOverview(bestIdx);

                                int ovrFullW = rBandObj.XSize;
                                int ovrFullH = rBandObj.YSize;
                                int ovrXOff = Math.Clamp((int)Math.Floor((double)xOff / fullW * ovrFullW), 0, Math.Max(0, ovrFullW - 1));
                                int ovrYOff = Math.Clamp((int)Math.Floor((double)yOff / fullH * ovrFullH), 0, Math.Max(0, ovrFullH - 1));
                                int ovrWinW = Math.Clamp((int)Math.Ceiling((double)winW / fullW * ovrFullW), 1, ovrFullW - ovrXOff);
                                int ovrWinH = Math.Clamp((int)Math.Ceiling((double)winH / fullH * ovrFullH), 1, ovrFullH - ovrYOff);

                                rBandObj.ReadRaster(ovrXOff, ovrYOff, ovrWinW, ovrWinH, rData, targetW, targetH, 0, 0);
                                gBandObj.ReadRaster(ovrXOff, ovrYOff, ovrWinW, ovrWinH, gData, targetW, targetH, 0, 0);
                                bBandObj.ReadRaster(ovrXOff, ovrYOff, ovrWinW, ovrWinH, bData, targetW, targetH, 0, 0);
                                if (aBandObj != null && aData != null)
                                    aBandObj.ReadRaster(ovrXOff, ovrYOff, ovrWinW, ovrWinH, aData, targetW, targetH, 0, 0);
                            }
                            else
                            {
                                int safeWinW = Math.Min(winW, fullW - xOff);
                                int safeWinH = Math.Min(winH, fullH - yOff);
                                rBandObj.ReadRaster(xOff, yOff, safeWinW, safeWinH, rData, targetW, targetH, 0, 0);
                                gBandObj.ReadRaster(xOff, yOff, safeWinW, safeWinH, gData, targetW, targetH, 0, 0);
                                bBandObj.ReadRaster(xOff, yOff, safeWinW, safeWinH, bData, targetW, targetH, 0, 0);
                                if (aBandObj != null && aData != null)
                                    aBandObj.ReadRaster(xOff, yOff, safeWinW, safeWinH, aData, targetW, targetH, 0, 0);
                            }
                        }
                        else
                        {
                            if (winW > 8192)
                            {
                                return new WindowRenderResult { Success = false };
                            }

                            int safeWinW = Math.Min(winW, fullW - xOff);
                            int safeWinH = Math.Min(winH, fullH - yOff);
                            rBandObj.ReadRaster(xOff, yOff, safeWinW, safeWinH, rData, targetW, targetH, 0, 0);
                            gBandObj.ReadRaster(xOff, yOff, safeWinW, safeWinH, gData, targetW, targetH, 0, 0);
                            bBandObj.ReadRaster(xOff, yOff, safeWinW, safeWinH, bData, targetW, targetH, 0, 0);
                            if (aBandObj != null && aData != null)
                                aBandObj.ReadRaster(xOff, yOff, safeWinW, safeWinH, aData, targetW, targetH, 0, 0);
                        }
                    }

                    bgra = new byte[targetW * targetH * 4];

                    uint[] colorLut = new uint[256];
                    if (isClassified && bands == 1)
                    {
                        if (GeoStudio.Raster.Services.RasterSymbologyService.LayerCustomLuts.TryGetValue(filePath, out var customLut) && customLut != null)
                        {
                            Array.Copy(customLut, colorLut, 256);
                        }
                        else if (ctObj != null && ctObj.GetCount() > 0)
                        {
                            int cnt = ctObj.GetCount();
                            for (int i = 0; i < 256; i++)
                            {
                                if (i < cnt)
                                {
                                    var entry = ctObj.GetColorEntry(i);
                                    byte cr = (byte)Math.Clamp((int)entry.c1, 0, 255);
                                    byte cg = (byte)Math.Clamp((int)entry.c2, 0, 255);
                                    byte cb = (byte)Math.Clamp((int)entry.c3, 0, 255);
                                    byte ca = (byte)Math.Clamp((int)entry.c4, 0, 255);
                                    if (i == 0) ca = 0;
                                    colorLut[i] = (uint)(cb | (cg << 8) | (cr << 16) | (ca << 24));
                                }
                            }
                        }
                        else
                        {
                            foreach (var kvp in GeoStudio.Raster.Services.RasterSymbologyService.Lulc22Taxonomy)
                            {
                                if (kvp.Key >= 0 && kvp.Key < 256)
                                {
                                    var (cr, cg, cb, ca) = GeoStudio.Raster.Services.RasterSymbologyService.ParseHexToRgba(kvp.Value.Hex);
                                    if (kvp.Key == 0) ca = 0;
                                    colorLut[kvp.Key] = (uint)(cb | (cg << 8) | (cr << 16) | (ca << 24));
                                }
                            }
                        }
                    }

                    unsafe
                    {
                        fixed (byte* pBgra = bgra, pR = rData, pG = gData, pB = bData)
                        {
                            byte* pDst = pBgra;
                            byte* pEnd = pBgra + (targetW * targetH * 4);
                            byte* pSrcR = pR;
                            byte* pSrcG = pG;
                            byte* pSrcB = pB;

                            if (isClassified && bands == 1)
                            {
                                fixed (uint* pLut = colorLut)
                                {
                                    uint* pDstU = (uint*)pBgra;
                                    byte* pSrc = pR;
                                    while (pDst < pEnd)
                                    {
                                        *pDstU++ = pLut[*pSrc++];
                                        pDst += 4;
                                    }
                                }
                            }
                            else if (aData != null)
                            {
                                fixed (byte* pA = aData)
                                {
                                    byte* pSrcA = pA;
                                    while (pDst < pEnd)
                                    {
                                        byte b = *pSrcB++;
                                        byte g = *pSrcG++;
                                        byte r = *pSrcR++;
                                        byte a = *pSrcA++;
                                        if (a == 0 && (r != 0 || g != 0 || b != 0)) a = 255;
                                        *pDst++ = b;
                                        *pDst++ = g;
                                        *pDst++ = r;
                                        *pDst++ = a;
                                    }
                                }
                            }
                            else
                            {
                                bool isSingleBand = bands == 1;
                                while (pDst < pEnd)
                                {
                                    byte b = *pSrcB++;
                                    byte g = *pSrcG++;
                                    byte r = *pSrcR++;
                                    *pDst++ = b;
                                    *pDst++ = g;
                                    *pDst++ = r;
                                    *pDst++ = (byte)(isSingleBand ? 255 : ((r == 0 && g == 0 && b == 0) ? 0 : 255));
                                }
                            }
                        }
                    }
                }

                return GdalWindowWriter.SavePngAndComputeResult(bgra, targetW, targetH, gt, xOff, xEnd, yOff, yEnd, ctTo4326, fullH, flipPositiveY);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Window render warning: {ex.Message}");
                return new WindowRenderResult { Success = false };
            }
        }
    }
}
