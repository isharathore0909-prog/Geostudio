using System.Collections.Generic;
using GeoStudio.Raster;
using OSGeo.OGR;

namespace GeoStudio.Services
{
    public static class VectorExportFormats
    {
        public static List<VectorExportFormat> GetSupportedFormats()
        {
            GdalRasterService.Initialize();

            var formats = new List<VectorExportFormat>
            {
                new()
                {
                    DisplayName = "GeoPackage", OgrDriverName = "GPKG", Extension = ".gpkg", SupportsLayerName = true,
                    LayerOptions = new()
                    {
                        new() { Key = "DESCRIPTION", DefaultValue = "", Description = "Optional layer description" },
                        new() { Key = "FID", DefaultValue = "fid", Description = "Name of the feature ID column" },
                        new() { Key = "GEOMETRY_NAME", DefaultValue = "geom", Description = "Name of the geometry column" },
                        new() { Key = "IDENTIFIER", DefaultValue = "", Description = "Optional layer identifier" },
                        new() { Key = "SPATIAL_INDEX", DefaultValue = "YES", Choices = new[] { "YES", "NO" }, Description = "Create RTree spatial index" }
                    }
                },
                new()
                {
                    DisplayName = "ESRI Shapefile", OgrDriverName = "ESRI Shapefile", Extension = ".shp", SupportsLayerName = false,
                    LayerOptions = new()
                    {
                        new() { Key = "ENCODING", DefaultValue = "UTF-8", Choices = new[] { "UTF-8", "ISO-8859-1", "CP1252", "ASCII" }, Description = "DBF character encoding" },
                        new() { Key = "RESIZE", DefaultValue = "NO", Choices = new[] { "YES", "NO" }, Description = "Resize DBF columns to minimum width" },
                        new() { Key = "SHPT", DefaultValue = "", Choices = new[] { "", "POINT", "ARC", "POLYGON", "MULTIPOINT", "POINTZ", "ARCZ", "POLYGONZ", "MULTIPOINTZ" }, Description = "Override shapefile geometry type" }
                    }
                },
                new() { DisplayName = "(Geo)Arrow", OgrDriverName = "Arrow", Extension = ".arrow", SupportsLayerName = false },
                new()
                {
                    DisplayName = "(Geo)Parquet", OgrDriverName = "Parquet", Extension = ".parquet", SupportsLayerName = false,
                    LayerOptions = new()
                    {
                        new() { Key = "COMPRESSION", DefaultValue = "SNAPPY", Choices = new[] { "SNAPPY", "GZIP", "ZSTD", "UNCOMPRESSED" } },
                        new() { Key = "GEOMETRY_ENCODING", DefaultValue = "WKB", Choices = new[] { "WKB", "GEOARROW" } }
                    }
                },
                new() { DisplayName = "AutoCAD DXF", OgrDriverName = "DXF", Extension = ".dxf", SupportsLayerName = false },
                new()
                {
                    DisplayName = "Comma Separated Value [CSV]", OgrDriverName = "CSV", Extension = ".csv", SupportsLayerName = false,
                    LayerOptions = new()
                    {
                        new() { Key = "GEOMETRY", DefaultValue = "AS_WKT", Choices = new[] { "AS_WKT", "AS_XY", "AS_XYZ", "AS_YX", "NONE" }, Description = "How to export geometry" },
                        new() { Key = "SEPARATOR", DefaultValue = "COMMA", Choices = new[] { "COMMA", "SEMICOLON", "TAB", "SPACE" } },
                        new() { Key = "CREATE_CSVT", DefaultValue = "NO", Choices = new[] { "NO", "YES" }, Description = "Create .csvt type definition file" },
                        new() { Key = "LINEFORMAT", DefaultValue = "CRLF", Choices = new[] { "CRLF", "LF" } }
                    }
                },
                new() { DisplayName = "ESRI File Geodatabase", OgrDriverName = "OpenFileGDB", Extension = ".gdb", SupportsLayerName = true },
                new()
                {
                    DisplayName = "FlatGeobuf", OgrDriverName = "FlatGeobuf", Extension = ".fgb", SupportsLayerName = false,
                    LayerOptions = new() { new() { Key = "SPATIAL_INDEX", DefaultValue = "YES", Choices = new[] { "YES", "NO" } } }
                },
                new() { DisplayName = "Geography Markup Language [GML]", OgrDriverName = "GML", Extension = ".gml", SupportsLayerName = true },
                new()
                {
                    DisplayName = "GeoJSON", OgrDriverName = "GeoJSON", Extension = ".geojson", SupportsLayerName = false,
                    LayerOptions = new()
                    {
                        new() { Key = "COORDINATE_PRECISION", DefaultValue = "7", Description = "Decimal places for coordinates" },
                        new() { Key = "RFC7946", DefaultValue = "NO", Choices = new[] { "NO", "YES" } },
                        new() { Key = "WRITE_BBOX", DefaultValue = "NO", Choices = new[] { "NO", "YES" } },
                        new() { Key = "ID_FIELD", DefaultValue = "", Description = "Attribute field to use as feature id" }
                    }
                },
                new()
                {
                    DisplayName = "GeoJSON - Newline Delimited", OgrDriverName = "GeoJSONSeq", Extension = ".geojsonl", SupportsLayerName = false,
                    LayerOptions = new() { new() { Key = "COORDINATE_PRECISION", DefaultValue = "7" } }
                },
                new() { DisplayName = "GeoRSS", OgrDriverName = "GeoRSS", Extension = ".xml", SupportsLayerName = false },
                new()
                {
                    DisplayName = "GPS eXchange Format [GPX]", OgrDriverName = "GPX", Extension = ".gpx", SupportsLayerName = false,
                    LayerOptions = new() { new() { Key = "GPX_USE_EXTENSIONS", DefaultValue = "YES", Choices = new[] { "YES", "NO" } } }
                },
                new()
                {
                    DisplayName = "Keyhole Markup Language [KML]", OgrDriverName = "KML", Extension = ".kml", SupportsLayerName = true,
                    LayerOptions = new() { new() { Key = "NameField", DefaultValue = "Name" }, new() { Key = "DescriptionField", DefaultValue = "Description" } }
                },
                new() { DisplayName = "MapInfo MIF", OgrDriverName = "MapInfo File", Extension = ".mif", SupportsLayerName = false, ForcedDatasourceOptions = new() { new("FORMAT", "MIF") } },
                new() { DisplayName = "MapInfo TAB", OgrDriverName = "MapInfo File", Extension = ".tab", SupportsLayerName = false },
                new() { DisplayName = "Microstation DGN", OgrDriverName = "DGN", Extension = ".dgn", SupportsLayerName = false },
                new() { DisplayName = "MS Office Open XML spreadsheet [XLSX]", OgrDriverName = "XLSX", Extension = ".xlsx", SupportsLayerName = true },
                new() { DisplayName = "Open Document Spreadsheet [ODS]", OgrDriverName = "ODS", Extension = ".ods", SupportsLayerName = true },
                new() { DisplayName = "PostgreSQL SQL dump", OgrDriverName = "PGDump", Extension = ".sql", SupportsLayerName = true },
                new() { DisplayName = "S-57 Base file", OgrDriverName = "S57", Extension = ".000", SupportsLayerName = false },
                new()
                {
                    DisplayName = "SpatiaLite", OgrDriverName = "SQLite", Extension = ".sqlite", SupportsLayerName = true,
                    ForcedDatasourceOptions = new() { new("SPATIALITE", "YES") },
                    LayerOptions = new()
                    {
                        new() { Key = "SPATIAL_INDEX", DefaultValue = "YES", Choices = new[] { "YES", "NO" } },
                        new() { Key = "FORMAT", DefaultValue = "SPATIALITE", Choices = new[] { "SPATIALITE", "WKB", "WKT" } }
                    }
                },
                new()
                {
                    DisplayName = "SQLite", OgrDriverName = "SQLite", Extension = ".sqlite", SupportsLayerName = true,
                    LayerOptions = new() { new() { Key = "FORMAT", DefaultValue = "WKB", Choices = new[] { "WKB", "WKT", "SPATIALITE" } } }
                }
            };

            foreach (var fmt in formats)
            {
                try
                {
                    using var drv = Ogr.GetDriverByName(fmt.OgrDriverName);
                    fmt.IsAvailable = drv != null;
                }
                catch
                {
                    fmt.IsAvailable = false;
                }
            }

            return formats;
        }
    }
}
