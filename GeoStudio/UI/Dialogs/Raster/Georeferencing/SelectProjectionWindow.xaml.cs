using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OSGeo.OSR;

namespace GeoStudio.UI.Dialogs.Raster
{
    public class ProjectionParamRow
    {
        public string Attribute { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
    }

    public partial class SelectProjectionWindow : Window
    {
        public string SelectedEpsg { get; private set; }
        public string SelectedDescription { get; private set; }

        private readonly List<DatumDefinition> _datums;
        private readonly ObservableCollection<ProjectionParamRow> _paramRows = new();
        private bool _initializing = true;
        private string? _overrideCustomCrs;
        private string? _overrideCustomLabel;

        public SelectProjectionWindow(string currentEpsg)
        {
            InitializeComponent();
            SelectedEpsg = string.IsNullOrWhiteSpace(currentEpsg) ? "EPSG:4326" : currentEpsg.Trim();
            SelectedDescription = "Geographic (Latitude/Longitude) / WGS84 / arc deg";

            _datums = SelectProjectionCatalog.CreateDefaultDatums();
            GridParams.ItemsSource = _paramRows;

            PopulateProjections();
            PopulateDatums();
            SelectFromCrs(SelectedEpsg);

            _initializing = false;
            UpdateProjectionState();
        }

        private void PopulateProjections()
        {
            ComboProjection.Items.Clear();
            foreach (var p in SelectProjectionCatalog.Projections)
            {
                ComboProjection.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
            }
        }

        private void PopulateDatums()
        {
            ComboDatum.Items.Clear();
            foreach (var d in _datums)
            {
                ComboDatum.Items.Add(new ComboBoxItem { Content = d.Name, Tag = d });
            }
            if (ComboDatum.Items.Count > 0) ComboDatum.SelectedIndex = 0;
        }

        private void PopulateUnits(bool isGeographic)
        {
            string? prevKey = (ComboUnits.SelectedItem as ComboBoxItem)?.Tag is UnitDefinition u ? u.Key : null;
            ComboUnits.Items.Clear();
            var list = isGeographic ? SelectProjectionCatalog.AngularUnits : SelectProjectionCatalog.LinearUnits;
            foreach (var unit in list)
            {
                ComboUnits.Items.Add(new ComboBoxItem { Content = unit.Name, Tag = unit });
            }
            if (!string.IsNullOrEmpty(prevKey))
            {
                foreach (ComboBoxItem item in ComboUnits.Items)
                {
                    if (item.Tag is UnitDefinition ud && ud.Key == prevKey)
                    {
                        ComboUnits.SelectedItem = item;
                        return;
                    }
                }
            }
            if (ComboUnits.Items.Count > 0) ComboUnits.SelectedIndex = 0;
        }

        private void PopulateZones(ProjectionDefinition proj)
        {
            ComboZone.Items.Clear();
            var zones = SelectProjectionCatalog.BuildZonesFor(proj);
            foreach (var z in zones)
            {
                ComboZone.Items.Add(new ComboBoxItem { Content = z.Label, Tag = z });
            }
            ComboZone.IsEnabled = zones.Count > 0;
            if (zones.Count > 0)
            {
                if (proj.ZoneKind == ProjectionZoneKind.Utm)
                    SelectZoneNumber(43);
                else
                    ComboZone.SelectedIndex = 0;
            }
        }

        private void SelectProjectionByKey(string key)
        {
            foreach (ComboBoxItem item in ComboProjection.Items)
            {
                if (item.Tag is ProjectionDefinition p && string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    ComboProjection.SelectedItem = item;
                    return;
                }
            }
            if (ComboProjection.Items.Count > 0) ComboProjection.SelectedIndex = 0;
        }

        private void SelectDatumByKey(string key)
        {
            foreach (ComboBoxItem item in ComboDatum.Items)
            {
                if (item.Tag is DatumDefinition d && string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    ComboDatum.SelectedItem = item;
                    return;
                }
            }
        }

        private void SelectZoneNumber(int zoneNumber)
        {
            foreach (ComboBoxItem item in ComboZone.Items)
            {
                if (item.Tag is ZoneOption z && z.ZoneNumber == zoneNumber)
                {
                    ComboZone.SelectedItem = item;
                    return;
                }
            }
            if (ComboZone.Items.Count > 0) ComboZone.SelectedIndex = 0;
        }

        private void SelectFromCrs(string crs)
        {
            _overrideCustomCrs = null;
            _overrideCustomLabel = null;

            if (int.TryParse(crs.Replace("EPSG:", "", StringComparison.OrdinalIgnoreCase).Trim(), out int code))
            {
                if (code == 4326)
                {
                    SelectProjectionByKey("GEO");
                    var proj = GetSelectedProjection();
                    PopulateZones(proj);
                    SelectDatumByKey("WGS84");
                    PopulateUnits(true);
                    return;
                }
                if (code >= 32601 && code <= 32660)
                {
                    SelectProjectionByKey("UTM");
                    var proj = GetSelectedProjection();
                    PopulateZones(proj);
                    SelectZoneNumber(code - 32600);
                    SelectDatumByKey("WGS84");
                    PopulateUnits(false);
                    return;
                }
                if (code >= 32701 && code <= 32760)
                {
                    SelectProjectionByKey("UTM");
                    var proj = GetSelectedProjection();
                    PopulateZones(proj);
                    SelectZoneNumber(-(code - 32700));
                    SelectDatumByKey("WGS84");
                    PopulateUnits(false);
                    return;
                }

                // Check fixed EPSG projections in catalog
                foreach (ComboBoxItem item in ComboProjection.Items)
                {
                    if (item.Tag is ProjectionDefinition p && p.FixedEpsg == code)
                    {
                        ComboProjection.SelectedItem = item;
                        PopulateZones(p);
                        SelectDatumByKey(p.DefaultDatumKey);
                        PopulateUnits(p.IsGeographic);
                        return;
                    }
                }

                // Fallback: try OSR lookup for any other EPSG code
                if (TryApplyOsrEpsg(code))
                    return;
            }

            // Try parsing PROJ / WKT string with OSR
            if (!string.IsNullOrWhiteSpace(crs) && !crs.Equals("EPSG:4326", StringComparison.OrdinalIgnoreCase))
            {
                if (TryApplyOsrUserInput(crs, null))
                    return;
            }

            SelectProjectionByKey("GEO");
            PopulateZones(GetSelectedProjection());
            SelectDatumByKey("WGS84");
            PopulateUnits(true);
        }

        private ProjectionDefinition GetSelectedProjection() =>
            (ComboProjection.SelectedItem as ComboBoxItem)?.Tag as ProjectionDefinition
            ?? SelectProjectionCatalog.Projections[0];

        private DatumDefinition GetSelectedDatum() =>
            (ComboDatum.SelectedItem as ComboBoxItem)?.Tag as DatumDefinition
            ?? _datums[0];

        private UnitDefinition GetSelectedUnit(bool isGeographic) =>
            (ComboUnits.SelectedItem as ComboBoxItem)?.Tag as UnitDefinition
            ?? (isGeographic ? SelectProjectionCatalog.AngularUnits[0] : SelectProjectionCatalog.LinearUnits[0]);

        private void ComboProjection_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_initializing) return;
            _overrideCustomCrs = null;
            _overrideCustomLabel = null;

            var proj = GetSelectedProjection();
            _initializing = true;
            PopulateZones(proj);
            SelectDatumByKey(proj.DefaultDatumKey);
            PopulateUnits(proj.IsGeographic);
            _initializing = false;

            LoadDefaultParamsForCurrentSelection();
            UpdateProjectionState();
        }

        private void ComboZone_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_initializing) return;
            _overrideCustomCrs = null;
            _overrideCustomLabel = null;
            LoadDefaultParamsForCurrentSelection();
            UpdateProjectionState();
        }

        private void ComboDatum_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_initializing) return;
            _overrideCustomCrs = null;
            _overrideCustomLabel = null;
            UpdateEllipsoidRowsInParams();
            UpdateProjectionState();
        }

        private void ComboUnits_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_initializing) return;
            _overrideCustomCrs = null;
            _overrideCustomLabel = null;
            UpdateProjectionState();
        }

        private void GridParams_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (_initializing || e.EditAction != DataGridEditAction.Commit) return;
            _overrideCustomCrs = null;
            _overrideCustomLabel = null;
            Dispatcher.BeginInvoke(new Action(UpdateProjectionState), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void LoadDefaultParamsForCurrentSelection()
        {
            var proj = GetSelectedProjection();
            var datum = GetSelectedDatum();
            _paramRows.Clear();

            if (proj.IsGeographic)
            {
                _paramRows.Add(new ProjectionParamRow
                {
                    Attribute = "CENTRAL LONGITUDE",
                    Value = proj.DefaultParams.TryGetValue("CENTRAL LONGITUDE", out var cl) ? cl : "0"
                });
                _paramRows.Add(new ProjectionParamRow { Attribute = "SEMI-MAJOR AXIS (m)", Value = datum.SemiMajor });
                _paramRows.Add(new ProjectionParamRow { Attribute = "INVERSE FLATTENING", Value = datum.InvFlattening });
                return;
            }

            if (proj.ZoneKind == ProjectionZoneKind.Utm || proj.ZoneKind == ProjectionZoneKind.AmgMga)
            {
                int z = (ComboZone.SelectedItem as ComboBoxItem)?.Tag is ZoneOption zo ? zo.ZoneNumber : 43;
                bool north = z > 0;
                int absZ = Math.Abs(z);
                int cm = (absZ - 1) * 6 - 180 + 3;
                int fn = north ? 0 : 10000000;
                _paramRows.Add(new ProjectionParamRow { Attribute = "SCALE FACTOR", Value = "0.9996" });
                _paramRows.Add(new ProjectionParamRow { Attribute = "CENTRAL MERIDIAN", Value = cm.ToString(CultureInfo.InvariantCulture) });
                _paramRows.Add(new ProjectionParamRow { Attribute = "ORIGIN LATITUDE", Value = "0" });
                _paramRows.Add(new ProjectionParamRow { Attribute = "FALSE EASTING (m)", Value = "500000" });
                _paramRows.Add(new ProjectionParamRow { Attribute = "FALSE NORTHING (m)", Value = fn.ToString(CultureInfo.InvariantCulture) });
                return;
            }

            if ((ComboZone.SelectedItem as ComboBoxItem)?.Tag is ZoneOption zoneOpt && !string.IsNullOrEmpty(zoneOpt.ProjOverride))
            {
                PopulateParamsFromProjString(zoneOpt.ProjOverride);
                return;
            }

            foreach (var kv in proj.DefaultParams)
            {
                _paramRows.Add(new ProjectionParamRow { Attribute = kv.Key, Value = kv.Value });
            }
        }

        private void UpdateEllipsoidRowsInParams()
        {
            var datum = GetSelectedDatum();
            foreach (var row in _paramRows)
            {
                if (row.Attribute == "SEMI-MAJOR AXIS (m)") row.Value = datum.SemiMajor;
                else if (row.Attribute == "INVERSE FLATTENING") row.Value = datum.InvFlattening;
            }
            GridParams.Items.Refresh();
        }

        private void UpdateProjectionState()
        {
            if (_paramRows.Count == 0 && _overrideCustomCrs == null)
                LoadDefaultParamsForCurrentSelection();

            if (!string.IsNullOrEmpty(_overrideCustomCrs))
            {
                SelectedEpsg = _overrideCustomCrs;
                TxtEpsgLabel.Text = _overrideCustomLabel ?? _overrideCustomCrs;
                SelectedDescription = TxtEpsgLabel.Text;
                return;
            }

            var proj = GetSelectedProjection();
            var datum = GetSelectedDatum();
            var unit = GetSelectedUnit(proj.IsGeographic);
            var zoneOpt = (ComboZone.SelectedItem as ComboBoxItem)?.Tag as ZoneOption;

            bool isDefaultUnit = proj.IsGeographic ? unit.Key == "DEG" : unit.Key == "M";
            bool isDefaultDatum = string.Equals(datum.Key, proj.DefaultDatumKey, StringComparison.OrdinalIgnoreCase);

            if (proj.IsGeographic)
            {
                string centralLon = GetParamValue("CENTRAL LONGITUDE", "0");
                bool isZeroPrime = centralLon == "0" || centralLon == "0.0";
                if (isDefaultDatum && isDefaultUnit && isZeroPrime)
                {
                    SelectedEpsg = "EPSG:4326";
                    TxtEpsgLabel.Text = "EPSG: 4326  (GCS_WGS_1984)";
                    SelectedDescription = $"Geographic (Latitude/Longitude) / {datum.Name} / {unit.ShortLabel}";
                }
                else
                {
                    SelectedEpsg = $"+proj=longlat {datum.ProjArgs} +pm={centralLon} +no_defs";
                    TxtEpsgLabel.Text = $"Geographic  ({datum.Name})";
                    SelectedDescription = $"Geographic (Latitude/Longitude) / {datum.Name} / {unit.ShortLabel}";
                }
                return;
            }

            if (proj.ZoneKind == ProjectionZoneKind.Utm)
            {
                int z = zoneOpt?.ZoneNumber ?? 43;
                bool north = z > 0;
                int absZ = Math.Abs(z);
                int epsgCode = (north ? 32600 : 32700) + absZ;

                if (datum.Key == "WGS84" && isDefaultUnit && !ParamsModifiedFromUtmDefaults(absZ, north))
                {
                    SelectedEpsg = $"EPSG:{epsgCode}";
                    TxtEpsgLabel.Text = $"EPSG: {epsgCode}  (WGS_1984_UTM_Zone_{absZ}{(north ? "N" : "S")})";
                }
                else
                {
                    string southFlag = north ? "" : " +south";
                    SelectedEpsg = $"+proj=utm +zone={absZ}{southFlag} {datum.ProjArgs} +units={unit.ProjUnit} +no_defs";
                    TxtEpsgLabel.Text = $"UTM Zone {absZ}{(north ? "N" : "S")}  ({datum.Name})";
                }
                SelectedDescription = $"UTM Zone {absZ}{(north ? "N" : "S")} / {datum.Name} / {unit.ShortLabel}";
                return;
            }

            if (zoneOpt?.EpsgCode is int zEpsg && isDefaultDatum && isDefaultUnit)
            {
                SelectedEpsg = $"EPSG:{zEpsg}";
                TxtEpsgLabel.Text = $"EPSG: {zEpsg}  ({proj.Name} - {zoneOpt.Label})";
                SelectedDescription = $"{proj.Name} ({zoneOpt.Label}) / {datum.Name} / {unit.ShortLabel}";
                return;
            }

            if (proj.FixedEpsg is int fEpsg && isDefaultDatum && isDefaultUnit)
            {
                SelectedEpsg = $"EPSG:{fEpsg}";
                TxtEpsgLabel.Text = $"EPSG: {fEpsg}  ({proj.FixedEpsgLabel ?? proj.Name})";
                SelectedDescription = $"{proj.Name} / {datum.Name} / {unit.ShortLabel}";
                return;
            }

            // Build custom PROJ4 string from current projection, datum, units, and parameters
            SelectedEpsg = BuildProjStringFromParams(proj, datum, unit);
            TxtEpsgLabel.Text = $"{proj.Name}  ({datum.Name})";
            SelectedDescription = $"{proj.Name} / {datum.Name} / {unit.ShortLabel}";
        }

        private bool ParamsModifiedFromUtmDefaults(int absZ, bool north)
        {
            int cm = (absZ - 1) * 6 - 180 + 3;
            int fn = north ? 0 : 10000000;
            return GetParamValue("SCALE FACTOR", "0.9996") != "0.9996"
                || GetParamValue("CENTRAL MERIDIAN", cm.ToString(CultureInfo.InvariantCulture)) != cm.ToString(CultureInfo.InvariantCulture)
                || GetParamValue("ORIGIN LATITUDE", "0") != "0"
                || GetParamValue("FALSE EASTING (m)", "500000") != "500000"
                || GetParamValue("FALSE NORTHING (m)", fn.ToString(CultureInfo.InvariantCulture)) != fn.ToString(CultureInfo.InvariantCulture);
        }

        private string GetParamValue(string attr, string fallback)
        {
            var row = _paramRows.FirstOrDefault(r => r.Attribute.Equals(attr, StringComparison.OrdinalIgnoreCase));
            return row != null && !string.IsNullOrWhiteSpace(row.Value) ? row.Value.Trim() : fallback;
        }

        private string BuildProjStringFromParams(ProjectionDefinition proj, DatumDefinition datum, UnitDefinition unit)
        {
            var sb = new StringBuilder($"+proj={proj.ProjMethod}");
            foreach (var r in _paramRows)
            {
                string val = r.Value?.Trim() ?? "0";
                switch (r.Attribute.ToUpperInvariant())
                {
                    case "CENTRAL MERIDIAN":
                    case "CENTRAL LONGITUDE":
                        sb.Append($" +lon_0={val}"); break;
                    case "ORIGIN LATITUDE":
                        sb.Append($" +lat_0={val}"); break;
                    case "STANDARD PARALLEL 1":
                        sb.Append($" +lat_1={val}"); break;
                    case "STANDARD PARALLEL 2":
                        sb.Append($" +lat_2={val}"); break;
                    case "TRUE SCALE LATITUDE":
                        sb.Append($" +lat_ts={val}"); break;
                    case "SCALE FACTOR":
                        sb.Append(proj.ProjMethod == "lcc" ? $" +k_0={val}" : $" +k={val}"); break;
                    case "FALSE EASTING (m)":
                        sb.Append($" +x_0={val}"); break;
                    case "FALSE NORTHING (m)":
                        sb.Append($" +y_0={val}"); break;
                    case "AZIMUTH":
                        sb.Append($" +alpha={val}"); break;
                }
            }
            sb.Append($" {datum.ProjArgs} +units={unit.ProjUnit} +no_defs");
            return sb.ToString();
        }

        private void PopulateParamsFromProjString(string projStr)
        {
            _paramRows.Clear();
            void AddIfPresent(string token, string label)
            {
                var m = Regex.Match(projStr, $@"\+{token}=([^\s]+)");
                if (m.Success) _paramRows.Add(new ProjectionParamRow { Attribute = label, Value = m.Groups[1].Value });
            }
            AddIfPresent("k", "SCALE FACTOR");
            AddIfPresent("k_0", "SCALE FACTOR");
            AddIfPresent("lat_1", "STANDARD PARALLEL 1");
            AddIfPresent("lat_2", "STANDARD PARALLEL 2");
            AddIfPresent("lon_0", "CENTRAL MERIDIAN");
            AddIfPresent("lat_0", "ORIGIN LATITUDE");
            AddIfPresent("x_0", "FALSE EASTING (m)");
            AddIfPresent("y_0", "FALSE NORTHING (m)");
        }

        private bool TryApplyOsrEpsg(int epsgCode)
        {
            try
            {
                GeoStudio.Raster.GdalCacheManager.Initialize();
                using var srs = new SpatialReference("");
                if (srs.ImportFromEPSG(epsgCode) != 0) return false;
                ApplyOsrSpatialReference(srs, $"EPSG:{epsgCode}", $"EPSG: {epsgCode}  ({srs.GetName()})");
                return true;
            }
            catch
            {
                return false;
            }
        }

        private bool TryApplyOsrUserInput(string input, string? explicitLabel)
        {
            try
            {
                GeoStudio.Raster.GdalCacheManager.Initialize();
                using var srs = new SpatialReference("");
                if (srs.SetFromUserInput(input) != 0) return false;
                srs.AutoIdentifyEPSG();
                string? authName = srs.GetAuthorityName(null);
                string? authCode = srs.GetAuthorityCode(null);
                string crsValue = (!string.IsNullOrEmpty(authName) && !string.IsNullOrEmpty(authCode))
                    ? $"{authName}:{authCode}"
                    : input;
                string label = explicitLabel ?? (!string.IsNullOrEmpty(authCode)
                    ? $"EPSG: {authCode}  ({srs.GetName()})"
                    : srs.GetName());
                ApplyOsrSpatialReference(srs, crsValue, label);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void ApplyOsrSpatialReference(SpatialReference srs, string crsValue, string label)
        {
            bool isGeo = srs.IsGeographic() == 1;
            _initializing = true;
            PopulateUnits(isGeo);
            ComboZone.Items.Clear();
            ComboZone.IsEnabled = false;

            string datumName = srs.GetAttrValue("DATUM", 0) ?? "";
            if (datumName.Contains("WGS", StringComparison.OrdinalIgnoreCase)) SelectDatumByKey("WGS84");
            else if (datumName.Contains("Kalianpur", StringComparison.OrdinalIgnoreCase)) SelectDatumByKey("KALIANPUR");
            else if (datumName.Contains("Everest", StringComparison.OrdinalIgnoreCase)) SelectDatumByKey("EVEREST");
            else if (datumName.Contains("NAD83", StringComparison.OrdinalIgnoreCase) || datumName.Contains("North_American_Datum_1983", StringComparison.OrdinalIgnoreCase)) SelectDatumByKey("NAD83");

            _paramRows.Clear();
            if (isGeo)
            {
                SelectProjectionByKey("GEO");
                _paramRows.Add(new ProjectionParamRow { Attribute = "CENTRAL LONGITUDE", Value = "0" });
                _paramRows.Add(new ProjectionParamRow { Attribute = "SEMI-MAJOR AXIS (m)", Value = srs.GetSemiMajor().ToString(CultureInfo.InvariantCulture) });
                _paramRows.Add(new ProjectionParamRow { Attribute = "INVERSE FLATTENING", Value = srs.GetInvFlattening().ToString(CultureInfo.InvariantCulture) });
            }
            else
            {
                string projName = srs.GetAttrValue("PROJECTION", 0) ?? "";
                if (projName.Contains("Transverse_Mercator", StringComparison.OrdinalIgnoreCase)) SelectProjectionByKey("TMERC");
                else if (projName.Contains("Lambert_Conformal_Conic", StringComparison.OrdinalIgnoreCase)) SelectProjectionByKey("LCC");
                else if (projName.Contains("Albers", StringComparison.OrdinalIgnoreCase)) SelectProjectionByKey("ALBERS");
                else if (projName.Contains("Mercator", StringComparison.OrdinalIgnoreCase)) SelectProjectionByKey("MERC");

                void AddParm(string osrName, string displayName)
                {
                    double val = srs.GetProjParm(osrName, double.NaN);
                    if (!double.IsNaN(val))
                        _paramRows.Add(new ProjectionParamRow { Attribute = displayName, Value = val.ToString(CultureInfo.InvariantCulture) });
                }
                AddParm("scale_factor", "SCALE FACTOR");
                AddParm("standard_parallel_1", "STANDARD PARALLEL 1");
                AddParm("standard_parallel_2", "STANDARD PARALLEL 2");
                AddParm("central_meridian", "CENTRAL MERIDIAN");
                AddParm("latitude_of_origin", "ORIGIN LATITUDE");
                AddParm("false_easting", "FALSE EASTING (m)");
                AddParm("false_northing", "FALSE NORTHING (m)");
                if (_paramRows.Count == 0)
                    _paramRows.Add(new ProjectionParamRow { Attribute = "CRS", Value = crsValue });
            }

            _overrideCustomCrs = crsValue;
            _overrideCustomLabel = label;
            _initializing = false;
            UpdateProjectionState();
        }

        private void BtnSearchEpsg_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Window
            {
                Title = "Search by EPSG Code",
                Width = 340, Height = 160,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this, ResizeMode = ResizeMode.NoResize,
                Background = Background
            };
            var sp = new StackPanel { Margin = new Thickness(14) };
            sp.Children.Add(new TextBlock { Text = "Enter EPSG Code (e.g. 4326, 32643, 32644, 24378, 3857):", Margin = new Thickness(0, 0, 0, 6) });
            var txt = new TextBox { Height = 24, Text = SelectedEpsg.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase) ? SelectedEpsg.Substring(5) : "", Margin = new Thickness(0, 0, 0, 12) };
            sp.Children.Add(txt);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "OK", Width = 72, Height = 24, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Cancel", Width = 72, Height = 24, IsCancel = true };
            ok.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
            btns.Children.Add(ok); btns.Children.Add(cancel);
            sp.Children.Add(btns);
            dlg.Content = sp;

            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(txt.Text))
            {
                string raw = txt.Text.Trim().Replace("EPSG:", "", StringComparison.OrdinalIgnoreCase).Trim();
                if (!int.TryParse(raw, out int code))
                {
                    MessageBox.Show("Please enter a valid numeric EPSG code (e.g. 4326, 32643).", "Invalid EPSG Code", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _initializing = true;
                SelectFromCrs($"EPSG:{code}");
                _initializing = false;
                UpdateProjectionState();
            }
        }

        private void BtnAddDatum_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Window
            {
                Title = "Add Custom Datum",
                Width = 340, Height = 250,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this, ResizeMode = ResizeMode.NoResize,
                Background = Background
            };

            var grid = new Grid { Margin = new Thickness(14) };
            for (int i = 0; i < 6; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            void AddRow(int row, string label, out TextBox box, string def)
            {
                var lbl = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) };
                box = new TextBox { Height = 22, Text = def, Margin = new Thickness(0, 0, 0, 6) };
                Grid.SetRow(lbl, row); Grid.SetColumn(lbl, 0);
                Grid.SetRow(box, row); Grid.SetColumn(box, 1);
                grid.Children.Add(lbl); grid.Children.Add(box);
            }

            AddRow(0, "Datum Name:", out var txtName, "Custom Datum");
            AddRow(1, "Semi-Major Axis (m):", out var txtA, "6378137");
            AddRow(2, "Inverse Flattening:", out var txtRf, "298.257223563");
            AddRow(3, "Shift dX,dY,dZ (m):", out var txtShift, "0,0,0");

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var ok = new Button { Content = "Add", Width = 72, Height = 24, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Cancel", Width = 72, Height = 24, IsCancel = true };
            ok.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
            btns.Children.Add(ok); btns.Children.Add(cancel);
            Grid.SetRow(btns, 5); Grid.SetColumnSpan(btns, 2);
            grid.Children.Add(btns);
            dlg.Content = grid;

            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(txtName.Text))
            {
                string name = txtName.Text.Trim();
                string a = txtA.Text.Trim();
                string rf = txtRf.Text.Trim();
                string shift = txtShift.Text.Trim();
                string towgs = string.IsNullOrWhiteSpace(shift) ? "" : $" +towgs84={shift},0,0,0,0";
                var custom = new DatumDefinition
                {
                    Name = name,
                    Key = "CUSTOM_" + Guid.NewGuid().ToString("N")[..6],
                    SemiMajor = a,
                    InvFlattening = rf,
                    ProjArgs = $"+a={a} +rf={rf}{towgs}"
                };
                _datums.Add(custom);
                var item = new ComboBoxItem { Content = custom.Name, Tag = custom };
                ComboDatum.Items.Add(item);
                ComboDatum.SelectedItem = item;
            }
        }

        private void BtnLoadPrj_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Title = "Load Projection (.prj)", Filter = "Projection Files (*.prj)|*.prj|All Files (*.*)|*.*" };
            if (dlg.ShowDialog() != true) return;

            string content = File.ReadAllText(dlg.FileName).Trim();
            if (string.IsNullOrWhiteSpace(content)) return;

            // Handle simple comment + EPSG file or full WKT/PROJ
            var epsgLine = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                                  .FirstOrDefault(l => l.Trim().StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase));
            if (epsgLine != null)
            {
                _initializing = true;
                SelectFromCrs(epsgLine.Trim());
                _initializing = false;
                UpdateProjectionState();
                return;
            }

            if (!TryApplyOsrUserInput(content, null))
            {
                MessageBox.Show("Could not parse the selected projection file.", "Load Projection", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnSavePrj_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Title = "Save Projection (.prj)",
                Filter = "Projection Files (*.prj)|*.prj",
                FileName = (SelectedEpsg.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase) ? SelectedEpsg.Replace(":", "_") : "projection") + ".prj"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                GeoStudio.Raster.GdalCacheManager.Initialize();
                using var srs = new SpatialReference("");
                if (srs.SetFromUserInput(SelectedEpsg) == 0)
                {
                    srs.MorphToESRI();
                    srs.ExportToWkt(out string wkt, null);
                    if (!string.IsNullOrWhiteSpace(wkt))
                    {
                        File.WriteAllText(dlg.FileName, wkt);
                        return;
                    }
                }
            }
            catch { }

            File.WriteAllText(dlg.FileName, $"# {SelectedDescription}\n{SelectedEpsg}\n");
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void BtnHelp_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show(
                "Choose the coordinate system of your Ground Control Points:\n\n" +
                "• Select Projection (e.g. Geographic, UTM, Albers Conic, India Zone, etc.)\n" +
                "• Select Zone (when applicable, e.g. UTM -60..60)\n" +
                "• Select Datum or click Add Datum... for custom ellipsoid/shift\n" +
                "• Choose Planar Units or edit Parameters directly in the table\n" +
                "• Or use Search by EPSG Code / Load From File (.prj)",
                "Projection Help", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
