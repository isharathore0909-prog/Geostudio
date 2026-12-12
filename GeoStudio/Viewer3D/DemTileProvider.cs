using System;
using System.IO;
using MaxRev.Gdal.Core;
using OSGeo.GDAL;

namespace GeoStudio.Viewer3D
{
    public sealed class DemMetadata
    {
        public string Role { get; set; } = "DEM";
        public int Width { get; set; }
        public int Height { get; set; }
        public double MinX { get; set; }
        public double MaxX { get; set; }
        public double MinY { get; set; }
        public double MaxY { get; set; }
        public double MinZ { get; set; }
        public double MaxZ { get; set; }
        public double WorldWidthMeters { get; set; }
        public double WorldHeightMeters { get; set; }
        public double CellSizeX { get; set; }
        public double CellSizeY { get; set; }
        public int BandCount { get; set; }
        public bool HasRgb { get; set; }
        public int OverviewCount { get; set; }
    }

    public static class DemTileProvider
    {
        private static bool _gdalReady;
        private static readonly object _gdalLock = new();

        public static void EnsureGdal()
        {
            if (_gdalReady) return;
            lock (_gdalLock)
            {
                if (_gdalReady) return;
                GdalBase.ConfigureAll();
                Gdal.AllRegister();
                _gdalReady = true;
            }
        }

        public static string DetectRasterRole(string filePath)
        {
            string name = Path.GetFileNameWithoutExtension(filePath).ToLowerInvariant();
            if (name.Contains("dsm")) return "DSM";
            if (name.Contains("dtm")) return "DTM";
            if (name.Contains("chm")) return "CHM";
            if (name.Contains("dem")) return "DEM";
            return "DEM";
        }

        public static DemMetadata GetMetadata(string filePath)
        {
            EnsureGdal();
            using var ds = Gdal.Open(filePath, Access.GA_ReadOnly)
                ?? throw new InvalidOperationException($"GDAL could not open raster: {filePath}");

            int w = ds.RasterXSize;
            int h = ds.RasterYSize;
            double[] gt = new double[6];
            ds.GetGeoTransform(gt);
            if (gt[1] == 0) { gt[1] = 1.0; gt[5] = -1.0; }

            double minX = gt[0];
            double maxX = gt[0] + w * gt[1];
            double maxY = gt[3];
            double minY = gt[3] + h * gt[5];
            if (minX > maxX) (minX, maxX) = (maxX, minX);
            if (minY > maxY) (minY, maxY) = (maxY, minY);

            // Fast overview sample for min/max Z on 40 GB rasters (never scan full raster)
            var sample = ReadElevationWindow(ds, 0, 0, w, h, 256, 256);
            ComputeRobustMinMax(sample, out double minZ, out double maxZ);

            bool isGeographic = Math.Abs(minX) <= 180.0 && Math.Abs(maxX) <= 180.0 &&
                                Math.Abs(minY) <= 90.0 && Math.Abs(maxY) <= 90.0 &&
                                (maxX - minX) < 10.0 && (maxY - minY) < 10.0;
            double midLatRad = ((minY + maxY) * 0.5) * Math.PI / 180.0;
            double scaleX = isGeographic ? 111320.0 * Math.Cos(midLatRad) : 1.0;
            double scaleY = isGeographic ? 111320.0 : 1.0;

            using var band = ds.GetRasterBand(1);
            bool hasRgb = ds.RasterCount >= 3 && band.DataType == DataType.GDT_Byte;
            return new DemMetadata
            {
                Role = DetectRasterRole(filePath),
                Width = w,
                Height = h,
                MinX = minX,
                MaxX = maxX,
                MinY = minY,
                MaxY = maxY,
                MinZ = minZ,
                MaxZ = maxZ,
                WorldWidthMeters = Math.Max(1.0, (maxX - minX) * scaleX),
                WorldHeightMeters = Math.Max(1.0, (maxY - minY) * scaleY),
                CellSizeX = Math.Abs(gt[1]) * scaleX,
                CellSizeY = Math.Abs(gt[5]) * scaleY,
                BandCount = ds.RasterCount,
                HasRgb = hasRgb,
                OverviewCount = band.GetOverviewCount()
            };
        }

        public static float[] ReadTileFloat32(string filePath, int xOff, int yOff, int xSize, int ySize, int outW, int outH)
        {
            EnsureGdal();
            using var ds = Gdal.Open(filePath, Access.GA_ReadOnly)
                ?? throw new InvalidOperationException($"GDAL could not open raster: {filePath}");

            int w = Math.Max(1, Math.Min(xSize, ds.RasterXSize - xOff));
            int h = Math.Max(1, Math.Min(ySize, ds.RasterYSize - yOff));
            return ReadElevationWindow(ds, xOff, yOff, w, h, outW, outH);
        }

        public static byte[]? ReadTileRgb(string filePath, int xOff, int yOff, int xSize, int ySize, int outW, int outH)
        {
            EnsureGdal();
            using var ds = Gdal.Open(filePath, Access.GA_ReadOnly);
            if (ds == null || ds.RasterCount < 3) return null;

            int w = Math.Max(1, Math.Min(xSize, ds.RasterXSize - xOff));
            int h = Math.Max(1, Math.Min(ySize, ds.RasterYSize - yOff));
            int count = outW * outH;
            byte[] r = new byte[count], g = new byte[count], b = new byte[count];

            using (var b1 = ds.GetRasterBand(1)) b1.ReadRaster(xOff, yOff, w, h, r, outW, outH, 0, 0);
            using (var b2 = ds.GetRasterBand(2)) b2.ReadRaster(xOff, yOff, w, h, g, outW, outH, 0, 0);
            using (var b3 = ds.GetRasterBand(3)) b3.ReadRaster(xOff, yOff, w, h, b, outW, outH, 0, 0);

            byte[] rgb = new byte[count * 3];
            for (int i = 0; i < count; i++)
            {
                int o = i * 3;
                rgb[o] = r[i];
                rgb[o + 1] = g[i];
                rgb[o + 2] = b[i];
            }
            return rgb;
        }

        private static float[] ReadElevationWindow(Dataset ds, int xOff, int yOff, int xSize, int ySize, int outW, int outH)
        {
            using var band = ds.GetRasterBand(1);
            band.GetNoDataValue(out double nodata, out int hasNoData);

            float[] buf = new float[outW * outH];
            var extra = new RasterIOExtraArg { eResampleAlg = RIOResampleAlg.GRIORA_NearestNeighbour };
            band.ReadRaster(xOff, yOff, xSize, ySize, buf, outW, outH, 0, 0, extra);

            for (int i = 0; i < buf.Length; i++)
            {
                float v = buf[i];
                if (float.IsNaN(v) || float.IsInfinity(v) || v < -9000f || v > 90000f ||
                    (hasNoData != 0 && Math.Abs(v - nodata) < 1e-4))
                {
                    buf[i] = float.NaN;
                }
            }
            return buf;
        }

        private static void ComputeRobustMinMax(float[] data, out double minZ, out double maxZ)
        {
            var valid = new System.Collections.Generic.List<float>(data.Length);
            for (int i = 0; i < data.Length; i++)
            {
                float v = data[i];
                if (!float.IsNaN(v)) valid.Add(v);
            }
            if (valid.Count == 0) { minZ = 0; maxZ = 1; return; }
            valid.Sort();
            double p02 = valid[(int)(valid.Count * 0.02)];
            // If 0 is used as untagged NoData background on elevated terrain, exclude 0s
            if (valid[0] == 0f && p02 > 10.0)
            {
                int firstNonZero = valid.FindIndex(v => v > 0.001f);
                if (firstNonZero >= 0)
                {
                    minZ = valid[firstNonZero];
                    maxZ = valid[valid.Count - 1];
                    return;
                }
            }
            minZ = valid[0];
            maxZ = valid[valid.Count - 1];
        }
    }
}
