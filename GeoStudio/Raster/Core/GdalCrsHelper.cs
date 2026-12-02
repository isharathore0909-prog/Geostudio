using System;
using OSGeo.OSR;

namespace GeoStudio.Raster.Core;

/// <summary>
/// Disposable wrapper holding source/WGS84 SpatialReferences and their CoordinateTransformation.
/// </summary>
public sealed class Wgs84CrsTransform : IDisposable
{
    public SpatialReference Src { get; }
    public SpatialReference Dst { get; }
    public CoordinateTransformation Ct { get; }
    public bool AssumedFallback { get; }

    public Wgs84CrsTransform(SpatialReference src, SpatialReference dst, CoordinateTransformation ct, bool assumedFallback = false)
    {
        Src = src;
        Dst = dst;
        Ct = ct;
        AssumedFallback = assumedFallback;
    }

    /// <summary>
    /// Transform a 2D bounding box to WGS84 (minLon, minLat, maxLon, maxLat).
    /// </summary>
    public (double minLon, double minLat, double maxLon, double maxLat) TransformBounds(double minX, double minY, double maxX, double maxY)
    {
        double[] cornersX = { minX, maxX, maxX, minX };
        double[] cornersY = { minY, minY, maxY, maxY };

        double minLon = double.PositiveInfinity, maxLon = double.NegativeInfinity;
        double minLat = double.PositiveInfinity, maxLat = double.NegativeInfinity;

        for (int i = 0; i < 4; i++)
        {
            double[] pt = { cornersX[i], cornersY[i], 0 };
            Ct.TransformPoint(pt);
            if (pt[0] < minLon) minLon = pt[0];
            if (pt[0] > maxLon) maxLon = pt[0];
            if (pt[1] < minLat) minLat = pt[1];
            if (pt[1] > maxLat) maxLat = pt[1];
        }

        return (minLon, minLat, maxLon, maxLat);
    }

    public void Dispose()
    {
        Ct.Dispose();
        Src.Dispose();
        Dst.Dispose();
    }
}

/// <summary>
/// Centralized OSR / GDAL CRS and WGS84 coordinate-transformation helpers.
/// </summary>
public static class GdalCrsHelper
{
    public static SpatialReference CreateWgs84Srs()
    {
        var srs = new SpatialReference("");
        srs.ImportFromEPSG(4326);
        srs.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);
        return srs;
    }

    /// <summary>
    /// Create a CoordinateTransformation from WKT or EPSG to WGS84 (EPSG:4326) with traditional GIS axis order.
    /// Returns null if the source CRS cannot be determined (unless fallbackEpsg > 0) or is already WGS84.
    /// </summary>
    public static Wgs84CrsTransform? CreateToWgs84Transform(
        string? wkt,
        int? epsg = null,
        int fallbackEpsg = 0,
        bool requireProjected = false)
    {
        SpatialReference? src = null;
        bool assumed = false;

        if (!string.IsNullOrWhiteSpace(wkt))
        {
            src = new SpatialReference(wkt);
        }
        else if (epsg is > 0)
        {
            src = new SpatialReference("");
            src.ImportFromEPSG(epsg.Value);
        }
        else if (fallbackEpsg > 0)
        {
            src = new SpatialReference("");
            src.ImportFromEPSG(fallbackEpsg);
            assumed = true;
        }

        if (src == null) return null;
        src.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);

        var dst = CreateWgs84Srs();
        if (src.IsSame(dst, null) != 0 || (requireProjected && src.IsProjected() != 1))
        {
            src.Dispose();
            dst.Dispose();
            return null;
        }

        var ct = new CoordinateTransformation(src, dst);
        return new Wgs84CrsTransform(src, dst, ct, assumed);
    }
}
