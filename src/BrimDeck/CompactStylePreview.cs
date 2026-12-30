using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// The panel theme cards' picture: the collapsed capsule with a corner of the open panel behind it, in the theme's colors. The content
// is fixed (four quota rings and the clock), so it reads as a theme rather than as live data.
internal static class CompactStylePreview
{
    // A theme card's height; the card that makes a new theme is as high (SettingsAddCard).
    public const double ThemeHeight = 84;

    // A theme card: the collapsed capsule at the real island's default size (32 high, rings 12 across, the clock at 12.5), so the
    // rim, the shadow or glow and the text keep the widths they have on screen; enlarging the capsule would widen the rim and the
    // glow with it. Behind it, at the lower right, a corner of the open panel shows the theme's surface, text and accent colors.
    // The scene sits on the settings window's own inset color, the same for every theme, and shrinks only when the card is
    // narrower than it.
    public static FrameworkElement Theme(PanelPalette palette)
    {
        const double width = 180, height = 32, ring = 12, gap = 8, inset = 16;
        string Hex(string key) => palette[key].ToString();
        IslandBorder Shape() => new()
        {
            Background = UI.Brush(Hex("surface")), MaterialOpacity = 1, Width = width, Height = height, CornerRadius = new CornerRadius(height / 2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var shadow = Shadow(Shape(), palette);
        var island = Shape();
        PanelTheme.Dress(island, palette);
        var rings = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (app, percent) in new[] { (ProviderId.Claude, 47d), (ProviderId.Codex, 23), (ProviderId.Antigravity, 16), (ProviderId.GrokBuild, 37) })
        {
            var arc = UI.Ring(percent, palette.AppColor(app).ToString(), ring, 2, Hex("ringTrack"));
            if (rings.Children.Count > 0) arc.Margin = new Thickness(gap, 0, 0, 0);
            rings.Children.Add(arc);
        }
        var time = new BrowserLabel { Text = "14:32", FontFamily = UI.PanelFont, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(Hex("clock")),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(gap, 0, 0, 0) };
        var row = new DockPanel { Margin = new Thickness(inset, 0, inset, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(time, Dock.Right); row.Children.Add(time); row.Children.Add(rings);
        island.Child = row;
        // A corner of the open panel behind the capsule, at the card's lower right (SW-13): its surface, a title and a line of secondary
        // text, and the accent, so themes whose capsules look alike still tell apart.
        Border Bar(double barWidth, double barHeight, string key, Thickness margin) => new()
        {
            Width = barWidth, Height = barHeight, CornerRadius = new CornerRadius(barHeight / 2), Background = UI.Brush(Hex(key)), Margin = margin,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        var corner = new Grid();
        corner.Children.Add(Bar(46, 6, "textPrimary", new Thickness(16, 16, 0, 0)));
        corner.Children.Add(Bar(70, 4, "textSecondary", new Thickness(16, 28, 0, 0)));
        corner.Children.Add(Bar(22, 8, "accent", new Thickness(96, 15, 0, 0)));
        var panel = new IslandBorder
        {
            MaterialOpacity = 1, Width = 136, Height = 100, CornerRadius = new CornerRadius(12), Background = UI.Brush(Hex("surface")),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -14, -62), Child = corner
        };
        PanelTheme.Dress(panel, palette);
        // Room around the capsule for a wide glow to fade out before the card's edge.
        // The panel goes on past the scene, which a narrow card shows smaller, down to the card's own edge.
        var scene = new Grid { Width = width + 48, Height = ThemeHeight, IsHitTestVisible = false };
        scene.Children.Add(panel); scene.Children.Add(shadow); scene.Children.Add(island);
        var card = new Border { Height = ThemeHeight, CornerRadius = new CornerRadius(7),
            Child = new Viewbox { Child = scene, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly } };
        card.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        card.SizeChanged += (_, e) => card.Clip = new RectangleGeometry(new Rect(e.NewSize), 7, 7);
        return card;
    }

    // The card of the choice that follows Windows: dark at the left up to the third ring, light from there on.
    public static FrameworkElement Theme(PanelPalette dark, PanelPalette light)
    {
        var left = new Border { Child = Theme(dark) }; left.SizeChanged += (_, e) => left.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width / 2 - 18 * Math.Min(1, e.NewSize.Width / 228), e.NewSize.Height));
        var both = new Grid(); both.Children.Add(Theme(light)); both.Children.Add(left);
        return both;
    }

    // The shadow under the collapsed surface, or the glow of a theme that gives it no depth, as the real island draws it: on a
    // grid around a copy of the shape, since an island clips what it draws to its own outline and would cut off its own effect.
    // The copy is drawn inset (IslandBorder.Inset), so its edge does not double the island's. A card never changes, so the blur
    // is kept as a bitmap (for up to a 200% display) instead of being drawn again whenever the page scrolls.
    private static Grid Shadow(IslandBorder shape, PanelPalette palette)
    {
        shape.Inset = 1;
        var glow = new System.Windows.Media.Effects.DropShadowEffect { Direction = 270 };
        PanelTheme.Dress(glow, palette); glow.Freeze();
        var shadow = new Grid { Effect = glow, CacheMode = new BitmapCache { RenderAtScale = 2 },
            HorizontalAlignment = shape.HorizontalAlignment, VerticalAlignment = shape.VerticalAlignment };
        shadow.Children.Add(shape);
        return shadow;
    }
}
