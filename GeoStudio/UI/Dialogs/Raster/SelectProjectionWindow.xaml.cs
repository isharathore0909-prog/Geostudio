using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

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
        private bool _initializing = true;

        public SelectProjectionWindow(string currentEpsg)
        {
            InitializeComponent();
            SelectedEpsg = string.IsNullOrWhiteSpace(currentEpsg) ? "EPSG:4326" : currentEpsg.Trim();
            SelectedDescription = "Geographic (Latitude/Longitude) / WGS84 / arc deg";

            PopulateZones();
            SelectFromEpsg(SelectedEpsg);
            _initializing = false;
            UpdateProjectionState();
        }

        private void PopulateZones()
        {
            ComboZone.Items.Clear();
            for (int z = 1; z <= 60; z++)
            {
                int minLon = (z - 1) * 6 - 180;
                int maxLon = minLon + 6;
                string lonRange = $"{FmtLon(minLon)} - {FmtLon(maxLon)}";
                ComboZone.Items.Add(new ComboBoxItem { Content = $"{z} ({lonRange} - Northern Hemisphere)", Tag = z });
            }
            for (int z = 1; z <= 60; z++)
            {
                int minLon = (z - 1) * 6 - 180;
                int maxLon = minLon + 6;
                string lonRange = $"{FmtLon(minLon)} - {FmtLon(maxLon)}";
                ComboZone.Items.Add(new ComboBoxItem { Content = $"-{z} ({lonRange} - Southern Hemisphere)", Tag = -z });
            }
        }

        private static string FmtLon(int lon) => lon < 0 ? $"{Math.Abs(lon)}°W" : (lon > 0 ? $"{lon}°E" : "0°");

        private void SelectFromEpsg(string epsg)
        {
            if (int.TryParse(epsg.Replace("EPSG:", "", StringComparison.OrdinalIgnoreCase).Trim(), out int code))
            {
                if (code == 4326)
                {
                    ComboProjection.SelectedIndex = 0; // Geographic
                    ComboUnits.SelectedIndex = 0; // ARC DEGREES
                    return;
                }
                if (code >= 32601 && code <= 32660)
                {
                    ComboProjection.SelectedIndex = 1; // UTM
                    SelectZoneTag(code - 32600);
                    ComboUnits.SelectedIndex = 1; // METERS
                    return;
                }
                if (code >= 32701 && code <= 32760)
                {
                    ComboProjection.SelectedIndex = 1; // UTM
                    SelectZoneTag(-(code - 32700));
                    ComboUnits.SelectedIndex = 1; // METERS
                    return;
                }
                if (code == 24378) { ComboProjection.SelectedIndex = 2; ComboDatum.SelectedIndex = 2; ComboUnits.SelectedIndex = 1; return; }
                if (code == 24379) { ComboProjection.SelectedIndex = 3; ComboDatum.SelectedIndex = 2; ComboUnits.SelectedIndex = 1; return; }
                if (code == 3857) { ComboProjection.SelectedIndex = 4; ComboUnits.SelectedIndex = 1; return; }
            }

            ComboProjection.SelectedIndex = 0;
            ComboUnits.SelectedIndex = 0;
        }

        private void SelectZoneTag(int zoneTag)
        {
            foreach (ComboBoxItem item in ComboZone.Items)
            {
                if (item.Tag is int z && z == zoneTag)
                {
                    ComboZone.SelectedItem = item;
                    return;
                }
            }
        }

        private void ComboProjection_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_initializing) return;
            if ((ComboProjection.SelectedItem as ComboBoxItem)?.Tag as string == "UTM")
            {
                if (ComboZone.SelectedItem == null) SelectZoneTag(43);
                ComboUnits.SelectedIndex = 1;
            }
            else if ((ComboProjection.SelectedItem as ComboBoxItem)?.Tag as string == "GEO")
            {
                ComboUnits.SelectedIndex = 0;
            }
            else
            {
                ComboUnits.SelectedIndex = 1;
            }
            UpdateProjectionState();
        }

        private void ComboZone_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_initializing) UpdateProjectionState();
        }

        private void ComboDatum_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_initializing) UpdateProjectionState();
        }

        private void UpdateProjectionState()
        {
            string projTag = (ComboProjection.SelectedItem as ComboBoxItem)?.Tag as string ?? "GEO";
            ComboZone.IsEnabled = projTag == "UTM";

            var rows = new List<ProjectionParamRow>();
            if (projTag == "GEO")
            {
                SelectedEpsg = "EPSG:4326";
                TxtEpsgLabel.Text = "EPSG: 4326  (GCS_WGS_1984)";
                SelectedDescription = "Geographic (Latitude/Longitude) / WGS84 / arc deg";
                rows.Add(new ProjectionParamRow { Attribute = "SEMI-MAJOR AXIS (m)", Value = "6378137" });
                rows.Add(new ProjectionParamRow { Attribute = "INVERSE FLATTENING", Value = "298.257223563" });
                rows.Add(new ProjectionParamRow { Attribute = "PRIME MERIDIAN", Value = "0" });
            }
            else if (projTag == "UTM")
            {
                int zone = (ComboZone.SelectedItem as ComboBoxItem)?.Tag is int z ? z : 43;
                bool north = zone > 0;
                int absZ = Math.Abs(zone);
                int epsgCode = (north ? 32600 : 32700) + absZ;
                int centralMeridian = (absZ - 1) * 6 - 180 + 3;
                int falseNorthing = north ? 0 : 10000000;

                SelectedEpsg = $"EPSG:{epsgCode}";
                TxtEpsgLabel.Text = $"EPSG: {epsgCode}  (WGS_1984_UTM_Zone_{absZ}{(north ? "N" : "S")})";
                SelectedDescription = $"UTM Zone {absZ}{(north ? "N" : "S")} / WGS84 / meters";

                rows.Add(new ProjectionParamRow { Attribute = "SCALE FACTOR", Value = "0.9996" });
                rows.Add(new ProjectionParamRow { Attribute = "CENTRAL MERIDIAN", Value = centralMeridian.ToString(CultureInfo.InvariantCulture) });
                rows.Add(new ProjectionParamRow { Attribute = "ORIGIN LATITUDE", Value = "0" });
                rows.Add(new ProjectionParamRow { Attribute = "FALSE EASTING (m)", Value = "500000" });
                rows.Add(new ProjectionParamRow { Attribute = "FALSE NORTHING (m)", Value = falseNorthing.ToString(CultureInfo.InvariantCulture) });
            }
            else
            {
                SelectedEpsg = projTag;
                string label = (ComboProjection.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? projTag;
                TxtEpsgLabel.Text = $"{projTag}  ({label})";
                SelectedDescription = $"{label} / meters";
                rows.Add(new ProjectionParamRow { Attribute = "EPSG CODE", Value = projTag });
            }

            GridParams.ItemsSource = rows;
        }

        private void BtnSearchEpsg_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Window
            {
                Title = "Search by EPSG Code",
                Width = 300, Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this, ResizeMode = ResizeMode.NoResize,
                Background = Background
            };
            var sp = new StackPanel { Margin = new Thickness(14) };
            sp.Children.Add(new TextBlock { Text = "Enter EPSG Code (e.g. 4326, 32643, 32644):", Margin = new Thickness(0, 0, 0, 6) });
            var txt = new TextBox { Height = 24, Text = SelectedEpsg.Replace("EPSG:", ""), Margin = new Thickness(0, 0, 0, 12) };
            sp.Children.Add(txt);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "OK", Width = 70, Height = 24, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Cancel", Width = 70, Height = 24, IsCancel = true };
            ok.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
            btns.Children.Add(ok); btns.Children.Add(cancel);
            sp.Children.Add(btns);
            dlg.Content = sp;

            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(txt.Text))
            {
                string raw = txt.Text.Trim();
                string epsg = raw.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase) ? raw.ToUpperInvariant() : $"EPSG:{raw}";
                _initializing = true;
                SelectFromEpsg(epsg);
                _initializing = false;
                UpdateProjectionState();
                if (!SelectedEpsg.Equals(epsg, StringComparison.OrdinalIgnoreCase))
                {
                    SelectedEpsg = epsg;
                    TxtEpsgLabel.Text = epsg;
                    SelectedDescription = $"Custom Projection ({epsg})";
                }
            }
        }

        private void BtnLoadPrj_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Title = "Load Projection (.prj)", Filter = "Projection Files (*.prj)|*.prj|All Files (*.*)|*.*" };
            if (dlg.ShowDialog() == true)
            {
                string wkt = File.ReadAllText(dlg.FileName);
                var m = Regex.Match(wkt, @"UTM_Zone_(\d+)([NS])", RegexOptions.IgnoreCase);
                if (m.Success && int.TryParse(m.Groups[1].Value, out int z))
                {
                    int code = (m.Groups[2].Value.Equals("N", StringComparison.OrdinalIgnoreCase) ? 32600 : 32700) + z;
                    _initializing = true;
                    SelectFromEpsg($"EPSG:{code}");
                    _initializing = false;
                    UpdateProjectionState();
                }
                else if (wkt.Contains("GCS_WGS_1984", StringComparison.OrdinalIgnoreCase))
                {
                    _initializing = true;
                    SelectFromEpsg("EPSG:4326");
                    _initializing = false;
                    UpdateProjectionState();
                }
            }
        }

        private void BtnSavePrj_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog { Title = "Save Projection (.prj)", Filter = "Projection Files (*.prj)|*.prj", FileName = SelectedEpsg.Replace(":", "_") + ".prj" };
            if (dlg.ShowDialog() == true)
            {
                File.WriteAllText(dlg.FileName, $"# {SelectedDescription}\n{SelectedEpsg}\n");
            }
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void BtnHelp_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("Choose the coordinate system of your Ground Control Points (e.g. Geographic WGS84 for Lat/Lon, or UTM Zone 43N/44N for meters).", "Projection Help", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
