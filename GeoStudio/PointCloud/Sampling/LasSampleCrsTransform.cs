using System;
using OSGeo.OSR;
using GeoStudio.Raster.Core;

namespace GeoStudio.PointCloud
{
    internal sealed class Worker : IDisposable
    {
        public readonly double[] Pt = new double[3];
        public readonly CrsTransform? T;

        public Worker(LasCrsInfo? crs, double minX, double maxX, double minY, double maxY)
        {
            if (crs.HasValue) T = CrsTransform.Create(crs.Value, minX, maxX, minY, maxY);
        }
        public void Dispose() => T?.Dispose();
    }

    internal sealed class CrsTransform : IDisposable
    {
        private readonly Wgs84CrsTransform _inner;
        public CoordinateTransformation Ct => _inner.Ct;
        public bool Assumed => _inner.AssumedFallback;

        private CrsTransform(Wgs84CrsTransform inner) => _inner = inner;

        public static CrsTransform? Create(LasCrsInfo crs, double minX, double maxX, double minY, double maxY)
        {
            int fallback = (crs.IsProjected || Math.Abs(minX) > 180 || Math.Abs(maxY) > 90) ? 32643 : 0;
            var wgs = GdalCrsHelper.CreateToWgs84Transform(crs.Wkt, crs.Epsg, fallbackEpsg: fallback, requireProjected: !crs.IsProjected);
            return wgs != null ? new CrsTransform(wgs) : null;
        }

        public void Dispose() => _inner.Dispose();
    }
}
