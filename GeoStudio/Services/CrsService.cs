using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GeoStudio.Raster;
using OSGeo.OSR;

namespace GeoStudio.Services
{
    public sealed class CrsCatalogEntry
    {
        public string Authority { get; set; } = "EPSG";
        public string Code { get; set; } = string.Empty;
        public string AuthorityId => string.IsNullOrEmpty(Authority) ? Code : $"{Authority}:{Code}";
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = "Projected Coordinate Systems";
        public string GroupName { get; set; } = "Other";
        public bool IsDeprecated { get; set; }
        public string AreaName { get; set; } = string.Empty;
        public double WestLon { get; set; } = -180;
        public double SouthLat { get; set; } = -90;
        public double EastLon { get; set; } = 180;
        public double NorthLat { get; set; } = 90;
        public bool HasBounds { get; set; }
        public string DisplayLabel => string.IsNullOrWhiteSpace(Name) ? AuthorityId : $"{AuthorityId} - {Name}";
    }

    public sealed class CrsDetailsInfo
    {
        public string AuthorityId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Units { get; set; } = string.Empty;
        public string TypeLabel { get; set; } = string.Empty;
        public string Datum { get; set; } = string.Empty;
        public string Method { get; set; } = string.Empty;
        public string AreaOfUse { get; set; } = string.Empty;
        public string Proj4 { get; set; } = string.Empty;
        public string Wkt { get; set; } = string.Empty;
        public double WestLon { get; set; } = -180;
        public double SouthLat { get; set; } = -90;
        public double EastLon { get; set; } = 180;
        public double NorthLat { get; set; } = 90;
        public bool HasBounds { get; set; }
    }

    public static class CrsService
    {
        private const int MaxRecentCrs = 12;
        private static List<CrsCatalogEntry>? _cachedCatalog;
        private static readonly object _catalogLock = new();

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private static string RecentCrsFilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GeoStudio",
            "recent_crs.json");

        public static IReadOnlyList<CrsCatalogEntry> GetPredefinedCrsList()
        {
            lock (_catalogLock)
            {
                if (_cachedCatalog != null) return _cachedCatalog;

                var list = new List<CrsCatalogEntry>();
                try
                {
                    GdalCacheManager.Initialize();
                    foreach (string auth in new[] { "EPSG", "ESRI", "IGNF", "IAU_2015" })
                    {
                        try
                        {
                            using var infos = Osr.GetCRSInfoListFromDatabase(auth, out int count);
                            if (infos == null) continue;

                            for (int i = 0; i < count; i++)
                            {
                                var info = infos[i];
                                if (info == null || string.IsNullOrWhiteSpace(info.code)) continue;
                                string name = info.name ?? string.Empty;
                                string typeStr = info.type.ToString();
                                string category = ClassifyCategory(typeStr, name);
                                string groupName = ClassifyGroup(typeStr, name);
                                bool hasBounds = !double.IsNaN(info.west_lon_degree) &&
                                                 !double.IsNaN(info.south_lat_degree) &&
                                                 !double.IsNaN(info.east_lon_degree) &&
                                                 !double.IsNaN(info.north_lat_degree) &&
                                                 info.east_lon_degree > info.west_lon_degree &&
                                                 info.north_lat_degree > info.south_lat_degree;

                                list.Add(new CrsCatalogEntry
                                {
                                    Authority = info.auth_name ?? auth,
                                    Code = info.code,
                                    Name = name,
                                    Category = category,
                                    GroupName = groupName,
                                    IsDeprecated = info.deprecated,
                                    AreaName = info.area_name ?? string.Empty,
                                    WestLon = hasBounds ? info.west_lon_degree : -180,
                                    SouthLat = hasBounds ? info.south_lat_degree : -90,
                                    EastLon = hasBounds ? info.east_lon_degree : 180,
                                    NorthLat = hasBounds ? info.north_lat_degree : 90,
                                    HasBounds = hasBounds
                                });
                            }
                        }
                        catch
                        {
                            // Continue if an authority is unavailable
                        }
                    }
                }
                catch
                {
                    // Fallback below if GDAL/PROJ database cannot be queried
                }

                if (list.Count == 0)
                {
                    list.AddRange(BuildFallbackCatalog());
                }
                else
                {
                    // Put common CRSs at top of their groups or sort nicely by Name
                    list.Sort((a, b) =>
                    {
                        int cmp = string.Compare(a.GroupName, b.GroupName, StringComparison.OrdinalIgnoreCase);
                        if (cmp != 0) return cmp;
                        return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                    });
                }

                _cachedCatalog = list;
                return _cachedCatalog;
            }
        }

        public static CrsCatalogEntry? FindByAuthorityId(string? authorityId)
        {
            if (string.IsNullOrWhiteSpace(authorityId)) return null;
            string normalized = NormalizeAuthorityId(authorityId);
            var catalog = GetPredefinedCrsList();
            return catalog.FirstOrDefault(c => string.Equals(c.AuthorityId, normalized, StringComparison.OrdinalIgnoreCase));
        }

        public static string NormalizeAuthorityId(string crs)
        {
            if (string.IsNullOrWhiteSpace(crs)) return "EPSG:4326";
            string trimmed = crs.Trim();
            int dashIdx = trimmed.IndexOf(" - ", StringComparison.Ordinal);
            if (dashIdx > 0) trimmed = trimmed[..dashIdx].Trim();
            if (int.TryParse(trimmed, out int numericCode))
                return $"EPSG:{numericCode}";
            return trimmed.ToUpperInvariant();
        }

        public static string ResolveCrsName(string? authorityId)
        {
            if (string.IsNullOrWhiteSpace(authorityId)) return string.Empty;
            string norm = NormalizeAuthorityId(authorityId);
            var entry = FindByAuthorityId(norm);
            if (entry != null && !string.IsNullOrWhiteSpace(entry.Name))
                return entry.Name;

            try
            {
                GdalCacheManager.Initialize();
                using var srs = new SpatialReference("");
                if (srs.SetFromUserInput(norm) == 0)
                {
                    return srs.GetName() ?? string.Empty;
                }
            }
            catch { }
            return string.Empty;
        }

        public static CrsDetailsInfo GetCrsDetails(CrsCatalogEntry entry)
        {
            var details = new CrsDetailsInfo
            {
                AuthorityId = entry.AuthorityId,
                Name = entry.Name,
                AreaOfUse = entry.AreaName,
                WestLon = entry.WestLon,
                SouthLat = entry.SouthLat,
                EastLon = entry.EastLon,
                NorthLat = entry.NorthLat,
                HasBounds = entry.HasBounds
            };

            try
            {
                GdalCacheManager.Initialize();
                using var srs = new SpatialReference("");
                if (srs.SetFromUserInput(entry.AuthorityId) == 0)
                {
                    if (string.IsNullOrWhiteSpace(details.Name))
                        details.Name = srs.GetName() ?? entry.AuthorityId;

                    bool isGeo = srs.IsGeographic() != 0;
                    bool isProj = srs.IsProjected() != 0;
                    details.TypeLabel = isGeo ? "Geographic (2D)" : (isProj ? "Projected" : entry.Category);
                    details.Units = isGeo
                        ? (srs.GetAngularUnitsName() ?? "degree")
                        : (srs.GetLinearUnitsName() ?? "metre");
                    details.Datum = srs.GetAttrValue("DATUM", 0) ?? string.Empty;
                    details.Method = srs.GetAttrValue("PROJECTION", 0)?.Replace('_', ' ') ?? (isGeo ? "Geographic" : string.Empty);

                    srs.ExportToPrettyWkt(out string prettyWkt, 0);
                    details.Wkt = prettyWkt ?? string.Empty;

                    try
                    {
                        srs.ExportToProj4(out string proj4);
                        details.Proj4 = proj4 ?? string.Empty;
                    }
                    catch { }
                }
            }
            catch { }

            return details;
        }

        public static List<CrsCatalogEntry> GetRecentCrsList()
        {
            try
            {
                if (File.Exists(RecentCrsFilePath))
                {
                    string json = File.ReadAllText(RecentCrsFilePath);
                    var items = JsonSerializer.Deserialize<List<CrsCatalogEntry>>(json, JsonOptions);
                    if (items != null && items.Count > 0)
                        return items;
                }
            }
            catch { }

            return new List<CrsCatalogEntry>
            {
                new() { Authority = "EPSG", Code = "4326", Name = "WGS 84", Category = "Geographic Coordinate Systems", GroupName = "Geographic (WGS 84)" },
                new() { Authority = "EPSG", Code = "3857", Name = "WGS 84 / Pseudo-Mercator", Category = "Projected Coordinate Systems", GroupName = "Mercator" }
            };
        }

        public static void AddRecentCrs(string authorityId, string? name = null)
        {
            if (string.IsNullOrWhiteSpace(authorityId)) return;
            string norm = NormalizeAuthorityId(authorityId);

            var existing = FindByAuthorityId(norm);
            var entry = existing != null
                ? new CrsCatalogEntry
                {
                    Authority = existing.Authority,
                    Code = existing.Code,
                    Name = existing.Name,
                    Category = existing.Category,
                    GroupName = existing.GroupName,
                    IsDeprecated = existing.IsDeprecated,
                    AreaName = existing.AreaName,
                    WestLon = existing.WestLon,
                    SouthLat = existing.SouthLat,
                    EastLon = existing.EastLon,
                    NorthLat = existing.NorthLat,
                    HasBounds = existing.HasBounds
                }
                : ParseFallbackEntry(norm, name);

            var list = GetRecentCrsList();
            list.RemoveAll(c => string.Equals(c.AuthorityId, entry.AuthorityId, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, entry);
            if (list.Count > MaxRecentCrs)
                list.RemoveRange(MaxRecentCrs, list.Count - MaxRecentCrs);

            SaveRecentCrsList(list);
        }

        public static void RemoveRecentCrs(string authorityId)
        {
            if (string.IsNullOrWhiteSpace(authorityId)) return;
            string norm = NormalizeAuthorityId(authorityId);
            var list = GetRecentCrsList();
            list.RemoveAll(c => string.Equals(c.AuthorityId, norm, StringComparison.OrdinalIgnoreCase));
            SaveRecentCrsList(list);
        }

        private static void SaveRecentCrsList(List<CrsCatalogEntry> list)
        {
            try
            {
                string? dir = Path.GetDirectoryName(RecentCrsFilePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(RecentCrsFilePath, JsonSerializer.Serialize(list, JsonOptions));
            }
            catch { }
        }

        private static CrsCatalogEntry ParseFallbackEntry(string norm, string? name)
        {
            var parts = norm.Split(':', 2);
            string auth = parts.Length == 2 ? parts[0] : "EPSG";
            string code = parts.Length == 2 ? parts[1] : norm;
            string resolvedName = !string.IsNullOrWhiteSpace(name) ? name : ResolveCrsName(norm);
            return new CrsCatalogEntry
            {
                Authority = auth,
                Code = code,
                Name = resolvedName
            };
        }

        private static string ClassifyCategory(string typeStr, string name)
        {
            if (typeStr.Contains("GEOGRAPHIC", StringComparison.OrdinalIgnoreCase))
                return "Geographic Coordinate Systems";
            if (typeStr.Contains("PROJECTED", StringComparison.OrdinalIgnoreCase))
                return "Projected Coordinate Systems";
            if (typeStr.Contains("COMPOUND", StringComparison.OrdinalIgnoreCase))
                return "Compound Coordinate Systems";
            if (typeStr.Contains("GEOCENTRIC", StringComparison.OrdinalIgnoreCase))
                return "Geocentric Coordinate Systems";
            if (typeStr.Contains("VERTICAL", StringComparison.OrdinalIgnoreCase))
                return "Vertical Coordinate Systems";
            return name.Contains("UTM", StringComparison.OrdinalIgnoreCase)
                ? "Projected Coordinate Systems"
                : "Other Coordinate Systems";
        }

        private static string ClassifyGroup(string typeStr, string name)
        {
            if (typeStr.Contains("GEOGRAPHIC", StringComparison.OrdinalIgnoreCase))
                return "Geographic Coordinate Systems";
            if (name.Contains("UTM", StringComparison.OrdinalIgnoreCase))
                return "Universal Transverse Mercator (UTM)";
            if (name.Contains("Mercator", StringComparison.OrdinalIgnoreCase))
                return "Mercator";
            if (name.Contains("Lambert", StringComparison.OrdinalIgnoreCase))
                return "Lambert Conformal / Equal Area";
            if (name.Contains("Albers", StringComparison.OrdinalIgnoreCase))
                return "Albers Equal Area";
            if (name.Contains("Transverse", StringComparison.OrdinalIgnoreCase) || name.Contains("TM", StringComparison.Ordinal))
                return "Transverse Mercator";
            if (name.Contains("Gauss", StringComparison.OrdinalIgnoreCase))
                return "Gauss-Kruger";
            if (name.Contains("Stereographic", StringComparison.OrdinalIgnoreCase))
                return "Stereographic";
            if (name.Contains("Sinusoidal", StringComparison.OrdinalIgnoreCase))
                return "Sinusoidal";
            if (name.Contains("Mollweide", StringComparison.OrdinalIgnoreCase))
                return "Mollweide";
            if (name.Contains("Natural Earth", StringComparison.OrdinalIgnoreCase))
                return "Natural Earth";
            if (name.Contains("Miller", StringComparison.OrdinalIgnoreCase))
                return "Miller Cylindrical";
            if (typeStr.Contains("PROJECTED", StringComparison.OrdinalIgnoreCase))
                return "Projected Coordinate Systems";
            if (typeStr.Contains("COMPOUND", StringComparison.OrdinalIgnoreCase))
                return "Compound Coordinate Systems";
            if (typeStr.Contains("VERTICAL", StringComparison.OrdinalIgnoreCase))
                return "Vertical Coordinate Systems";
            return "Other Coordinate Systems";
        }

        private static IEnumerable<CrsCatalogEntry> BuildFallbackCatalog()
        {
            yield return new CrsCatalogEntry { Authority = "EPSG", Code = "4326", Name = "WGS 84", Category = "Geographic Coordinate Systems", GroupName = "Geographic Coordinate Systems", HasBounds = true };
            yield return new CrsCatalogEntry { Authority = "EPSG", Code = "3857", Name = "WGS 84 / Pseudo-Mercator", Category = "Projected Coordinate Systems", GroupName = "Mercator", HasBounds = true, WestLon = -180, SouthLat = -85.06, EastLon = 180, NorthLat = 85.06 };
            yield return new CrsCatalogEntry { Authority = "EPSG", Code = "3395", Name = "WGS 84 / World Mercator", Category = "Projected Coordinate Systems", GroupName = "Mercator", HasBounds = true, WestLon = -180, SouthLat = -80, EastLon = 180, NorthLat = 84 };
            for (int z = 1; z <= 60; z++)
            {
                double west = -180 + (z - 1) * 6;
                yield return new CrsCatalogEntry { Authority = "EPSG", Code = (32600 + z).ToString(), Name = $"WGS 84 / UTM zone {z}N", Category = "Projected Coordinate Systems", GroupName = "Universal Transverse Mercator (UTM)", HasBounds = true, WestLon = west, SouthLat = 0, EastLon = west + 6, NorthLat = 84 };
                yield return new CrsCatalogEntry { Authority = "EPSG", Code = (32700 + z).ToString(), Name = $"WGS 84 / UTM zone {z}S", Category = "Projected Coordinate Systems", GroupName = "Universal Transverse Mercator (UTM)", HasBounds = true, WestLon = west, SouthLat = -80, EastLon = west + 6, NorthLat = 0 };
            }
        }
    }
}
