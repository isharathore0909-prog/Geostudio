using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeoStudio.Models;
using OSGeo.GDAL;

namespace GeoStudio.Raster.Services
{
    public class RasterClassItem
    {
        public int Value { get; set; }
        public string Label { get; set; } = string.Empty;
        public string ColorHex { get; set; } = "#000000";
        public byte R { get; set; }
        public byte G { get; set; }
        public byte B { get; set; }
        public byte A { get; set; } = 255;
        public bool IsVisible { get; set; } = true;
    }

    public static class RasterSymbologyService
    {
        public static readonly Dictionary<string, uint[]> LayerCustomLuts = new(StringComparer.OrdinalIgnoreCase);
        public static readonly ConcurrentDictionary<string, Dictionary<int, uint>> LayerCustomIntLuts = new(StringComparer.OrdinalIgnoreCase);
        public static readonly ConcurrentDictionary<string, RasterSymbologyConfig> LayerRenderOptions = new(StringComparer.OrdinalIgnoreCase);

        public static readonly Dictionary<string, (byte R, byte G, byte B)[]> PredefinedRamps = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Blues"] = new[] { ((byte)247, (byte)251, (byte)255), ((byte)107, (byte)174, (byte)214), ((byte)8, (byte)48, (byte)107) },
            ["Cividis"] = new[] { ((byte)0, (byte)32, (byte)77), ((byte)124, (byte)123, (byte)120), ((byte)255, (byte)234, (byte)70) },
            ["Greens"] = new[] { ((byte)247, (byte)252, (byte)245), ((byte)116, (byte)196, (byte)118), ((byte)0, (byte)68, (byte)27) },
            ["Greys"] = new[] { ((byte)255, (byte)255, (byte)255), ((byte)128, (byte)128, (byte)128), ((byte)0, (byte)0, (byte)0) },
            ["Magma"] = new[] { ((byte)0, (byte)0, (byte)4), ((byte)182, (byte)54, (byte)121), ((byte)251, (byte)136, (byte)97), ((byte)252, (byte)253, (byte)191) },
            ["Mako"] = new[] { ((byte)11, (byte)4, (byte)5), ((byte)59, (byte)154, (byte)178), ((byte)222, (byte)245, (byte)229) },
            ["RdGy"] = new[] { ((byte)178, (byte)24, (byte)43), ((byte)255, (byte)255, (byte)255), ((byte)77, (byte)77, (byte)77) },
            ["Reds"] = new[] { ((byte)255, (byte)245, (byte)240), ((byte)251, (byte)106, (byte)74), ((byte)103, (byte)0, (byte)13) },
            ["Rocket"] = new[] { ((byte)3, (byte)5, (byte)26), ((byte)230, (byte)81, (byte)100), ((byte)250, (byte)235, (byte)221) },
            ["Spectral"] = new[] { ((byte)158, (byte)1, (byte)66), ((byte)244, (byte)109, (byte)67), ((byte)254, (byte)224, (byte)139), ((byte)102, (byte)194, (byte)165), ((byte)94, (byte)79, (byte)162) },
            ["Turbo"] = new[] { ((byte)48, (byte)18, (byte)59), ((byte)40, (byte)187, (byte)236), ((byte)162, (byte)252, (byte)60), ((byte)251, (byte)128, (byte)34), ((byte)122, (byte)4, (byte)3) },
            ["Viridis"] = new[] { ((byte)68, (byte)1, (byte)84), ((byte)49, (byte)104, (byte)142), ((byte)53, (byte)183, (byte)121), ((byte)253, (byte)231, (byte)37) },
            ["Inferno"] = new[] { ((byte)0, (byte)0, (byte)4), ((byte)120, (byte)28, (byte)109), ((byte)237, (byte)105, (byte)37), ((byte)252, (byte)255, (byte)164) },
            ["Terrain"] = new[] { ((byte)0, (byte)100, (byte)40), ((byte)120, (byte)180, (byte)70), ((byte)230, (byte)210, (byte)130), ((byte)150, (byte)105, (byte)65), ((byte)245, (byte)245, (byte)250) },
            ["GLOBAL_MAPPER_ATLAS"] = new[] { ((byte)0, (byte)97, (byte)71), ((byte)114, (byte)178, (byte)80), ((byte)245, (byte)230, (byte)130), ((byte)204, (byte)120, (byte)60), ((byte)140, (byte)80, (byte)55), ((byte)250, (byte)250, (byte)255) }
        };

        public static (byte R, byte G, byte B) InterpolateRamp(string rampName, double t, bool invert = false)
        {
            if (!PredefinedRamps.TryGetValue(rampName ?? "Viridis", out var stops) || stops == null || stops.Length < 2)
                stops = PredefinedRamps["Viridis"];

            t = Math.Clamp(t, 0.0, 1.0);
            if (invert) t = 1.0 - t;

            double scaled = t * (stops.Length - 1);
            int idx = (int)Math.Floor(scaled);
            int nextIdx = Math.Min(idx + 1, stops.Length - 1);
            double frac = scaled - idx;

            byte r = (byte)(stops[idx].R + frac * (stops[nextIdx].R - stops[idx].R));
            byte g = (byte)(stops[idx].G + frac * (stops[nextIdx].G - stops[idx].G));
            byte b = (byte)(stops[idx].B + frac * (stops[nextIdx].B - stops[idx].B));
            return (r, g, b);
        }

        public static void ApplyRasterSymbologyConfig(string filePath, RasterSymbologyConfig config)
        {
            if (string.IsNullOrWhiteSpace(filePath) || config == null) return;
            LayerRenderOptions[filePath] = config.Clone();

            if (string.Equals(config.RenderType, "paletted", StringComparison.OrdinalIgnoreCase) && config.Classes.Count > 0)
            {
                uint[] customLut = new uint[256];
                var intLut = new Dictionary<int, uint>();
                foreach (var item in config.Classes)
                {
                    uint argb = (item.IsVisible && item.Value != 0)
                        ? (uint)(item.B | (item.G << 8) | (item.R << 16) | (item.A << 24))
                        : 0;
                    intLut[item.Value] = argb;
                    if (item.Value >= 0 && item.Value < 256)
                        customLut[item.Value] = argb;
                }
                LayerCustomLuts[filePath] = customLut;
                LayerCustomIntLuts[filePath] = intLut;
            }
            else
            {
                LayerCustomLuts.Remove(filePath);
                LayerCustomIntLuts.TryRemove(filePath, out _);
            }
        }

        public static (double min, double max) ComputeBandStats(string filePath, int bandIndex, string stretchType = "minmax")
        {
            try
            {
                if (!File.Exists(filePath)) return (0, 255);
                GdalCacheManager.Initialize();
                using var ds = Gdal.Open(filePath, Access.GA_ReadOnly);
                if (ds == null || bandIndex < 1 || bandIndex > ds.RasterCount) return (0, 255);

                var band = ds.GetRasterBand(bandIndex);
                band.GetNoDataValue(out double noDataVal, out int hasNoData);

                int w = ds.RasterXSize;
                int h = ds.RasterYSize;
                int sampleW = Math.Min(512, w);
                int sampleH = Math.Min(512, h);

                float[] buf = new float[sampleW * sampleH];
                int ovrCount = band.GetOverviewCount();
                if (ovrCount > 0)
                {
                    int bestIdx = 0;
                    for (int o = 0; o < ovrCount; o++)
                    {
                        var ovr = band.GetOverview(o);
                        if (ovr != null && ovr.XSize >= sampleW) bestIdx = o;
                    }
                    var ovrBand = band.GetOverview(bestIdx);
                    ovrBand.ReadRaster(0, 0, ovrBand.XSize, ovrBand.YSize, buf, sampleW, sampleH, 0, 0);
                }
                else
                {
                    band.ReadRaster(0, 0, w, h, buf, sampleW, sampleH, 0, 0);
                }

                var valid = new List<double>(buf.Length);
                for (int i = 0; i < buf.Length; i++)
                {
                    float v = buf[i];
                    if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                    if (hasNoData != 0 && Math.Abs(v - noDataVal) < 1e-5) continue;
                    valid.Add(v);
                }

                if (valid.Count == 0) return (0, 255);
                valid.Sort();

                if (string.Equals(stretchType, "percent_clip", StringComparison.OrdinalIgnoreCase))
                {
                    int loIdx = (int)Math.Floor(valid.Count * 0.02);
                    int hiIdx = Math.Min(valid.Count - 1, (int)Math.Ceiling(valid.Count * 0.98));
                    double lo = valid[loIdx];
                    double hi = valid[hiIdx];
                    return hi > lo ? (lo, hi) : (valid[0], valid[^1]);
                }

                if (string.Equals(stretchType, "stddev", StringComparison.OrdinalIgnoreCase))
                {
                    double mean = valid.Average();
                    double sumSq = 0;
                    foreach (var v in valid) sumSq += (v - mean) * (v - mean);
                    double std = Math.Sqrt(sumSq / valid.Count);
                    double lo = Math.Max(valid[0], mean - 2.0 * std);
                    double hi = Math.Min(valid[^1], mean + 2.0 * std);
                    return hi > lo ? (lo, hi) : (valid[0], valid[^1]);
                }

                return (valid[0], valid[^1]);
            }
            catch
            {
                return (0, 255);
            }
        }

        public static readonly Dictionary<int, (string Name, string Hex)> Lulc22Taxonomy = new()
        {
            { 0,   ("Outside AOI", "#00000000") },
            { 10,  ("Tree Cover", "#228B22") },
            { 11,  ("Dense Forest", "#006400") },
            { 12,  ("Sparse Forest / Plantation", "#90EE90") },
            { 13,  ("Degraded Forest", "#808000") },
            { 20,  ("Shrubland", "#BDB76B") },
            { 30,  ("Grassland", "#ADFF2F") },
            { 40,  ("Cropland", "#FFA500") },
            { 41,  ("Irrigated Cropland", "#FFD700") },
            { 42,  ("Fallow / Rainfed Cropland", "#D2B48C") },
            { 50,  ("Built-up / Urban", "#FF4500") },
            { 60,  ("Bare / Sparse Veg", "#C0C0C0") },
            { 61,  ("Rocky / Barren", "#696969") },
            { 62,  ("Sandy / Alluvial", "#F5DEB3") },
            { 70,  ("Snow / Ice", "#FFFFFF") },
            { 80,  ("Water", "#0040FF") },
            { 81,  ("Permanent Water", "#0000CD") },
            { 82,  ("Seasonal Water", "#4682B4") },
            { 90,  ("Wetland", "#00CED1") },
            { 91,  ("Flooded Vegetation", "#008080") },
            { 92,  ("Mudflat / Bare Wetland", "#A0522D") },
            { 95,  ("Mangroves", "#006666") },
            { 100, ("Moss / Lichen", "#98FF98") }
        };

        public static List<RasterClassItem> GetLulc22Preset()
        {
            var list = new List<RasterClassItem>();
            foreach (var kvp in Lulc22Taxonomy)
            {
                var (r, g, b, a) = ParseHexToRgba(kvp.Value.Hex);
                list.Add(new RasterClassItem
                {
                    Value = kvp.Key,
                    Label = kvp.Value.Name,
                    ColorHex = kvp.Value.Hex,
                    R = r, G = g, B = b, A = a,
                    IsVisible = kvp.Key != 0
                });
            }
            return list;
        }

        public static List<RasterClassItem> GetDynamicWorldPreset()
        {
            var dw = new (int Val, string Name, string Hex)[]
            {
                (0, "Water", "#419BDF"),
                (1, "Trees", "#397D49"),
                (2, "Grass", "#88B053"),
                (3, "Flooded Vegetation", "#7A87C6"),
                (4, "Crops", "#E49635"),
                (5, "Shrub & Scrub", "#DFC35A"),
                (6, "Built Area", "#C4281B"),
                (7, "Bare Ground", "#A59B8F"),
                (8, "Snow & Ice", "#B39FE1")
            };

            return dw.Select(d =>
            {
                var (r, g, b, a) = ParseHexToRgba(d.Hex);
                return new RasterClassItem { Value = d.Val, Label = d.Name, ColorHex = d.Hex, R = r, G = g, B = b, A = a };
            }).ToList();
        }

        public static (byte R, byte G, byte B, byte A) ParseHexToRgba(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return (0, 0, 0, 255);
            string h = hex.Trim().TrimStart('#');
            if (h.Length == 8)
            {
                byte a = byte.Parse(h.Substring(0, 2), NumberStyles.HexNumber);
                byte r = byte.Parse(h.Substring(2, 2), NumberStyles.HexNumber);
                byte g = byte.Parse(h.Substring(4, 2), NumberStyles.HexNumber);
                byte b = byte.Parse(h.Substring(6, 2), NumberStyles.HexNumber);
                return (r, g, b, a);
            }
            if (h.Length == 6)
            {
                byte r = byte.Parse(h.Substring(0, 2), NumberStyles.HexNumber);
                byte g = byte.Parse(h.Substring(2, 2), NumberStyles.HexNumber);
                byte b = byte.Parse(h.Substring(4, 2), NumberStyles.HexNumber);
                return (r, g, b, 255);
            }
            return (0, 0, 0, 255);
        }

        private static HashSet<int>? ScanPresentValues(Band b1, int rasterXSize, int rasterYSize)
        {
            try
            {
                b1.GetNoDataValue(out double noDataVal, out int hasNoData);
                int sampleW = Math.Min(256, rasterXSize);
                int sampleH = Math.Min(256, rasterYSize);
                int[] buf = new int[sampleW * sampleH];
                int ovrCount = b1.GetOverviewCount();
                if (ovrCount > 0)
                {
                    int bestIdx = 0;
                    for (int o = 0; o < ovrCount; o++)
                    {
                        var ovr = b1.GetOverview(o);
                        if (ovr != null && ovr.XSize >= sampleW) bestIdx = o;
                    }
                    var ovrBand = b1.GetOverview(bestIdx);
                    ovrBand.ReadRaster(0, 0, ovrBand.XSize, ovrBand.YSize, buf, sampleW, sampleH, 0, 0);
                }
                else
                {
                    b1.ReadRaster(0, 0, rasterXSize, rasterYSize, buf, sampleW, sampleH, 0, 0);
                }
                var set = new HashSet<int>();
                foreach (int v in buf)
                {
                    if (hasNoData != 0 && Math.Abs(v - noDataVal) < 1e-5) continue;
                    set.Add(v);
                }
                return set;
            }
            catch
            {
                return null;
            }
        }

        public static List<RasterClassItem> ExtractOrScanClasses(string filePath)
        {
            var classes = new List<RasterClassItem>();
            if (!File.Exists(filePath)) return classes;

            GdalCacheManager.Initialize();
            using var ds = Gdal.Open(filePath, Access.GA_ReadOnly);
            if (ds == null || ds.RasterCount < 1) return classes;

            var b1 = ds.GetRasterBand(1);
            ColorTable? ct = null;
            try { ct = b1.GetRasterColorTable(); } catch { }

            HashSet<int>? presentVals = ScanPresentValues(b1, ds.RasterXSize, ds.RasterYSize);

            if (ct != null && ct.GetCount() > 0)
            {
                int cnt = ct.GetCount();
                for (int i = 0; i < cnt; i++)
                {
                    if (presentVals != null && presentVals.Count > 0 && !presentVals.Contains(i))
                        continue;

                    ColorEntry entry = ct.GetColorEntry(i);
                    byte r = (byte)Math.Clamp((int)entry.c1, 0, 255);
                    byte g = (byte)Math.Clamp((int)entry.c2, 0, 255);
                    byte b = (byte)Math.Clamp((int)entry.c3, 0, 255);
                    byte a = (byte)Math.Clamp((int)entry.c4, 0, 255);

                    if (i == 0) a = 0;

                    string label = Lulc22Taxonomy.TryGetValue(i, out var tax) ? tax.Name : $"Class {i}";
                    string hex = a == 0 ? "#00000000" : $"#{r:X2}{g:X2}{b:X2}";

                    classes.Add(new RasterClassItem
                    {
                        Value = i,
                        Label = label,
                        ColorHex = hex,
                        R = r, G = g, B = b, A = a,
                        IsVisible = a != 0
                    });
                }
                if (classes.Count > 0) return classes;
            }

            bool isLulcFile = filePath.Contains("LULC", StringComparison.OrdinalIgnoreCase) ||
                              filePath.Contains("LandCover", StringComparison.OrdinalIgnoreCase) ||
                              filePath.Contains("Classification", StringComparison.OrdinalIgnoreCase);

            var uniqueVals = (presentVals ?? new HashSet<int>()).OrderBy(v => v).Take(256).ToList();
            bool isLulcMatched = isLulcFile || uniqueVals.Any(v => v is 10 or 11 or 12 or 13 or 20 or 30 or 40 or 41 or 42 or 50 or 60 or 61 or 62 or 80 or 81 or 82 or 90 or 91 or 92 or 95 or 100);

            foreach (var val in uniqueVals)
            {
                if (val == 0)
                {
                    classes.Add(new RasterClassItem { Value = 0, Label = "Outside AOI / NoData", ColorHex = "#00000000", R = 0, G = 0, B = 0, A = 0, IsVisible = false });
                    continue;
                }

                if (isLulcMatched && Lulc22Taxonomy.TryGetValue(val, out var tax))
                {
                    var (r, g, b, a) = ParseHexToRgba(tax.Hex);
                    classes.Add(new RasterClassItem { Value = val, Label = tax.Name, ColorHex = tax.Hex, R = r, G = g, B = b, A = a });
                }
                else if (!isLulcFile)
                {
                    double hue = (Math.Abs(val) * 137.508) % 360.0;
                    var (r, g, b) = HslToRgb(hue / 360.0, 0.75, 0.50);
                    string hex = $"#{r:X2}{g:X2}{b:X2}";
                    classes.Add(new RasterClassItem { Value = val, Label = $"Class {val}", ColorHex = hex, R = r, G = g, B = b, A = 255 });
                }
            }

            if (isLulcFile && !classes.Any(c => c.Value != 0 && c.A > 0))
            {
                return GetLulc22Preset();
            }

            return classes;
        }

        public static (byte R, byte G, byte B) HslToRgb(double h, double s, double l)
        {
            double r, g, b;
            if (s == 0) r = g = b = l;
            else
            {
                double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
                double p = 2 * l - q;
                r = HueToRgb(p, q, h + 1.0 / 3);
                g = HueToRgb(p, q, h);
                b = HueToRgb(p, q, h - 1.0 / 3);
            }
            return ((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 1.0 / 2) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }
    }
}
