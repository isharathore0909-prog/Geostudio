using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace GeoStudio.UI.Dialogs.Vector
{
    internal static class VectorClassificationHelper
    {
        public static void ReadFeatures(string? geoJsonCachePath, string filePath, Action<JsonElement> onFeature, int max = int.MaxValue)
        {
            string? path = !string.IsNullOrEmpty(geoJsonCachePath) && File.Exists(geoJsonCachePath) ? geoJsonCachePath : filePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".geojson", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var fs = File.OpenRead(path);
                    using var doc = JsonDocument.Parse(fs);
                    if (doc.RootElement.TryGetProperty("features", out var feats) && feats.ValueKind == JsonValueKind.Array)
                    {
                        int n = 0;
                        foreach (var f in feats.EnumerateArray())
                        {
                            onFeature(f);
                            if (++n >= max) break;
                        }
                    }
                    return;
                }
                catch { }
            }

            // OGR fallback for Shapefile, GeoPackage, KML, etc. when GeoJSON cache is unavailable
            try
            {
                GeoStudio.Raster.GdalCacheManager.Initialize();
                using var ds = OSGeo.OGR.Ogr.Open(path, 0);
                if (ds == null || ds.GetLayerCount() == 0) return;
                using var layer = ds.GetLayerByIndex(0);
                var defn = layer.GetLayerDefn();
                int fieldCount = defn.GetFieldCount();
                int n = 0;
                OSGeo.OGR.Feature? feat;
                while ((feat = layer.GetNextFeature()) != null && n < max)
                {
                    using (feat)
                    {
                        var dict = new Dictionary<string, object?>(fieldCount);
                        for (int i = 0; i < fieldCount; i++)
                        {
                            using var fDefn = defn.GetFieldDefn(i);
                            string fname = fDefn.GetName();
                            if (!feat.IsFieldSetAndNotNull(i)) continue;
                            dict[fname] = fDefn.GetFieldType() switch
                            {
                                OSGeo.OGR.FieldType.OFTInteger or OSGeo.OGR.FieldType.OFTInteger64 => feat.GetFieldAsInteger64(i),
                                OSGeo.OGR.FieldType.OFTReal => feat.GetFieldAsDouble(i),
                                _ => feat.GetFieldAsString(i)
                            };
                        }
                        string json = JsonSerializer.Serialize(new { properties = dict });
                        using var doc = JsonDocument.Parse(json);
                        onFeature(doc.RootElement);
                        n++;
                    }
                }
            }
            catch { }
        }

        public static List<string> DiscoverAttributes(string? geoJsonCachePath, string filePath)
        {
            var fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ReadFeatures(geoJsonCachePath, filePath, f =>
            {
                if (f.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
                    foreach (var p in props.EnumerateObject()) fields.Add(p.Name);
            }, 100);
            return fields.ToList();
        }

        public static List<(double Lo, double Hi)> ComputeBreaks(List<double> sorted, double min, double max, int k, string method) => method switch
        {
            "quantile" => ComputeQuantileBreaks(sorted, min, max, k),
            "jenks" => ComputeJenksBreaks(sorted, min, max, k),
            "pretty" => ComputePrettyBreaks(min, max, k),
            _ => ComputeEqualIntervalBreaks(min, max, k)
        };

        private static List<(double Lo, double Hi)> ComputeEqualIntervalBreaks(double min, double max, int k)
        {
            var res = new List<(double, double)>(k);
            double step = (max - min) / k;
            for (int i = 0; i < k; i++)
                res.Add((min + i * step, i == k - 1 ? max : min + (i + 1) * step));
            return res;
        }

        private static List<(double Lo, double Hi)> ComputeQuantileBreaks(List<double> sorted, double min, double max, int k)
        {
            if (sorted.Count < k) return ComputeEqualIntervalBreaks(min, max, k);
            var res = new List<(double, double)>(k);
            double prev = min;
            for (int i = 1; i <= k; i++)
            {
                int idx = Math.Min(sorted.Count - 1, (int)Math.Round(i * (sorted.Count - 1) / (double)k));
                double next = i == k ? max : sorted[idx];
                if (next < prev) next = prev;
                res.Add((prev, next));
                prev = next;
            }
            return res;
        }

        private static List<(double Lo, double Hi)> ComputePrettyBreaks(double min, double max, int k)
        {
            double rawStep = (max - min) / k;
            double mag = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1e-9, rawStep))));
            double norm = rawStep / mag;
            double niceStep = (norm <= 1.5 ? 1 : norm <= 3 ? 2 : norm <= 7 ? 5 : 10) * mag;
            double start = Math.Floor(min / niceStep) * niceStep;
            var res = new List<(double, double)>();
            double cur = start;
            for (int i = 0; i < k + 2 && cur < max; i++)
            {
                double next = Math.Min(max, cur + niceStep);
                res.Add((i == 0 ? min : cur, next));
                cur += niceStep;
            }
            return res.Count > 0 ? res : ComputeEqualIntervalBreaks(min, max, k);
        }

        private static List<(double Lo, double Hi)> ComputeJenksBreaks(List<double> sorted, double min, double max, int k)
        {
            if (sorted.Count <= k) return ComputeEqualIntervalBreaks(min, max, k);
            var sample = sorted;
            if (sorted.Count > 400)
            {
                sample = new List<double>(400);
                for (int i = 0; i < 400; i++)
                    sample.Add(sorted[(int)(i * (sorted.Count - 1) / 399.0)]);
            }
            int n = sample.Count;
            var mat1 = new int[n + 1, k + 1];
            var mat2 = new double[n + 1, k + 1];

            for (int i = 1; i <= k; i++) { mat1[1, i] = 1; mat2[1, i] = 0; for (int j = 2; j <= n; j++) mat2[j, i] = double.PositiveInfinity; }

            for (int l = 2; l <= n; l++)
            {
                double s1 = 0, s2 = 0, w = 0;
                for (int m = 1; m <= l; m++)
                {
                    int i3 = l - m + 1;
                    double val = sample[i3 - 1];
                    s2 += val * val; s1 += val; w += 1;
                    double v = s2 - (s1 * s1) / w;
                    int i4 = i3 - 1;
                    if (i4 != 0)
                    {
                        for (int j = 2; j <= k; j++)
                        {
                            if (mat2[l, j] >= (v + mat2[i4, j - 1]))
                            {
                                mat1[l, j] = i3;
                                mat2[l, j] = v + mat2[i4, j - 1];
                            }
                        }
                    }
                }
                mat1[l, 1] = 1;
                mat2[l, 1] = s2 - (s1 * s1) / w;
            }

            var bounds = new double[k + 1];
            bounds[k] = max;
            bounds[0] = min;
            int kIdx = n;
            for (int j = k; j >= 2; j--)
            {
                int id = mat1[kIdx, j] - 1;
                bounds[j - 1] = sample[Math.Max(0, Math.Min(n - 1, id))];
                kIdx = Math.Max(1, mat1[kIdx, j] - 1);
            }

            var res = new List<(double, double)>(k);
            for (int i = 0; i < k; i++)
                res.Add((bounds[i], Math.Max(bounds[i], bounds[i + 1])));
            return res;
        }
    }
}
