using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using GeoStudio.Services;

namespace GeoStudio.UI.Dialogs.Layers
{
    public partial class SetLayerCrsWindow : Window
    {
        private readonly ObservableCollection<CrsCatalogEntry> _recentItems = new();
        private readonly List<CrsCatalogEntry> _allPredefined = new();
        private ICollectionView? _predefinedView;
        private CrsCatalogEntry? _selectedEntry;
        private CrsDetailsInfo? _currentDetails;
        private bool _isSyncingSelection;
        private bool _isNoCrsMode;

        public string SelectedCrs { get; private set; } = "EPSG:4326";
        public string SelectedCrsName { get; private set; } = "WGS 84";
        public string SelectedWkt { get; private set; } = string.Empty;

        public SetLayerCrsWindow(string? targetName, string? currentCrs = null, bool isProjectCrs = false)
        {
            InitializeComponent();

            Title = isProjectCrs
                ? "Project Properties - CRS"
                : string.IsNullOrWhiteSpace(targetName)
                    ? "Set CRS"
                    : $"Set CRS for {targetName}";

            SelectedCrs = string.IsNullOrWhiteSpace(currentCrs)
                ? "EPSG:4326"
                : CrsService.NormalizeAuthorityId(currentCrs);

            ListRecentCrs.ItemsSource = _recentItems;
            LoadCatalogAndRecent();
        }

        private void LoadCatalogAndRecent()
        {
            RefreshRecentList();

            _allPredefined.Clear();
            _allPredefined.AddRange(CrsService.GetPredefinedCrsList());

            _predefinedView = CollectionViewSource.GetDefaultView(_allPredefined);
            _predefinedView.Filter = PredefinedFilterPredicate;
            ApplyGrouping(grouped: true);
            ListPredefinedCrs.ItemsSource = _predefinedView;

            var initial = _allPredefined.FirstOrDefault(c =>
                              string.Equals(c.AuthorityId, SelectedCrs, StringComparison.OrdinalIgnoreCase))
                          ?? _recentItems.FirstOrDefault(c =>
                              string.Equals(c.AuthorityId, SelectedCrs, StringComparison.OrdinalIgnoreCase))
                          ?? _allPredefined.FirstOrDefault(c => c.AuthorityId == "EPSG:4326");

            if (initial != null)
            {
                SelectEntry(initial, fromRecent: false);
                ListPredefinedCrs.ScrollIntoView(initial);
            }
        }

        private void RefreshRecentList()
        {
            string filter = TxtFilter?.Text?.Trim() ?? string.Empty;
            var recent = CrsService.GetRecentCrsList();

            _recentItems.Clear();
            foreach (var item in recent)
            {
                if (string.IsNullOrEmpty(filter) ||
                    item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    item.AuthorityId.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    _recentItems.Add(item);
                }
            }
        }

        private bool PredefinedFilterPredicate(object obj)
        {
            if (obj is not CrsCatalogEntry entry) return false;

            if (ChkHideDeprecated?.IsChecked == true && entry.IsDeprecated)
                return false;

            string filter = TxtFilter?.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(filter))
                return true;

            return entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                   entry.AuthorityId.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                   entry.Code.Contains(filter, StringComparison.OrdinalIgnoreCase);
        }

        private void ApplyGrouping(bool grouped)
        {
            if (_predefinedView == null) return;
            using (_predefinedView.DeferRefresh())
            {
                _predefinedView.GroupDescriptions.Clear();
                if (grouped)
                {
                    _predefinedView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CrsCatalogEntry.GroupName)));
                }
            }
        }

        private void SelectEntry(CrsCatalogEntry entry, bool fromRecent)
        {
            _selectedEntry = entry;
            _isSyncingSelection = true;
            try
            {
                if (fromRecent)
                {
                    var match = _allPredefined.FirstOrDefault(c =>
                        string.Equals(c.AuthorityId, entry.AuthorityId, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        ListPredefinedCrs.SelectedItem = match;
                        ListPredefinedCrs.ScrollIntoView(match);
                    }
                }
                else
                {
                    var recentMatch = _recentItems.FirstOrDefault(c =>
                        string.Equals(c.AuthorityId, entry.AuthorityId, StringComparison.OrdinalIgnoreCase));
                    ListRecentCrs.SelectedItem = recentMatch;
                    ListPredefinedCrs.SelectedItem = entry;
                }
            }
            finally
            {
                _isSyncingSelection = false;
            }

            UpdatePropertiesPanel(entry);
        }

        private void UpdatePropertiesPanel(CrsCatalogEntry entry)
        {
            _currentDetails = CrsService.GetCrsDetails(entry);
            TxtPropTitle.Text = string.IsNullOrWhiteSpace(_currentDetails.Name)
                ? entry.AuthorityId
                : $"{entry.AuthorityId} — {_currentDetails.Name}";

            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(_currentDetails.Units))
                sb.AppendLine($"• Units: {_currentDetails.Units}");
            if (!string.IsNullOrWhiteSpace(_currentDetails.TypeLabel))
                sb.AppendLine($"• Type: {_currentDetails.TypeLabel}");
            if (!string.IsNullOrWhiteSpace(_currentDetails.Datum))
                sb.AppendLine($"• Datum: {_currentDetails.Datum}");
            if (!string.IsNullOrWhiteSpace(_currentDetails.Method))
                sb.AppendLine($"• Method: {_currentDetails.Method}");
            if (!string.IsNullOrWhiteSpace(_currentDetails.AreaOfUse))
                sb.AppendLine($"• Area of use: {_currentDetails.AreaOfUse}");
            if (!string.IsNullOrWhiteSpace(_currentDetails.Proj4))
                sb.AppendLine($"• PROJ: {_currentDetails.Proj4}");
            if (!string.IsNullOrWhiteSpace(_currentDetails.Wkt))
            {
                sb.AppendLine();
                sb.AppendLine("WKT:");
                sb.Append(_currentDetails.Wkt);
            }

            TxtPropBody.Text = sb.ToString().TrimEnd();
        }

        private void ComboCrsMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ComboCrsMode.SelectedItem is ComboBoxItem item)
            {
                _isNoCrsMode = string.Equals(item.Tag?.ToString(), "none", StringComparison.OrdinalIgnoreCase);
                if (MainCrsPanel != null)
                {
                    MainCrsPanel.IsEnabled = !_isNoCrsMode;
                    MainCrsPanel.Opacity = _isNoCrsMode ? 0.5 : 1.0;
                }
            }
        }

        private void TxtFilter_TextChanged(object sender, TextChangedEventArgs e)
        {
            string filter = TxtFilter.Text?.Trim() ?? string.Empty;
            BtnClearFilter.Visibility = string.IsNullOrEmpty(filter) ? Visibility.Collapsed : Visibility.Visible;

            RefreshRecentList();
            ApplyGrouping(grouped: string.IsNullOrEmpty(filter));
            _predefinedView?.Refresh();
        }

        private void BtnClearFilter_Click(object sender, RoutedEventArgs e)
        {
            TxtFilter.Text = string.Empty;
            TxtFilter.Focus();
        }

        private void ChkHideDeprecated_Changed(object sender, RoutedEventArgs e)
        {
            _predefinedView?.Refresh();
        }

        private void ListRecentCrs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncingSelection) return;
            if (ListRecentCrs.SelectedItem is CrsCatalogEntry entry)
            {
                SelectEntry(entry, fromRecent: true);
            }
        }

        private void ListPredefinedCrs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncingSelection) return;
            if (ListPredefinedCrs.SelectedItem is CrsCatalogEntry entry)
            {
                SelectEntry(entry, fromRecent: false);
            }
        }

        private void BtnRemoveRecent_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is Button btn && btn.Tag is string authId)
            {
                CrsService.RemoveRecentCrs(authId);
                RefreshRecentList();
            }
        }

        private void ListCrs_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (_selectedEntry != null)
            {
                ConfirmSelection();
            }
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            ConfirmSelection();
        }

        private void ConfirmSelection()
        {
            if (_isNoCrsMode)
            {
                SelectedCrs = string.Empty;
                SelectedCrsName = "Unknown CRS";
                SelectedWkt = string.Empty;
                DialogResult = true;
                Close();
                return;
            }

            if (_selectedEntry == null)
            {
                MessageBox.Show(this, "Please select a Coordinate Reference System.", "Set CRS", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SelectedCrs = _selectedEntry.AuthorityId;
            SelectedCrsName = _selectedEntry.Name;
            SelectedWkt = _currentDetails?.Wkt ?? string.Empty;

            CrsService.AddRecentCrs(SelectedCrs, SelectedCrsName);
            DialogResult = true;
            Close();
        }
    }
}
