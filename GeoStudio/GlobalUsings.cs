// Global using directives for GeoStudio modular architecture
global using GeoStudio.DuckDB;
global using GeoStudio.PointCloud;
global using GeoStudio.Raster;
global using GeoStudio.Python;
global using GeoStudio.Models;
global using GeoStudio.Config;

// Backwards compatibility for any legacy references to GeoStudio.Loading
namespace GeoStudio.Loading
{
    namespace Raster
    {
    }
    namespace PointCloud
    {
    }
}
