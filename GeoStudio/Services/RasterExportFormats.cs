using System.Collections.Generic;
using GeoStudio.Raster;
using OSGeo.GDAL;

namespace GeoStudio.Services
{
    public static class RasterExportFormats
    {
        public static List<RasterExportFormat> GetSupportedFormats()
        {
            GdalRasterService.Initialize();

            var formats = new List<RasterExportFormat>
            {
                new() { DisplayName = "GeoTIFF", GdalDriverName = "GTiff", Extension = ".tif" },
                new() { DisplayName = "GeoPackage", GdalDriverName = "GPKG", Extension = ".gpkg", SupportsLayerName = true },
                new() { DisplayName = "Bathymetry Attributed Grid", GdalDriverName = "BAG", Extension = ".bag" },
                new() { DisplayName = "ENVI .hdr Labelled", GdalDriverName = "ENVI", Extension = ".bin" },
                new() { DisplayName = "ERDAS Compressed Wavelets (SDK 5.5)", GdalDriverName = "ECW", Extension = ".ecw" },
                new() { DisplayName = "ERDAS JPEG2000 (SDK 5.5)", GdalDriverName = "JP2ECW", Extension = ".jp2" },
                new() { DisplayName = "ERMapper .ers Labelled", GdalDriverName = "ERS", Extension = ".ers" },
                new() { DisplayName = "ESRI .hdr Labelled", GdalDriverName = "EHdr", Extension = ".bil" },
                new() { DisplayName = "ESRI FileGeodatabase (using OpenFileGDB)", GdalDriverName = "OpenFileGDB", Extension = ".gdb", SupportsLayerName = true },
                new() { DisplayName = "Erdas Imagine Images (.img)", GdalDriverName = "HFA", Extension = ".img" },
                new() { DisplayName = "Golden Software 7 Binary Grid (.grd)", GdalDriverName = "GS7BG", Extension = ".grd" },
                new() { DisplayName = "Golden Software Binary Grid (.grd)", GdalDriverName = "GSBG", Extension = ".grd" },
                new() { DisplayName = "HDF4 Dataset", GdalDriverName = "HDF4Image", Extension = ".hdf" },
                new() { DisplayName = "ILWIS Raster Map", GdalDriverName = "ILWIS", Extension = ".mpr" },
                new() { DisplayName = "Idrisi Raster A.1", GdalDriverName = "RST", Extension = ".rst" },
                new() { DisplayName = "KOLOR Raw", GdalDriverName = "KRO", Extension = ".kro" },
                new() { DisplayName = "Leveller heightfield", GdalDriverName = "Leveller", Extension = ".ter" },
                new() { DisplayName = "MBTiles", GdalDriverName = "MBTiles", Extension = ".mbtiles", SupportsLayerName = true },
                new() { DisplayName = "MS Windows Device Independent Bitmap", GdalDriverName = "BMP", Extension = ".bmp" },
                new() { DisplayName = "Meta Raster Format", GdalDriverName = "MRF", Extension = ".mrf" },
                new() { DisplayName = "NASA Planetary Data System 4", GdalDriverName = "PDS4", Extension = ".xml" },
                new() { DisplayName = "NOAA Vertical Datum .GTX", GdalDriverName = "GTX", Extension = ".gtx" },
                new() { DisplayName = "National Imagery Transmission Format", GdalDriverName = "NITF", Extension = ".ntf" },
                new() { DisplayName = "Network Common Data Format", GdalDriverName = "netCDF", Extension = ".nc" },
                new() { DisplayName = "Northwood Numeric Grid Format .grd/.tab", GdalDriverName = "NWT_GRD", Extension = ".grd" },
                new() { DisplayName = "PCIDSK Database File", GdalDriverName = "PCIDSK", Extension = ".pix" },
                new() { DisplayName = "PCRaster Raster File", GdalDriverName = "PCRaster", Extension = ".map" },
                new() { DisplayName = "Portable Pixmap Format (netpbm)", GdalDriverName = "PNM", Extension = ".ppm" },
                new() { DisplayName = "R Raster", GdalDriverName = "R", Extension = ".grd" },
                new() { DisplayName = "Raster Matrix Format", GdalDriverName = "RMF", Extension = ".rsw" },
                new() { DisplayName = "SAGA GIS Binary Grid (.sdat, .sg-grd-z)", GdalDriverName = "SAGA", Extension = ".sdat" },
                new() { DisplayName = "Terragen heightfield", GdalDriverName = "Terragen", Extension = ".ter" },
                new() { DisplayName = "USGS Astrogeology ISIS cube (Version 3)", GdalDriverName = "ISIS3", Extension = ".cub" },
                new() { DisplayName = "VTP .bt (Binary Terrain) 1.3 Format", GdalDriverName = "BT", Extension = ".bt" },
                new() { DisplayName = "Zarr", GdalDriverName = "Zarr", Extension = ".zarr" }
            };

            foreach (var fmt in formats)
            {
                try
                {
                    using var drv = Gdal.GetDriverByName(fmt.GdalDriverName);
                    fmt.IsAvailable = drv != null;
                }
                catch
                {
                    fmt.IsAvailable = false;
                }
            }

            return formats;
        }

        public static List<RasterCreateOptionItem> GetProfileOptions(string profile) => profile switch
        {
            "No compression" => new()
            {
                new() { Name = "COMPRESS", Value = "NONE" },
                new() { Name = "TILED", Value = "YES" }
            },
            "Low compression" => new()
            {
                new() { Name = "COMPRESS", Value = "PACKBITS" },
                new() { Name = "TILED", Value = "YES" }
            },
            "High compression" => new()
            {
                new() { Name = "COMPRESS", Value = "DEFLATE" },
                new() { Name = "PREDICTOR", Value = "2" },
                new() { Name = "ZLEVEL", Value = "9" },
                new() { Name = "TILED", Value = "YES" }
            },
            "JPEG compression" => new()
            {
                new() { Name = "COMPRESS", Value = "JPEG" },
                new() { Name = "JPEG_QUALITY", Value = "75" },
                new() { Name = "TILED", Value = "YES" }
            },
            _ => new()
        };
    }
}
