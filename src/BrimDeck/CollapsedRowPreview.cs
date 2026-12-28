using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// The collapsed island for the settings window's previews of what stands on it: its own height, corners, room at the ends and shadow,
// in the present theme.
internal static class CollapsedRowPreview
{
    // The island holding child: a capsule, or a notch hanging from the top of the frame. scale: how many times its size it is drawn.
    public static FrameworkElement Surface(bool capsule, FrameworkElement child, double scale = 1)
    {
        var look = PanelTheme.Main; double height = CollapsedLimits.BaseHeight, inset = capsule ? CollapsedLimits.CapsuleInset : CollapsedLimits.NotchInset, shoulder = capsule ? 0 : CollapsedLimits.NotchShoulder;
        CornerRadius Corners(double times) => capsule ? new CornerRadius(height / 2 * times) : new CornerRadius(0, 0, CollapsedLimits.NotchCorner * times, CollapsedLimits.NotchCorner * times);
        child.VerticalAlignment = VerticalAlignment.Center; child.HorizontalAlignment = HorizontalAlignment.Center;
        // As in the window, where the row lies in a box of its own in the island (Compact: 26 DIPs for the row's 24,
        // MainWindow.ApplyCompactGeometry), each centred by the layout. At the scales Windows offers that is the island's middle; at
        // one between them the two roundings can give another pixel than centring the row in the island at once, and the preview
        // stands where the panel does.
        var box = new Grid { Height = Math.Max(1, CompactMusicLayout.Whole(26 * scale)), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        box.Children.Add(child);
        var island = new IslandBorder
        {
            Background = UI.Brush(look.Hex("surface")), MaterialOpacity = 1, Height = height * scale, Child = box, Padding = new Thickness(inset * scale, 0, inset * scale, 0),
            ShoulderRadius = shoulder * scale, CornerRadius = Corners(scale)
        };
        // As large as the island, which it stands behind.
        var shadow = new CompactShadowView { IsHitTestVisible = false, LayoutTransform = new ScaleTransform(scale, scale) };
        shadow.ApplyTheme(look.Current); shadow.SyncShape(Corners(1), shoulder);
        return new ThemedIsland(island, shadow) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = capsule ? VerticalAlignment.Center : VerticalAlignment.Top };
    }
}

// Parts of the collapsed row side by side on such an island, a gap apart, each put down the row as the window puts it
// (MainWindow.RenderCompactMusic): its midline (CompactLine.Middle of its height) on the row's, on whole device pixels at the scale
// it is drawn at. Centred by the layout instead, a cover 20 DIPs tall in a row of 24 stood half a pixel below the row's midline at
// 175 %, where the row's own stands half a pixel above it.
internal sealed class CollapsedRowParts : Panel
{
    private readonly double _gap;
    public CollapsedRowParts(double height, double gap) { Height = height; _gap = gap; }

    protected override Size MeasureOverride(Size available)
    {
        double width = 0;
        foreach (UIElement part in InternalChildren) { part.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); width += part.DesiredSize.Width; }
        return new(width + Math.Max(0, InternalChildren.Count - 1) * _gap, Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, left = 0;
        foreach (UIElement part in InternalChildren)
        {
            var own = part.DesiredSize;
            part.Arrange(new Rect(left, CompactLine.Top(size.Height, own.Height, dpi), own.Width, own.Height));
            left += own.Width + _gap;
        }
        return size;
    }
}

// An island in the present theme as the panel itself is dressed (MainWindow.ApplyTheme): its texture and scan lines on the pixels of the
// display it is on, also after a move to another one, and its text unsmoothed in a pixel theme. shadow: what it casts, behind it.
internal sealed class ThemedIsland : Grid
{
    private readonly IslandBorder _island;
    private double _dpi;

    public ThemedIsland(IslandBorder island, UIElement? shadow = null)
    {
        _island = island; if (shadow is not null) Children.Add(shadow); Children.Add(island);
        PanelTheme.Text(island); Dress(VisualTreeHelper.GetDpi(this).DpiScaleX);
        Loaded += (_, _) => Dress(VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    protected override void OnDpiChanged(DpiScale before, DpiScale now) { base.OnDpiChanged(before, now); Dress(now.DpiScaleX); }
    private void Dress(double dpi) { if (_dpi == dpi) return; _dpi = dpi; PanelTheme.Dress(_island, dpiScale: dpi); }
}
