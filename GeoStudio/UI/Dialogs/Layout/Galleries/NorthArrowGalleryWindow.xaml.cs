using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GeoStudio.UI.Dialogs.Layout
{
    public partial class NorthArrowGalleryWindow : Window
    {
        private sealed record StyleInfo(NorthArrowStyle Style, string Category, string Title, string Description);

        private static readonly StyleInfo[] Catalog =
        {
            new(NorthArrowStyle.Classic, "Classic & Simple Arrows", "Classic Split", "Traditional half-filled cartographic pointer."),
            new(NorthArrowStyle.Modern, "Classic & Simple Arrows", "Modern Chevron", "Sleek swept-back arrowhead with N label."),
            new(NorthArrowStyle.MinimalN, "Classic & Simple Arrows", "Minimalist Block", "Clean solid block arrow with stem."),
            new(NorthArrowStyle.ThinLine, "Classic & Simple Arrows", "Thin Line Arrow", "Minimalist line shaft with open chevron."),
            new(NorthArrowStyle.DoubleArrow, "Classic & Simple Arrows", "Double Chevron", "Layered dual-chevron directional pointer."),
            new(NorthArrowStyle.Triangle, "Classic & Simple Arrows", "Solid Triangle", "Bold geometric triangle pointer."),

            new(NorthArrowStyle.CompassRose4, "Compass & Rose Designs", "4-Point Rose", "Classic N-E-S-W split cardinal compass rose."),
            new(NorthArrowStyle.CompassRose8, "Compass & Rose Designs", "8-Point Rose", "Detailed 8-point compass rose with cardinals."),
            new(NorthArrowStyle.CircleCompass, "Compass & Rose Designs", "Circled Compass", "Split arrow framed in a double ring."),
            new(NorthArrowStyle.CrosshairCompass, "Compass & Rose Designs", "Survey Crosshair", "Crosshair ring with crisp north pointer."),
            new(NorthArrowStyle.NauticalRose, "Compass & Rose Designs", "Nautical Rose", "Faceted 4-point star inside graduated ring."),
            new(NorthArrowStyle.SunburstCompass, "Compass & Rose Designs", "Meridian Dial", "12-tick bezel dial with split north needle."),

            new(NorthArrowStyle.BannerNorth, "Cartographic & Survey Badges", "Shield Badge", "Solid shield badge with upward pointer."),
            new(NorthArrowStyle.Ornamental, "Cartographic & Survey Badges", "Ornamental Spear", "Elongated spear pointer with crossbar."),
            new(NorthArrowStyle.TrueMagnetic, "Cartographic & Survey Badges", "True & Magnetic", "Dual-pronged True (TN) and Magnetic (MN) arrow."),
            new(NorthArrowStyle.GridNorth, "Cartographic & Survey Badges", "Grid North (GN)", "Survey-style half-barb Grid North indicator."),
            new(NorthArrowStyle.HollowCircle, "Cartographic & Survey Badges", "Hollow Ring", "Solid disc with clean upward arrow cutout."),
            new(NorthArrowStyle.BoldPointer, "Cartographic & Survey Badges", "Diamond Needle", "Faceted N-S diamond needle with crossbar.")
        };

        public NorthArrowStyle SelectedStyle { get; private set; }

        public NorthArrowGalleryWindow(NorthArrowStyle currentStyle)
        {
            InitializeComponent();
            SelectedStyle = currentStyle;
            BuildGallery(currentStyle);
        }

        public static string GetStyleDisplayName(NorthArrowStyle style) =>
            Catalog.FirstOrDefault(c => c.Style == style)?.Title ?? style.ToString();

        public static Viewbox BuildStylePreview(NorthArrowStyle style, string foregroundHex = "#0F172A")
        {
            var previewModel = new LayoutElementModel
            {
                Kind = LayoutItemKind.NorthArrow,
                NorthArrowStyle = style,
                ForegroundHex = string.IsNullOrWhiteSpace(foregroundHex) ? "#0F172A" : foregroundHex,
                BackgroundHex = "#00FFFFFF",
                BorderThickness = 0
            };
            return new Viewbox
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                Child = MapLayoutElementRenderer.BuildNorthArrowVisual(previewModel)
            };
        }

        private void BuildGallery(NorthArrowStyle currentStyle)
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

                var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 12) };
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
                Padding = new Thickness(8, 6, 8, 6),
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
