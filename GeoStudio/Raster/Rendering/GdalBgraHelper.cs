using System;
using OSGeo.GDAL;
using GeoStudio.Raster.Services;

namespace GeoStudio.Raster
{
    internal static class GdalBgraHelper
    {
        public static uint[] BuildColorLut(string filePath, ColorTable? ct)
        {
            uint[] colorLut = new uint[256];
            if (RasterSymbologyService.LayerCustomLuts.TryGetValue(filePath, out var customLut) && customLut != null)
            {
                Array.Copy(customLut, colorLut, 256);
            }
            else if (ct != null && ct.GetCount() > 0)
            {
                int cnt = ct.GetCount();
                for (int i = 0; i < 256; i++)
                {
                    if (i < cnt)
                    {
                        var entry = ct.GetColorEntry(i);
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
                foreach (var kvp in RasterSymbologyService.Lulc22Taxonomy)
                {
                    if (kvp.Key >= 0 && kvp.Key < 256)
                    {
                        var (cr, cg, cb, ca) = RasterSymbologyService.ParseHexToRgba(kvp.Value.Hex);
                        if (kvp.Key == 0) ca = 0;
                        colorLut[kvp.Key] = (uint)(cb | (cg << 8) | (cr << 16) | (ca << 24));
                    }
                }
            }
            return colorLut;
        }

        public static unsafe void PackBgra(
            byte[] bgra,
            int width,
            int height,
            int bands,
            bool isClassified,
            uint[]? colorLut,
            byte[] rData,
            byte[] gData,
            byte[] bData,
            byte[]? aData)
        {
            fixed (byte* pBgra = bgra, pR = rData, pG = gData, pB = bData)
            {
                byte* pDst = pBgra;
                byte* pEnd = pBgra + (width * height * 4);
                byte* pSrcR = pR;
                byte* pSrcG = pG;
                byte* pSrcB = pB;

                if (isClassified && bands == 1 && colorLut != null)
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
}
