using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeoStudio.UI.Dialogs.Raster
{
    internal enum ProjectionZoneKind
    {
        None,
        Utm,
        GaussKruger,
        AmgMga,
        Alberta3Tm,
        Alberta10Tm,
        IndiaZone,
        ItalyCassiniLocal
    }

    internal sealed class ProjectionDefinition
    {
        public string Name { get; }
        public string Key { get; }
        public string ProjMethod { get; }
        public bool IsGeographic { get; }
        public ProjectionZoneKind ZoneKind { get; }
        public string DefaultDatumKey { get; }
        public int? FixedEpsg { get; }
        public string? FixedEpsgLabel { get; }
        public Dictionary<string, string> DefaultParams { get; }

        public ProjectionDefinition(
            string name,
            string key,
            string projMethod,
            bool isGeographic = false,
            ProjectionZoneKind zoneKind = ProjectionZoneKind.None,
            string defaultDatumKey = "WGS84",
            int? fixedEpsg = null,
            string? fixedEpsgLabel = null,
            Dictionary<string, string>? defaultParams = null)
        {
            Name = name;
            Key = key;
            ProjMethod = projMethod;
            IsGeographic = isGeographic;
            ZoneKind = zoneKind;
            DefaultDatumKey = defaultDatumKey;
            FixedEpsg = fixedEpsg;
            FixedEpsgLabel = fixedEpsgLabel;
            DefaultParams = defaultParams ?? new Dictionary<string, string>();
        }
    }

    internal sealed class DatumDefinition
    {
        public string Name { get; set; } = string.Empty;
        public string Key { get; set; } = string.Empty;
        public string ProjArgs { get; set; } = string.Empty;
        public string SemiMajor { get; set; } = "6378137";
        public string InvFlattening { get; set; } = "298.257223563";
    }

    internal sealed class UnitDefinition
    {
        public string Name { get; }
        public string Key { get; }
        public string ProjUnit { get; }
        public bool IsAngular { get; }
        public string ShortLabel { get; }

        public UnitDefinition(string name, string key, string projUnit, bool isAngular, string shortLabel)
        {
            Name = name;
            Key = key;
            ProjUnit = projUnit;
            IsAngular = isAngular;
            ShortLabel = shortLabel;
        }
    }

    internal sealed class ZoneOption
    {
        public string Label { get; }
        public string Key { get; }
        public int ZoneNumber { get; }
        public string ProjOverride { get; }
        public int? EpsgCode { get; }

        public ZoneOption(string label, string key, int zoneNumber = 0, string projOverride = "", int? epsgCode = null)
        {
            Label = label;
            Key = key;
            ZoneNumber = zoneNumber;
            ProjOverride = projOverride;
            EpsgCode = epsgCode;
        }
    }

    internal static class SelectProjectionCatalog
    {
        public static IReadOnlyList<ProjectionDefinition> Projections { get; } = new List<ProjectionDefinition>
        {
            new("Geographic (Latitude/Longitude)", "GEO", "longlat", isGeographic: true, fixedEpsg: 4326, fixedEpsgLabel: "GCS_WGS_1984",
                defaultParams: new() { ["CENTRAL LONGITUDE"] = "0" }),

            new("3TM (Alberta)", "3TM_AB", "tmerc", zoneKind: ProjectionZoneKind.Alberta3Tm, defaultDatumKey: "NAD83",
                defaultParams: new() { ["SCALE FACTOR"] = "0.9999", ["CENTRAL MERIDIAN"] = "-114", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("10TM (Alberta)", "10TM_AB", "tmerc", zoneKind: ProjectionZoneKind.Alberta10Tm, defaultDatumKey: "NAD83",
                defaultParams: new() { ["SCALE FACTOR"] = "0.9992", ["CENTRAL MERIDIAN"] = "-115", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "500000", ["FALSE NORTHING (m)"] = "0" }),

            new("Aitoff-Wagner", "AITOFF", "aitoff",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Alaska Conformal", "AK_CONF", "alsk", defaultDatumKey: "NAD83", fixedEpsg: 3338, fixedEpsgLabel: "NAD83 / Alaska Albers"),

            new("Albers Conic", "ALBERS", "aea",
                defaultParams: new() { ["STANDARD PARALLEL 1"] = "29.5", ["STANDARD PARALLEL 2"] = "45.5", ["CENTRAL MERIDIAN"] = "-96", ["ORIGIN LATITUDE"] = "23", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("AMG (Australian Map Grid)", "AMG", "utm", zoneKind: ProjectionZoneKind.AmgMga, defaultDatumKey: "AGD84"),

            new("Austrian Grid", "AUSTRIA", "tmerc", defaultDatumKey: "MGI", fixedEpsg: 31255, fixedEpsgLabel: "MGI / Austria GK Central",
                defaultParams: new() { ["SCALE FACTOR"] = "1", ["CENTRAL MERIDIAN"] = "13.3333333333333", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "-5000000" }),

            new("Azimuthal Equidistant", "AEQD", "aeqd",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Belge 1972 (Belgium Lambert 1972)", "BELGE72", "lcc", defaultDatumKey: "BELGE72", fixedEpsg: 31370, fixedEpsgLabel: "Belge 1972 / Belgian Lambert 72",
                defaultParams: new() { ["STANDARD PARALLEL 1"] = "51.1666672333333", ["STANDARD PARALLEL 2"] = "49.8333339", ["CENTRAL MERIDIAN"] = "4.36748666666667", ["ORIGIN LATITUDE"] = "90", ["FALSE EASTING (m)"] = "150000.013", ["FALSE NORTHING (m)"] = "5400088.438" }),

            new("Bipolar Oblique Conic West", "BIPOLAR", "bipc",
                defaultParams: new() { ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Bonne", "BONNE", "bonne",
                defaultParams: new() { ["STANDARD PARALLEL 1"] = "45", ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("British Grid", "BNG", "tmerc", defaultDatumKey: "OSGB36", fixedEpsg: 27700, fixedEpsgLabel: "OSGB36 / British National Grid",
                defaultParams: new() { ["SCALE FACTOR"] = "0.9996012717", ["CENTRAL MERIDIAN"] = "-2", ["ORIGIN LATITUDE"] = "49", ["FALSE EASTING (m)"] = "400000", ["FALSE NORTHING (m)"] = "-100000" }),

            new("Cassini Malaysia", "CASS_MY", "cass", defaultDatumKey: "KERTAU",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "102.25", ["ORIGIN LATITUDE"] = "2.12167974444444", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Cassini-Soldner", "CASS", "cass",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Cassini-Soldner (Italia)", "CASS_IT", "cass", defaultDatumKey: "MONTE_MARIO",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "12.4523333333", ["ORIGIN LATITUDE"] = "41.9028333333", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Cassini Soldner (Italia) [Origini - Grande Estensione]", "CASS_IT_GE", "cass", zoneKind: ProjectionZoneKind.ItalyCassiniLocal, defaultDatumKey: "MONTE_MARIO"),
            new("Cassini Soldner (Italia) [Origini - Locali - BAS]", "CASS_IT_BAS", "cass", defaultDatumKey: "MONTE_MARIO",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "15.805", ["ORIGIN LATITUDE"] = "40.633", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),
            new("Cassini Soldner (Italia) [Origini - Locali - CAM]", "CASS_IT_CAM", "cass", defaultDatumKey: "MONTE_MARIO",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "14.25", ["ORIGIN LATITUDE"] = "40.85", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),
            new("Cassini Soldner (Italia) [Origini - Locali - PUG]", "CASS_IT_PUG", "cass", defaultDatumKey: "MONTE_MARIO",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "16.866", ["ORIGIN LATITUDE"] = "41.116", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),
            new("Cassini Soldner (Italia) [Origini - Locali - VDA]", "CASS_IT_VDA", "cass", defaultDatumKey: "MONTE_MARIO",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "7.32", ["ORIGIN LATITUDE"] = "45.73", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),
            new("Cassini Soldner (Italia) [Origini - Locali - VEN]", "CASS_IT_VEN", "cass", defaultDatumKey: "MONTE_MARIO",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "12.33", ["ORIGIN LATITUDE"] = "45.43", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Croatia (TM)", "HTRS96_TM", "tmerc", defaultDatumKey: "ETRS89", fixedEpsg: 3765, fixedEpsgLabel: "HTRS96 / Croatia TM",
                defaultParams: new() { ["SCALE FACTOR"] = "0.9999", ["CENTRAL MERIDIAN"] = "16.5", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "500000", ["FALSE NORTHING (m)"] = "0" }),

            new("Double Stereographic", "STEREA", "sterea",
                defaultParams: new() { ["SCALE FACTOR"] = "0.999912", ["CENTRAL MERIDIAN"] = "-66.5", ["ORIGIN LATITUDE"] = "46.5", ["FALSE EASTING (m)"] = "2500000", ["FALSE NORTHING (m)"] = "7500000" }),

            new("Dutch Grid (RD)", "RD_NEW", "sterea", defaultDatumKey: "AMERSFOORT", fixedEpsg: 28992, fixedEpsgLabel: "Amersfoort / RD New",
                defaultParams: new() { ["SCALE FACTOR"] = "0.9999079", ["CENTRAL MERIDIAN"] = "5.38763888888889", ["ORIGIN LATITUDE"] = "52.1561605555556", ["FALSE EASTING (m)"] = "155000", ["FALSE NORTHING (m)"] = "463000" }),

            new("Eckert IV", "ECK4", "eck4",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Equal Earth", "EQEARTH", "eqearth", fixedEpsg: 8857, fixedEpsgLabel: "WGS 84 / Equal Earth Greenwich",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Equidistant Conic A", "EQDC_A", "eqdc",
                defaultParams: new() { ["STANDARD PARALLEL 1"] = "29.5", ["STANDARD PARALLEL 2"] = "45.5", ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Equidistant Conic B", "EQDC_B", "eqdc",
                defaultParams: new() { ["STANDARD PARALLEL 1"] = "20", ["STANDARD PARALLEL 2"] = "60", ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "40", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Equirectangular", "EQC", "eqc",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["TRUE SCALE LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Gall Stereographic", "GALL", "gall",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Gauss-Kruger", "GK", "tmerc", zoneKind: ProjectionZoneKind.GaussKruger, defaultDatumKey: "PULKOVO42"),

            new("Gnomonic", "GNOM", "gnom",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Goode Homolosine", "GOODE", "igh",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Hammer-Aitoff", "HAMMER", "hammer",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Hotine Oblique Mercator", "OMERC", "omerc",
                defaultParams: new() { ["SCALE FACTOR"] = "0.9996", ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["AZIMUTH"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("India Zone (Kalianpur 1975)", "INDIA_ZONE", "lcc", zoneKind: ProjectionZoneKind.IndiaZone, defaultDatumKey: "KALIANPUR"),

            new("Kalianpur 1975 / India Zone I", "EPSG:24378", "lcc", defaultDatumKey: "KALIANPUR", fixedEpsg: 24378, fixedEpsgLabel: "Kalianpur 1975 / India zone I",
                defaultParams: new() { ["SCALE FACTOR"] = "0.99878641", ["CENTRAL MERIDIAN"] = "68", ["ORIGIN LATITUDE"] = "32.5", ["FALSE EASTING (m)"] = "2743195.5", ["FALSE NORTHING (m)"] = "914398.5" }),

            new("Kalianpur 1975 / India Zone IIa", "EPSG:24379", "lcc", defaultDatumKey: "KALIANPUR", fixedEpsg: 24379, fixedEpsgLabel: "Kalianpur 1975 / India zone IIa",
                defaultParams: new() { ["SCALE FACTOR"] = "0.99878641", ["CENTRAL MERIDIAN"] = "74", ["ORIGIN LATITUDE"] = "26", ["FALSE EASTING (m)"] = "2743195.5", ["FALSE NORTHING (m)"] = "914398.5" }),

            new("Krovak", "KROVAK", "krovak", defaultDatumKey: "BESSEL", fixedEpsg: 5514, fixedEpsgLabel: "S-JTSK / Krovak East North",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "24.8333333333333", ["ORIGIN LATITUDE"] = "49.5", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Lambert Azimuthal Equal Area", "LAEA", "laea",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Lambert Conformal Conic", "LCC", "lcc",
                defaultParams: new() { ["STANDARD PARALLEL 1"] = "33", ["STANDARD PARALLEL 2"] = "45", ["CENTRAL MERIDIAN"] = "-96", ["ORIGIN LATITUDE"] = "39", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Mercator", "MERC", "merc",
                defaultParams: new() { ["SCALE FACTOR"] = "1", ["CENTRAL MERIDIAN"] = "0", ["TRUE SCALE LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("MGA (Map Grid of Australia)", "MGA", "utm", zoneKind: ProjectionZoneKind.AmgMga, defaultDatumKey: "GDA94"),

            new("Miller Cylindrical", "MILL", "mill",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Mollweide", "MOLL", "moll",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("New Zealand Map Grid", "NZMG", "nzmg", defaultDatumKey: "NZGD49", fixedEpsg: 27200, fixedEpsgLabel: "NZGD49 / New Zealand Map Grid",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "173", ["ORIGIN LATITUDE"] = "-41", ["FALSE EASTING (m)"] = "2510000", ["FALSE NORTHING (m)"] = "6023150" }),

            new("Orthographic", "ORTHO", "ortho",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Polyconic", "POLY", "poly",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Pseudo-Mercator (Web Mercator)", "EPSG:3857", "merc", fixedEpsg: 3857, fixedEpsgLabel: "WGS 84 / Pseudo-Mercator",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Robinson", "ROBIN", "robin",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Sinusoidal", "SINU", "sinu",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Stereographic", "STERE", "stere",
                defaultParams: new() { ["SCALE FACTOR"] = "1", ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "90", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Swiss Grid (CH1903)", "CH1903", "somerc", defaultDatumKey: "BESSEL", fixedEpsg: 21781, fixedEpsgLabel: "CH1903 / LV03",
                defaultParams: new() { ["SCALE FACTOR"] = "1", ["CENTRAL MERIDIAN"] = "7.43958333333333", ["ORIGIN LATITUDE"] = "46.9524055555556", ["FALSE EASTING (m)"] = "600000", ["FALSE NORTHING (m)"] = "200000" }),

            new("Transverse Mercator", "TMERC", "tmerc",
                defaultParams: new() { ["SCALE FACTOR"] = "0.9996", ["CENTRAL MERIDIAN"] = "0", ["ORIGIN LATITUDE"] = "0", ["FALSE EASTING (m)"] = "500000", ["FALSE NORTHING (m)"] = "0" }),

            new("UTM", "UTM", "utm", zoneKind: ProjectionZoneKind.Utm, defaultDatumKey: "WGS84"),

            new("Van der Grinten", "VANDG", "vandg",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),

            new("Winkel Tripel", "WINKRI", "wintri",
                defaultParams: new() { ["CENTRAL MERIDIAN"] = "0", ["STANDARD PARALLEL 1"] = "50.467", ["FALSE EASTING (m)"] = "0", ["FALSE NORTHING (m)"] = "0" }),
        };

        public static List<DatumDefinition> CreateDefaultDatums() => new()
        {
            new DatumDefinition { Name = "WGS84", Key = "WGS84", ProjArgs = "+datum=WGS84", SemiMajor = "6378137", InvFlattening = "298.257223563" },
            new DatumDefinition { Name = "NAD83", Key = "NAD83", ProjArgs = "+datum=NAD83", SemiMajor = "6378137", InvFlattening = "298.257222101" },
            new DatumDefinition { Name = "NAD27", Key = "NAD27", ProjArgs = "+datum=NAD27", SemiMajor = "6378206.4", InvFlattening = "294.978698213898" },
            new DatumDefinition { Name = "ETRS89", Key = "ETRS89", ProjArgs = "+ellps=GRS80 +towgs84=0,0,0,0,0,0,0", SemiMajor = "6378137", InvFlattening = "298.257222101" },
            new DatumDefinition { Name = "GDA94", Key = "GDA94", ProjArgs = "+ellps=GRS80 +towgs84=0,0,0,0,0,0,0", SemiMajor = "6378137", InvFlattening = "298.257222101" },
            new DatumDefinition { Name = "GDA2020", Key = "GDA2020", ProjArgs = "+ellps=GRS80 +towgs84=0,0,0,0,0,0,0", SemiMajor = "6378137", InvFlattening = "298.257222101" },
            new DatumDefinition { Name = "AGD84", Key = "AGD84", ProjArgs = "+ellps=aust_SA +towgs84=-117.763,-51.51,139.061,-0.292,-0.443,-0.277,-0.191", SemiMajor = "6378160", InvFlattening = "298.25" },
            new DatumDefinition { Name = "Everest 1956 (India)", Key = "EVEREST", ProjArgs = "+a=6377301.243 +rf=300.8017 +towgs84=295,736,257,0,0,0,0", SemiMajor = "6377301.243", InvFlattening = "300.8017" },
            new DatumDefinition { Name = "Everest 1830 (India)", Key = "EVEREST1830", ProjArgs = "+a=6377276.345 +rf=300.8017", SemiMajor = "6377276.345", InvFlattening = "300.8017" },
            new DatumDefinition { Name = "Kalianpur 1975", Key = "KALIANPUR", ProjArgs = "+a=6377299.151 +rf=300.8017255 +towgs84=295,736,257,0,0,0,0", SemiMajor = "6377299.151", InvFlattening = "300.8017255" },
            new DatumDefinition { Name = "Indian 1975", Key = "INDIAN75", ProjArgs = "+a=6377276.345 +rf=300.8017 +towgs84=210,814,289,0,0,0,0", SemiMajor = "6377276.345", InvFlattening = "300.8017" },
            new DatumDefinition { Name = "OSGB36 (Ordnance Survey GB)", Key = "OSGB36", ProjArgs = "+datum=OSGB36", SemiMajor = "6377563.396", InvFlattening = "299.3249646" },
            new DatumDefinition { Name = "Bessel 1841", Key = "BESSEL", ProjArgs = "+ellps=bessel", SemiMajor = "6377397.155", InvFlattening = "299.1528128" },
            new DatumDefinition { Name = "Clarke 1866", Key = "CLARK66", ProjArgs = "+ellps=clrk66", SemiMajor = "6378206.4", InvFlattening = "294.9786982" },
            new DatumDefinition { Name = "Clarke 1880", Key = "CLARK80", ProjArgs = "+ellps=clrk80", SemiMajor = "6378249.145", InvFlattening = "293.465" },
            new DatumDefinition { Name = "International 1924 (Hayford)", Key = "INTL24", ProjArgs = "+ellps=intl", SemiMajor = "6378388", InvFlattening = "297" },
            new DatumDefinition { Name = "Pulkovo 1942", Key = "PULKOVO42", ProjArgs = "+ellps=krass +towgs84=23.92,-141.27,-80.9,0,0.35,0.82,-0.12", SemiMajor = "6378245", InvFlattening = "298.3" },
            new DatumDefinition { Name = "MGI (Austria)", Key = "MGI", ProjArgs = "+ellps=bessel +towgs84=577.326,90.129,463.919,5.137,1.474,5.297,2.4232", SemiMajor = "6377397.155", InvFlattening = "299.1528128" },
            new DatumDefinition { Name = "Amersfoort", Key = "AMERSFOORT", ProjArgs = "+ellps=bessel +towgs84=565.417,50.3319,465.552,-0.398957,0.343988,-1.8774,4.0725", SemiMajor = "6377397.155", InvFlattening = "299.1528128" },
            new DatumDefinition { Name = "Belge 1972", Key = "BELGE72", ProjArgs = "+ellps=intl +towgs84=-106.8686,52.2978,-103.7239,0.3366,-0.457,1.8422,-1.2747", SemiMajor = "6378388", InvFlattening = "297" },
            new DatumDefinition { Name = "Monte Mario (Rome)", Key = "MONTE_MARIO", ProjArgs = "+ellps=intl +towgs84=-104.1,-49.1,-9.9,0.971,-2.917,0.714,-11.68", SemiMajor = "6378388", InvFlattening = "297" },
            new DatumDefinition { Name = "Kertau (Malaysia)", Key = "KERTAU", ProjArgs = "+ellps=evrst48", SemiMajor = "6377304.063", InvFlattening = "300.8017" },
            new DatumDefinition { Name = "NZGD49", Key = "NZGD49", ProjArgs = "+datum=nzgd49", SemiMajor = "6378388", InvFlattening = "297" },
            new DatumDefinition { Name = "Tokyo", Key = "TOKYO", ProjArgs = "+ellps=bessel +towgs84=-148,507,685,0,0,0,0", SemiMajor = "6377397.155", InvFlattening = "299.1528128" },
            new DatumDefinition { Name = "GRS80", Key = "GRS80", ProjArgs = "+ellps=GRS80", SemiMajor = "6378137", InvFlattening = "298.257222101" },
        };

        public static IReadOnlyList<UnitDefinition> AngularUnits { get; } = new List<UnitDefinition>
        {
            new("ARC DEGREES", "DEG", "deg", true, "arc deg"),
            new("ARC SECONDS", "ARCSEC", "arcsec", true, "arc sec"),
            new("RADIANS", "RAD", "rad", true, "rad"),
        };

        public static IReadOnlyList<UnitDefinition> LinearUnits { get; } = new List<UnitDefinition>
        {
            new("METERS", "M", "m", false, "meters"),
            new("KILOMETERS", "KM", "km", false, "kilometers"),
            new("FEET (INTERNATIONAL)", "FT", "ft", false, "feet"),
            new("FEET (US SURVEY)", "USFT", "us-ft", false, "US feet"),
            new("CENTIMETERS", "CM", "cm", false, "cm"),
        };

        public static List<ZoneOption> BuildZonesFor(ProjectionDefinition proj)
        {
            var list = new List<ZoneOption>();
            switch (proj.ZoneKind)
            {
                case ProjectionZoneKind.Utm:
                    // Southern Hemisphere -60 to -1 (matches Global Mapper order)
                    for (int z = 60; z >= 1; z--)
                    {
                        int minLon = (z - 1) * 6 - 180;
                        int maxLon = minLon + 6;
                        list.Add(new ZoneOption($"-{z} ({FmtLon(minLon)} - {FmtLon(maxLon)} - Southern Hemisphere)", $"-{z}", -z, epsgCode: 32700 + z));
                    }
                    // Northern Hemisphere 1 to 60
                    for (int z = 1; z <= 60; z++)
                    {
                        int minLon = (z - 1) * 6 - 180;
                        int maxLon = minLon + 6;
                        list.Add(new ZoneOption($"{z} ({FmtLon(minLon)} - {FmtLon(maxLon)} - Northern Hemisphere)", $"{z}", z, epsgCode: 32600 + z));
                    }
                    break;

                case ProjectionZoneKind.GaussKruger:
                    for (int z = 1; z <= 60; z++)
                    {
                        int cm = z * 6 - 3;
                        int fe = z * 1000000 + 500000;
                        list.Add(new ZoneOption($"Zone {z} (CM {FmtLon(cm > 180 ? cm - 360 : cm)}, FE {fe:N0}m)", $"GK_{z}", z,
                            $"+proj=tmerc +lat_0=0 +lon_0={(cm > 180 ? cm - 360 : cm)} +k=1 +x_0={fe} +y_0=0"));
                    }
                    break;

                case ProjectionZoneKind.AmgMga:
                    for (int z = 48; z <= 58; z++)
                    {
                        int minLon = (z - 1) * 6 - 180;
                        int maxLon = minLon + 6;
                        int? epsg = proj.Key == "MGA" ? (28300 + z) : (20300 + z);
                        list.Add(new ZoneOption($"Zone {z} ({FmtLon(minLon)} - {FmtLon(maxLon)} - Southern Hemisphere)", $"{z}", -z, epsgCode: epsg));
                    }
                    break;

                case ProjectionZoneKind.Alberta3Tm:
                    foreach (int cm in new[] { -111, -114, -117, -120 })
                    {
                        list.Add(new ZoneOption($"Central Meridian {Math.Abs(cm)}°W", $"3TM_{cm}", cm,
                            $"+proj=tmerc +lat_0=0 +lon_0={cm} +k=0.9999 +x_0=0 +y_0=0",
                            epsgCode: cm == -111 ? 3775 : cm == -114 ? 3776 : cm == -117 ? 3777 : 3778));
                    }
                    break;

                case ProjectionZoneKind.Alberta10Tm:
                    list.Add(new ZoneOption("10TM Forest (CM 115°W)", "10TM_F", 1,
                        "+proj=tmerc +lat_0=0 +lon_0=-115 +k=0.9992 +x_0=500000 +y_0=0", epsgCode: 3400));
                    list.Add(new ZoneOption("10TM Resource (CM 115°W)", "10TM_R", 2,
                        "+proj=tmerc +lat_0=0 +lon_0=-115 +k=0.9992 +x_0=0 +y_0=0", epsgCode: 3401));
                    break;

                case ProjectionZoneKind.IndiaZone:
                    list.Add(new ZoneOption("Zone 0 (North Pakistan / Kashmir)", "IN_0", 0, "+proj=lcc +lat_1=39.5 +lat_0=39.5 +lon_0=68 +k_0=0.99846154 +x_0=2153865.74 +y_0=2368292.3", epsgCode: 24370));
                    list.Add(new ZoneOption("Zone I (North India)", "IN_1", 1, "+proj=lcc +lat_1=32.5 +lat_0=32.5 +lon_0=68 +k_0=0.99878641 +x_0=2743195.5 +y_0=914398.5", epsgCode: 24378));
                    list.Add(new ZoneOption("Zone IIa (Central / West India)", "IN_2A", 2, "+proj=lcc +lat_1=26 +lat_0=26 +lon_0=74 +k_0=0.99878641 +x_0=2743195.5 +y_0=914398.5", epsgCode: 24379));
                    list.Add(new ZoneOption("Zone IIb (East India / NE)", "IN_2B", 3, "+proj=lcc +lat_1=26 +lat_0=26 +lon_0=90 +k_0=0.99878641 +x_0=2743195.5 +y_0=914398.5", epsgCode: 24380));
                    list.Add(new ZoneOption("Zone IIIa (South-Central India)", "IN_3A", 4, "+proj=lcc +lat_1=19 +lat_0=19 +lon_0=80 +k_0=0.99878641 +x_0=2743195.5 +y_0=914398.5", epsgCode: 24381));
                    list.Add(new ZoneOption("Zone IVa (South India)", "IN_4A", 5, "+proj=lcc +lat_1=12 +lat_0=12 +lon_0=80 +k_0=0.99878641 +x_0=2743195.5 +y_0=914398.5", epsgCode: 24383));
                    break;

                case ProjectionZoneKind.ItalyCassiniLocal:
                    list.Add(new ZoneOption("Genova (1877)", "IT_GE", 1, "+proj=cass +lat_0=44.416 +lon_0=8.933 +x_0=0 +y_0=0"));
                    list.Add(new ZoneOption("Roma (Monte Mario)", "IT_RM", 2, "+proj=cass +lat_0=41.9028333333 +lon_0=12.4523333333 +x_0=0 +y_0=0"));
                    list.Add(new ZoneOption("Portici (Napoli)", "IT_NA", 3, "+proj=cass +lat_0=40.816 +lon_0=14.333 +x_0=0 +y_0=0"));
                    break;
            }
            return list;
        }

        private static string FmtLon(int lon) =>
            lon < 0 ? $"{Math.Abs(lon)}°W" : (lon > 0 ? $"{lon}°E" : "0°");
    }
}
