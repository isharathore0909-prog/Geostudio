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

        public static void PackBgraClassifiedInt(
            byte[] bgra,
            int width,
            int height,
            int[] intData,
            System.Collections.Generic.Dictionary<int, uint> intLut)
        {
            int count = width * height;
            for (int i = 0; i < count; i++)
            {
                uint col = intLut.TryGetValue(intData[i], out uint c) ? c : 0;
                int dst = i * 4;
                bgra[dst] = (byte)(col & 0xFF);
                bgra[dst + 1] = (byte)((col >> 8) & 0xFF);
                bgra[dst + 2] = (byte)((col >> 16) & 0xFF);
                bgra[dst + 3] = (byte)((col >> 24) & 0xFF);
            }
        }

        public static byte[] StretchFloatToByte(float[] src, double minVal, double maxVal)
        {
            byte[] dst = new byte[src.Length];
            double span = maxVal - minVal;
            if (span <= 1e-6) span = 1.0;
            for (int i = 0; i < src.Length; i++)
            {
                float v = src[i];
                if (float.IsNaN(v) || float.IsInfinity(v)) { dst[i] = 0; continue; }
                double norm = (v - minVal) / span;
                dst[i] = (byte)Math.Clamp((int)(norm * 255.0), 0, 255);
            }
            return dst;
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
