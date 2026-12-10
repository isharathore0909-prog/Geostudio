using System;
using System.IO;
using GeoStudio.Raster;
using OSGeo.OSR;

namespace GeoStudio.PointCloud
{
    internal static class LasSurfaceGenerator
    {
        public static string GenerateSurfaceRaster(string lasFilePath, int targetResolution = 4096, Action<int, string>? progress = null)
        {
            var (actualPath, header, minX, maxX, minY, maxY, spanX, spanY, gridW, gridH, ct) =
                PrepareGridContext(lasFilePath, targetResolution, 512, 6144, false,
                    "Inspecting LiDAR header and coordinate system...", progress);
            using (ct)
            {
                int totalPixels = gridW * gridH;
                byte[] rGrid = new byte[totalPixels];
                byte[] gGrid = new byte[totalPixels];
                byte[] bGrid = new byte[totalPixels];
                byte[] aGrid = new byte[totalPixels];

                int recordLen = header.PointDataRecordLength;
                ulong total = header.TotalPointCount;
                ulong step = Math.Max(1, total / 30_000_000UL);

                int rgbOffset = header.PointDataRecordFormat switch
                {
                    2 when recordLen >= 26 => 20,
                    3 when recordLen >= 34 => 28,
                    7 or 8 when recordLen >= 36 => 30,
                    _ => -1
                };
                bool hasRgb = rgbOffset > 0;
                progress?.Invoke(25, "Streaming & binning LiDAR points into surface grid...");

                using (var fs = new FileStream(actualPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4194304))
                {
                    byte[] buf = new byte[recordLen];
                    long startPos = (long)header.OffsetToPointData;
                    var (cMin, cMax) = hasRgb ? LasRasterizationHelpers.SampleRgbRange(fs, startPos, total, recordLen, rgbOffset) : (0f, 255f);
                    float cRange = Math.Max(1f, cMax - cMin);
                    double[] ptBuf = new double[3];

                    for (ulong i = 0; i < total; i += step)
                    {
                        long pos = startPos + ((long)i * recordLen);
                        if (pos + recordLen > fs.Length) break;
                        fs.Seek(pos, SeekOrigin.Begin);
                        if (fs.Read(buf, 0, recordLen) < recordLen) break;

                        LasRasterizationHelpers.DecodeAndTransformPoint(buf, header, ct, ptBuf, out double x, out double y, out _);
                        int px = (int)((x - minX) / spanX * (gridW - 1));
                        int py = (int)((maxY - y) / spanY * (gridH - 1));
                        if (px < 0 || px >= gridW || py < 0 || py >= gridH) continue;

                        byte r = 180, g = 180, b = 180;
                        if (hasRgb)
                        {
                            ushort r16 = BitConverter.ToUInt16(buf, rgbOffset);
                            ushort g16 = BitConverter.ToUInt16(buf, rgbOffset + 2);
                            ushort b16 = BitConverter.ToUInt16(buf, rgbOffset + 4);
                            r = ScaleRgbChannel(r16, cMin, cMax, cRange);
                            g = ScaleRgbChannel(g16, cMin, cMax, cRange);
                            b = ScaleRgbChannel(b16, cMin, cMax, cRange);
                        }

                        int idx = py * gridW + px;
                        rGrid[idx] = r; gGrid[idx] = g; bGrid[idx] = b; aGrid[idx] = 255;
                    }
                }

                progress?.Invoke(65, "Infilling surface void holes with neighborhood interpolation...");
                InfillRgbaVoids(gridW, gridH, rGrid, gGrid, bGrid, aGrid);

                progress?.Invoke(85, "Writing GeoTIFF surface raster...");
                string outTif = LasRasterizationHelpers.PrepareSurfaceOutputPath(lasFilePath, "_surface");
                LasRasterizationHelpers.WriteRgbaGeoTiff(outTif, gridW, gridH, minX, maxY, spanX, spanY, rGrid, gGrid, bGrid, aGrid);
                progress?.Invoke(100, "Surface generation complete!");
                return outTif;
            }
        }

        public static string GenerateDtmRaster(string lasFilePath, int targetResolution = 2048, Action<int, string>? progress = null)
        {
            var (actualPath, header, minX, maxX, minY, maxY, spanX, spanY, gridW, gridH, ct) =
                PrepareGridContext(lasFilePath, targetResolution, 256, 4096, true,
                    "Inspecting LiDAR ground returns for Bare-Earth DTM...", progress);
            using (ct)
            {
                int totalPixels = gridW * gridH;
                float[] dtmGrid = new float[totalPixels];
                bool[] validGrid = new bool[totalPixels];
                Array.Fill(dtmGrid, float.MaxValue);

                int recordLen = header.PointDataRecordLength;
                ulong total = header.TotalPointCount;
                ulong step = Math.Max(1, total / 20_000_000UL);
                bool hasGroundClass = DetectGroundClassPresence(actualPath, header);

                progress?.Invoke(30, hasGroundClass
                    ? "Extracting ASPRS Class 2 Ground returns for bare-earth DTM..."
                    : "Filtering minimum returns for bare-earth terrain surface...");

                using (var fs = new FileStream(actualPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4194304))
                {
                    byte[] buf = new byte[recordLen];
                    long startPos = (long)header.OffsetToPointData;
                    double[] ptBuf = new double[3];

                    for (ulong i = 0; i < total; i += step)
                    {
                        long pos = startPos + ((long)i * recordLen);
                        if (pos + recordLen > fs.Length) break;
                        fs.Seek(pos, SeekOrigin.Begin);
                        if (fs.Read(buf, 0, recordLen) < recordLen) break;

                        byte cls = LasRasterizationHelpers.ReadClassification(buf, header.PointDataRecordFormat);
                        if (cls == 7 || cls == 18) continue;
                        if (hasGroundClass ? (cls != 2 && cls != 8) : (cls > 1 && cls != 2 && cls != 8)) continue;

                        LasRasterizationHelpers.DecodeAndTransformPoint(buf, header, ct, ptBuf, out double x, out double y, out float z);
                        int px = (int)((x - minX) / spanX * (gridW - 1));
                        int py = (int)((maxY - y) / spanY * (gridH - 1));
                        if (px < 0 || px >= gridW || py < 0 || py >= gridH) continue;

                        int idx = py * gridW + px;
                        if (z < dtmGrid[idx]) { dtmGrid[idx] = z; validGrid[idx] = true; }
                    }
                }

                progress?.Invoke(70, "Infilling bare-earth gaps under canopy and buildings...");
                InfillBoundedDtmVoids(gridW, gridH, dtmGrid, validGrid);

                for (int i = 0; i < totalPixels; i++)
                    if (!validGrid[i]) dtmGrid[i] = -9999.0f;

                progress?.Invoke(85, "Writing high-resolution Bare-Earth DTM GeoTIFF...");
                string outTif = LasRasterizationHelpers.PrepareSurfaceOutputPath(lasFilePath, "_DTM");
                LasRasterizationHelpers.WriteFloatGeoTiff(outTif, gridW, gridH, minX, maxY, spanX, spanY, dtmGrid);
                progress?.Invoke(100, "Bare-Earth DTM generation complete!");
                return outTif;
            }
        }

        public static string GenerateChmRaster(string lasFilePath, int targetResolution = 2048, Action<int, string>? progress = null)
        {
            var (actualPath, header, minX, maxX, minY, maxY, spanX, spanY, gridW, gridH, ct) =
                PrepareGridContext(lasFilePath, targetResolution, 256, 4096, true,
                    "Extracting DSM and DTM surfaces for Canopy Height Model...", progress);
            using (ct)
            {
                int totalPixels = gridW * gridH;
                float[] dsmGrid = new float[totalPixels];
                float[] dtmGrid = new float[totalPixels];
                bool[] validDsm = new bool[totalPixels];
                bool[] validDtm = new bool[totalPixels];
                Array.Fill(dsmGrid, float.MinValue);
                Array.Fill(dtmGrid, float.MaxValue);

                int recordLen = header.PointDataRecordLength;
                ulong total = header.TotalPointCount;
                ulong step = Math.Max(1, total / 20_000_000UL);

                progress?.Invoke(30, "Calculating tree crown DSM and bare-earth DTM heights...");
                using (var fs = new FileStream(actualPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4194304))
                {
                    byte[] buf = new byte[recordLen];
                    long startPos = (long)header.OffsetToPointData;
                    double[] ptBuf = new double[3];

                    for (ulong i = 0; i < total; i += step)
                    {
                        long pos = startPos + ((long)i * recordLen);
                        if (pos + recordLen > fs.Length) break;
                        fs.Seek(pos, SeekOrigin.Begin);
                        if (fs.Read(buf, 0, recordLen) < recordLen) break;

                        byte cls = LasRasterizationHelpers.ReadClassification(buf, header.PointDataRecordFormat);
                        LasRasterizationHelpers.DecodeAndTransformPoint(buf, header, ct, ptBuf, out double x, out double y, out float z);
                        int px = (int)((x - minX) / spanX * (gridW - 1));
                        int py = (int)((maxY - y) / spanY * (gridH - 1));
                        if (px < 0 || px >= gridW || py < 0 || py >= gridH) continue;

                        int idx = py * gridW + px;
                        if (z > dsmGrid[idx]) { dsmGrid[idx] = z; validDsm[idx] = true; }
                        if (cls == 2 || z < dtmGrid[idx]) { dtmGrid[idx] = z; validDtm[idx] = true; }
                    }
                }

                InfillHorizontalNeighbors(gridW, gridH, dtmGrid, validDtm, dsmGrid, validDsm);

                progress?.Invoke(70, "Computing Canopy Height Model: CHM = DSM - DTM...");
                float[] chmGrid = new float[totalPixels];
                for (int i = 0; i < totalPixels; i++)
                    chmGrid[i] = (validDsm[i] && validDtm[i]) ? Math.Clamp(dsmGrid[i] - dtmGrid[i], 0f, 150f) : -9999.0f;

                progress?.Invoke(85, "Writing Canopy Height Model (CHM) GeoTIFF...");
                string outTif = LasRasterizationHelpers.PrepareSurfaceOutputPath(lasFilePath, "_CHM");
                LasRasterizationHelpers.WriteFloatGeoTiff(outTif, gridW, gridH, minX, maxY, spanX, spanY, chmGrid);
                progress?.Invoke(100, "Canopy Height Model (CHM) complete!");
                return outTif;
            }
        }

        private static (string actualPath, LasHeaderInfo header, double minX, double maxX, double minY, double maxY,
            double spanX, double spanY, int gridW, int gridH, CoordinateTransformation? ct) PrepareGridContext(
            string lasFilePath, int targetRes, int minDim, int maxDim, bool decompressIfLaz,
            string startMsg, Action<int, string>? progress)
        {
            GdalRasterService.Initialize();
            if (!File.Exists(lasFilePath)) throw new FileNotFoundException("Point cloud file not found", lasFilePath);
            progress?.Invoke(10, startMsg);

            string actualPath = decompressIfLaz
                ? LasPointCloudService.EnsureUncompressedLas(lasFilePath, (p, m) => progress?.Invoke(p, m))
                : lasFilePath;
            var header = LasPointCloudService.InspectLasHeader(actualPath);
            if (header.TotalPointCount == 0) throw new InvalidOperationException("Invalid or empty LAS point cloud file");

            double minX = header.MinX, maxX = header.MaxX, minY = header.MinY, maxY = header.MaxY;
            var ct = LasRasterizationHelpers.SetupWgs84TransformAndBounds(header, ref minX, ref maxX, ref minY, ref maxY, !decompressIfLaz);
            double spanX = Math.Max(1e-9, maxX - minX);
            double spanY = Math.Max(1e-9, maxY - minY);
            var (gridW, gridH) = LasRasterizationHelpers.ComputeGridDimensions(spanX, spanY, targetRes, minDim, maxDim);
            return (actualPath, header, minX, maxX, minY, maxY, spanX, spanY, gridW, gridH, ct);
        }

        private static byte ScaleRgbChannel(ushort val, float cMin, float cMax, float cRange)
            => cMax > 255f
                ? (byte)Math.Clamp((int)(((val - cMin) / cRange) * 255f), 0, 255)
                : (byte)Math.Clamp((int)val, 0, 255);

        private static bool DetectGroundClassPresence(string actualPath, LasHeaderInfo header)
        {
            ulong total = header.TotalPointCount;
            ulong checkStep = Math.Max(1, total / Math.Min(total, 50_000UL));
            int recordLen = header.PointDataRecordLength;
            using var fs = new FileStream(actualPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1048576);
            byte[] buf = new byte[recordLen];
            long startPos = (long)header.OffsetToPointData;
            int groundCount = 0;
            for (ulong i = 0; i < total && groundCount < 30; i += checkStep)
            {
                long pos = startPos + ((long)i * recordLen);
                if (pos + recordLen > fs.Length) break;
                fs.Seek(pos, SeekOrigin.Begin);
                if (fs.Read(buf, 0, recordLen) < recordLen) break;
                byte c = LasRasterizationHelpers.ReadClassification(buf, header.PointDataRecordFormat);
                if (c == 2 || c == 8) groundCount++;
            }
            return groundCount >= 10;
        }

        private static void InfillRgbaVoids(int gridW, int gridH, byte[] rGrid, byte[] gGrid, byte[] bGrid, byte[] aGrid)
        {
            byte[] aCopy = (byte[])aGrid.Clone();
            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 1; y < gridH - 1; y++)
                {
                    int row = y * gridW;
                    for (int x = 1; x < gridW - 1; x++)
                    {
                        int idx = row + x;
                        if (aCopy[idx] != 0) continue;
                        int sumR = 0, sumG = 0, sumB = 0, count = 0;
                        void Accum(int n) { if (aCopy[n] > 0) { sumR += rGrid[n]; sumG += gGrid[n]; sumB += bGrid[n]; count++; } }
                        Accum(idx - 1); Accum(idx + 1); Accum(idx - gridW); Accum(idx + gridW);
                        if (count >= 2)
                        {
                            rGrid[idx] = (byte)(sumR / count); gGrid[idx] = (byte)(sumG / count);
                            bGrid[idx] = (byte)(sumB / count); aGrid[idx] = 255;
                        }
                    }
                }
                Array.Copy(aGrid, aCopy, aGrid.Length);
            }
        }

        private static void InfillBoundedDtmVoids(int gridW, int gridH, float[] dtmGrid, bool[] validGrid)
        {
            int[] minXRow = new int[gridH], maxXRow = new int[gridH], minYCol = new int[gridW], maxYCol = new int[gridW];
            Array.Fill(minXRow, gridW); Array.Fill(maxXRow, -1);
            Array.Fill(minYCol, gridH); Array.Fill(maxYCol, -1);

            for (int y = 0; y < gridH; y++)
                for (int x = 0; x < gridW; x++)
                    if (validGrid[y * gridW + x])
                    {
                        if (x < minXRow[y]) minXRow[y] = x; if (x > maxXRow[y]) maxXRow[y] = x;
                        if (y < minYCol[x]) minYCol[x] = y; if (y > maxYCol[x]) maxYCol[x] = y;
                    }

            bool[] readValid = (bool[])validGrid.Clone();
            float[] readDtm = (float[])dtmGrid.Clone();
            for (int pass = 0; pass < 25; pass++)
            {
                bool filledAny = false;
                Array.Copy(validGrid, readValid, validGrid.Length);
                Array.Copy(dtmGrid, readDtm, dtmGrid.Length);

                for (int y = 1; y < gridH - 1; y++)
                {
                    int rowMinX = Math.Max(1, minXRow[y]), rowMaxX = Math.Min(gridW - 2, maxXRow[y]);
                    if (rowMinX > rowMaxX) continue;
                    int row = y * gridW;
                    for (int x = rowMinX; x <= rowMaxX; x++)
                    {
                        if (y < minYCol[x] || y > maxYCol[x]) continue;
                        int idx = row + x;
                        if (readValid[idx]) continue;

                        float sumZ = 0; int count = 0;
                        if (readValid[idx - 1]) { sumZ += readDtm[idx - 1]; count++; }
                        if (readValid[idx + 1]) { sumZ += readDtm[idx + 1]; count++; }
                        if (readValid[idx - gridW]) { sumZ += readDtm[idx - gridW]; count++; }
                        if (readValid[idx + gridW]) { sumZ += readDtm[idx + gridW]; count++; }
                        if (count >= 2) { dtmGrid[idx] = sumZ / count; validGrid[idx] = true; filledAny = true; }
                    }
                }
                if (!filledAny) break;
            }
        }

        private static void InfillHorizontalNeighbors(int gridW, int gridH, float[] dtmGrid, bool[] validDtm, float[] dsmGrid, bool[] validDsm)
        {
            for (int pass = 0; pass < 2; pass++)
                for (int y = 1; y < gridH - 1; y++)
                {
                    int row = y * gridW;
                    for (int x = 1; x < gridW - 1; x++)
                    {
                        int idx = row + x;
                        if (!validDtm[idx] && validDtm[idx - 1] && validDtm[idx + 1]) { dtmGrid[idx] = (dtmGrid[idx - 1] + dtmGrid[idx + 1]) * 0.5f; validDtm[idx] = true; }
                        if (!validDsm[idx] && validDsm[idx - 1] && validDsm[idx + 1]) { dsmGrid[idx] = (dsmGrid[idx - 1] + dsmGrid[idx + 1]) * 0.5f; validDsm[idx] = true; }
                    }
                }
        }
    }
}
