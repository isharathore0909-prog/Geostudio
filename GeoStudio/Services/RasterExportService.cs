using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using GeoStudio.Raster;
using OSGeo.GDAL;
using OSGeo.OSR;

namespace GeoStudio.Services
{
    public static class RasterExportService
    {
        public static RasterSourceMetadata InspectRaster(string filePath, string? fallbackCrs = null)
        {
            var meta = new RasterSourceMetadata
            {
                SourceCrs = string.IsNullOrWhiteSpace(fallbackCrs) ? "EPSG:4326" : fallbackCrs
            };

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return meta;

            GdalRasterService.Initialize();
            try
            {
                using var ds = Gdal.Open(filePath, Access.GA_ReadOnly);
                if (ds == null) return meta;

                meta.Width = ds.RasterXSize;
                meta.Height = ds.RasterYSize;

                double[] gt = new double[6];
                ds.GetGeoTransform(gt);
                if (gt[1] != 0 && gt[5] != 0)
                {
                    meta.HasGeoTransform = true;
                    meta.PixelSizeX = Math.Abs(gt[1]);
                    meta.PixelSizeY = Math.Abs(gt[5]);
                    meta.West = gt[0];
                    meta.North = gt[3];
                    meta.East = gt[0] + gt[1] * ds.RasterXSize;
                    meta.South = gt[3] + gt[5] * ds.RasterYSize;
                    if (meta.West > meta.East) (meta.West, meta.East) = (meta.East, meta.West);
                    if (meta.South > meta.North) (meta.South, meta.North) = (meta.North, meta.South);
                }

                string proj = ds.GetProjection();
                if (!string.IsNullOrWhiteSpace(proj))
                {
                    using var sr = new SpatialReference(proj);
                    sr.AutoIdentifyEPSG();
                    string? authName = sr.GetAuthorityName(null);
                    string? authCode = sr.GetAuthorityCode(null);
                    if (!string.IsNullOrWhiteSpace(authName) && !string.IsNullOrWhiteSpace(authCode))
                    {
                        meta.SourceCrs = $"{authName}:{authCode}";
                    }
                }

                if (ds.RasterCount > 0)
                {
                    using var band = ds.GetRasterBand(1);
                    band.GetNoDataValue(out double ndv, out int hasVal);
                    if (hasVal != 0) meta.NoDataValue = ndv;
                }
            }
            catch { }

            return meta;
        }

        public static async Task<(bool Success, string Message)> ExportRasterLayerAsync(RasterExportRequest request)
        {
            return await Task.Run(() =>
            {
                GdalRasterService.Initialize();
                try
                {
                    if (string.IsNullOrWhiteSpace(request.SourcePath) || !File.Exists(request.SourcePath))
                        return (false, "Source raster file could not be found.");

                    string driverName = request.CreateVrt ? "VRT" : request.Format.GdalDriverName;
                    if (!request.CreateVrt && !request.Format.IsAvailable)
                        return (false, $"The GDAL driver '{request.Format.GdalDriverName}' is not available in this build.");

                    string? outDir = Path.GetDirectoryName(request.OutputPath);
                    if (!string.IsNullOrWhiteSpace(outDir) && !Directory.Exists(outDir))
                        Directory.CreateDirectory(outDir);

                    using var srcDs = Gdal.Open(request.SourcePath, Access.GA_ReadOnly);
                    if (srcDs == null)
                        return (false, "Failed to open source raster dataset with GDAL.");

                    bool needsReproject = !string.IsNullOrWhiteSpace(request.TargetCrs) &&
                                          !string.IsNullOrWhiteSpace(request.SourceCrs) &&
                                          !request.TargetCrs.Equals(request.SourceCrs, StringComparison.OrdinalIgnoreCase);

                    Dataset? outDs;
                    if (needsReproject && !request.CreateVrt)
                    {
                        var warpArgs = BuildWarpArgs(request, driverName);
                        outDs = Gdal.Warp(request.OutputPath, new[] { srcDs }, new GDALWarpAppOptions(warpArgs.ToArray()), null, null);
                    }
                    else
                    {
                        var transArgs = BuildTranslateArgs(request, driverName);
                        outDs = Gdal.wrapper_GDALTranslate(request.OutputPath, srcDs, new GDALTranslateOptions(transArgs.ToArray()), null, null);
                    }

                    if (outDs == null)
                        return (false, $"GDAL failed to export raster to '{request.OutputPath}'.");

                    using (outDs)
                    {
                        if (request.BuildPyramids && !request.CreateVrt && request.PyramidLevels.Count > 0)
                        {
                            BuildPyramids(outDs, request);
                        }
                        outDs.FlushCache();
                    }

                    return (true, $"Successfully exported to {Path.GetFileName(request.OutputPath)}");
                }
                catch (Exception ex)
                {
                    return (false, $"Raster export failed: {ex.Message}");
                }
            });
        }

        private static List<string> BuildTranslateArgs(RasterExportRequest request, string driverName)
        {
            var args = new List<string> { "-of", driverName };

            if (request.UseExtent)
            {
                args.Add("-projwin");
                args.Add(request.West.ToString(CultureInfo.InvariantCulture));
                args.Add(request.North.ToString(CultureInfo.InvariantCulture));
                args.Add(request.East.ToString(CultureInfo.InvariantCulture));
                args.Add(request.South.ToString(CultureInfo.InvariantCulture));
            }

            if (request.UsePixelSize && request.ResolutionX > 0 && request.ResolutionY > 0)
            {
                args.Add("-tr");
                args.Add(request.ResolutionX.ToString(CultureInfo.InvariantCulture));
                args.Add(request.ResolutionY.ToString(CultureInfo.InvariantCulture));
            }
            else if (!request.UsePixelSize && request.Columns > 0 && request.Rows > 0)
            {
                args.Add("-outsize");
                args.Add(request.Columns.ToString(CultureInfo.InvariantCulture));
                args.Add(request.Rows.ToString(CultureInfo.InvariantCulture));
            }

            if (request.UseNoData && request.NoDataRanges.Count > 0 && !string.IsNullOrWhiteSpace(request.NoDataRanges[0].From))
            {
                args.Add("-a_nodata");
                args.Add(request.NoDataRanges[0].From.Trim());
            }

            AddCreationOptions(args, request);
            return args;
        }

        private static List<string> BuildWarpArgs(RasterExportRequest request, string driverName)
        {
            var args = new List<string> { "-of", driverName, "-t_srs", request.TargetCrs };
            if (!string.IsNullOrWhiteSpace(request.SourceCrs) && !request.SourceCrs.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            {
                args.Add("-s_srs");
                args.Add(request.SourceCrs);
            }

            if (request.UseExtent)
            {
                args.Add("-te");
                args.Add(request.West.ToString(CultureInfo.InvariantCulture));
                args.Add(request.South.ToString(CultureInfo.InvariantCulture));
                args.Add(request.East.ToString(CultureInfo.InvariantCulture));
                args.Add(request.North.ToString(CultureInfo.InvariantCulture));
                args.Add("-te_srs");
                args.Add(request.SourceCrs);
            }

            if (request.UsePixelSize && request.ResolutionX > 0 && request.ResolutionY > 0)
            {
                args.Add("-tr");
                args.Add(request.ResolutionX.ToString(CultureInfo.InvariantCulture));
                args.Add(request.ResolutionY.ToString(CultureInfo.InvariantCulture));
            }
            else if (!request.UsePixelSize && request.Columns > 0 && request.Rows > 0)
            {
                args.Add("-ts");
                args.Add(request.Columns.ToString(CultureInfo.InvariantCulture));
                args.Add(request.Rows.ToString(CultureInfo.InvariantCulture));
            }

            if (request.UseNoData && request.NoDataRanges.Count > 0 && !string.IsNullOrWhiteSpace(request.NoDataRanges[0].From))
            {
                args.Add("-dstnodata");
                args.Add(request.NoDataRanges[0].From.Trim());
            }

            AddCreationOptions(args, request);
            return args;
        }

        private static void AddCreationOptions(List<string> args, RasterExportRequest request)
        {
            if (request.Format.SupportsLayerName && !string.IsNullOrWhiteSpace(request.LayerName))
            {
                args.Add("-co");
                args.Add($"RASTER_TABLE={request.LayerName.Trim()}");
            }

            if (request.UseCreateOptions)
            {
                foreach (var opt in request.CreateOptions)
                {
                    if (!string.IsNullOrWhiteSpace(opt.Name) && !string.IsNullOrWhiteSpace(opt.Value))
                    {
                        args.Add("-co");
                        args.Add($"{opt.Name.Trim()}={opt.Value.Trim()}");
                    }
                }
            }
        }

        private static void BuildPyramids(Dataset outDs, RasterExportRequest request)
        {
            string prevRrd = Gdal.GetConfigOption("USE_RRD", "NO");
            try
            {
                if (request.OverviewFormat.Contains(".aux", StringComparison.OrdinalIgnoreCase))
                    Gdal.SetConfigOption("USE_RRD", "YES");
                else
                    Gdal.SetConfigOption("USE_RRD", "NO");

                string resampling = request.OverviewResampling switch
                {
                    "Nearest neighbour" => "NEAREST",
                    "Gauss" => "GAUSS",
                    "Cubic" => "CUBIC",
                    "Cubic spline" => "CUBICSPLINE",
                    "Lanczos" => "LANCZOS",
                    "Mode" => "MODE",
                    _ => "AVERAGE"
                };

                outDs.BuildOverviews(resampling, request.PyramidLevels.ToArray(), null, null);
            }
            catch { }
            finally
            {
                Gdal.SetConfigOption("USE_RRD", prevRrd);
            }
        }
    }
}
