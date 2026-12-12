using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using GeoStudio.PointCloud;
using GeoStudio.Python;

namespace GeoStudio.Viewer3D
{
    public sealed class PointCloudMetadata
    {
        public string Role { get; set; } = "LAZ";
        public ulong TotalPoints { get; set; }
        public double MinX { get; set; }
        public double MaxX { get; set; }
        public double MinY { get; set; }
        public double MaxY { get; set; }
        public double MinZ { get; set; }
        public double MaxZ { get; set; }
        public double WorldWidthMeters { get; set; }
        public double WorldHeightMeters { get; set; }
        public bool IsCompressed { get; set; }
        public bool IsCopc { get; set; }
        public bool HasRgb { get; set; }
    }

    public static class PointCloudStreamProvider
    {
        public static PointCloudMetadata GetMetadata(string filePath)
        {
            var hdr = LasPointCloudService.InspectLasHeader(filePath);
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            bool isCopc = filePath.EndsWith(".copc.laz", StringComparison.OrdinalIgnoreCase);
            bool isLaz = ext == ".laz";
            bool hasRgb = hdr.PointDataRecordFormat is 2 or 3 or 5 or 7 or 8 or 10;

            GetMetricScales(hdr.MinX, hdr.MaxX, hdr.MinY, hdr.MaxY, out double sx, out double sy);
            return new PointCloudMetadata
            {
                Role = isCopc ? "COPC" : (isLaz ? "LAZ" : "LAS"),
                TotalPoints = hdr.TotalPointCount,
                MinX = hdr.MinX,
                MaxX = hdr.MaxX,
                MinY = hdr.MinY,
                MaxY = hdr.MaxY,
                MinZ = hdr.MinZ,
                MaxZ = hdr.MaxZ,
                WorldWidthMeters = Math.Max(1.0, (hdr.MaxX - hdr.MinX) * sx),
                WorldHeightMeters = Math.Max(1.0, (hdr.MaxY - hdr.MinY) * sy),
                IsCompressed = isLaz,
                IsCopc = isCopc,
                HasRgb = hasRgb
            };
        }

        private static void GetMetricScales(double minX, double maxX, double minY, double maxY, out double sx, out double sy)
        {
            bool isGeographic = Math.Abs(minX) <= 180.0 && Math.Abs(maxX) <= 180.0 &&
                                Math.Abs(minY) <= 90.0 && Math.Abs(maxY) <= 90.0 &&
                                (maxX - minX) < 10.0 && (maxY - minY) < 10.0;
            double midLatRad = ((minY + maxY) * 0.5) * Math.PI / 180.0;
            sx = isGeographic ? 111320.0 * Math.Cos(midLatRad) : 1.0;
            sy = isGeographic ? 111320.0 : 1.0;
        }

        /// <summary>
        /// Reads strided overview or chunk of points as packed Float32 buffer:
        /// 9 floats per point: [x, y, z, intensity, classification, returnNumber, r, g, b].
        /// Coordinates are centered at (midX, midY, minZ) for full GPU Float32 precision.
        /// </summary>
        public static byte[] ReadPointBatchBinary(string filePath, ulong startIdx, int maxPoints)
        {
            var hdr = LasPointCloudService.InspectLasHeader(filePath);
            bool isLaz = Path.GetExtension(filePath).Equals(".laz", StringComparison.OrdinalIgnoreCase);

            if (!isLaz)
                return ReadLasStrided(filePath, hdr, startIdx, maxPoints);

            return ReadLazViaChunkedWorker(filePath, hdr, startIdx, maxPoints);
        }

        private static byte[] ReadLasStrided(string filePath, LasHeaderInfo hdr, ulong startIdx, int maxPoints)
        {
            ulong total = hdr.TotalPointCount;
            if (total == 0 || startIdx >= total) return Array.Empty<byte>();

            ulong remaining = total - startIdx;
            ulong step = remaining <= (ulong)maxPoints ? 1 : Math.Max(1UL, remaining / (ulong)maxPoints);
            int count = (int)Math.Min((ulong)maxPoints, (remaining + step - 1) / step);

            double cx = (hdr.MinX + hdr.MaxX) * 0.5;
            double cy = (hdr.MinY + hdr.MaxY) * 0.5;
            double cz = hdr.MinZ;
            GetMetricScales(hdr.MinX, hdr.MaxX, hdr.MinY, hdr.MaxY, out double sx, out double sy);

            int recLen = Math.Max(20, (int)hdr.PointDataRecordLength);
            bool isFormat6Plus = hdr.PointDataRecordFormat >= 6;
            int rgbOffset = GetRgbOffset(hdr.PointDataRecordFormat);

            byte[] outBytes = new byte[count * 9 * 4];
            float[] fbuf = new float[9];

            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            using var br = new BinaryReader(fs);

            byte[] rec = new byte[recLen];
            int written = 0;
            for (ulong i = startIdx; i < total && written < count; i += step)
            {
                long pos = (long)hdr.OffsetToPointData + (long)i * recLen;
                if (pos + recLen > fs.Length) break;
                fs.Seek(pos, SeekOrigin.Begin);
                if (br.Read(rec, 0, recLen) < 20) break;

                int ix = BitConverter.ToInt32(rec, 0);
                int iy = BitConverter.ToInt32(rec, 4);
                int iz = BitConverter.ToInt32(rec, 8);
                ushort intensity = BitConverter.ToUInt16(rec, 12);

                byte cls, retNum;
                if (isFormat6Plus && recLen >= 17)
                {
                    retNum = (byte)(rec[14] & 0x0F);
                    cls = rec[16];
                }
                else
                {
                    retNum = (byte)(rec[14] & 0x07);
                    cls = (byte)(rec[15] & 0x1F);
                }

                float r = 0f, g = 0f, b = 0f;
                if (rgbOffset >= 0 && rgbOffset + 6 <= recLen)
                {
                    ushort r16 = BitConverter.ToUInt16(rec, rgbOffset);
                    ushort g16 = BitConverter.ToUInt16(rec, rgbOffset + 2);
                    ushort b16 = BitConverter.ToUInt16(rec, rgbOffset + 4);
                    float scale = (r16 > 255 || g16 > 255 || b16 > 255) ? 65535f : 255f;
                    r = r16 / scale;
                    g = g16 / scale;
                    b = b16 / scale;
                }

                fbuf[0] = (float)((ix * hdr.ScaleX + hdr.OffsetX - cx) * sx);
                fbuf[1] = (float)((iy * hdr.ScaleY + hdr.OffsetY - cy) * sy);
                fbuf[2] = (float)(iz * hdr.ScaleZ + hdr.OffsetZ - cz);
                fbuf[3] = intensity / 65535f;
                fbuf[4] = cls;
                fbuf[5] = retNum;
                fbuf[6] = r;
                fbuf[7] = g;
                fbuf[8] = b;

                Buffer.BlockCopy(fbuf, 0, outBytes, written * 36, 36);
                written++;
            }

            if (written == count) return outBytes;
            byte[] trimmed = new byte[written * 36];
            Buffer.BlockCopy(outBytes, 0, trimmed, 0, trimmed.Length);
            return trimmed;
        }

        private static int GetRgbOffset(byte fmt) => fmt switch
        {
            2 => 20,
            3 => 28,
            5 => 28,
            7 => 30,
            8 => 30,
            10 => 30,
            _ => -1
        };

        private static byte[] ReadLazViaChunkedWorker(string filePath, LasHeaderInfo hdr, ulong startIdx, int maxPoints)
        {
            // Stream LAZ in chunks via Python laspy.open().chunk_iterator (never loads full 40GB LAZ into RAM)
            string pythonExe = PythonPipelineService.ResolvePythonExecutable();
            string scriptPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Python", "PythonPipeline", "tasks", "laz_stream_chunk.py");
            if (!File.Exists(scriptPath))
                throw new FileNotFoundException("LAZ stream helper not found", scriptPath);

            string args = $"\"{scriptPath}\" \"{filePath}\" {startIdx} {maxPoints}";
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? "cmd.exe" : pythonExe,
                Arguments = pythonExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? $"/c \"\"{pythonExe}\" {args}\"" : args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start LAZ stream worker");
            using var ms = new MemoryStream();
            proc.StandardOutput.BaseStream.CopyTo(ms);
            string err = proc.StandardError.ReadToEnd();
            proc.WaitForExit(120000);
            if (proc.ExitCode != 0 && ms.Length == 0)
                throw new InvalidOperationException($"LAZ stream error: {err}");

            return ms.ToArray();
        }
    }
}
