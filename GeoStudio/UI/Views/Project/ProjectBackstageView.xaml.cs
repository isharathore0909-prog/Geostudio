using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GeoStudio.Services;

namespace GeoStudio.UI.Views.Project
{
    public partial class ProjectBackstageView : UserControl
    {
        private sealed class RecentProjectDisplayItem
        {
            public string Name { get; init; } = string.Empty;
            public string FilePath { get; init; } = string.Empty;
            public DateTime LastOpened { get; init; }
            public string FormattedDate => LastOpened.ToLocalTime().ToString("dd-MM-yyyy hh:mm tt");
        }

        private List<RecentProjectDisplayItem> _allRecent = new();
        private bool _sortByName;

        public MainWindow? OwnerWindow => Window.GetWindow(this) as MainWindow;

        public ProjectBackstageView()
        {
            InitializeComponent();
        }

        public void OpenBackstage(string defaultSection = "Open")
        {
            RefreshRecentProjects();
            RefreshProjectInfo();
            SelectSection(defaultSection);
            Visibility = Visibility.Visible;
        }

        public void CloseBackstage()
        {
            Visibility = Visibility.Collapsed;
            OwnerWindow?.ReturnFromProjectBackstage();
        }

        public void SelectSection(string section)
        {
            switch (section)
            {
                case "New":
                    if (NavNew != null) NavNew.IsChecked = true;
                    break;
                case "Info":
                    if (NavInfo != null) NavInfo.IsChecked = true;
                    break;
                case "Options":
                    if (NavOptions != null) NavOptions.IsChecked = true;
                    break;
                case "Help":
                    if (NavHelp != null) NavHelp.IsChecked = true;
                    break;
                case "About":
                    if (NavAbout != null) NavAbout.IsChecked = true;
                    break;
                default:
                    if (NavOpen != null) NavOpen.IsChecked = true;
                    break;
            }
            ShowSectionPanel(section);
        }

        private void ShowSectionPanel(string section)
        {
            if (PanelOpen == null) return;

            PanelOpen.Visibility = section == "Open" ? Visibility.Visible : Visibility.Collapsed;
            PanelNew.Visibility = section == "New" ? Visibility.Visible : Visibility.Collapsed;
            PanelInfo.Visibility = section == "Info" ? Visibility.Visible : Visibility.Collapsed;
            PanelOptions.Visibility = section == "Options" ? Visibility.Visible : Visibility.Collapsed;
            PanelHelp.Visibility = section == "Help" ? Visibility.Visible : Visibility.Collapsed;
            PanelAbout.Visibility = section == "About" ? Visibility.Visible : Visibility.Collapsed;

            if (section == "Info")
            {
                RefreshProjectInfo();
            }
            else if (section == "Open")
            {
                RefreshRecentProjects();
            }
        }

        public void RefreshRecentProjects()
        {
            var entries = ProjectService.GetRecentProjects();
            _allRecent = entries.Select(e => new RecentProjectDisplayItem
            {
                Name = string.IsNullOrWhiteSpace(e.Name) ? Path.GetFileNameWithoutExtension(e.FilePath) : e.Name,
                FilePath = e.FilePath,
                LastOpened = e.LastOpened
            }).ToList();

            ApplyRecentFilterAndSort();
        }

        private void ApplyRecentFilterAndSort()
        {
            if (RecentProjectsList == null || RecentProjectsGrid == null || EmptyRecentState == null) return;

            string query = TxtFindProject?.Text?.Trim() ?? string.Empty;
            IEnumerable<RecentProjectDisplayItem> filtered = _allRecent;

            if (!string.IsNullOrEmpty(query))
            {
                filtered = filtered.Where(p =>
                    p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.FilePath.Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            filtered = _sortByName
                ? filtered.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                : filtered.OrderByDescending(p => p.LastOpened);

            var list = filtered.ToList();
            RecentProjectsList.ItemsSource = list;
            RecentProjectsGrid.ItemsSource = list;

            bool isGrid = BtnGridView?.IsChecked == true;
            RecentProjectsList.Visibility = list.Count > 0 && !isGrid ? Visibility.Visible : Visibility.Collapsed;
            RecentProjectsGrid.Visibility = list.Count > 0 && isGrid ? Visibility.Visible : Visibility.Collapsed;
            EmptyRecentState.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshProjectInfo()
        {
            var owner = OwnerWindow;
            if (owner == null || TxtInfoProjectName == null) return;

            var summary = owner.GetProjectBackstageInfo();
            TxtInfoProjectName.Text = summary.Name;
            TxtInfoProjectPath.Text = string.IsNullOrWhiteSpace(summary.FilePath) ? "Not saved yet (Unsaved workspace)" : summary.FilePath;
            TxtInfoLayerCount.Text = summary.LayerCount.ToString();
            TxtInfoCrs.Text = summary.Crs;
            TxtInfoDirty.Text = summary.IsDirty ? "Unsaved changes" : "Up to date";
        }

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            CloseBackstage();
        }

        private void NavSection_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is string section)
            {
                ShowSectionPanel(section);
            }
        }

        private void TxtFindProject_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TxtFindWatermark != null)
            {
                TxtFindWatermark.Visibility = string.IsNullOrWhiteSpace(TxtFindProject.Text)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
            ApplyRecentFilterAndSort();
        }

        private void BtnSortProjects_Click(object sender, RoutedEventArgs e)
        {
            _sortByName = !_sortByName;
            if (BtnSortProjects != null)
            {
                BtnSortProjects.ToolTip = _sortByName ? "Sorted by Name (click for Date)" : "Sorted by Date (click for Name)";
            }
            ApplyRecentFilterAndSort();
        }

        private void ViewMode_Changed(object sender, RoutedEventArgs e)
        {
            ApplyRecentFilterAndSort();
        }

        private async void RecentProjectItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not string filePath) return;
            var owner = OwnerWindow;
            if (owner == null) return;

            if (!await owner.ConfirmSaveIfDirtyAsync()) return;
            CloseBackstage();
            await owner.OpenProjectFromPathAsync(filePath);
        }

        private async void BtnBrowseProject_Click(object sender, RoutedEventArgs e)
        {
            var owner = OwnerWindow;
            if (owner == null) return;

            CloseBackstage();
            owner.MenuOpenProject_Click(sender, e);
            await System.Threading.Tasks.Task.CompletedTask;
        }

        private void BtnNewBlankProject_Click(object sender, RoutedEventArgs e)
        {
            var owner = OwnerWindow;
            if (owner == null) return;

            CloseBackstage();
            owner.MenuNewProject_Click(sender, e);
        }

        private void BtnSaveProject_Click(object sender, RoutedEventArgs e)
        {
            OwnerWindow?.MenuSaveProject_Click(sender, e);
            RefreshProjectInfo();
        }

        private void BtnSaveProjectAs_Click(object sender, RoutedEventArgs e)
        {
            OwnerWindow?.MenuSaveProjectAs_Click(sender, e);
            RefreshProjectInfo();
        }

        private void BtnPrintLayout_Click(object sender, RoutedEventArgs e)
        {
            CloseBackstage();
            OwnerWindow?.BtnPrint_Click(sender, e);
        }

        private void BtnClearCache_Click(object sender, RoutedEventArgs e)
        {
            OwnerWindow?.MenuClearCache_Click(sender, e);
        }

        private void BtnExit_Click(object sender, RoutedEventArgs e)
        {
            OwnerWindow?.MenuExit_Click(sender, e);
        }
    }
}
