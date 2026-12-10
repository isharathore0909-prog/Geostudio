using System;
using System.Collections.Generic;
using System.IO;
using GeoStudio.Raster;
using OSGeo.GDAL;
using OSGeo.OSR;

namespace GeoStudio.PointCloud
{
    internal static class LasRasterizationHelpers
    {
        public static SpatialReference? ResolveSourceSrs(LasHeaderInfo header, double minX, double maxY)
        {
            if (!string.IsNullOrEmpty(header.CrsWkt))
            {
                var srs = new SpatialReference(header.CrsWkt);
                srs.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);
                return srs;
            }
            if (header.EpsgCode.HasValue && header.EpsgCode.Value > 0)
            {
                var srs = new SpatialReference("");
                srs.ImportFromEPSG(header.EpsgCode.Value);
                srs.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);
                return srs;
            }
            if (header.IsProjected || Math.Abs(minX) > 180 || Math.Abs(maxY) > 90)
            {
                var srs = new SpatialReference("");
                srs.ImportFromEPSG(32643);
                srs.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);
                return srs;
            }
            return null;
        }

        public static CoordinateTransformation? SetupWgs84TransformAndBounds(
            LasHeaderInfo header,
            ref double minX,
            ref double maxX,
            ref double minY,
            ref double maxY,
            bool logWarning = false)
        {
            try
            {
                using var srcSrs = ResolveSourceSrs(header, minX, maxY);
                if (srcSrs == null) return null;

                using var dstSrs = new SpatialReference("");
                dstSrs.ImportFromEPSG(4326);
                dstSrs.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);

                if (srcSrs.IsSame(dstSrs, null) == 0 && (srcSrs.IsProjected() == 1 || header.IsProjected))
                {
                    var ct = new CoordinateTransformation(srcSrs, dstSrs);
                    double[] pMin = new[] { minX, minY, header.MinZ };
                    double[] pMax = new[] { maxX, maxY, header.MaxZ };
                    ct.TransformPoint(pMin);
                    ct.TransformPoint(pMax);
                    minX = Math.Min(pMin[0], pMax[0]);
                    maxX = Math.Max(pMin[0], pMax[0]);
                    minY = Math.Min(pMin[1], pMax[1]);
                    maxY = Math.Max(pMin[1], pMax[1]);
                    return ct;
                }
            }
            catch (Exception ex)
            {
                if (logWarning)
                    System.Diagnostics.Debug.WriteLine($"CRS setup warning in surface rasterizer: {ex.Message}");
            }
            return null;
        }

        public static (int gridW, int gridH) ComputeGridDimensions(
            double spanX, double spanY, int targetResolution, int minDim, int maxDim)
        {
            double aspect = spanX / spanY;
            int gridW = aspect >= 1.0 ? targetResolution : Math.Max(minDim, (int)(targetResolution * aspect));
            int gridH = aspect >= 1.0 ? Math.Max(minDim, (int)(targetResolution / aspect)) : targetResolution;
            return (Math.Min(maxDim, Math.Max(minDim, gridW)), Math.Min(maxDim, Math.Max(minDim, gridH)));
        }

        public static string PrepareSurfaceOutputPath(string lasFilePath, string suffix)
        {
            string outDir = Path.Combine(Path.GetTempPath(), "GeoStudio", "Surfaces");
            Directory.CreateDirectory(outDir);
            string outTif = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(lasFilePath)}{suffix}.tif");
            if (File.Exists(outTif))
            {
                try { File.Delete(outTif); } catch { }
            }
            return outTif;
        }

        public static void WriteFloatGeoTiff(
            string outTif, int gridW, int gridH,
            double minX, double maxY, double spanX, double spanY,
            float[] data, SpatialReference? customSrs = null)
        {
            var drv = Gdal.GetDriverByName("GTiff");
            string[] options = new[] { "COMPRESS=DEFLATE", "TILED=YES", "PREDICTOR=3" };
            using var ds = drv.Create(outTif, gridW, gridH, 1, DataType.GDT_Float32, options);
            ds.SetGeoTransform(new[] { minX, spanX / gridW, 0, maxY, 0, -(spanY / gridH) });
            SetDatasetProjection(ds, customSrs);

            var band = ds.GetRasterBand(1);
            band.SetNoDataValue(-9999.0);
            band.WriteRaster(0, 0, gridW, gridH, data, gridW, gridH, 0, 0);
            band.FlushCache();
            ds.FlushCache();
        }

        public static void WriteRgbaGeoTiff(
            string outTif, int gridW, int gridH,
            double minX, double maxY, double spanX, double spanY,
            byte[] rGrid, byte[] gGrid, byte[] bGrid, byte[] aGrid)
        {
            var drv = Gdal.GetDriverByName("GTiff");
            string[] options = new[] { "COMPRESS=DEFLATE", "TILED=YES", "PREDICTOR=2" };
            using var ds = drv.Create(outTif, gridW, gridH, 4, DataType.GDT_Byte, options);
            ds.SetGeoTransform(new[] { minX, spanX / gridW, 0, maxY, 0, -(spanY / gridH) });
            SetDatasetProjection(ds, null);

            ds.GetRasterBand(1).WriteRaster(0, 0, gridW, gridH, rGrid, gridW, gridH, 0, 0);
            ds.GetRasterBand(2).WriteRaster(0, 0, gridW, gridH, gGrid, gridW, gridH, 0, 0);
            ds.GetRasterBand(3).WriteRaster(0, 0, gridW, gridH, bGrid, gridW, gridH, 0, 0);
            ds.GetRasterBand(4).WriteRaster(0, 0, gridW, gridH, aGrid, gridW, gridH, 0, 0);
            ds.FlushCache();
        }

        private static void SetDatasetProjection(Dataset ds, SpatialReference? customSrs)
        {
            if (customSrs != null)
            {
                customSrs.ExportToWkt(out string customWkt, null);
                ds.SetProjection(customWkt);
                return;
            }
            using var srs = new SpatialReference("");
            srs.ImportFromEPSG(4326);
            srs.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);
            srs.ExportToWkt(out string wkt, null);
            ds.SetProjection(wkt);
        }

        public static (float cMin, float cMax) SampleRgbRange(
            FileStream fs, long startPos, ulong total, int recordLen, int rgbOffset)
        {
            float cMin = 0f, cMax = 255f;
            var sampleVals = new List<ushort>(3000);
            int sampleStep = Math.Max(1, (int)(total / 1000));
            byte[] sBuf = new byte[recordLen];

            for (int s = 0; s < 1000; s++)
            {
                long sPos = startPos + ((long)s * sampleStep * recordLen);
                if (sPos + recordLen > fs.Length) break;
                fs.Seek(sPos, SeekOrigin.Begin);
                if (fs.Read(sBuf, 0, recordLen) < recordLen) break;

                ushort sr = BitConverter.ToUInt16(sBuf, rgbOffset);
                ushort sg = BitConverter.ToUInt16(sBuf, rgbOffset + 2);
                ushort sb = BitConverter.ToUInt16(sBuf, rgbOffset + 4);
                if (sr > 0 || sg > 0 || sb > 0)
                {
                    sampleVals.Add(sr);
                    sampleVals.Add(sg);
                    sampleVals.Add(sb);
                }
            }

            if (sampleVals.Count > 60)
            {
                sampleVals.Sort();
                if (sampleVals[^1] > 255)
                {
                    int idx1 = Math.Clamp((int)(sampleVals.Count * 0.01), 0, sampleVals.Count - 1);
                    int idx99 = Math.Clamp((int)(sampleVals.Count * 0.99), 0, sampleVals.Count - 1);
                    ushort p1 = sampleVals[idx1];
                    ushort p99 = sampleVals[idx99];
                    if (p99 - p1 > 100) { cMin = p1; cMax = p99; } else { cMin = 0; cMax = 65535; }
                }
            }

            return (cMin, cMax);
        }

        public static byte ReadClassification(byte[] buf, int recordFormat)
            => recordFormat >= 6 ? buf[16] : (byte)(buf[15] & 0x1F);

        public static void DecodeAndTransformPoint(
            byte[] buf, LasHeaderInfo header, CoordinateTransformation? ct, double[] ptBuf,
            out double x, out double y, out float z)
        {
            x = (BitConverter.ToInt32(buf, 0) * header.ScaleX) + header.OffsetX;
            y = (BitConverter.ToInt32(buf, 4) * header.ScaleY) + header.OffsetY;
            z = (float)((BitConverter.ToInt32(buf, 8) * header.ScaleZ) + header.OffsetZ);
            if (ct != null)
            {
                ptBuf[0] = x; ptBuf[1] = y; ptBuf[2] = z;
                ct.TransformPoint(ptBuf);
                x = ptBuf[0]; y = ptBuf[1];
            }
        }
    }
}
