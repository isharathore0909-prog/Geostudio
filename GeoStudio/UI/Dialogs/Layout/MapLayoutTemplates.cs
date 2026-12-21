using System.Collections.Generic;

namespace GeoStudio.UI.Dialogs.Layout
{
    public static class LayoutTemplateFactory
    {
        public static List<LayoutElementModel> CreateTemplate(string templateName, double pageWidthMm, double pageHeightMm)
        {
            var items = new List<LayoutElementModel>();
            double m = 10.0;

            switch (templateName)
            {
                case "A3 Survey / Engineering":
                case "A4 Landscape Classic":
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.Rectangle,
                        Name = "Page Neatline",
                        XMm = m, YMm = m,
                        WidthMm = pageWidthMm - 2 * m,
                        HeightMm = pageHeightMm - 2 * m,
                        BackgroundHex = "#00FFFFFF",
                        BorderHex = "#1E293B",
                        BorderThickness = 1.4
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.MapFrame,
                        Name = "Main Map Frame",
                        XMm = m + 4, YMm = m + 18,
                        WidthMm = pageWidthMm - 2 * m - 62,
                        HeightMm = pageHeightMm - 2 * m - 26,
                        BorderHex = "#334155",
                        BorderThickness = 1.0,
                        GridStyle = MapGridStyle.Graticule,
                        ShowGridLabels = true,
                        ShowGridLines = true
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.Text,
                        Name = "Map Title",
                        XMm = m + 4, YMm = m + 3,
                        WidthMm = pageWidthMm - 2 * m - 8,
                        HeightMm = 12,
                        Text = "{title}",
                        FontSize = 18,
                        IsBold = true,
                        BackgroundHex = "#00FFFFFF",
                        BorderThickness = 0
                    });
                    double sideX = pageWidthMm - m - 54;
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.NorthArrow,
                        Name = "North Arrow",
                        XMm = sideX + 17, YMm = m + 20,
                        WidthMm = 20, HeightMm = 22,
                        BackgroundHex = "#00FFFFFF",
                        BorderThickness = 0
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.Legend,
                        Name = "Legend",
                        XMm = sideX, YMm = m + 46,
                        WidthMm = 50, HeightMm = pageHeightMm - 2 * m - 90,
                        Text = "LEGEND",
                        FontSize = 10,
                        BackgroundHex = "#F8FAFC",
                        BorderHex = "#CBD5E1",
                        BorderThickness = 0.8
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.ScaleBar,
                        Name = "Scale Bar",
                        XMm = sideX, YMm = pageHeightMm - m - 38,
                        WidthMm = 50, HeightMm = 14,
                        FontSize = 8.5,
                        BackgroundHex = "#FFFFFF",
                        BorderThickness = 0
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.Text,
                        Name = "Metadata Block",
                        XMm = sideX, YMm = pageHeightMm - m - 22,
                        WidthMm = 50, HeightMm = 18,
                        Text = "Scale: {scale}\nCRS: {crs}\nDate: {date}",
                        FontSize = 8.5,
                        ForegroundHex = "#475569",
                        BackgroundHex = "#F8FAFC",
                        BorderHex = "#CBD5E1",
                        BorderThickness = 0.6
                    });
                    break;

                case "Portrait Report":
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.Rectangle,
                        Name = "Page Neatline",
                        XMm = m, YMm = m,
                        WidthMm = pageWidthMm - 2 * m,
                        HeightMm = pageHeightMm - 2 * m,
                        BackgroundHex = "#00FFFFFF",
                        BorderHex = "#1E293B",
                        BorderThickness = 1.2
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.Text,
                        Name = "Report Title",
                        XMm = m + 4, YMm = m + 4,
                        WidthMm = pageWidthMm - 2 * m - 8,
                        HeightMm = 12,
                        Text = "{title}",
                        FontSize = 18,
                        IsBold = true,
                        BackgroundHex = "#00FFFFFF",
                        BorderThickness = 0
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.MapFrame,
                        Name = "Main Map Frame",
                        XMm = m + 4, YMm = m + 18,
                        WidthMm = pageWidthMm - 2 * m - 8,
                        HeightMm = pageHeightMm - 2 * m - 74,
                        BorderHex = "#334155",
                        BorderThickness = 1.0,
                        GridStyle = MapGridStyle.Graticule,
                        ShowGridLabels = true,
                        ShowGridLines = false
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.Legend,
                        Name = "Legend",
                        XMm = m + 4, YMm = pageHeightMm - m - 52,
                        WidthMm = (pageWidthMm - 2 * m - 12) * 0.58,
                        HeightMm = 48,
                        Text = "LEGEND",
                        FontSize = 9.5,
                        BackgroundHex = "#F8FAFC",
                        BorderHex = "#CBD5E1",
                        BorderThickness = 0.8
                    });
                    double rightColX = m + 8 + (pageWidthMm - 2 * m - 12) * 0.58;
                    double rightColW = (pageWidthMm - 2 * m - 12) * 0.42;
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.NorthArrow,
                        Name = "North Arrow",
                        XMm = rightColX + rightColW - 22, YMm = pageHeightMm - m - 52,
                        WidthMm = 18, HeightMm = 20,
                        BackgroundHex = "#00FFFFFF",
                        BorderThickness = 0
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.ScaleBar,
                        Name = "Scale Bar",
                        XMm = rightColX, YMm = pageHeightMm - m - 30,
                        WidthMm = rightColW, HeightMm = 12,
                        FontSize = 8.5,
                        BackgroundHex = "#FFFFFF",
                        BorderThickness = 0
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.Text,
                        Name = "Map Info",
                        XMm = rightColX, YMm = pageHeightMm - m - 17,
                        WidthMm = rightColW, HeightMm = 13,
                        Text = "Scale: {scale} | {crs} | {date}",
                        FontSize = 8,
                        ForegroundHex = "#475569",
                        BackgroundHex = "#00FFFFFF",
                        BorderThickness = 0
                    });
                    break;

                default: // "Clean Map + Legend"
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.MapFrame,
                        Name = "Main Map Frame",
                        XMm = m, YMm = m,
                        WidthMm = pageWidthMm - 2 * m,
                        HeightMm = pageHeightMm - 2 * m,
                        BorderHex = "#1E293B",
                        BorderThickness = 1.2,
                        GridStyle = MapGridStyle.None
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.Text,
                        Name = "Floating Title",
                        XMm = m + 6, YMm = m + 6,
                        WidthMm = System.Math.Min(135, pageWidthMm - 2 * m - 36), HeightMm = 15,
                        Text = "{title}",
                        FontSize = 13.5,
                        IsBold = true,
                        BackgroundHex = "#EBFFFFFF",
                        BorderHex = "#CBD5E1",
                        BorderThickness = 0.8
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.NorthArrow,
                        Name = "North Arrow",
                        XMm = pageWidthMm - m - 24, YMm = m + 6,
                        WidthMm = 18, HeightMm = 20,
                        BackgroundHex = "#EBFFFFFF",
                        BorderHex = "#CBD5E1",
                        BorderThickness = 0.6
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.ScaleBar,
                        Name = "Scale Bar",
                        XMm = m + 6, YMm = pageHeightMm - m - 20,
                        WidthMm = 54, HeightMm = 14,
                        FontSize = 8.5,
                        BackgroundHex = "#EBFFFFFF",
                        BorderHex = "#CBD5E1",
                        BorderThickness = 0.6
                    });
                    items.Add(new LayoutElementModel
                    {
                        Kind = LayoutItemKind.Legend,
                        Name = "Floating Legend",
                        XMm = pageWidthMm - m - 56, YMm = pageHeightMm - m - 64,
                        WidthMm = 50, HeightMm = 58,
                        Text = "LEGEND",
                        FontSize = 9.5,
                        BackgroundHex = "#EBFFFFFF",
                        BorderHex = "#CBD5E1",
                        BorderThickness = 0.8
                    });
                    break;
            }

            return items;
        }
    }
}
