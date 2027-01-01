using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// What a move starts from (MainWindow.Move.cs), on the screen in DIPs relative to the monitor's top-left corner. Surface is the
// collapsed surface's box on the screen. For the notch and the line: the edge they hang from and whether from the screen's edge over a taskbar
// there, what the settings say they hang from (DeckSettings.NotchAnchor, LineAnchor), the length along the edge and the depth away from it (the line's thickness), the notch's depth on the edges that run the
// other way (its height setting: there the content decides once it has landed), its shoulders and bottom corners, and the line's
// distance from the edge. Grab is where the pointer was pressed.
internal sealed record MoveStart(CompactStyle Style, double ScreenWidth, double ScreenHeight, DipRect Work, DipRect Surface,
    ScreenEdge Edge, bool OverTaskbar, EdgeAnchor? SavedAnchor, double Length, double Depth, double OtherDepth, double Shoulder, double Corner, double Gap, Point Grab);

// Where a move ended: the notch's or the line's edge, its saved offset along it and what it hangs from there (null where that edge
// has no taskbar, keeping the saved choice), or the capsule's top-left corner.
internal readonly record struct MovePlacement(ScreenEdge Edge, double Offset, double X, double Y, EdgeAnchor? Anchor);

// The lit outline and move arrows shown while move mode is armed, before a drag starts. Dragging itself moves the island's own
// window now (MainWindow.Move.cs), so the simplified ghost drawing is gone.
internal static class MoveLook
{
    public static double IconSize(double surface) => Math.Clamp(surface * .52, 12, 24);

    // The surface: opaque while dragged, or over the island a veil of the surface color that quiets its content under the icon.
    public static void Surface(DrawingContext drawing, Geometry outline, double opacity, bool veil, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        if (opacity < .01) return;
        drawing.PushOpacity((veil ? .86 : 1) * opacity);
        drawing.DrawGeometry(UI.Brush(Look.Hex("surface")), null, outline);
        drawing.Pop();
    }

    // The lit outline. A notch hangs from the screen edge (hangs): its line along the edge is left dark.
    public static void Outline(DrawingContext drawing, Geometry outline, double opacity, bool hangs, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        if (opacity < .01 || outline.IsEmpty()) return;
        var bounds = outline.Bounds;
        if (hangs) drawing.PushClip(new RectangleGeometry(new Rect(bounds.X - 24, bounds.Y + 1.5, bounds.Width + 48, bounds.Height + 24)));
        string accent = ResizeGripLayer.AccentOf(Look);
        foreach (var (width, alpha) in new[] { (10.0, .06), (6.0, .11), (3.4, .2) })
        {
            drawing.PushOpacity(alpha * ResizeGripLayer.GlowOf(Look) * opacity);
            drawing.DrawGeometry(null, Pen(accent, width), outline);
            drawing.Pop();
        }
        drawing.PushOpacity(.95 * opacity);
        drawing.DrawGeometry(null, Pen(accent, 1.6), outline);
        drawing.Pop();
        if (hangs) drawing.Pop();
    }

    // A brighter rim around the island itself while it is being dragged: no veil over its content, but the moving state is
    // unmistakable. Each halo is a pen with its alpha baked into the brush, so the whole glow draws into the layer's own
    // surface in one pass: PushOpacity groups would each make an offscreen picture that presents a frame behind the HWND.
    private static Geometry? _glowClip;
    private static Rect _glowClipBounds;
    public static void DragGlow(DrawingContext drawing, Geometry outline, double opacity, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        if (opacity < .01 || outline.IsEmpty()) return;
        var bounds = outline.Bounds;
        var clip = new Rect(bounds.X - 20, bounds.Y - 20, bounds.Width + 40, bounds.Height + 40);
        if (_glowClip is null || _glowClipBounds != clip)
        {
            _glowClip = Frozen(new RectangleGeometry(clip));
            _glowClipBounds = clip;
        }
        drawing.PushClip(_glowClip);
        string accent = ResizeGripLayer.AccentOf(Look);
        double strength = ResizeGripLayer.GlowOf(Look);
        foreach (var (width, alpha) in new[] { (18.0, .05), (11.0, .09), (6.0, .16), (3.2, .28) })
            drawing.DrawGeometry(null, AlphaPen(accent, width, alpha * strength * opacity), outline);
        drawing.DrawGeometry(null, AlphaPen(accent, 2.0, .95 * opacity), outline);
        drawing.Pop();
    }

    // A thin accent guide that fades out toward its ends, shown while the dragged island is held on a centre.
    public static void Guide(DrawingContext drawing, Rect line, double opacity, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        if (opacity < .01) return;
        drawing.PushOpacity(.9 * opacity);
        drawing.DrawRectangle(Fade(ResizeGripLayer.AccentOf(Look), line.Height > line.Width), null, line);
        drawing.Pop();
    }

    private static readonly Dictionary<(string, bool), Brush> Fades = [];
    private static Brush Fade(string color, bool vertical)
    {
        if (Fades.TryGetValue((color, vertical), out var brush)) return brush;
        var c = (Color)ColorConverter.ConvertFromString(color);
        var stops = new GradientStopCollection
        {
            new(Color.FromArgb(0, c.R, c.G, c.B), 0), new(c, .3), new(c, .7), new(Color.FromArgb(0, c.R, c.G, c.B), 1)
        };
        brush = Frozen(new LinearGradientBrush(stops, new Point(0, 0), vertical ? new Point(0, 1) : new Point(1, 0)));
        if (Fades.Count > 32) Fades.Clear();
        return Fades[(color, vertical)] = brush;
    }
    private static T Frozen<T>(T freezable) where T : Freezable { freezable.Freeze(); return freezable; }

    // Four arrows from the middle, drawn rather than taken from a font, in the accent color.
    public static void Icon(DrawingContext drawing, Point centre, double size, double opacity, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        if (opacity < .01) return;
        double a = size / 2, head = size * .2;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(centre.X - a, centre.Y), false, false); path.LineTo(new Point(centre.X + a, centre.Y), true, false);
            path.BeginFigure(new Point(centre.X, centre.Y - a), false, false); path.LineTo(new Point(centre.X, centre.Y + a), true, false);
            foreach (var (dx, dy) in new[] { (1.0, 0.0), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0) })
            {
                var tip = new Point(centre.X + a * dx, centre.Y + a * dy);
                path.BeginFigure(new Point(tip.X - head * dx - head * dy, tip.Y - head * dy + head * dx), false, false);
                path.LineTo(tip, true, true);
                path.LineTo(new Point(tip.X - head * dx + head * dy, tip.Y - head * dy - head * dx), true, true);
            }
        }
        geometry.Freeze();
        drawing.PushOpacity(opacity);
        drawing.DrawGeometry(null, Pen(ResizeGripLayer.AccentOf(Look), Math.Max(1.4, Math.Round(size / 11 * 2) / 2), round: true), geometry);
        drawing.Pop();
    }

    private static readonly Dictionary<(string, double, bool), Pen> Pens = [];
    private static Pen Pen(string color, double width, bool round = false)
    {
        if (Pens.TryGetValue((color, width, round), out var pen)) return pen;
        pen = new Pen(UI.Brush(color), width) { LineJoin = PenLineJoin.Round };
        if (round) { pen.StartLineCap = PenLineCap.Round; pen.EndLineCap = PenLineCap.Round; }
        pen.Freeze();
        if (Pens.Count > 64) Pens.Clear();
        return Pens[(color, width, round)] = pen;
    }

    // A frozen pen whose alpha is part of its brush, so it needs no PushOpacity group. Quantized to 1/64 so the easing
    // reuses a small set of pens instead of allocating on every frame.
    private static readonly Dictionary<(string, double, int), Pen> AlphaPens = [];
    private static Pen AlphaPen(string color, double width, double alpha)
    {
        byte a = (byte)Math.Clamp((int)Math.Round(Math.Clamp(alpha, 0, 1) * 255), 0, 255);
        int step = a >> 2;
        var key = (color, width, step);
        if (AlphaPens.TryGetValue(key, out var pen)) return pen;
        var c = (Color)ColorConverter.ConvertFromString(color);
        var brush = Frozen(new SolidColorBrush(Color.FromArgb((byte)(step * 4 + 2), c.R, c.G, c.B)));
        pen = new Pen(brush, width) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        if (AlphaPens.Count > 96) AlphaPens.Clear();
        return AlphaPens[key] = pen;
    }
}
