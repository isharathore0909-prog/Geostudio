using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;

namespace GeoStudio.UI.Dialogs.Common
{
    public static partial class ToolSchemas
    {
        public static ToolSchema VectorIo(MainWindow main, string mode = "export")
        {
            string title = mode switch
            {
                "csv_import" => "Import CSV XY Points",
                "reproject" => "Reproject Vector Layer",
                "merge" => "Merge Vector Layers",
                _ => "Export / Convert Vector Layer"
            };

            var fields = new List<ToolParamField>();
            if (mode == "csv_import")
            {
                fields.Add(new()
                {
                    Key = "input",
                    Label = "Input CSV File:",
                    Type = ToolParamType.InputFile,
                    Filter = "CSV / Text (*.csv;*.txt)|*.csv;*.txt|All Files (*.*)|*.*"
                });
                fields.Add(new() { Key = "x_col", Label = "X (Longitude / Easting) Column:", Type = ToolParamType.Text, DefaultValue = "lon" });
                fields.Add(new() { Key = "y_col", Label = "Y (Latitude / Northing) Column:", Type = ToolParamType.Text, DefaultValue = "lat" });
                fields.Add(new() { Key = "csv_crs", Label = "Source CRS:", Type = ToolParamType.Text, DefaultValue = "EPSG:4326" });
            }
            else
            {
                fields.Add(new()
                {
                    Key = "input",
                    Label = "Primary Vector Layer:",
                    Type = ToolParamType.Layer,
                    Filter = VectorFilter,
                    LayerFilter = IsVector
                });
            }

            if (mode == "merge")
            {
                fields.Add(new()
                {
                    Key = "secondary",
                    Label = "Secondary Vector Layer to Merge:",
                    Type = ToolParamType.Layer,
                    Filter = VectorFilter,
                    LayerFilter = IsVector
                });
            }
            else if (mode == "export" || mode == "reproject")
            {
                fields.Add(new()
                {
                    Key = "source_crs",
                    Label = "Source CRS (optional override):",
                    Type = ToolParamType.Crs,
                    Required = false,
                    DefaultValue = string.Empty,
                    HelperText = "Leave blank to auto-detect from file. Set this if the file has missing or wrong CRS."
                });
                fields.Add(new() { Key = "target_crs", Label = "Target CRS (EPSG):", Type = ToolParamType.Crs, DefaultValue = "EPSG:4326" });
            }

            fields.Add(new()
            {
                Key = "output",
                Label = "Output Vector File:",
                Type = ToolParamType.OutputFile,
                Filter = "GeoJSON (*.geojson)|*.geojson|GeoPackage (*.gpkg)|*.gpkg|Shapefile (*.shp)|*.shp|KML (*.kml)|*.kml|All Files (*.*)|*.*",
                SourceFieldKey = "input",
                AutoOutputSuffix = $"_{mode}.geojson"
            });

            return new()
            {
                Title = title,
                TaskName = "vector_io",
                Mode = mode,
                RunningStatus = $"Running {mode}...",
                LoadOutputToMap = false,
                Fields = fields,
                BuildArgs = v => new ToolPipelineArgs(
                    Task: "vector_io",
                    InputFile: v.GetValueOrDefault("input"),
                    OutputFile: v.GetValueOrDefault("output"),
                    Mode: mode,
                    Param1: mode switch
                    {
                        "csv_import" => JsonSerializer.Serialize(new
                        {
                            x_col = v.GetValueOrDefault("x_col") ?? string.Empty,
                            y_col = v.GetValueOrDefault("y_col") ?? string.Empty,
                            crs = v.GetValueOrDefault("csv_crs") ?? "EPSG:4326"
                        }),
                        "merge" => v.GetValueOrDefault("secondary"),
                        _ => v.GetValueOrDefault("target_crs") ?? "EPSG:4326"
                    },
                    Param2: mode is "export" or "reproject"
                        ? v.GetValueOrDefault("source_crs")
                        : null),
                OnSuccessAsync = (res, _, _) =>
                {
                    if (!string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                    {
                        if (res.OutputFilePath.EndsWith(".geojson", StringComparison.OrdinalIgnoreCase) ||
                            res.OutputFilePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                        {
                            main.LoadVectorFile(res.OutputFilePath, customColor: "#0EA5E9");
                        }
                        else
                        {
                            MessageBox.Show($"Exported successfully:\n{res.OutputFilePath}", "Vector I/O", MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                    }
                    return Task.CompletedTask;
                }
            };
        }

        public static ToolSchema VectorGeoprocessing(MainWindow main, string mode)
        {
            string title = mode switch
            {
                "buffer" => "Buffer Vector Features",
                "convex_hull" => "Convex Hull",
                "centroids" => "Feature Centroids",
                "voronoi" => "Voronoi / Thiessen Polygons",
                "intersect" => "Intersect Vector Layers",
                "union" => "Union Vector Layers",
                "difference" => "Difference / Erase Vector Layers",
                _ => $"Vector Geoprocessing ({mode})"
            };

            string color = mode switch
            {
                "buffer" => "#2563EB",
                "convex_hull" => "#9333EA",
                "centroids" => "#EF4444",
                "voronoi" => "#D97706",
                "intersect" => "#0284C7",
                "union" => "#7C3AED",
                "difference" => "#DC2626",
                _ => "#3B82F6"
            };

            var fields = new List<ToolParamField>
            {
                new()
                {
                    Key = "input",
                    Label = "Input Vector Layer:",
                    Type = ToolParamType.Layer,
                    Filter = VectorFilter,
                    LayerFilter = IsVector
                }
            };

            if (mode == "buffer")
            {
                fields.Add(new() { Key = "distance", Label = "Buffer Distance:", Type = ToolParamType.Number, DefaultValue = "100.0", UnitSuffix = "Meters" });
                fields.Add(new() { Key = "segments", Label = "Segments:", Type = ToolParamType.Choice, Choices = new[] { "8", "16", "32", "64" }, DefaultValue = "16" });
                fields.Add(new() { Key = "dissolve", Label = "Dissolve overlapping result buffers", Type = ToolParamType.Bool, DefaultChecked = false });
            }
            else if (mode == "convex_hull")
            {
                fields.Add(new()
                {
                    Key = "hull_scope",
                    Label = "Hull Scope:",
                    Type = ToolParamType.Choice,
                    Choices = new[] { "Overall Enclosing Hull (All features combined)", "Per-Feature Hull (Each feature independently)" },
                    DefaultValue = "Overall Enclosing Hull (All features combined)"
                });
            }
            else if (mode is "intersect" or "union" or "difference")
            {
                fields.Add(new()
                {
                    Key = "overlay",
                    Label = "Overlay Vector Layer:",
                    Type = ToolParamType.Layer,
                    Filter = VectorFilter,
                    LayerFilter = IsVector
                });
            }

            fields.Add(new()
            {
                Key = "output",
                Label = "Output GeoJSON:",
                Type = ToolParamType.OutputFile,
                Filter = GeoJsonFilter,
                SourceFieldKey = "input",
                AutoOutputSuffix = $"_{mode}.geojson"
            });

            return new()
            {
                Title = title,
                TaskName = "vector_geoprocessing",
                Mode = mode,
                RunningStatus = $"Executing {mode} algorithm...",
                LoadOutputToMap = false,
                Fields = fields,
                Validate = v =>
                {
                    if (mode == "buffer" && (!double.TryParse(v.GetValueOrDefault("distance"), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || d <= 0))
                        return "Please enter a valid positive buffer distance.";
                    return null;
                },
                BuildArgs = v =>
                {
                    string? p1 = mode switch
                    {
                        "buffer" => v.GetValueOrDefault("distance"),
                        "convex_hull" => (v.GetValueOrDefault("hull_scope") ?? string.Empty).StartsWith("Per-Feature", StringComparison.OrdinalIgnoreCase) ? "per_feature" : "all",
                        "intersect" or "union" or "difference" => v.GetValueOrDefault("overlay"),
                        _ => null
                    };
                    string? p2 = mode == "buffer"
                        ? JsonSerializer.Serialize(new
                        {
                            segments = int.TryParse(v.GetValueOrDefault("segments"), out int s) ? s : 16,
                            dissolve = IsTrue(v, "dissolve")
                        })
                        : null;
                    return new ToolPipelineArgs("vector_geoprocessing", v.GetValueOrDefault("input"), v.GetValueOrDefault("output"), mode, p1, p2);
                },
                OnSuccessAsync = (res, _, _) =>
                {
                    if (!string.IsNullOrEmpty(res.OutputFilePath) && File.Exists(res.OutputFilePath))
                        main.LoadVectorFile(res.OutputFilePath, customColor: color);
                    return Task.CompletedTask;
                }
            };
        }
    }
}
