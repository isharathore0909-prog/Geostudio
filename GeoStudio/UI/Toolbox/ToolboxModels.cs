using System;
using System.Collections.ObjectModel;

namespace GeoStudio.UI.Toolbox
{
    public class ToolboxAlgorithm
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Icon { get; set; } = "⚙️";
        public string Description { get; set; } = string.Empty;
        public Action<MainWindow> Launch { get; set; } = _ => { };

        public string SearchText => $"{Name} {Category} {Description}".ToLowerInvariant();
    }

    public class ToolboxCategoryGroup
    {
        public string Name { get; set; } = string.Empty;
        public string Icon { get; set; } = "📁";
        public bool IsExpanded { get; set; } = false;
        public ObservableCollection<ToolboxAlgorithm> Algorithms { get; set; } = new();
        public int Count => Algorithms.Count;
    }
}
