using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class ScaleBarGalleryWindow : Window
    {
        private sealed record StyleInfo(ScaleBarStyle Style, string Category, string Title, string Description);

        private static readonly StyleInfo[] Catalog =
        {
            new(ScaleBarStyle.Alternating, "Rectangular Scale Bars", "Alternating Scale Bar", "Alternating black and white segments."),
            new(ScaleBarStyle.SingleBar, "Rectangular Scale Bars", "Single Bar", "Single continuous rectangular bar."),
            new(ScaleBarStyle.Double, "Rectangular Scale Bars", "Double Alternating", "Two rows of alternating segments."),
            new(ScaleBarStyle.SubdividedBar, "Rectangular Scale Bars", "Subdivided Bar", "Major divisions with smaller subdivisions."),
            new(ScaleBarStyle.GraduatedBar, "Rectangular Scale Bars", "Graduated Bar", "Graduated distance segments."),
            new(ScaleBarStyle.Hollow, "Rectangular Scale Bars", "Outlined Bar", "Hollow segments with outlines."),

            new(ScaleBarStyle.SingleLine, "Line-Based Scale Bars", "Line Scale", "Horizontal baseline with vertical division ticks."),
            new(ScaleBarStyle.GraduatedLine, "Line-Based Scale Bars", "Graduated Line", "Baseline with major and subdivision ticks."),
            new(ScaleBarStyle.TickedLine, "Line-Based Scale Bars", "Tick Scale", "Centerline with ticks extending above and below."),
            new(ScaleBarStyle.EndpointLine, "Line-Based Scale Bars", "Endpoint Line", "Minimalist line with vertical end brackets."),
            new(ScaleBarStyle.RulerScale, "Line-Based Scale Bars", "Ruler Scale", "Dense ruler-style graduation ticks."),
            new(ScaleBarStyle.DoubleLine, "Line-Based Scale Bars", "Double Line Scale", "Parallel top and bottom rails with ticks."),

            new(ScaleBarStyle.SteppedLine, "Advanced Cartographic Scale Bars", "Stepped Scale", "Alternating stepped horizontal segments."),
            new(ScaleBarStyle.Hatching, "Advanced Cartographic Scale Bars", "Hatching Scale", "Alternating diagonal hatched segments."),
            new(ScaleBarStyle.Gradient, "Advanced Cartographic Scale Bars", "Gradient Scale", "Smooth gradient fill with division lines."),
            new(ScaleBarStyle.Multicolor, "Advanced Cartographic Scale Bars", "Multicolor Scale", "Distinct cartographic color segments."),
            new(ScaleBarStyle.Circular, "Advanced Cartographic Scale Bars", "Circular Scale", "Radial arc dial with division ticks."),
            new(ScaleBarStyle.Vertical, "Advanced Cartographic Scale Bars", "Vertical Scale", "Upright vertical scale bar with labels.")
        };

        public ScaleBarStyle SelectedStyle { get; private set; }

        public ScaleBarGalleryWindow(ScaleBarStyle currentStyle)
        {
            InitializeComponent();
            SelectedStyle = currentStyle;
            BuildGallery(currentStyle);
        }

        public static string GetStyleDisplayName(ScaleBarStyle style) =>
            Catalog.FirstOrDefault(c => c.Style == style)?.Title ?? style.ToString();

        public static Viewbox BuildStylePreview(ScaleBarStyle style, double barHeight = 7, double fontSize = 8.5)
        {
            var previewModel = new LayoutElementModel
            {
                Kind = LayoutItemKind.ScaleBar,
                ScaleBarStyle = style,
                ScaleBarUnits = "km",
                ScaleBarDivisions = 4,
                ScaleBarSubdivisions = 2,
                ScaleBarBarHeight = barHeight,
                FontSize = fontSize,
                WidthMm = style is ScaleBarStyle.Circular or ScaleBarStyle.Vertical ? 30 : 62,
                HeightMm = style is ScaleBarStyle.Circular or ScaleBarStyle.Vertical ? 26 : 14,
                BackgroundHex = "#00FFFFFF",
                BorderThickness = 0
            };
            return new Viewbox
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                Child = MapLayoutElementRenderer.BuildScaleBarVisual(previewModel, 100.0)
            };
        }

        private void BuildGallery(ScaleBarStyle currentStyle)
        {
            foreach (var group in Catalog.GroupBy(c => c.Category))
            {
                GalleryRoot.Children.Add(new TextBlock
                {
                    Text = group.Key,
                    FontSize = 13.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = MapLayoutElementRenderer.ColorBrush(15, 23, 42),
                    Margin = new Thickness(0, 6, 0, 8)
                });

                var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 12) };
                foreach (var item in group)
                {
                    grid.Children.Add(BuildCard(item, item.Style == currentStyle));
                }
                GalleryRoot.Children.Add(grid);
            }
        }

        private Border BuildCard(StyleInfo info, bool isSelected)
        {
            var previewBox = new Border
            {
                Height = 68,
                Background = Brushes.White,
                BorderBrush = MapLayoutElementRenderer.ColorBrush(226, 232, 240),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 4, 8, 4),
                Child = BuildStylePreview(info.Style)
            };

            var stack = new StackPanel();
            stack.Children.Add(previewBox);
            stack.Children.Add(new TextBlock
            {
                Text = info.Title,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = MapLayoutElementRenderer.ColorBrush(15, 23, 42),
                Margin = new Thickness(2, 7, 2, 1)
            });
            stack.Children.Add(new TextBlock
            {
                Text = info.Description,
                FontSize = 11,
                Foreground = MapLayoutElementRenderer.ColorBrush(100, 116, 139),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(2, 0, 2, 0)
            });

            var card = new Border
            {
                Margin = new Thickness(0, 0, 10, 10),
                Padding = new Thickness(8),
                CornerRadius = new CornerRadius(8),
                Background = isSelected ? MapLayoutElementRenderer.ColorBrush(224, 242, 254) : Brushes.White,
                BorderBrush = isSelected ? MapLayoutElementRenderer.ColorBrush(2, 132, 199) : MapLayoutElementRenderer.ColorBrush(203, 213, 225),
                BorderThickness = new Thickness(isSelected ? 2 : 1),
                Cursor = Cursors.Hand,
                Child = stack
            };

            card.MouseLeftButtonUp += (_, _) =>
            {
                SelectedStyle = info.Style;
                DialogResult = true;
                Close();
            };

            return card;
        }
    }
}
