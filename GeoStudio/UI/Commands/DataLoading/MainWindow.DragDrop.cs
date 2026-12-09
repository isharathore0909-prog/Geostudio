using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace GeoStudio
{
    public partial class MainWindow
    {
        private static readonly HashSet<string> DropRasterExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".tif", ".tiff", ".ecw", ".jp2", ".j2k", ".img", ".sid",
            ".dem", ".asc", ".vrt", ".nc",
            ".jpg", ".jpeg", ".png", ".bmp", ".webp"
        };

        private static readonly HashSet<string> DropVectorExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".geojson", ".json", ".shp", ".gpkg", ".kml"
        };

        private static readonly HashSet<string> DropLidarExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".las", ".laz"
        };

        private static readonly HashSet<string> DropIgnoredSidecarExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".dbf", ".shx", ".prj", ".cpg", ".sbn", ".sbx", ".qix", ".fix",
            ".tfw", ".jgw", ".pgw", ".bpw", ".wld", ".ovr", ".aux", ".xml"
        };

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
            {
                e.Handled = true;
                _ = Dispatcher.InvokeAsync(() => OpenDroppedFilesAsync(paths));
            }
        }

        public async Task OpenDroppedFilesAsync(IEnumerable<string> rawPaths)
        {
            var distinctPaths = rawPaths
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (distinctPaths.Count == 0) return;

            int openedCount = 0;
            var unsupported = new List<string>();
            var failed = new List<string>();

            foreach (string path in distinctPaths)
            {
                if (!File.Exists(path))
                {
                    // Skip directories or missing paths
                    continue;
                }

                string ext = Path.GetExtension(path);
                if (string.IsNullOrEmpty(ext))
                {
                    unsupported.Add(Path.GetFileName(path));
                    continue;
                }

                if (DropIgnoredSidecarExtensions.Contains(ext) ||
                    path.EndsWith(".aux.xml", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    if (DropRasterExtensions.Contains(ext))
                    {
                        await LoadRasterFile(path);
                        openedCount++;
                    }
                    else if (DropVectorExtensions.Contains(ext))
                    {
                        await LoadVectorFileAsync(path);
                        openedCount++;
                    }
                    else if (DropLidarExtensions.Contains(ext))
                    {
                        await LoadLidarFile(path);
                        openedCount++;
                    }
                    else
                    {
                        unsupported.Add(Path.GetFileName(path));
                    }
                }
                catch (Exception ex)
                {
                    failed.Add($"{Path.GetFileName(path)} ({ex.Message})");
                }
            }

            if (failed.Count > 0)
            {
                TxtStatus.Text = $"Drop completed ({openedCount} opened); failed: {string.Join(", ", failed)}";
            }
            else if (unsupported.Count > 0)
            {
                TxtStatus.Text = openedCount > 0
                    ? $"Opened {openedCount} file(s); skipped unsupported: {string.Join(", ", unsupported)}"
                    : $"Unsupported file type(s): {string.Join(", ", unsupported)}";
            }
        }
    }
}
