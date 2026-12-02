using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OSGeo.GDAL;

namespace GeoStudio.Raster
{
    public enum RasterCompressionFormat
    {
        Ecw,
        Jp2Wavelet,
        GeoTiffDeflate,
        GeoTiffLzw,
        GeoTiffZstd,
        GeoTiffJpeg,
        CloudOptimizedGeoTiff,
        GlobalMapperEcwScript
    }

    public sealed class RasterInputSummary
    {
        public string FilePath { get; set; } = string.Empty;
        public string DriverName { get; set; } = string.Empty;
        public int Width { get; set; }
        public int Height { get; set; }
        public int BandCount { get; set; }
        public DataType BandDataType { get; set; }
        public string DataTypeName { get; set; } = string.Empty;
        public long FileSizeBytes { get; set; }
        public bool HasGeoreference { get; set; }
        public string ProjectionSummary { get; set; } = "Unreferenced";
    }

    public sealed class RasterCompressionOptions
    {
        public string InputPath { get; set; } = string.Empty;
        public string OutputPath { get; set; } = string.Empty;
        public RasterCompressionFormat Format { get; set; } = RasterCompressionFormat.Jp2Wavelet;
        public int TargetRatio { get; set; } = 10; // e.g., 10 = 10:1 compression
        public bool Lossless { get; set; } = false;
        public bool BuildOverviews { get; set; } = true;
        public bool GenerateWorldFile { get; set; } = false;
        public bool FallbackToJp2IfEcwUnavailable { get; set; } = true;
    }

    public sealed class RasterCompressionResult
    {
        public bool Success { get; set; }
        public string OutputPath { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public long InputBytes { get; set; }
        public long OutputBytes { get; set; }
        public double AchievedRatio => OutputBytes > 0 ? (double)InputBytes / OutputBytes : 0.0;
        public bool UsedFallback { get; set; }
        public string? GeneratedGmsPath { get; set; }
    }

    public static class RasterCompressionService
    {
        public const string AllRasterOpenFilter =
            "All Supported Rasters & Images (*.tif;*.tiff;*.ecw;*.jp2;*.j2k;*.img;*.sid;*.dem;*.asc;*.vrt;*.nc;*.jpg;*.jpeg;*.png;*.bmp;*.webp)|" +
            "*.tif;*.tiff;*.ecw;*.jp2;*.j2k;*.img;*.sid;*.dem;*.asc;*.vrt;*.nc;*.jpg;*.jpeg;*.png;*.bmp;*.webp|" +
            "Wavelet Rasters (*.ecw;*.jp2;*.j2k;*.sid)|*.ecw;*.jp2;*.j2k;*.sid|" +
            "GeoTIFF & BigTIFF (*.tif;*.tiff;*.dem;*.asc;*.vrt)|*.tif;*.tiff;*.dem;*.asc;*.vrt|" +
            "Standard Images (*.jpg;*.jpeg;*.png;*.bmp;*.webp)|*.jpg;*.jpeg;*.png;*.bmp;*.webp|" +
            "All Files (*.*)|*.*";

        public static bool IsDriverWriteSupported(string driverName)
        {
            GdalCacheManager.Initialize();
            using var drv = Gdal.GetDriverByName(driverName);
            if (drv == null) return false;
            string? createCopy = drv.GetMetadataItem("DCAP_CREATECOPY", null);
            string? create = drv.GetMetadataItem("DCAP_CREATE", null);
            return string.Equals(createCopy, "YES", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(create, "YES", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsEcwWriteSupported() => IsDriverWriteSupported("ECW");

        public static bool IsEcwReadSupported()
        {
            GdalCacheManager.Initialize();
            using var drv = Gdal.GetDriverByName("ECW");
            return drv != null;
        }

        public static string? GetAvailableJp2Driver()
        {
            foreach (var name in new[] { "JP2OpenJPEG", "JP2ECW", "JP2KAK", "JPEG2000" })
            {
                if (IsDriverWriteSupported(name))
                    return name;
            }
            return null;
        }

        public static RasterInputSummary InspectInput(string filePath)
        {
            GdalCacheManager.Initialize();
            var fi = new FileInfo(filePath);
            if (!fi.Exists)
                throw new FileNotFoundException("Input raster file not found.", filePath);

            using var ds = Gdal.Open(filePath, Access.GA_ReadOnly)
                ?? throw new InvalidOperationException($"GDAL could not open '{Path.GetFileName(filePath)}'.");

            using var drv = ds.GetDriver();
            DataType dt = ds.RasterCount > 0 ? ds.GetRasterBand(1).DataType : DataType.GDT_Byte;
            string wkt = ds.GetProjectionRef() ?? string.Empty;

            double[] gt = new double[6];
            ds.GetGeoTransform(gt);
            bool hasGt = !(Math.Abs(gt[0]) < 1e-9 && Math.Abs(gt[1] - 1.0) < 1e-9 &&
                           Math.Abs(gt[2]) < 1e-9 && Math.Abs(gt[3]) < 1e-9 &&
                           Math.Abs(gt[4]) < 1e-9 && (Math.Abs(gt[5] - 1.0) < 1e-9 || Math.Abs(gt[5] + 1.0) < 1e-9));

            string projSummary = string.IsNullOrWhiteSpace(wkt)
                ? (hasGt ? "Geotransform (No CRS)" : "Unreferenced")
                : ExtractCrsLabel(wkt);

            return new RasterInputSummary
            {
                FilePath = filePath,
                DriverName = drv?.ShortName ?? "Unknown",
                Width = ds.RasterXSize,
                Height = ds.RasterYSize,
                BandCount = ds.RasterCount,
                BandDataType = dt,
                DataTypeName = Gdal.GetDataTypeName(dt),
                FileSizeBytes = fi.Length,
                HasGeoreference = !string.IsNullOrWhiteSpace(wkt) || hasGt,
                ProjectionSummary = projSummary
            };
        }

        private static string ExtractCrsLabel(string wkt)
        {
            try
            {
                using var sr = new OSGeo.OSR.SpatialReference(wkt);
                string? authName = sr.GetAuthorityName(null);
                string? authCode = sr.GetAuthorityCode(null);
                if (!string.IsNullOrEmpty(authName) && !string.IsNullOrEmpty(authCode))
                    return $"{authName}:{authCode}";
                string name = sr.GetName();
                return string.IsNullOrWhiteSpace(name) ? "Projected/Geographic CRS" : name;
            }
            catch
            {
                return "Custom CRS";
            }
        }

        public static Task<RasterCompressionResult> CompressAsync(
            RasterCompressionOptions options,
            IProgress<(int pct, string msg)>? progress = null,
            CancellationToken ct = default)
        {
            return Task.Run(() => CompressInternal(options, progress, ct), ct);
        }

        private static RasterCompressionResult CompressInternal(
            RasterCompressionOptions options,
            IProgress<(int pct, string msg)>? progress,
            CancellationToken ct)
        {
            GdalCacheManager.Initialize();

            if (string.IsNullOrWhiteSpace(options.InputPath) || !File.Exists(options.InputPath))
                return new RasterCompressionResult { Success = false, Message = "Input raster file does not exist." };

            long inputBytes = new FileInfo(options.InputPath).Length;
            string outPath = options.OutputPath;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);

            if (options.Format == RasterCompressionFormat.GlobalMapperEcwScript)
            {
                progress?.Report((30, "Generating Global Mapper ECW export script (.gms)..."));
                string gmsPath = outPath.EndsWith(".gms", StringComparison.OrdinalIgnoreCase)
                    ? outPath
                    : Path.ChangeExtension(outPath, null) + "_ecw_export.gms";
                string ecwBase = Path.ChangeExtension(gmsPath, null) ?? gmsPath;
                if (ecwBase.EndsWith("_ecw_export", StringComparison.OrdinalIgnoreCase))
                    ecwBase = ecwBase[..^"_ecw_export".Length];
                string ecwTarget = ecwBase + "_compressed.ecw";

                string createdGms = GenerateGlobalMapperEcwScript(
                    options.InputPath,
                    ecwTarget,
                    gmsPath,
                    options.TargetRatio,
                    options.GenerateWorldFile);

                progress?.Report((100, "Global Mapper ECW script generated."));
                return new RasterCompressionResult
                {
                    Success = true,
                    OutputPath = createdGms,
                    GeneratedGmsPath = createdGms,
                    InputBytes = inputBytes,
                    OutputBytes = 0,
                    Message = $"Generated Global Mapper ECW script: {Path.GetFileName(createdGms)}"
                };
            }

            progress?.Report((5, $"Opening {Path.GetFileName(options.InputPath)}..."));
            using var src = Gdal.Open(options.InputPath, Access.GA_ReadOnly);
            if (src == null)
                return new RasterCompressionResult { Success = false, Message = "Failed to open input raster with GDAL." };

            DataType bandType = src.RasterCount > 0 ? src.GetRasterBand(1).DataType : DataType.GDT_Byte;
            bool isFloat = bandType is DataType.GDT_Float32 or DataType.GDT_Float64;
            bool isLargeInt = bandType is DataType.GDT_Int32 or DataType.GDT_UInt32;

            RasterCompressionFormat effectiveFormat = options.Format;
            bool usedFallback = false;

            if (effectiveFormat == RasterCompressionFormat.Ecw && !IsEcwWriteSupported())
            {
                if (!options.FallbackToJp2IfEcwUnavailable)
                {
                    return new RasterCompressionResult
                    {
                        Success = false,
                        Message = "GDAL in this environment does not include the proprietary ERDAS ECW write SDK. Choose JPEG2000 (.jp2) Wavelet, Compressed GeoTIFF, or Global Mapper Script (.gms)."
                    };
                }

                if (isFloat || isLargeInt)
                {
                    effectiveFormat = RasterCompressionFormat.GeoTiffZstd;
                    outPath = Path.ChangeExtension(outPath, ".tif");
                }
                else
                {
                    effectiveFormat = RasterCompressionFormat.Jp2Wavelet;
                    outPath = Path.ChangeExtension(outPath, ".jp2");
                }
                usedFallback = true;
            }

            bool quantizeFloatToUInt16ForJp2 = effectiveFormat == RasterCompressionFormat.Jp2Wavelet && (isFloat || isLargeInt);

            if (effectiveFormat == RasterCompressionFormat.GeoTiffJpeg && bandType != DataType.GDT_Byte)
            {
                return new RasterCompressionResult
                {
                    Success = false,
                    Message = $"JPEG-in-TIFF compression requires 8-bit Byte data, but input is {Gdal.GetDataTypeName(bandType)}. Use DEFLATE, ZSTD, or LZW instead."
                };
            }

            var args = BuildTranslateArgs(effectiveFormat, options, src.RasterCount, isFloat, quantizeFloatToUInt16ForJp2, out string? driverUsed);
            if (driverUsed == null)
            {
                return new RasterCompressionResult
                {
                    Success = false,
                    Message = $"No writable GDAL driver is available for {effectiveFormat}."
                };
            }

            string tempOut = outPath + ".tmp" + Path.GetExtension(outPath);
            if (File.Exists(tempOut)) File.Delete(tempOut);

            try
            {
                progress?.Report((10, $"Compressing with {driverUsed}..."));
                Gdal.GDALProgressFuncDelegate cb = (double complete, IntPtr message, IntPtr data) =>
                {
                    int pct = 10 + (int)Math.Clamp(complete * 80.0, 0, 80);
                    progress?.Report((pct, $"Compressing ({(int)(complete * 100)}%)..."));
                    return ct.IsCancellationRequested ? 0 : 1;
                };

                using var translateOpts = new GDALTranslateOptions(args);
                using var outDs = Gdal.wrapper_GDALTranslate(tempOut, src, translateOpts, cb, null);
                GC.KeepAlive(cb);

                if (ct.IsCancellationRequested)
                {
                    TryDelete(tempOut);
                    return new RasterCompressionResult { Success = false, Message = "Compression cancelled." };
                }

                if (outDs == null)
                {
                    TryDelete(tempOut);
                    return new RasterCompressionResult { Success = false, Message = $"GDAL translation to {driverUsed} failed." };
                }

                if (options.BuildOverviews && effectiveFormat is RasterCompressionFormat.GeoTiffDeflate
                    or RasterCompressionFormat.GeoTiffLzw
                    or RasterCompressionFormat.GeoTiffZstd
                    or RasterCompressionFormat.GeoTiffJpeg)
                {
                    progress?.Report((92, "Building pyramid overviews..."));
                    outDs.BuildOverviews("AVERAGE", new[] { 2, 4, 8, 16 }, null, null);
                }

                outDs.FlushCache();
            }
            catch (Exception ex)
            {
                TryDelete(tempOut);
                return new RasterCompressionResult { Success = false, Message = ex.Message };
            }

            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(tempOut, outPath);

            // Move sidecar world file if GDAL created one alongside tempOut
            foreach (var wext in new[] { ".tfw", ".j2w", ".wld", ".ecw.aux.xml", ".aux.xml" })
            {
                string tmpSidecar = Path.ChangeExtension(tempOut, wext);
                if (File.Exists(tmpSidecar))
                {
                    string finalSidecar = Path.ChangeExtension(outPath, wext);
                    if (File.Exists(finalSidecar)) File.Delete(finalSidecar);
                    File.Move(tmpSidecar, finalSidecar);
                }
            }

            progress?.Report((100, "Compression complete."));
            long outputBytes = new FileInfo(outPath).Length;

            string msg = usedFallback
                ? (effectiveFormat == RasterCompressionFormat.GeoTiffZstd
                    ? $"GDAL ECW write SDK is unavailable; compressed {Gdal.GetDataTypeName(bandType)} raster losslessly using GeoTIFF ZSTD ({Path.GetFileName(outPath)})."
                    : $"GDAL ECW write SDK is unavailable; compressed using open-standard JPEG2000 Wavelet ({Path.GetFileName(outPath)}).")
                : (quantizeFloatToUInt16ForJp2
                    ? $"Compressed to JPEG2000 Wavelet ({Path.GetFileName(outPath)}, scaled to 16-bit UInt16)."
                    : $"Compressed successfully to {Path.GetFileName(outPath)}.");

            return new RasterCompressionResult
            {
                Success = true,
                OutputPath = outPath,
                InputBytes = inputBytes,
                OutputBytes = outputBytes,
                UsedFallback = usedFallback,
                Message = msg
            };
        }

        private static string[] BuildTranslateArgs(
            RasterCompressionFormat format,
            RasterCompressionOptions options,
            int bandCount,
            bool isFloat,
            bool quantizeToUInt16ForJp2,
            out string? driverName)
        {
            var args = new List<string>();
            int ratio = Math.Clamp(options.TargetRatio, 2, 100);
            string predictor = isFloat ? "3" : "2";

            switch (format)
            {
                case RasterCompressionFormat.Ecw:
                    driverName = "ECW";
                    args.AddRange(new[] { "-of", "ECW", "-co", $"TARGET={Math.Clamp(100 / ratio, 1, 99)}", "-co", "LARGE_OK=YES" });
                    break;

                case RasterCompressionFormat.Jp2Wavelet:
                    driverName = GetAvailableJp2Driver();
                    if (driverName == null) return Array.Empty<string>();
                    args.AddRange(new[] { "-of", driverName });
                    if (quantizeToUInt16ForJp2)
                    {
                        args.AddRange(new[] { "-ot", "UInt16", "-scale" });
                    }
                    if (driverName == "JP2OpenJPEG")
                    {
                        if (options.Lossless)
                        {
                            args.AddRange(new[] { "-co", "REVERSIBLE=YES", "-co", "QUALITY=100" });
                        }
                        else
                        {
                            // OpenJPEG QUALITY is a percentage (1..100); map ratio 10:1 -> ~25, 20:1 -> ~12
                            int quality = Math.Clamp((int)Math.Round(100.0 / Math.Sqrt(ratio)), 5, 95);
                            args.AddRange(new[] { "-co", "REVERSIBLE=NO", "-co", $"QUALITY={quality}" });
                        }
                        args.AddRange(new[] { "-co", "YCBCR420=NO" });
                    }
                    if (options.GenerateWorldFile)
                        args.AddRange(new[] { "-co", "WRITE_METADATA=YES" });
                    break;

                case RasterCompressionFormat.CloudOptimizedGeoTiff:
                    driverName = "COG";
                    args.AddRange(new[]
                    {
                        "-of", "COG",
                        "-co", "COMPRESS=DEFLATE",
                        "-co", $"PREDICTOR={(isFloat ? "YES" : "STANDARD")}",
                        "-co", "BIGTIFF=IF_SAFER",
                        "-co", "OVERVIEW_RESAMPLING=AVERAGE",
                        "-co", "NUM_THREADS=ALL_CPUS"
                    });
                    break;

                case RasterCompressionFormat.GeoTiffLzw:
                    driverName = "GTiff";
                    args.AddRange(new[]
                    {
                        "-of", "GTiff",
                        "-co", "COMPRESS=LZW",
                        "-co", $"PREDICTOR={predictor}",
                        "-co", "TILED=YES",
                        "-co", "BIGTIFF=IF_SAFER",
                        "-co", "NUM_THREADS=ALL_CPUS"
                    });
                    if (options.GenerateWorldFile) args.AddRange(new[] { "-co", "TFW=YES" });
                    break;

                case RasterCompressionFormat.GeoTiffZstd:
                    driverName = "GTiff";
                    args.AddRange(new[]
                    {
                        "-of", "GTiff",
                        "-co", "COMPRESS=ZSTD",
                        "-co", $"PREDICTOR={predictor}",
                        "-co", "TILED=YES",
                        "-co", "BIGTIFF=IF_SAFER",
                        "-co", "NUM_THREADS=ALL_CPUS"
                    });
                    if (options.GenerateWorldFile) args.AddRange(new[] { "-co", "TFW=YES" });
                    break;

                case RasterCompressionFormat.GeoTiffJpeg:
                    driverName = "GTiff";
                    int jpegQuality = Math.Clamp(100 - ratio * 2, 30, 95);
                    args.AddRange(new[]
                    {
                        "-of", "GTiff",
                        "-co", "COMPRESS=JPEG",
                        "-co", $"JPEG_QUALITY={jpegQuality}",
                        "-co", "TILED=YES",
                        "-co", "BIGTIFF=IF_SAFER",
                        "-co", "NUM_THREADS=ALL_CPUS"
                    });
                    if (bandCount == 3)
                        args.AddRange(new[] { "-co", "PHOTOMETRIC=YCBCR" });
                    if (options.GenerateWorldFile) args.AddRange(new[] { "-co", "TFW=YES" });
                    break;

                case RasterCompressionFormat.GeoTiffDeflate:
                default:
                    driverName = "GTiff";
                    args.AddRange(new[]
                    {
                        "-of", "GTiff",
                        "-co", "COMPRESS=DEFLATE",
                        "-co", $"PREDICTOR={predictor}",
                        "-co", "TILED=YES",
                        "-co", "BIGTIFF=IF_SAFER",
                        "-co", "NUM_THREADS=ALL_CPUS"
                    });
                    if (options.GenerateWorldFile) args.AddRange(new[] { "-co", "TFW=YES" });
                    break;
            }

            return args.ToArray();
        }

        public static string GenerateGlobalMapperEcwScript(
            string inputRaster,
            string outputEcwPath,
            string? gmsOutputPath = null,
            int targetRatio = 10,
            bool genWorldFile = true)
        {
            string gmsPath = !string.IsNullOrWhiteSpace(gmsOutputPath)
                ? gmsOutputPath
                : (Path.ChangeExtension(outputEcwPath, null) ?? outputEcwPath) + "_ecw_export.gms";
            string batPath = (Path.ChangeExtension(gmsPath, null) ?? gmsPath) + "_run.bat";

            string absIn = Path.GetFullPath(inputRaster);
            string absOut = Path.GetFullPath(outputEcwPath);
            int ratio = Math.Clamp(targetRatio, 2, 100);

            var gms = new StringBuilder()
                .AppendLine("GLOBAL_MAPPER_SCRIPT VERSION=\"1.00\"")
                .AppendLine("// GeoStudio Enhanced Compression Wavelet (ECW) Export Script")
                .AppendLine("UNLOAD_ALL")
                .AppendLine($"IMPORT FILENAME=\"{absIn}\"")
                .AppendLine($"EXPORT_RASTER FILENAME=\"{absOut}\" \\")
                .AppendLine("    TYPE=\"ECW\" \\")
                .AppendLine($"    TARGET_COMPRESSION=\"{ratio}\" \\")
                .AppendLine($"    GEN_WORLD_FILE={(genWorldFile ? "YES" : "NO")} \\")
                .AppendLine("    GEN_PRJ_FILE=YES");

            File.WriteAllText(gmsPath, gms.ToString(), Encoding.UTF8);

            const string gmExe = @"C:\Program Files\GlobalMapper23.0_64bit\global_mapper.exe";
            string bat = $@"@echo off
if exist ""{gmExe}"" (
    ""{gmExe}"" ""{Path.GetFullPath(gmsPath)}""
) else (
    echo Global Mapper 23 executable not found at default path.
    echo Please run this script manually in Global Mapper: ""{Path.GetFullPath(gmsPath)}""
)
pause
";
            File.WriteAllText(batPath, bat, Encoding.UTF8);
            return gmsPath;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
