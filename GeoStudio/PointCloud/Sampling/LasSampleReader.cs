using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Threading.Tasks;
using GeoStudio.Raster;

namespace GeoStudio.PointCloud
{
    public static class LasSampleReader
    {
        public static unsafe LasSampleResult Read(string path, LasCrsInfo crs, int targetPoints = 800_000, Action<int, string>? progress = null)
        {
            GdalRasterService.Initialize();

            if (string.Equals(Path.GetExtension(path), ".laz", StringComparison.OrdinalIgnoreCase))
            {
                if (LasZipReader.IsAvailable)
                    return ReadLazDirect(path, crs, targetPoints, progress, uniformFull: false, System.Threading.CancellationToken.None);
                throw new NotSupportedException("LAZ (compressed) files are not supported by the instant LAS preview yet.");
            }

            using var mmf = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            using var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            byte* ptr = null;
            accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            try
            {
                long fileLen = accessor.Capacity;
                if (fileLen < 227 || ptr[0] != (byte)'L' || ptr[1] != (byte)'A' || ptr[2] != (byte)'S' || ptr[3] != (byte)'F')
                    throw new InvalidDataException("Not a valid standard LAS file.");

                byte vMinor = ptr[25];
                uint dataOffset = *(uint*)(ptr + 96);
                if (dataOffset < 227 || dataOffset > (ulong)fileLen)
                    throw new InvalidDataException("LAS header is incomplete or corrupted (invalid point data offset).");
                byte fmtRaw = ptr[104];
                if ((fmtRaw & 0xC0) != 0)
                    throw new NotSupportedException("LAZ (compressed) files must be decompressed to LAS first.");

                int fmt = fmtRaw & 0x3F;
                int recLen = *(ushort*)(ptr + 105);
                ulong total = *(uint*)(ptr + 107);
                if (vMinor >= 4 && fileLen >= 255)
                {
                    ulong t14 = *(ulong*)(ptr + 247);
                    if (t14 > 0) total = t14;
                }
                if (recLen < 20) throw new InvalidDataException("Unsupported point record length.");
                ulong avail = (ulong)Math.Max(0, (fileLen - dataOffset) / recLen);
                if (total == 0 || total > avail) total = avail;
                if (total == 0) throw new InvalidDataException("LAS file contains no points.");

                double sx = *(double*)(ptr + 131), sy = *(double*)(ptr + 139), sz = *(double*)(ptr + 147);
                double ox = *(double*)(ptr + 155), oy = *(double*)(ptr + 163), oz = *(double*)(ptr + 171);
                double maxX = *(double*)(ptr + 179), minX = *(double*)(ptr + 187);
                double maxY = *(double*)(ptr + 195), minY = *(double*)(ptr + 203);
                double maxZ = *(double*)(ptr + 211), minZ = *(double*)(ptr + 219);

                int clsOff = fmt >= 6 ? 16 : 15;
                byte clsMask = fmt >= 6 ? (byte)0xFF : (byte)0x1F;
                int rgbOff = fmt switch { 2 => 20, 3 => 28, 5 => 28, 7 => 30, 8 => 30, 10 => 30, _ => -1 };
                bool hasRgbFmt = rgbOff > 0 && recLen >= rgbOff + 6;

                ulong step = Math.Max(1, total / (ulong)targetPoints);
                int count = (int)(total / step);

                double realMinX = Math.Min(minX, maxX);
                double realMaxX = Math.Max(minX, maxX);
                double realMinY = Math.Min(minY, maxY);
                double realMaxY = Math.Max(minY, maxY);
                bool hasValidHeaderBounds =
                    double.IsFinite(realMinX) && double.IsFinite(realMaxX) &&
                    double.IsFinite(realMinY) && double.IsFinite(realMaxY) &&
                    Math.Abs(realMinX) < 1e100 && Math.Abs(realMaxX) < 1e100 &&
                    Math.Abs(realMinY) < 1e100 && Math.Abs(realMaxY) < 1e100;

                double[] bounds = hasValidHeaderBounds
                    ? new[] { realMinX, realMinY, realMaxX, realMaxY }
                    : new[] { 0.0, 0.0, 0.0, 0.0 };
                bool reproj = false, assumed = false;
                bool boundsReprojected = false;
                using (var mainT = CrsTransform.Create(crs, realMinX, realMaxX, realMinY, realMaxY))
                {
                    if (mainT != null)
                    {
                        reproj = true;
                        assumed = mainT.Assumed;
                        if (hasValidHeaderBounds)
                        {
                            double bx0 = double.MaxValue, by0 = double.MaxValue, bx1 = double.MinValue, by1 = double.MinValue;
                            int okCorners = 0;
                            foreach (var (cx, cy) in new[] { (realMinX, realMinY), (realMaxX, realMinY), (realMinX, realMaxY), (realMaxX, realMaxY) })
                            {
                                try
                                {
                                    var p = new[] { cx, cy, double.IsFinite(minZ) && Math.Abs(minZ) < 1e100 ? minZ : 0.0 };
                                    mainT.Ct.TransformPoint(p);
                                    if (double.IsFinite(p[0]) && double.IsFinite(p[1]))
                                    {
                                        bx0 = Math.Min(bx0, p[0]); bx1 = Math.Max(bx1, p[0]);
                                        by0 = Math.Min(by0, p[1]); by1 = Math.Max(by1, p[1]);
                                        okCorners++;
                                    }
                                }
                                catch { }
                            }
                            if (okCorners > 0)
                            {
                                bounds = new[] { Math.Min(bx0, bx1), Math.Min(by0, by1), Math.Max(bx0, bx1), Math.Max(by0, by1) };
                                boundsReprojected = true;
                            }
                        }
                    }
                }
                int digits = (reproj || (Math.Abs(bounds[0]) <= 180 && Math.Abs(bounds[2]) <= 180)) ? 7 : 3;

                var xs = new double[count];
                var ys = new double[count];
                var zs = new float[count];
                var inten = new byte[count];
                var cls = new byte[count];
                var retNum = new byte[count];
                var numRet = new byte[count];
                var scanAng = new byte[count];
                var ptSrc = new byte[count * 2];
                var flags = new byte[count];
                var gpsTimes = new double[count];
                var r16 = new ushort[hasRgbFmt ? count : 0];
                var g16 = new ushort[hasRgbFmt ? count : 0];
                var b16 = new ushort[hasRgbFmt ? count : 0];
                var nirBytes = (fmt == 8 && recLen >= 38) ? new byte[count] : null;

                byte* basePtr = ptr + dataOffset;

                var opts = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 8) };
                Parallel.For(0, count, opts, () => new Worker(reproj ? crs : (LasCrsInfo?)null, realMinX, realMaxX, realMinY, realMaxY), (i, _, w) =>
                {
                    byte* p = basePtr + ((long)i * (long)step * (long)recLen);
                    int rx = *(int*)p;
                    int ry = *(int*)(p + 4);
                    int rz = *(int*)(p + 8);
                    ushort rawInten = *(ushort*)(p + 12);
                    byte retByte = *(p + 14);

                    byte rn, nr, clsVal, wth, kp, ovl;
                    int saDeg;
                    ushort psVal;
                    double curGps = 0;

                    if (fmt >= 6)
                    {
                        rn = (byte)(retByte & 0x0F);
                        nr = (byte)((retByte >> 4) & 0x0F);
                        byte flgByte = *(p + 15);
                        wth = (byte)((flgByte >> 2) & 1);
                        kp = (byte)((flgByte >> 1) & 1);
                        ovl = (byte)((flgByte >> 3) & 1);
                        clsVal = *(p + 16);
                        short saRaw = *(short*)(p + 18);
                        saDeg = (int)Math.Round(saRaw * 0.006);
                        psVal = *(ushort*)(p + 20);
                        if (recLen >= 30)
                        {
                            curGps = *(double*)(p + 22);
                        }
                        if (nirBytes != null)
                        {
                            ushort rawNir = *(ushort*)(p + 36);
                            nirBytes[i] = (byte)(rawNir > 255 ? (rawNir >> 8) : rawNir);
                        }
                    }
                    else
                    {
                        rn = (byte)(retByte & 0x07);
                        nr = (byte)((retByte >> 3) & 0x07);
                        byte clsByte = *(p + 15);
                        clsVal = (byte)(clsByte & 0x1F);
                        wth = (byte)((clsByte >> 7) & 1);
                        kp = (byte)((clsByte >> 6) & 1);
                        ovl = (byte)(clsVal == 12 ? 1 : 0);
                        sbyte saRank = *(sbyte*)(p + 16);
                        saDeg = saRank;
                        psVal = *(ushort*)(p + 18);
                        if ((fmt == 1 || fmt == 3 || fmt == 4 || fmt == 5) && recLen >= 28)
                        {
                            curGps = *(double*)(p + 20);
                        }
                    }

                    gpsTimes[i] = curGps;
                    retNum[i] = rn > 0 ? rn : (byte)1;
                    numRet[i] = nr > 0 ? nr : (byte)1;
                    flags[i] = (byte)(wth | (kp << 1) | (ovl << 2));
                    scanAng[i] = (byte)Math.Clamp(saDeg + 128, 0, 255);
                    ptSrc[i * 2] = (byte)(psVal & 0xFF);
                    ptSrc[i * 2 + 1] = (byte)((psVal >> 8) & 0xFF);

                    double curX = rx * sx + ox;
                    double curY = ry * sy + oy;
                    double curZ = rz * sz + oz;

                    if (w.T != null)
                    {
                        try
                        {
                            w.Pt[0] = curX; w.Pt[1] = curY; w.Pt[2] = curZ;
                            w.T.Ct.TransformPoint(w.Pt);
                            curX = w.Pt[0]; curY = w.Pt[1];
                        }
                        catch
                        {
                            curX = double.NaN;
                            curY = double.NaN;
                        }
                    }

                    xs[i] = double.IsFinite(curX) ? Math.Round(curX, digits) : double.NaN;
                    ys[i] = double.IsFinite(curY) ? Math.Round(curY, digits) : double.NaN;
                    zs[i] = (float)Math.Round(curZ, 2);
                    inten[i] = (byte)(rawInten > 255 ? (rawInten >> 8) : rawInten);
                    cls[i] = clsVal;

                    if (hasRgbFmt)
                    {
                        r16[i] = *(ushort*)(p + rgbOff);
                        g16[i] = *(ushort*)(p + rgbOff + 2);
                        b16[i] = *(ushort*)(p + rgbOff + 4);
                    }
                    return w;
                }, w => w.Dispose());

                if (!boundsReprojected || Array.Exists(xs, v => !double.IsFinite(v)))
                {
                    double vx0 = double.MaxValue, vy0 = double.MaxValue, vx1 = double.MinValue, vy1 = double.MinValue;
                    int validCount = 0;
                    for (int i = 0; i < count; i++)
                    {
                        if (double.IsFinite(xs[i]) && double.IsFinite(ys[i]))
                        {
                            if (xs[i] < vx0) vx0 = xs[i];
                            if (xs[i] > vx1) vx1 = xs[i];
                            if (ys[i] < vy0) vy0 = ys[i];
                            if (ys[i] > vy1) vy1 = ys[i];
                            validCount++;
                        }
                    }
                    if (validCount == 0)
                        throw new InvalidOperationException("All sampled points fell outside the projection domain.");

                    if (!boundsReprojected)
                        bounds = new[] { vx0, vy0, vx1, vy1 };

                    if (validCount < count)
                    {
                        double cx = Math.Round((vx0 + vx1) * 0.5, digits);
                        double cy = Math.Round((vy0 + vy1) * 0.5, digits);
                        for (int i = 0; i < count; i++)
                        {
                            if (!double.IsFinite(xs[i]) || !double.IsFinite(ys[i]))
                            {
                                xs[i] = cx;
                                ys[i] = cy;
                            }
                        }
                    }
                }

                return BuildSampleResult(
                    count, total, bounds, minZ, maxZ, reproj, assumed, hasRgbFmt,
                    xs, ys, zs, inten, cls, retNum, numRet, scanAng, ptSrc, flags, gpsTimes, r16, g16, b16, nirBytes);
            }
            finally
            {
                accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }

        public static LasSampleResult ReadLazUniformFull(
            string path, LasCrsInfo crs, int targetPoints = 800_000,
            Action<int, string>? progress = null,
            System.Threading.CancellationToken ct = default)
        {
            GdalRasterService.Initialize();
            return ReadLazDirect(path, crs, targetPoints, progress, uniformFull: true, ct);
        }

        private static unsafe LasSampleResult ReadLazDirect(
            string path, LasCrsInfo crs, int targetPoints, Action<int, string>? progress,
            bool uniformFull, System.Threading.CancellationToken ct)
        {
            byte[] hdr = new byte[255];
            int hdrRead;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                hdrRead = fs.Read(hdr, 0, hdr.Length);
            }

            if (hdrRead < 227 || hdr[0] != (byte)'L' || hdr[1] != (byte)'A' || hdr[2] != (byte)'S' || hdr[3] != (byte)'F')
                throw new InvalidDataException("Not a valid LAS/LAZ file.");

            byte vMinor = hdr[25];
            int fmt = hdr[104] & 0x3F;
            int recLen = BitConverter.ToUInt16(hdr, 105);
            ulong total = BitConverter.ToUInt32(hdr, 107);
            if (vMinor >= 4 && hdrRead >= 255)
            {
                ulong t14 = BitConverter.ToUInt64(hdr, 247);
                if (t14 > 0) total = t14;
            }
            if (total == 0) throw new InvalidDataException("LAZ file contains no points.");

            double sx = BitConverter.ToDouble(hdr, 131), sy = BitConverter.ToDouble(hdr, 139), sz = BitConverter.ToDouble(hdr, 147);
            double ox = BitConverter.ToDouble(hdr, 155), oy = BitConverter.ToDouble(hdr, 163), oz = BitConverter.ToDouble(hdr, 171);
            double maxX = BitConverter.ToDouble(hdr, 179), minX = BitConverter.ToDouble(hdr, 187);
            double maxY = BitConverter.ToDouble(hdr, 195), minY = BitConverter.ToDouble(hdr, 203);
            double maxZ = BitConverter.ToDouble(hdr, 211), minZ = BitConverter.ToDouble(hdr, 219);

            bool hasRgbFmt = (fmt == 2 || fmt == 3 || fmt == 5 || fmt == 7 || fmt == 8 || fmt == 10);
            bool hasNir = (fmt == 8 && recLen >= 38);
            bool hasGps = (fmt >= 6 && recLen >= 30) || ((fmt == 1 || fmt == 3 || fmt == 4 || fmt == 5) && recLen >= 28);

            double realMinX = Math.Min(minX, maxX);
            double realMaxX = Math.Max(minX, maxX);
            double realMinY = Math.Min(minY, maxY);
            double realMaxY = Math.Max(minY, maxY);
            bool hasValidHeaderBounds =
                double.IsFinite(realMinX) && double.IsFinite(realMaxX) &&
                double.IsFinite(realMinY) && double.IsFinite(realMaxY) &&
                Math.Abs(realMinX) < 1e100 && Math.Abs(realMaxX) < 1e100 &&
                Math.Abs(realMinY) < 1e100 && Math.Abs(realMaxY) < 1e100;

            double[] bounds = hasValidHeaderBounds
                ? new[] { realMinX, realMinY, realMaxX, realMaxY }
                : new[] { 0.0, 0.0, 0.0, 0.0 };
            bool reproj = false, assumed = false, boundsReprojected = false;
            using (var mainT = CrsTransform.Create(crs, realMinX, realMaxX, realMinY, realMaxY))
            {
                if (mainT != null)
                {
                    reproj = true;
                    assumed = mainT.Assumed;
                    if (hasValidHeaderBounds)
                    {
                        double bx0 = double.MaxValue, by0 = double.MaxValue, bx1 = double.MinValue, by1 = double.MinValue;
                        int okCorners = 0;
                        foreach (var (cx, cy) in new[] { (realMinX, realMinY), (realMaxX, realMinY), (realMinX, realMaxY), (realMaxX, realMaxY) })
                        {
                            try
                            {
                                var p = new[] { cx, cy, double.IsFinite(minZ) && Math.Abs(minZ) < 1e100 ? minZ : 0.0 };
                                mainT.Ct.TransformPoint(p);
                                if (double.IsFinite(p[0]) && double.IsFinite(p[1]))
                                {
                                    bx0 = Math.Min(bx0, p[0]); bx1 = Math.Max(bx1, p[0]);
                                    by0 = Math.Min(by0, p[1]); by1 = Math.Max(by1, p[1]);
                                    okCorners++;
                                }
                            }
                            catch { }
                        }
                        if (okCorners > 0)
                        {
                            bounds = new[] { Math.Min(bx0, bx1), Math.Min(by0, by1), Math.Max(bx0, bx1), Math.Max(by0, by1) };
                            boundsReprojected = true;
                        }
                    }
                }
            }
            int digits = (reproj || (Math.Abs(bounds[0]) <= 180 && Math.Abs(bounds[2]) <= 180)) ? 7 : 3;

            const ulong chunkSize = 50_000UL;
            ulong totalChunks = Math.Max(1UL, (total + chunkSize - 1UL) / chunkSize);
            int workers = Math.Clamp(Environment.ProcessorCount, 1, 8);
            int numWindows;
            int ptsPerWindow;
            ulong inChunkStride;

            if (uniformFull)
            {
                numWindows = total <= (ulong)targetPoints * 2 ? 1 : workers;
                ptsPerWindow = Math.Max(1, Math.Min(targetPoints, (int)Math.Min(int.MaxValue, (long)total)) / numWindows);
                inChunkStride = Math.Max(1UL, (total - 1UL) / (ulong)(numWindows * ptsPerWindow));
            }
            else
            {
                numWindows = total <= (ulong)targetPoints * 2
                    ? 1
                    : (int)Math.Min((ulong)targetPoints, totalChunks);
                ptsPerWindow = numWindows == 1
                    ? (int)Math.Min((ulong)targetPoints, total)
                    : Math.Max(1, targetPoints / numWindows);
                inChunkStride = numWindows == 1
                    ? Math.Max(1UL, total / (ulong)ptsPerWindow)
                    : Math.Clamp(chunkSize / (ulong)ptsPerWindow, 1UL, 25UL);
            }
            int count = numWindows * ptsPerWindow;

            var xs = new double[count];
            var ys = new double[count];
            var zs = new float[count];
            var inten = new byte[count];
            var cls = new byte[count];
            var retNum = new byte[count];
            var numRet = new byte[count];
            var scanAng = new byte[count];
            var ptSrc = new byte[count * 2];
            var flags = new byte[count];
            var gpsTimes = new double[count];
            var r16 = new ushort[hasRgbFmt ? count : 0];
            var g16 = new ushort[hasRgbFmt ? count : 0];
            var b16 = new ushort[hasRgbFmt ? count : 0];
            var nirBytes = hasNir ? new byte[count] : null;

            progress?.Invoke(15, $"Streaming LAZ across {Math.Clamp(Environment.ProcessorCount, 1, 8)} CPU cores...");
            int doneWindows = 0;
            int totalTicks = uniformFull ? numWindows * 20 : numWindows;
            int tickInterval = uniformFull ? Math.Max(1, ptsPerWindow / 20) : 0;

            var opts = new ParallelOptions { MaxDegreeOfParallelism = numWindows == 1 ? 1 : Math.Clamp(Environment.ProcessorCount, 1, 8) };
            Parallel.For(0, numWindows, opts,
                () => (Reader: new LasZipReader(path), Worker: new Worker(reproj ? crs : (LasCrsInfo?)null, realMinX, realMaxX, realMinY, realMaxY)),
                (wIdx, _, state) =>
                {
                    var reader = state.Reader;
                    var w = state.Worker;
                    byte* pt = (byte*)reader.GetPointPointer();

                    ulong startPt = uniformFull
                        ? ((ulong)wIdx * total) / (ulong)numWindows
                        : (numWindows == 1
                            ? 0UL
                            : (((ulong)wIdx * totalChunks) / (ulong)numWindows) * chunkSize);

                    if (startPt > 0)
                        reader.Seek((long)startPt);

                    int baseOut = wIdx * ptsPerWindow;
                    for (int k = 0; k < ptsPerWindow; k++)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (inChunkStride > 1 && k > 0)
                        {
                            for (ulong s = 1; s < inChunkStride; s++)
                                if (!reader.ReadNext()) break;
                        }
                        if (!reader.ReadNext())
                        {
                            int outIdxMiss = baseOut + k;
                            xs[outIdxMiss] = double.NaN;
                            ys[outIdxMiss] = double.NaN;
                            continue;
                        }

                        int outIdx = baseOut + k;
                        int rx = *(int*)pt;
                        int ry = *(int*)(pt + 4);
                        int rz = *(int*)(pt + 8);
                        ushort rawInten = *(ushort*)(pt + 12);

                        byte rn, nr, clsVal, wth, kp, ovl;
                        int saDeg;
                        ushort psVal = *(ushort*)(pt + 18);

                        if (fmt >= 6)
                        {
                            rn = *(pt + 25);
                            nr = *(pt + 26);
                            byte extClsFlg = *(pt + 23);
                            kp = (byte)((extClsFlg >> 1) & 1);
                            wth = (byte)((extClsFlg >> 2) & 1);
                            ovl = (byte)((extClsFlg >> 3) & 1);
                            clsVal = *(pt + 24);
                            short saRaw = *(short*)(pt + 20);
                            saDeg = (int)Math.Round(saRaw * 0.006);
                            if (nirBytes != null)
                            {
                                ushort rawNir = *(ushort*)(pt + 46);
                                nirBytes[outIdx] = (byte)(rawNir > 255 ? (rawNir >> 8) : rawNir);
                            }
                        }
                        else
                        {
                            byte bitFld = *(pt + 14);
                            rn = (byte)(bitFld & 0x07);
                            nr = (byte)((bitFld >> 3) & 0x07);
                            byte clsByte = *(pt + 15);
                            clsVal = (byte)(clsByte & 0x1F);
                            kp = (byte)((clsByte >> 6) & 1);
                            wth = (byte)((clsByte >> 7) & 1);
                            ovl = (byte)(clsVal == 12 ? 1 : 0);
                            saDeg = *(sbyte*)(pt + 16);
                        }

                        gpsTimes[outIdx] = hasGps ? *(double*)(pt + 32) : 0.0;
                        retNum[outIdx] = rn > 0 ? rn : (byte)1;
                        numRet[outIdx] = nr > 0 ? nr : (byte)1;
                        flags[outIdx] = (byte)(wth | (kp << 1) | (ovl << 2));
                        scanAng[outIdx] = (byte)Math.Clamp(saDeg + 128, 0, 255);
                        ptSrc[outIdx * 2] = (byte)(psVal & 0xFF);
                        ptSrc[outIdx * 2 + 1] = (byte)((psVal >> 8) & 0xFF);

                        double curX = rx * sx + ox;
                        double curY = ry * sy + oy;
                        double curZ = rz * sz + oz;

                        if (w.T != null)
                        {
                            try
                            {
                                w.Pt[0] = curX; w.Pt[1] = curY; w.Pt[2] = curZ;
                                w.T.Ct.TransformPoint(w.Pt);
                                curX = w.Pt[0]; curY = w.Pt[1];
                            }
                            catch
                            {
                                curX = double.NaN;
                                curY = double.NaN;
                            }
                        }

                        xs[outIdx] = double.IsFinite(curX) ? Math.Round(curX, digits) : double.NaN;
                        ys[outIdx] = double.IsFinite(curY) ? Math.Round(curY, digits) : double.NaN;
                        zs[outIdx] = (float)Math.Round(curZ, 2);
                        inten[outIdx] = (byte)(rawInten > 255 ? (rawInten >> 8) : rawInten);
                        cls[outIdx] = clsVal;

                        if (hasRgbFmt)
                        {
                            r16[outIdx] = *(ushort*)(pt + 40);
                            g16[outIdx] = *(ushort*)(pt + 42);
                            b16[outIdx] = *(ushort*)(pt + 44);
                        }

                        if (uniformFull && tickInterval > 0 && ((k + 1) % tickInterval == 0))
                        {
                            int tDone = System.Threading.Interlocked.Increment(ref doneWindows);
                            int pct = Math.Clamp((int)((tDone * 100.0) / totalTicks), 1, 99);
                            progress?.Invoke(pct, $"Refining full point cloud: {pct}%");
                        }
                    }

                    if (!uniformFull)
                    {
                        int done = System.Threading.Interlocked.Increment(ref doneWindows);
                        int progressStep = Math.Max(1, numWindows / 50);
                        if (done % progressStep == 0 || done == numWindows)
                        {
                            int pct = 15 + (int)((done * 70.0) / numWindows);
                            progress?.Invoke(pct, "Streaming & sampling LAZ in parallel...");
                        }
                    }

                    return state;
                },
                state =>
                {
                    state.Reader.Dispose();
                    state.Worker.Dispose();
                });

            if (!boundsReprojected || Array.Exists(xs, v => !double.IsFinite(v)))
            {
                double vx0 = double.MaxValue, vy0 = double.MaxValue, vx1 = double.MinValue, vy1 = double.MinValue;
                int validCount = 0;
                for (int i = 0; i < count; i++)
                {
                    if (double.IsFinite(xs[i]) && double.IsFinite(ys[i]))
                    {
                        if (xs[i] < vx0) vx0 = xs[i];
                        if (xs[i] > vx1) vx1 = xs[i];
                        if (ys[i] < vy0) vy0 = ys[i];
                        if (ys[i] > vy1) vy1 = ys[i];
                        validCount++;
                    }
                }
                if (validCount == 0)
                    throw new InvalidOperationException("All sampled points fell outside the projection domain.");

                if (!boundsReprojected)
                    bounds = new[] { vx0, vy0, vx1, vy1 };

                if (validCount < count)
                {
                    double cx = Math.Round((vx0 + vx1) * 0.5, digits);
                    double cy = Math.Round((vy0 + vy1) * 0.5, digits);
                    for (int i = 0; i < count; i++)
                    {
                        if (!double.IsFinite(xs[i]) || !double.IsFinite(ys[i]))
                        {
                            xs[i] = cx;
                            ys[i] = cy;
                        }
                    }
                }
            }

            return BuildSampleResult(
                count, total, bounds, minZ, maxZ, reproj, assumed, hasRgbFmt,
                xs, ys, zs, inten, cls, retNum, numRet, scanAng, ptSrc, flags, gpsTimes, r16, g16, b16, nirBytes);
        }

        private static LasSampleResult BuildSampleResult(
            int count, ulong total, double[] bounds, double minZ, double maxZ,
            bool reproj, bool assumed, bool hasRgbFmt,
            double[] xs, double[] ys, float[] zs, byte[] inten, byte[] cls,
            byte[] retNum, byte[] numRet, byte[] scanAng, byte[] ptSrc, byte[] flags, double[] gpsTimes,
            ushort[] r16, ushort[] g16, ushort[] b16, byte[]? nirBytes)
        {
            byte[]? r = null;
                byte[]? g = null;
                byte[]? b = null;
                bool hasRgb = false;
                if (hasRgbFmt)
                {
                    var vals = new List<ushort>(3200);
                    int sampleStep = Math.Max(1, count / 1000);
                    for (int i = 0; i < count; i += sampleStep)
                        if (r16[i] > 0 || g16[i] > 0 || b16[i] > 0) { vals.Add(r16[i]); vals.Add(g16[i]); vals.Add(b16[i]); }

                    hasRgb = vals.Count > 0;
                    if (hasRgb)
                    {
                        r = new byte[count];
                        g = new byte[count];
                        b = new byte[count];

                        float cMin = 0f, cMax = 255f;
                        if (vals.Count > 60)
                        {
                            vals.Sort();
                            if (vals[^1] > 255)
                            {
                                ushort p1 = vals[Math.Clamp((int)(vals.Count * 0.01), 0, vals.Count - 1)];
                                ushort p99 = vals[Math.Clamp((int)(vals.Count * 0.99), 0, vals.Count - 1)];
                                if (p99 - p1 > 100) { cMin = p1; cMax = p99; } else { cMin = 0; cMax = 65535; }
                            }
                        }
                        float range = Math.Max(1f, cMax - cMin);
                        for (int i = 0; i < count; i++)
                        {
                            if (cMax > 255f)
                            {
                                r[i] = (byte)Math.Clamp((int)((r16[i] - cMin) / range * 255f), 0, 255);
                                g[i] = (byte)Math.Clamp((int)((g16[i] - cMin) / range * 255f), 0, 255);
                                b[i] = (byte)Math.Clamp((int)((b16[i] - cMin) / range * 255f), 0, 255);
                            }
                            else
                            {
                                r[i] = (byte)Math.Min(r16[i], (ushort)255);
                                g[i] = (byte)Math.Min(g16[i], (ushort)255);
                                b[i] = (byte)Math.Min(b16[i], (ushort)255);
                            }
                        }
                    }
                }
                byte[] t = new byte[count];
                double minGps = double.MaxValue, maxGps = double.MinValue;
                for (int i = 0; i < count; i++)
                {
                    if (gpsTimes[i] != 0)
                    {
                        if (gpsTimes[i] < minGps) minGps = gpsTimes[i];
                        if (gpsTimes[i] > maxGps) maxGps = gpsTimes[i];
                    }
                }
                if (maxGps > minGps && (maxGps - minGps) > 1e-4)
                {
                    double gpsSpan = maxGps - minGps;
                    for (int i = 0; i < count; i++)
                    {
                        if (gpsTimes[i] != 0)
                            t[i] = (byte)Math.Clamp((int)(((gpsTimes[i] - minGps) / gpsSpan) * 255.0), 0, 255);
                        else
                            t[i] = (byte)Math.Clamp((int)(((double)i / Math.Max(1, count - 1)) * 255.0), 0, 255);
                    }
                }
                else
                {
                    for (int i = 0; i < count; i++)
                        t[i] = (byte)Math.Clamp((int)(((double)i / Math.Max(1, count - 1)) * 255.0), 0, 255);
                }

                int unassigned = 0;
                int checkMax = Math.Min(count, 2000);
                for (int i = 0; i < checkMax; i++) if (cls[i] <= 1) unassigned++;
                if (unassigned > (checkMax * 0.5))
                {
                    cls = PointCloudClassifier.ClassifySMRF(xs, ys, zs);
                }

                return new LasSampleResult
                {
                    Batch = new PointCloudBatch
                    {
                        count = count,
                        x = xs,
                        y = ys,
                        z = zs,
                        i = inten,
                        c = cls,
                        r = r,
                        g = g,
                        b = b,
                        rn = retNum,
                        nr = numRet,
                        sa = scanAng,
                        ps = ptSrc,
                        fl = flags,
                        nir = nirBytes,
                        t = t,
                        hasRgb = hasRgb
                    },
                    TotalPoints = (long)total,
                    Bounds = bounds,
                    MinZ = minZ,
                    MaxZ = maxZ,
                    HasRgb = hasRgb,
                    Reprojected = reproj,
                    AssumedCrs = assumed
                };
        }
    }
}
