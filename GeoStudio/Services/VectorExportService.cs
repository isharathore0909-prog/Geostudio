using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GeoStudio.Raster;
using OSGeo.GDAL;
using OSGeo.OGR;

namespace GeoStudio.Services
{
    public static class VectorExportService
    {
        public static List<VectorExportFormat> GetSupportedFormats() => VectorExportFormats.GetSupportedFormats();

        public static List<ExportFieldOption> ReadSourceFields(string? sourcePath, string? inlineGeoJson = null)
        {
            var result = new List<ExportFieldOption>();
            GdalRasterService.Initialize();

            string? tempFile = null;
            try
            {
                string pathToOpen = sourcePath ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(inlineGeoJson))
                {
                    tempFile = Path.Combine(Path.GetTempPath(), $"geostudio_inspect_{Guid.NewGuid():N}.geojson");
                    File.WriteAllText(tempFile, inlineGeoJson, Encoding.UTF8);
                    pathToOpen = tempFile;
                }

                if (string.IsNullOrWhiteSpace(pathToOpen) || (!File.Exists(pathToOpen) && !Directory.Exists(pathToOpen)))
                    return result;

                using var ds = Ogr.Open(pathToOpen, 0);
                if (ds == null || ds.GetLayerCount() == 0) return result;

                using var layer = ds.GetLayerByIndex(0);
                if (layer == null) return result;

                using var defn = layer.GetLayerDefn();
                int count = defn.GetFieldCount();
                for (int i = 0; i < count; i++)
                {
                    using var fDefn = defn.GetFieldDefn(i);
                    string name = fDefn.GetName();
                    result.Add(new ExportFieldOption
                    {
                        IsSelected = true,
                        SourceName = name,
                        ExportName = name,
                        FieldType = fDefn.GetFieldTypeName(fDefn.GetFieldType())
                    });
                }
            }
            catch { }
            finally
            {
                if (tempFile != null && File.Exists(tempFile))
                {
                    try { File.Delete(tempFile); } catch { }
                }
            }

            return result;
        }

        public static async Task<(bool Success, string Message)> ExportVectorLayerAsync(VectorExportRequest request)
        {
            return await Task.Run(() =>
            {
                GdalRasterService.Initialize();

                string? tempInputPath = null;
                try
                {
                    string inputPath = request.SourcePath;
                    if (!string.IsNullOrWhiteSpace(request.InlineGeoJson))
                    {
                        tempInputPath = Path.Combine(Path.GetTempPath(), $"geostudio_export_src_{Guid.NewGuid():N}.geojson");
                        File.WriteAllText(tempInputPath, request.InlineGeoJson, Encoding.UTF8);
                        inputPath = tempInputPath;
                    }

                    if (string.IsNullOrWhiteSpace(inputPath) || (!File.Exists(inputPath) && !Directory.Exists(inputPath)))
                        return (false, "Source vector dataset could not be found.");

                    if (!request.Format.IsAvailable)
                        return (false, $"The GDAL/OGR driver '{request.Format.OgrDriverName}' is not available in this build.");

                    string? outDir = Path.GetDirectoryName(request.OutputPath);
                    if (!string.IsNullOrWhiteSpace(outDir) && !Directory.Exists(outDir))
                        Directory.CreateDirectory(outDir);

                    if (File.Exists(request.OutputPath) && !request.Format.OgrDriverName.Equals("GPKG", StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(request.OutputPath); } catch { }
                    }

                    using var srcDs = Gdal.OpenEx(inputPath, 4, null, null, null);
                    if (srcDs == null)
                        return (false, "Failed to open source vector dataset with GDAL/OGR.");

                    var (srcLayerName, srcHasSrs) = InspectSourceLayer(inputPath);
                    var args = BuildTranslateArgs(request, srcLayerName, srcHasSrs);

                    var translateOpts = new GDALVectorTranslateOptions(args.ToArray());
                    using var outDs = Gdal.wrapper_GDALVectorTranslateDestName(request.OutputPath, srcDs, translateOpts, null, null);
                    if (outDs == null)
                        return (false, $"GDAL/OGR failed to export layer to '{request.OutputPath}'.");

                    outDs.FlushCache();
                    return (true, $"Successfully exported to {Path.GetFileName(request.OutputPath)}");
                }
                catch (Exception ex)
                {
                    return (false, $"Export failed: {ex.Message}");
                }
                finally
                {
                    if (tempInputPath != null && File.Exists(tempInputPath))
                    {
                        try { File.Delete(tempInputPath); } catch { }
                    }
                }
            });
        }

        private static (string LayerName, bool HasSrs) InspectSourceLayer(string inputPath)
        {
            string srcLayerName = Path.GetFileNameWithoutExtension(inputPath);
            bool srcHasSrs = false;
            using var ogrDs = Ogr.Open(inputPath, 0);
            if (ogrDs != null && ogrDs.GetLayerCount() > 0)
            {
                using var srcLayer = ogrDs.GetLayerByIndex(0);
                if (srcLayer != null)
                {
                    srcLayerName = srcLayer.GetName() ?? srcLayerName;
                    using var sr = srcLayer.GetSpatialRef();
                    srcHasSrs = sr != null;
                }
            }
            return (srcLayerName, srcHasSrs);
        }

        private static List<string> BuildTranslateArgs(VectorExportRequest request, string srcLayerName, bool srcHasSrs)
        {
            var args = new List<string> { "-f", request.Format.OgrDriverName };

            if (!string.IsNullOrWhiteSpace(request.LayerName))
            {
                args.Add("-nln");
                args.Add(request.LayerName.Trim());
            }

            if (!string.IsNullOrWhiteSpace(request.TargetCrs) && !request.TargetCrs.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            {
                bool hasValidSourceCrs = !string.IsNullOrWhiteSpace(request.SourceCrs) && !request.SourceCrs.Equals("Unknown", StringComparison.OrdinalIgnoreCase);
                if (!srcHasSrs && hasValidSourceCrs)
                {
                    args.Add("-s_srs");
                    args.Add(request.SourceCrs!);
                }

                args.Add(srcHasSrs || hasValidSourceCrs ? "-t_srs" : "-a_srs");
                args.Add(request.TargetCrs);
            }

            string geomArg = MapGeometryTypeArg(request.GeometryType);
            if (!string.IsNullOrEmpty(geomArg))
            {
                args.Add("-nlt");
                args.Add(geomArg);
            }
            else if (request.ForceMultiType)
            {
                args.Add("-nlt");
                args.Add("PROMOTE_TO_MULTI");
            }

            if (request.IncludeZDimension)
            {
                args.Add("-dim");
                args.Add("XYZ");
            }

            if (request.UseExtent)
            {
                args.Add("-spat");
                args.Add(request.ExtentWest.ToString(CultureInfo.InvariantCulture));
                args.Add(request.ExtentSouth.ToString(CultureInfo.InvariantCulture));
                args.Add(request.ExtentEast.ToString(CultureInfo.InvariantCulture));
                args.Add(request.ExtentNorth.ToString(CultureInfo.InvariantCulture));
                args.Add("-spat_srs");
                args.Add("EPSG:4326");
            }

            AddFieldSelectionArgs(args, request.Fields, srcLayerName);

            foreach (var dsco in request.Format.ForcedDatasourceOptions)
            {
                args.Add("-dsco");
                args.Add($"{dsco.Key}={dsco.Value}");
            }
            AddCustomOptions(args, "-dsco", request.CustomDatasourceOptions);

            foreach (var lco in request.Format.ForcedLayerOptions)
            {
                args.Add("-lco");
                args.Add($"{lco.Key}={lco.Value}");
            }

            if (request.Format.OgrDriverName.Equals("ESRI Shapefile", StringComparison.OrdinalIgnoreCase) &&
                !request.LayerOptions.ContainsKey("ENCODING") &&
                !string.IsNullOrWhiteSpace(request.Encoding))
            {
                args.Add("-lco");
                args.Add($"ENCODING={request.Encoding}");
            }

            foreach (var kv in request.LayerOptions)
            {
                if (!string.IsNullOrWhiteSpace(kv.Value))
                {
                    args.Add("-lco");
                    args.Add($"{kv.Key}={kv.Value.Trim()}");
                }
            }
            AddCustomOptions(args, "-lco", request.CustomLayerOptions);

            if (request.Format.OgrDriverName.Equals("GPKG", StringComparison.OrdinalIgnoreCase) && File.Exists(request.OutputPath))
            {
                args.Add("-update");
                args.Add("-overwrite");
            }

            args.Add("-skipfailures");
            return args;
        }

        private static void AddFieldSelectionArgs(List<string> args, List<ExportFieldOption> fields, string srcLayerName)
        {
            if (fields.Count == 0) return;

            var selected = fields.Where(f => f.IsSelected).ToList();
            bool anyDeselected = selected.Count < fields.Count;
            bool anyRenamed = selected.Any(f => !string.Equals(f.SourceName, f.ExportName, StringComparison.Ordinal));

            if (selected.Count == 0)
            {
                args.Add("-select");
                args.Add("");
            }
            else if (anyRenamed)
            {
                var cols = selected.Select(f =>
                {
                    string src = QuoteOgrIdentifier(f.SourceName);
                    string exp = string.IsNullOrWhiteSpace(f.ExportName) ? f.SourceName : f.ExportName.Trim();
                    return string.Equals(f.SourceName, exp, StringComparison.Ordinal) ? src : $"{src} AS {QuoteOgrIdentifier(exp)}";
                });
                args.Add("-sql");
                args.Add($"SELECT {string.Join(", ", cols)} FROM {QuoteOgrIdentifier(srcLayerName)}");
                args.Add("-dialect");
                args.Add("OGRSQL");
            }
            else if (anyDeselected)
            {
                args.Add("-select");
                args.Add(string.Join(",", selected.Select(f => f.SourceName)));
            }
        }

        private static string MapGeometryTypeArg(string uiType) => uiType switch
        {
            "Point" => "POINT",
            "LineString" => "LINESTRING",
            "Polygon" => "POLYGON",
            "MultiPoint" => "MULTIPOINT",
            "MultiLineString" => "MULTILINESTRING",
            "MultiPolygon" => "MULTIPOLYGON",
            "GeometryCollection" => "GEOMETRYCOLLECTION",
            "No geometry" => "NONE",
            _ => string.Empty
        };

        private static string QuoteOgrIdentifier(string ident) => $"\"{ident.Replace("\"", "\"\"")}\"";

        private static void AddCustomOptions(List<string> args, string flag, string rawOptions)
        {
            if (string.IsNullOrWhiteSpace(rawOptions)) return;
            foreach (var part in rawOptions.Split(new[] { ' ', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.Contains('='))
                {
                    args.Add(flag);
                    args.Add(part.Trim());
                }
            }
        }
    }
}
