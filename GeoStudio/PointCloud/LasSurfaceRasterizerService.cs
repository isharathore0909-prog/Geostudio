using System;
using System.Collections.Generic;
using System.IO;

namespace GeoStudio.PointCloud
{
    public static class LasSurfaceRasterizerService
    {
        public static string GenerateSurfaceRaster(string lasFilePath, int targetResolution = 4096, Action<int, string>? progress = null)
            => LasSurfaceGenerator.GenerateSurfaceRaster(lasFilePath, targetResolution, progress);

        public static string GenerateDtmRaster(string lasFilePath, int targetResolution = 2048, Action<int, string>? progress = null)
            => LasSurfaceGenerator.GenerateDtmRaster(lasFilePath, targetResolution, progress);

        public static string GenerateChmRaster(string lasFilePath, int targetResolution = 2048, Action<int, string>? progress = null)
            => LasSurfaceGenerator.GenerateChmRaster(lasFilePath, targetResolution, progress);

        public static string ThinLasFile(string lasFilePath, string outFilePath, int step = 2, Action<int, string>? progress = null)
            => LasClassExporter.ThinLasFile(lasFilePath, outFilePath, step, progress);

        public static (string outPath, ulong writtenCount) ExportClassifiedLas(
            string lasFilePath,
            string outFilePath,
            ISet<byte> allowedClasses,
            Action<int, string>? progress = null)
            => LasClassExporter.ExportClassifiedLas(lasFilePath, outFilePath, allowedClasses, progress);

        public static (string outPath, ulong writtenCount) ExportClassifiedRaster(
            string lasFilePath,
            string outFilePath,
            ISet<byte> allowedClasses,
            string format,
            Action<int, string>? progress = null)
            => LasClassExporter.ExportClassifiedRaster(lasFilePath, outFilePath, allowedClasses, format, progress);

        internal static (float cMin, float cMax) SampleRgbRange(
            FileStream fs,
            long startPos,
            ulong total,
            int recordLen,
            int rgbOffset)
            => LasRasterizationHelpers.SampleRgbRange(fs, startPos, total, recordLen, rgbOffset);
    }
}
