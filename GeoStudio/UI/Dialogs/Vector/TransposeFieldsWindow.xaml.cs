using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using GeoStudio.Models;
using GeoStudio.UI.Services;

namespace GeoStudio.UI.Dialogs
{
    public partial class TransposeFieldsWindow : Window
    {
        private readonly List<LayerItem> _vectorLayers;
        private readonly Action<string>? _onTransposeReady;
        private string? _customInputFilePath;
        private string? _lastInputPath;

        private const string OutputFileFilter =
            "CSV Files (*.csv)|*.csv|" +
            "GeoJSON Dataset (*.geojson)|*.geojson|" +
            "JSON Array (*.json)|*.json|" +
            "TSV (Tab-Separated) (*.tsv)|*.tsv|" +
            "GeoPackage (*.gpkg)|*.gpkg|" +
            "ESRI Shapefile (*.shp)|*.shp|" +
            "All Files (*.*)|*.*";

        public TransposeFieldsWindow(List<LayerItem> vectorLayers, LayerItem? selectedLayer = null, Action<string>? onTransposeReady = null)
        {
            InitializeComponent();
            _vectorLayers = vectorLayers ?? new List<LayerItem>();
            _onTransposeReady = onTransposeReady;

            PopulateLayerCombo(selectedLayer);
        }

        private void PopulateLayerCombo(LayerItem? selectedLayer)
        {
            ComboInputLayer.Items.Clear();
            foreach (var l in _vectorLayers)
            {
                var item = new ComboBoxItem
                {
                    Content = $"📁  {l.Name} ({(l.FeatureCount > 0 ? $"{l.FeatureCount:N0} features" : "Vector")})",
                    Tag = l.FilePath,
                    DataContext = l
                };
                ComboInputLayer.Items.Add(item);
                if (selectedLayer != null && (l.Id == selectedLayer.Id || l.FilePath == selectedLayer.FilePath))
                {
                    ComboInputLayer.SelectedItem = item;
                }
            }

            if (ComboInputLayer.SelectedItem == null && ComboInputLayer.Items.Count > 0)
            {
                ComboInputLayer.SelectedIndex = 0;
            }
        }

        private void ComboInputLayer_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var item = ComboInputLayer.SelectedItem as ComboBoxItem;
            var layer = item?.DataContext as LayerItem;
            string? filePath = layer?.FilePath ?? (item?.Tag as string);
            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
            {
                LoadFieldsFromPath(filePath);
            }
        }

        private void BtnBrowseInput_Click(object sender, RoutedEventArgs e)
        {
            if (FileDialogHelper.PromptOpen("All Vector & Tabular Files (*.geojson;*.json;*.csv;*.shp)|*.geojson;*.json;*.csv;*.shp|GeoJSON (*.geojson)|*.geojson|CSV Files (*.csv)|*.csv|All Files (*.*)|*.*", "Select Vector Dataset to Transpose") is { } file)
            {
                _customInputFilePath = file;
                ComboInputLayer.Items.Insert(0, new ComboBoxItem { Content = $"📄  {Path.GetFileName(file)}", Tag = file, IsSelected = true });
                ComboInputLayer.SelectedIndex = 0;
                LoadFieldsFromPath(file);
            }
        }

        private void LoadFieldsFromPath(string filePath)
        {
            _lastInputPath = filePath;
            ListAvailableFields.Items.Clear();
            ListTransposeFields.Items.Clear();
            ListKeepFields.Items.Clear();

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            var discoveredFields = new List<string>();

            try
            {
                if (ext == ".csv")
                {
                    using var reader = new StreamReader(filePath);
                    string? headerLine = reader.ReadLine();
                    if (!string.IsNullOrEmpty(headerLine))
                    {
                        var parts = headerLine.Split(new[] { ',', ';', '\t' });
                        foreach (var p in parts)
                        {
                            string clean = p.Trim('\"', ' ', '\r', '\n');
                            if (!string.IsNullOrWhiteSpace(clean)) discoveredFields.Add(clean);
                        }
                    }
                }
                else if (ext == ".geojson" || ext == ".json")
                {
                    using var fs = File.OpenRead(filePath);
                    using var doc = JsonDocument.Parse(fs);
                    if (doc.RootElement.TryGetProperty("features", out var feats) && feats.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var feat in feats.EnumerateArray())
                        {
                            if (feat.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
                            {
                                foreach (var p in props.EnumerateObject())
                                {
                                    if (!discoveredFields.Contains(p.Name, StringComparer.OrdinalIgnoreCase))
                                    {
                                        discoveredFields.Add(p.Name);
                                    }
                                }
                            }
                            if (discoveredFields.Count > 0) break;
                        }
                    }
                }
                else
                {
                    // Attempt OGR reflection if MaxRev.Gdal is loaded
                    try
                    {
                        using var ds = OSGeo.OGR.Ogr.Open(filePath, 0);
                        if (ds != null && ds.GetLayerCount() > 0)
                        {
                            var lyr = ds.GetLayerByIndex(0);
                            var defn = lyr.GetLayerDefn();
                            int count = defn.GetFieldCount();
                            for (int i = 0; i < count; i++)
                            {
                                discoveredFields.Add(defn.GetFieldDefn(i).GetName());
                            }
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Error reading fields: {ex.Message}";
            }

            // Fallback: check if the LayerItem has AttributeFields
            if (discoveredFields.Count == 0 && ComboInputLayer.SelectedItem is ComboBoxItem cbi && cbi.DataContext is LayerItem li && li.AttributeFields.Count > 0)
            {
                discoveredFields.AddRange(li.AttributeFields);
            }

            foreach (var f in discoveredFields)
            {
                if (f.Equals("fid", StringComparison.OrdinalIgnoreCase) || f.Equals("ogc_fid", StringComparison.OrdinalIgnoreCase))
                    continue;
                ListAvailableFields.Items.Add(f);
            }

            TxtStatus.Text = $"Found {ListAvailableFields.Items.Count} fields available for transpose.";
        }

        private void BtnAddTranspose_Click(object sender, RoutedEventArgs e)
        {
            var selected = ListAvailableFields.SelectedItems.Cast<object>().ToList();
            foreach (var item in selected)
            {
                string val = item.ToString() ?? "";
                if (!ListTransposeFields.Items.Contains(val) && !ListKeepFields.Items.Contains(val))
                {
                    ListTransposeFields.Items.Add(val);
                }
            }
        }

        private void BtnAddKeep_Click(object sender, RoutedEventArgs e)
        {
            var selected = ListAvailableFields.SelectedItems.Cast<object>().ToList();
            foreach (var item in selected)
            {
                string val = item.ToString() ?? "";
                if (!ListTransposeFields.Items.Contains(val) && !ListKeepFields.Items.Contains(val))
                {
                    ListKeepFields.Items.Add(val);
                }
            }
        }

        private void BtnRemoveField_Click(object sender, RoutedEventArgs e)
        {
            var selTrans = ListTransposeFields.SelectedItems.Cast<object>().ToList();
            foreach (var item in selTrans) ListTransposeFields.Items.Remove(item);

            var selKeep = ListKeepFields.SelectedItems.Cast<object>().ToList();
            foreach (var item in selKeep) ListKeepFields.Items.Remove(item);
        }

        private void TxtOutputPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TxtTempPlaceholder != null)
            {
                TxtTempPlaceholder.Visibility = string.IsNullOrWhiteSpace(TxtOutputPath.Text)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }

        private void BtnOutputOptions_Click(object sender, RoutedEventArgs e)
        {
            if (BtnOutputOptions.ContextMenu != null)
            {
                BtnOutputOptions.ContextMenu.PlacementTarget = BtnOutputOptions;
                BtnOutputOptions.ContextMenu.Placement = PlacementMode.Bottom;
                BtnOutputOptions.ContextMenu.IsOpen = true;
            }
        }

        private void MenuSaveTemp_Click(object sender, RoutedEventArgs e)
        {
            TxtOutputPath.Text = string.Empty;
        }

        private void MenuSaveToFile_Click(object sender, RoutedEventArgs e)
        {
            string baseName = !string.IsNullOrEmpty(_lastInputPath)
                ? Path.GetFileNameWithoutExtension(_lastInputPath)
                : "output";
            string defaultName = !string.IsNullOrWhiteSpace(TxtOutputPath.Text)
                ? Path.GetFileName(TxtOutputPath.Text.Trim())
                : $"{baseName}_transposed.csv";

            if (FileDialogHelper.PromptSave(OutputFileFilter, defaultName, "Save Transposed Output") is { } path)
            {
                TxtOutputPath.Text = path;
            }
        }

        private async void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            string? inputPath = _customInputFilePath;
            if (string.IsNullOrEmpty(inputPath) && ComboInputLayer.SelectedItem is ComboBoxItem item)
            {
                var layer = item.DataContext as LayerItem;
                inputPath = layer?.FilePath ?? (item.Tag as string);
            }

            if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath))
            {
                MessageBox.Show("Please select or browse a valid vector dataset.", "Transpose Fields", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var transposeFields = ListTransposeFields.Items.Cast<string>().ToList();
            if (transposeFields.Count == 0)
            {
                MessageBox.Show("Please add at least one field to the 'Fields to Transpose' list.", "Transpose Fields", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var keepFields = ListKeepFields.Items.Cast<string>().ToList();
            string transposedColName = string.IsNullOrWhiteSpace(TxtTransposedFieldName.Text) ? "Attribute" : TxtTransposedFieldName.Text.Trim();
            string valueColName = string.IsNullOrWhiteSpace(TxtValueFieldName.Text) ? "Value" : TxtValueFieldName.Text.Trim();

            string outputPath = TxtOutputPath.Text.Trim();
            bool isTemporary = string.IsNullOrEmpty(outputPath);
            if (isTemporary)
            {
                string inputExt = Path.GetExtension(inputPath).ToLowerInvariant();
                string tempExt = (inputExt == ".geojson" || inputExt == ".json" || inputExt == ".shp" || inputExt == ".gpkg")
                    ? ".geojson"
                    : ".csv";
                outputPath = Path.Combine(Path.GetTempPath(), $"GeoStudio_transposed_{Guid.NewGuid():N}{tempExt}");
            }

            BtnRun.IsEnabled = false;
            ProgressBarTranspose.Visibility = Visibility.Visible;
            TxtStatus.Text = "Running Transpose (Melt) operation...";

            try
            {
                int rowCount = await Task.Run(() => ExecuteTransposition(inputPath, transposeFields, keepFields, transposedColName, valueColName, outputPath));

                ProgressBarTranspose.Visibility = Visibility.Collapsed;
                string destLabel = isTemporary ? "temporary file" : Path.GetFileName(outputPath);
                TxtStatus.Text = $"✓ Completed: {rowCount:N0} transposed rows written to {destLabel}";

                if (ChkOpenOutput.IsChecked == true && _onTransposeReady != null)
                {
                    _onTransposeReady.Invoke(outputPath);
                    Close();
                }
                else
                {
                    string message = isTemporary
                        ? $"Transpose Fields Completed Successfully!\n\nOutput Rows: {rowCount:N0}\nSaved to temporary file."
                        : $"Transpose Fields Completed Successfully!\n\nOutput Rows: {rowCount:N0}\nDestination: {outputPath}";

                    MessageBox.Show(message, "Transpose Fields", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                ProgressBarTranspose.Visibility = Visibility.Collapsed;
                TxtStatus.Text = $"Error: {ex.Message}";
                MessageBox.Show($"Failed to transpose fields: {ex.Message}", "Transpose Fields Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnRun.IsEnabled = true;
            }
        }

        private sealed class InputRecord
        {
            public Dictionary<string, object?> Properties { get; } = new(StringComparer.OrdinalIgnoreCase);
            public string? GeometryJson { get; set; }
        }

        private static int ExecuteTransposition(
            string inputPath,
            List<string> transposeFields,
            List<string> keepFields,
            string transposedColName,
            string valueColName,
            string outputPath)
        {
            var records = ReadInputRecords(inputPath);
            if (records.Count == 0)
            {
                throw new InvalidOperationException("No records found in the input dataset.");
            }

            // Perform Melt / Transposition
            var outputRecords = new List<InputRecord>();
            foreach (var r in records)
            {
                foreach (var tf in transposeFields)
                {
                    var newRec = new InputRecord { GeometryJson = r.GeometryJson };
                    foreach (var kf in keepFields)
                    {
                        newRec.Properties[kf] = r.Properties.TryGetValue(kf, out var v) ? v : null;
                    }
                    newRec.Properties[transposedColName] = tf;
                    newRec.Properties[valueColName] = r.Properties.TryGetValue(tf, out var val) ? val : null;
                    outputRecords.Add(newRec);
                }
            }

            string outDir = Path.GetDirectoryName(outputPath) ?? "";
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            var allOutputHeaders = new List<string>(keepFields) { transposedColName, valueColName };
            string outExt = Path.GetExtension(outputPath).ToLowerInvariant();

            switch (outExt)
            {
                case ".geojson":
                    WriteGeoJson(outputPath, allOutputHeaders, outputRecords);
                    break;
                case ".json":
                    WriteJsonArray(outputPath, allOutputHeaders, outputRecords);
                    break;
                case ".tsv":
                    WriteDelimited(outputPath, allOutputHeaders, outputRecords, '\t');
                    break;
                case ".gpkg":
                case ".shp":
                    WriteOgrDataset(outputPath, outExt, allOutputHeaders, outputRecords);
                    break;
                default:
                    WriteDelimited(outputPath, allOutputHeaders, outputRecords, ',');
                    break;
            }

            return outputRecords.Count;
        }

        private static List<InputRecord> ReadInputRecords(string inputPath)
        {
            string ext = Path.GetExtension(inputPath).ToLowerInvariant();
            var records = new List<InputRecord>();

            if (ext == ".csv" || ext == ".tsv")
            {
                char[] delims = ext == ".tsv" ? new[] { '\t' } : new[] { ',', ';', '\t' };
                using var reader = new StreamReader(inputPath);
                string? header = reader.ReadLine();
                if (header != null)
                {
                    var cols = header.Split(delims).Select(c => c.Trim('\"', ' ')).ToArray();
                    string? line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        var vals = line.Split(delims);
                        var rec = new InputRecord();
                        for (int i = 0; i < cols.Length && i < vals.Length; i++)
                        {
                            rec.Properties[cols[i]] = vals[i].Trim('\"', ' ');
                        }
                        records.Add(rec);
                    }
                }
            }
            else if (ext == ".geojson" || ext == ".json")
            {
                using var fs = File.OpenRead(inputPath);
                using var doc = JsonDocument.Parse(fs);
                if (doc.RootElement.TryGetProperty("features", out var feats) && feats.ValueKind == JsonValueKind.Array)
                {
                    foreach (var feat in feats.EnumerateArray())
                    {
                        var rec = new InputRecord();
                        if (feat.TryGetProperty("geometry", out var geom) && geom.ValueKind != JsonValueKind.Null && geom.ValueKind != JsonValueKind.Undefined)
                        {
                            rec.GeometryJson = geom.GetRawText();
                        }
                        if (feat.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var p in props.EnumerateObject())
                            {
                                rec.Properties[p.Name] = p.Value.ValueKind switch
                                {
                                    JsonValueKind.String => p.Value.GetString(),
                                    JsonValueKind.Number => p.Value.GetRawText(),
                                    JsonValueKind.True => "true",
                                    JsonValueKind.False => "false",
                                    JsonValueKind.Null => null,
                                    _ => p.Value.GetRawText()
                                };
                            }
                        }
                        records.Add(rec);
                    }
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var elem in doc.RootElement.EnumerateArray())
                    {
                        if (elem.ValueKind != JsonValueKind.Object) continue;
                        var rec = new InputRecord();
                        foreach (var p in elem.EnumerateObject())
                        {
                            rec.Properties[p.Name] = p.Value.ValueKind == JsonValueKind.String
                                ? p.Value.GetString()
                                : (p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetRawText());
                        }
                        records.Add(rec);
                    }
                }
            }
            else
            {
                using var ds = OSGeo.OGR.Ogr.Open(inputPath, 0)
                    ?? throw new InvalidOperationException($"Unable to open dataset: {Path.GetFileName(inputPath)}");
                if (ds.GetLayerCount() > 0)
                {
                    var lyr = ds.GetLayerByIndex(0);
                    var defn = lyr.GetLayerDefn();
                    int count = defn.GetFieldCount();
                    lyr.ResetReading();
                    OSGeo.OGR.Feature? feat;
                    while ((feat = lyr.GetNextFeature()) != null)
                    {
                        using (feat)
                        {
                            var rec = new InputRecord();
                            var geom = feat.GetGeometryRef();
                            if (geom != null)
                            {
                                rec.GeometryJson = geom.ExportToJson(Array.Empty<string>());
                            }
                            for (int i = 0; i < count; i++)
                            {
                                string name = defn.GetFieldDefn(i).GetName();
                                rec.Properties[name] = feat.IsFieldNull(i) ? null : feat.GetFieldAsString(i);
                            }
                            records.Add(rec);
                        }
                    }
                }
            }

            return records;
        }

        private static void WriteDelimited(string outputPath, List<string> headers, List<InputRecord> records, char delimiter)
        {
            using var sw = new StreamWriter(outputPath, false, Encoding.UTF8);
            sw.WriteLine(string.Join(delimiter, headers.Select(h => $"\"{EscapeCsv(h)}\"")));

            foreach (var rec in records)
            {
                var lineVals = headers.Select(h =>
                {
                    string v = rec.Properties.TryGetValue(h, out var val) && val != null ? val.ToString() ?? "" : "";
                    return $"\"{EscapeCsv(v)}\"";
                });
                sw.WriteLine(string.Join(delimiter, lineVals));
            }
        }

        private static void WriteJsonArray(string outputPath, List<string> headers, List<InputRecord> records)
        {
            var rows = records.Select(rec =>
            {
                var dict = new Dictionary<string, object?>();
                foreach (var h in headers)
                {
                    dict[h] = rec.Properties.TryGetValue(h, out var val) ? val : null;
                }
                return dict;
            }).ToList();

            string json = JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(outputPath, json, Encoding.UTF8);
        }

        private static void WriteGeoJson(string outputPath, List<string> headers, List<InputRecord> records)
        {
            using var fs = File.Create(outputPath);
            using var writer = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true });

            writer.WriteStartObject();
            writer.WriteString("type", "FeatureCollection");
            writer.WriteStartArray("features");

            foreach (var rec in records)
            {
                writer.WriteStartObject();
                writer.WriteString("type", "Feature");

                writer.WritePropertyName("geometry");
                if (!string.IsNullOrWhiteSpace(rec.GeometryJson))
                {
                    using var geomDoc = JsonDocument.Parse(rec.GeometryJson);
                    geomDoc.RootElement.WriteTo(writer);
                }
                else
                {
                    writer.WriteNullValue();
                }

                writer.WriteStartObject("properties");
                foreach (var h in headers)
                {
                    if (rec.Properties.TryGetValue(h, out var val) && val != null)
                    {
                        writer.WriteString(h, val.ToString());
                    }
                    else
                    {
                        writer.WriteNull(h);
                    }
                }
                writer.WriteEndObject();

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        private static void WriteOgrDataset(string outputPath, string ext, List<string> headers, List<InputRecord> records)
        {
            string driverName = ext == ".gpkg" ? "GPKG" : "ESRI Shapefile";
            var driver = OSGeo.OGR.Ogr.GetDriverByName(driverName)
                ?? throw new InvalidOperationException($"OGR driver '{driverName}' is not available.");

            if (File.Exists(outputPath))
            {
                driver.DeleteDataSource(outputPath);
            }

            using var ds = driver.CreateDataSource(outputPath, Array.Empty<string>())
                ?? throw new InvalidOperationException($"Failed to create output dataset: {Path.GetFileName(outputPath)}");

            using var srs = new OSGeo.OSR.SpatialReference("");
            srs.ImportFromEPSG(4326);

            bool hasGeom = records.Any(r => !string.IsNullOrWhiteSpace(r.GeometryJson));
            var geomType = hasGeom ? OSGeo.OGR.wkbGeometryType.wkbUnknown : OSGeo.OGR.wkbGeometryType.wkbNone;

            var layer = ds.CreateLayer(Path.GetFileNameWithoutExtension(outputPath), hasGeom ? srs : null, geomType, Array.Empty<string>())
                ?? throw new InvalidOperationException("Failed to create output layer.");

            foreach (var h in headers)
            {
                using var fieldDefn = new OSGeo.OGR.FieldDefn(h, OSGeo.OGR.FieldType.OFTString);
                layer.CreateField(fieldDefn, 1);
            }

            var layerDefn = layer.GetLayerDefn();
            foreach (var rec in records)
            {
                using var feat = new OSGeo.OGR.Feature(layerDefn);
                if (!string.IsNullOrWhiteSpace(rec.GeometryJson))
                {
                    using var geom = OSGeo.OGR.Ogr.CreateGeometryFromJson(rec.GeometryJson);
                    if (geom != null)
                    {
                        feat.SetGeometry(geom);
                    }
                }

                for (int i = 0; i < headers.Count; i++)
                {
                    if (rec.Properties.TryGetValue(headers[i], out var val) && val != null)
                    {
                        feat.SetField(i, val.ToString());
                    }
                }

                layer.CreateFeature(feat);
            }

            ds.FlushCache();
        }

        private static string EscapeCsv(string s) => s.Replace("\"", "\"\"");

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
