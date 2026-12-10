using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GeoStudio.Raster;

namespace GeoStudio.PointCloud
{
    internal static class LasClassExporter
    {
        public static string ThinLasFile(string lasFilePath, string outFilePath, int step = 2, Action<int, string>? progress = null)
        {
            if (!File.Exists(lasFilePath)) throw new FileNotFoundException("File not found", lasFilePath);
            step = Math.Max(2, step);

            progress?.Invoke(15, $"Thinning point cloud by decimation factor {step}...");
            string actualPath = LasPointCloudService.EnsureUncompressedLas(lasFilePath, (p, m) => progress?.Invoke(p, m));
            var header = LasPointCloudService.InspectLasHeader(actualPath);

            using var fsIn = new FileStream(actualPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4194304);
            using var fsOut = new FileStream(outFilePath, FileMode.Create, FileAccess.Write, FileShare.None, 4194304);

            byte[] headerBuf = new byte[header.OffsetToPointData];
            fsIn.Read(headerBuf, 0, headerBuf.Length);

            ulong origTotal = header.TotalPointCount;
            ulong thinnedTotal = origTotal / (ulong)step;

            if (header.VersionMajor == 1 && header.VersionMinor >= 4 && headerBuf.Length >= 255)
                Array.Copy(BitConverter.GetBytes(thinnedTotal), 0, headerBuf, 247, 8);
            Array.Copy(BitConverter.GetBytes((uint)Math.Min((ulong)uint.MaxValue, thinnedTotal)), 0, headerBuf, 107, 4);
            fsOut.Write(headerBuf, 0, headerBuf.Length);

            int recLen = header.PointDataRecordLength;
            byte[] recBuf = new byte[recLen];
            long startPos = (long)header.OffsetToPointData;
            ulong written = 0;

            for (ulong i = 0; i < origTotal; i += (ulong)step)
            {
                long pos = startPos + ((long)i * recLen);
                if (pos + recLen > fsIn.Length) break;
                fsIn.Seek(pos, SeekOrigin.Begin);
                if (fsIn.Read(recBuf, 0, recLen) < recLen) break;

                fsOut.Write(recBuf, 0, recLen);
                written++;
                if (written % 50000 == 0 && thinnedTotal > 0)
                    progress?.Invoke(15 + (int)((written * 80) / thinnedTotal), $"Writing decimated points ({written:N0}/{thinnedTotal:N0})...");
            }

            fsOut.Flush();
            progress?.Invoke(100, $"Point cloud decimation complete: {written:N0} points written.");
            return outFilePath;
        }

        public static (string outPath, ulong writtenCount) ExportClassifiedLas(
            string lasFilePath, string outFilePath, ISet<byte> allowedClasses, Action<int, string>? progress = null)
        {
            ValidateExportInputs(lasFilePath, allowedClasses);
            progress?.Invoke(5, "Preparing point cloud for class filtering...");
            string actualPath = LasPointCloudService.EnsureUncompressedLas(lasFilePath, (p, m) => progress?.Invoke(p, m));
            var header = LasPointCloudService.InspectLasHeader(actualPath);

            string ext = Path.GetExtension(outFilePath).ToLowerInvariant();
            bool isCsv = ext == ".csv" || ext == ".txt" || ext == ".xyz";

            return isCsv
                ? ExportClassifiedCsv(actualPath, outFilePath, header, allowedClasses, progress)
                : ExportClassifiedBinaryLas(actualPath, outFilePath, header, allowedClasses, progress);
        }

        public static (string outPath, ulong writtenCount) ExportClassifiedRaster(
            string lasFilePath, string outFilePath, ISet<byte> allowedClasses, string format, Action<int, string>? progress = null)
        {
            ValidateExportInputs(lasFilePath, allowedClasses);
            GdalRasterService.Initialize();
            progress?.Invoke(5, "Preparing point cloud for raster export...");
            string actualPath = LasPointCloudService.EnsureUncompressedLas(lasFilePath, (p, m) => progress?.Invoke(p, m));
            var header = LasPointCloudService.InspectLasHeader(actualPath);

            double minX = header.MinX, maxX = header.MaxX, minY = header.MinY, maxY = header.MaxY;
            using var srcSrs = LasRasterizationHelpers.ResolveSourceSrs(header, minX, maxY);

            double spanX = Math.Max(1e-9, maxX - minX);
            double spanY = Math.Max(1e-9, maxY - minY);
            var (gridW, gridH) = LasRasterizationHelpers.ComputeGridDimensions(spanX, spanY, 2048, 256, 4096);
            double cellX = spanX / gridW, cellY = spanY / gridH;
            int totalPixels = gridW * gridH;
            bool isTiff = format.ToLowerInvariant().Contains("tif");

            float[] elevGrid = isTiff ? new float[totalPixels] : Array.Empty<float>();
            if (isTiff) Array.Fill(elevGrid, -9999.0f);
            byte[] rgba = !isTiff ? new byte[totalPixels * 4] : Array.Empty<byte>();
            var classRgbLut = !isTiff ? BuildClassRgbLut() : Array.Empty<(byte R, byte G, byte B)>();

            int recLen = header.PointDataRecordLength;
            ulong origTotal = header.TotalPointCount;
            long startPos = (long)header.OffsetToPointData;
            int fmt = header.PointDataRecordFormat;

            using var fsIn = new FileStream(actualPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4194304);
            byte[] recBuf = new byte[recLen];
            ulong written = 0;

            progress?.Invoke(20, "Rasterizing selected LiDAR classes...");
            for (ulong i = 0; i < origTotal; i++)
            {
                long pos = startPos + ((long)i * recLen);
                if (pos + recLen > fsIn.Length) break;
                fsIn.Seek(pos, SeekOrigin.Begin);
                if (fsIn.Read(recBuf, 0, recLen) < recLen) break;

                byte cls = LasRasterizationHelpers.ReadClassification(recBuf, fmt);
                if (!allowedClasses.Contains(cls)) continue;

                double x = (BitConverter.ToInt32(recBuf, 0) * header.ScaleX) + header.OffsetX;
                double y = (BitConverter.ToInt32(recBuf, 4) * header.ScaleY) + header.OffsetY;
                float z = (float)((BitConverter.ToInt32(recBuf, 8) * header.ScaleZ) + header.OffsetZ);

                int col = (int)((x - minX) / cellX), row = (int)((maxY - y) / cellY);
                if (col >= 0 && col < gridW && row >= 0 && row < gridH)
                {
                    int idx = row * gridW + col;
                    if (isTiff)
                    {
                        if (elevGrid[idx] == -9999.0f || z > elevGrid[idx]) elevGrid[idx] = z;
                    }
                    else
                    {
                        var (r, g, b) = classRgbLut[cls];
                        int p = idx * 4;
                        rgba[p] = b; rgba[p + 1] = g; rgba[p + 2] = r; rgba[p + 3] = 255;
                    }
                }

                written++;
                if (written % 100000 == 0 && origTotal > 0)
                    progress?.Invoke(20 + (int)((i * 65) / origTotal), $"Rasterizing points ({written:N0} processed)...");
            }

            progress?.Invoke(88, $"Encoding {format.ToUpperInvariant()} raster file...");
            if (isTiff)
            {
                LasRasterizationHelpers.WriteFloatGeoTiff(outFilePath, gridW, gridH, minX, maxY, spanX, spanY, elevGrid, srcSrs);
            }
            else
            {
                var bmp = BitmapSource.Create(gridW, gridH, 96, 96, PixelFormats.Bgra32, null, rgba, gridW * 4);
                using var fsOut = new FileStream(outFilePath, FileMode.Create, FileAccess.Write);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bmp));
                encoder.Save(fsOut);
            }

            progress?.Invoke(100, $"Raster export complete: {Path.GetFileName(outFilePath)} saved ({written:N0} points).");
            return (outFilePath, written);
        }

        private static (string outPath, ulong writtenCount) ExportClassifiedCsv(
            string actualPath, string outFilePath, LasHeaderInfo header, ISet<byte> allowedClasses, Action<int, string>? progress)
        {
            using var fsIn = new FileStream(actualPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4194304);
            using var sw = new StreamWriter(outFilePath, false, Encoding.UTF8, 65536);
            sw.WriteLine("X,Y,Z,Intensity,Classification,ReturnNumber");

            int recLen = header.PointDataRecordLength, fmt = header.PointDataRecordFormat;
            ulong origTotal = header.TotalPointCount, written = 0;
            long startPos = (long)header.OffsetToPointData;
            byte[] recBuf = new byte[recLen];

            for (ulong i = 0; i < origTotal; i++)
            {
                long pos = startPos + ((long)i * recLen);
                if (pos + recLen > fsIn.Length) break;
                fsIn.Seek(pos, SeekOrigin.Begin);
                if (fsIn.Read(recBuf, 0, recLen) < recLen) break;

                byte cls = LasRasterizationHelpers.ReadClassification(recBuf, fmt);
                if (!allowedClasses.Contains(cls)) continue;

                ushort intensity = BitConverter.ToUInt16(recBuf, 12);
                byte rn = fmt >= 6 ? (byte)(recBuf[14] & 0x0F) : (byte)(recBuf[14] & 0x07);
                double x = (BitConverter.ToInt32(recBuf, 0) * header.ScaleX) + header.OffsetX;
                double y = (BitConverter.ToInt32(recBuf, 4) * header.ScaleY) + header.OffsetY;
                double z = (BitConverter.ToInt32(recBuf, 8) * header.ScaleZ) + header.OffsetZ;

                sw.WriteLine($"{x:F3},{y:F3},{z:F3},{intensity},{cls},{rn}");
                written++;
                if (written % 50000 == 0 && origTotal > 0)
                    progress?.Invoke(10 + (int)((i * 85) / origTotal), $"Exporting points ({written:N0} selected)...");
            }

            progress?.Invoke(100, $"Export complete: {written:N0} points saved to text file.");
            return (outFilePath, written);
        }

        private static (string outPath, ulong writtenCount) ExportClassifiedBinaryLas(
            string actualPath, string outFilePath, LasHeaderInfo header, ISet<byte> allowedClasses, Action<int, string>? progress)
        {
            using var fsIn = new FileStream(actualPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4194304);
            using var fsOut = new FileStream(outFilePath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 4194304);

            byte[] headerBuf = new byte[header.OffsetToPointData];
            fsIn.Read(headerBuf, 0, headerBuf.Length);
            fsOut.Write(headerBuf, 0, headerBuf.Length);

            int recLen = header.PointDataRecordLength, fmt = header.PointDataRecordFormat;
            ulong origTotal = header.TotalPointCount, written = 0;
            long startPos = (long)header.OffsetToPointData;
            byte[] recBuf = new byte[recLen];

            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
            for (ulong i = 0; i < origTotal; i++)
            {
                long pos = startPos + ((long)i * recLen);
                if (pos + recLen > fsIn.Length) break;
                fsIn.Seek(pos, SeekOrigin.Begin);
                if (fsIn.Read(recBuf, 0, recLen) < recLen) break;

                byte cls = LasRasterizationHelpers.ReadClassification(recBuf, fmt);
                if (!allowedClasses.Contains(cls)) continue;

                double x = (BitConverter.ToInt32(recBuf, 0) * header.ScaleX) + header.OffsetX;
                double y = (BitConverter.ToInt32(recBuf, 4) * header.ScaleY) + header.OffsetY;
                double z = (BitConverter.ToInt32(recBuf, 8) * header.ScaleZ) + header.OffsetZ;
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;

                fsOut.Write(recBuf, 0, recLen);
                written++;
                if (written % 50000 == 0 && origTotal > 0)
                    progress?.Invoke(10 + (int)((i * 80) / origTotal), $"Filtering & writing ASPRS points ({written:N0} selected)...");
            }

            fsOut.Seek(107, SeekOrigin.Begin);
            fsOut.Write(BitConverter.GetBytes((uint)Math.Min((ulong)uint.MaxValue, written)), 0, 4);
            if (header.VersionMajor == 1 && header.VersionMinor >= 4 && fsOut.Length >= 255)
            {
                fsOut.Seek(247, SeekOrigin.Begin);
                fsOut.Write(BitConverter.GetBytes(written), 0, 8);
            }
            if (written > 0)
            {
                fsOut.Seek(179, SeekOrigin.Begin);
                foreach (double b in new[] { maxX, minX, maxY, minY, maxZ, minZ })
                    fsOut.Write(BitConverter.GetBytes(b), 0, 8);
            }

            fsOut.Flush();
            progress?.Invoke(100, $"ASPRS LAS export complete: {written:N0} points written.");
            return (outFilePath, written);
        }

        private static void ValidateExportInputs(string lasFilePath, ISet<byte> allowedClasses)
        {
            if (!File.Exists(lasFilePath)) throw new FileNotFoundException("Point cloud file not found", lasFilePath);
            if (allowedClasses == null || allowedClasses.Count == 0)
                throw new InvalidOperationException("At least one classification must be selected for export.");
        }

        private static (byte R, byte G, byte B)[] BuildClassRgbLut()
        {
            var lut = new (byte R, byte G, byte B)[256];
            for (int cIdx = 0; cIdx < 256; cIdx++)
            {
                var meta = LasPointCloudService.GetClassMeta((byte)cIdx);
                byte cr = 128, cg = 128, cb = 128;
                try
                {
                    var col = (Color)ColorConverter.ConvertFromString(meta.ColorHex);
                    cr = col.R; cg = col.G; cb = col.B;
                }
                catch { }
                lut[cIdx] = (cr, cg, cb);
            }
            return lut;
        }
    }
}
