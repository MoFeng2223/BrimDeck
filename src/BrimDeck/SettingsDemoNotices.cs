using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// How a notice comes to a demonstration's island and leaves it, on the tracks of the real one (IslandNotice).
internal static class DemoNoticeMotion
{
    // The island's own words leave before the notice's come, and the light and the ripples begin with those. Popup: how long the
    // indicator takes to become the notch or the capsule for a notice, and to go back (IslandNotice.PopupReturn.cs, at the default speed).
    public const double Leaves = IslandNotice.FadeOut / 1000d, Comes = IslandNotice.FadeIn / 1000d, Popup = .26;
    private static readonly IEasingFunction InOut = Frozen(new CubicEase { EasingMode = EasingMode.EaseInOut }), Out = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static T Frozen<T>(T ease) where T : Freezable { ease.Freeze(); return ease; }
    private static double Share(double t, double start, double seconds) => Math.Clamp((t - start) / seconds, 0, 1);

    // How far the old content has gone and the new one has come.
    public static (double Left, double Come) Turns(DemoIsland from, DemoIsland to, double t)
    {
        if (to.Forms) return (1, Share(t / Popup, .55, .45));
        if (to.IsLine) { double stays = Math.Max(0, 1 - 3 * t / Popup); return (1 - stays * stays, 0); }
        if (!to.Springs && from.Notice != NoticeShapeMotion.Rebound) return (Soft.Out.Ease(Share(t, 0, Leaves)), Soft.Out.Ease(Share(t, Leaves, Comes)));
        double comes = NoticeRebound.ContentFadeInStart;
        // The notice's words wait until the island is wide enough to show them whole (StartReboundEnter).
        if (to.Springs)
        {
            double inset = to.Style == CompactStyle.Capsule ? CollapsedLimits.CapsuleInset : CollapsedLimits.NotchInset, clear = to.Box.Width - 2 * Math.Min(.3 * inset, Math.Max(0, inset - to.Box.Height / 4));
            if (from.Box.Width < clear) comes = Math.Max(comes, NoticeRebound.Enter(from.Box.Width, to.Box.Width, 0, 1).Reaches(clear));
        }
        return (InOut.Ease(Share(t, 0, NoticeRebound.ExitFadeSeconds)), Out.Ease(Share(t, comes, NoticeRebound.ContentFadeInDuration)));
    }

    // The island on its way between the indicator and the notch or the capsule that shows a notice for it (DrawPopupReturn): the
    // notch docks first and detaches last, a capsule has its height before most of its width. Line: how much of the indicator's
    // color it has, which shows only at the very end of the way back.
    public static (Rect Box, double Shoulder, double Near, double Far, double Line) Between(DemoIsland from, DemoIsland to, double t)
    {
        bool comes = to.Forms; var (notice, line) = comes ? (to, from) : (from, to);
        double u = Share(t, 0, Popup), p = IslandLiquid.Smooth(comes ? 1 - u : u); bool notch = notice.Style == CompactStyle.Notch;
        double release = notch ? .85 : .65, v = Math.Max(0, (p - release) / (1 - release)), lift = v * v * (2 - v);
        double width = DemoStage.Mix(notice.Box.Width, line.Box.Width, p), y = DemoStage.Mix(notice.Box.Y, line.Box.Y, lift);
        double height = notch ? DemoStage.Mix(notice.Box.Bottom, line.Box.Bottom, p) - y : DemoStage.Mix(notice.Box.Height, line.Box.Height, lift), radius = Math.Min(width, height) / 2;
        double middle = DemoStage.Mix(notice.Box.X + notice.Box.Width / 2, line.Box.X + line.Box.Width / 2, p), apart = Math.Max(Math.Abs(width - line.Box.Width), Math.Abs(height - line.Box.Height));
        return (new Rect(middle - width / 2, y, width, height), notch ? notice.Shoulder * Math.Max(0, 1 - p / release) : 0, radius * (notch ? lift : 1), Math.Min(radius, DemoStage.Mix(notice.Far, radius, p)),
            comes ? 0 : Math.Max(0, 1 - Math.Max((1 - p) / .05, apart / 6)));
    }
}

// A notice's light behind the island: the shade that sets it off on a bright desktop and the backlight over it. While the island
// moves they are the pictures the real notice puts together (ReboundSlices, IslandNotice.ReboundBackdrop); round an island that
// keeps still it blurs its layers itself (IslandNotice.DrawGlow, DrawShade), and so does this. The indicator's is a bloom that
// breathes with it.
internal sealed class DemoNoticeLight : Canvas
{
    // The scale the pictures are made for: about what the closest view of the desktop shows on a sharp screen.
    public const double Dpi = 3;
    private readonly IslandNotice.ReboundBackdrop _behind = Backdrop();
    private readonly Rectangle[] _blooms;
    private readonly Path _shade = Layer(5.5 * 3), _wide = Layer(3.2 * 3), _core = Layer(0);
    private (DemoIsland Island, Rect Box)? _drawn;
    private static Path Layer(double blur) => new() { Effect = blur > 0 ? new BlurEffect { Radius = blur, RenderingBias = RenderingBias.Performance } : null };

    public DemoNoticeLight()
    {
        // The indicator's shade, and its bloom from wide to close (IslandNotice.DressEffects).
        _blooms = [.. new[] { 21, 27, 12, 4.8 }.Select(radius => new Rectangle { Effect = new BlurEffect { Radius = radius, RenderingBias = RenderingBias.Performance } })];
        foreach (var layer in (UIElement[])[_behind, _shade, _wide, _core, .. _blooms]) Children.Add(layer);
        Visibility = Visibility.Collapsed;
    }

    // Put together on the pictures' own pixels and scaled as a whole: scaled one by one, its pieces showed a line where they meet.
    internal static IslandNotice.ReboundBackdrop Backdrop() => new() { CacheMode = new BitmapCache(Dpi) };
    internal static IslandForm Form(DemoIsland island) => island.Style == CompactStyle.Capsule ? IslandForm.Capsule : IslandForm.Notch;
    internal static CornerRadius Corners(DemoIsland island) => new(island.Near, island.Near, island.Far, island.Far);
    private static double Luminance(Color color) => new ThemeColor(255, color.R, color.G, color.B).Luminance;
    // The color the indicator itself brightens towards (IslandNotice.LineColor).
    public static Color OnLine(Color light) => light == IslandNotice.DefaultLight ? Color.FromRgb(0xF5, 0xF5, 0xF7) : light;

    // box: the island as it is at this moment. t: since the light began.
    public void Show(DemoIsland island, Rect box, double t)
    {
        double lit = island.Light is null || island.Open ? 0 : island.IsLine ? IslandLiquid.BreathAt(t) : IslandLiquid.GlowAt(t);
        Visibility = lit > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (lit <= 0 || island.Light is not { } color) return;
        bool still = !island.IsLine && !island.Liquid && island.Notice != NoticeShapeMotion.Rebound;
        _behind.Visibility = island.IsLine || still ? Visibility.Collapsed : Visibility.Visible;
        foreach (var layer in new[] { _shade, _wide, _core }) layer.Visibility = still ? Visibility.Visible : Visibility.Collapsed;
        foreach (var bloom in _blooms) bloom.Visibility = island.IsLine ? Visibility.Visible : Visibility.Collapsed;
        if (island.IsLine)
        {
            foreach (var (bloom, grow, drop, strength, fill) in new[] { (_blooms[0], 4, 3, .65 * Luminance(color), Colors.Black), (_blooms[1], 3, 4, .55, color), (_blooms[2], 1.5, 1.5, .6, color), (_blooms[3], .5, 0, .8, color) })
            {
                bloom.Width = box.Width + 2 * grow; bloom.Height = box.Height + 2 * grow; bloom.RadiusX = bloom.RadiusY = bloom.Height / 2; bloom.Fill = DemoIslandView.Solid(fill); bloom.Opacity = lit * strength;
                SetLeft(bloom, box.X - grow); SetTop(bloom, box.Y - grow + drop);
            }
            return;
        }
        var form = Form(island); var corners = Corners(island);
        if (still)
        {
            if (_drawn != (island, box)) { _drawn = (island, box); Draw(form, box, island.Shoulder, corners, color); }
            _shade.Opacity = lit * .55 * Luminance(color); _wide.Opacity = _core.Opacity = lit;
            return;
        }
        _behind.Update(box.X, box.Y, box.Width, box.Height, Dpi, null, 0, false, 0, ReboundSlices.GetShade(form, box.Height, island.Shoulder, corners, 1, Dpi), ReboundSlices.GetGlow(form, box.Height, island.Shoulder, corners, 1, Dpi, color), null, true, null, null, (_, _, _, _, _) => { });
        _behind.SetOpacities(lit * .55 * Luminance(color), lit, 0);
    }

    private void Draw(IslandForm form, Rect box, double shoulder, CornerRadius corners, Color color)
    {
        var outline = IslandBorder.BuildOutline(box.Width, box.Height, shoulder, corners).Clone(); outline.Transform = new TranslateTransform(box.X, box.Y); outline.Freeze();
        _shade.Data = outline; _shade.Fill = _shade.Stroke = Brushes.Black; _shade.StrokeThickness = 4; _shade.StrokeLineJoin = PenLineJoin.Round;
        bool capsule = form == IslandForm.Capsule; var model = new IslandLiquid(form, box.Width, box.Height, liquid: false, corner: corners.BottomLeft, shoulder: shoulder);
        // Brightest over the middle.
        var fill = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(box.X, 0), EndPoint = new Point(box.Right, 0) };
        foreach (var (at, alpha) in capsule ? new[] { (0d, .6), (.12, .78), (.32, 1), (.68, 1), (.88, .78), (1, .6) } : [(0d, .6), (.06, .72), (.28, 1), (.72, 1), (.94, .72), (1, .6)]) fill.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B), at));
        fill.Freeze(); _wide.Fill = _core.Fill = fill; _wide.Data = Band(capsule ? 10 : 12); _core.Data = Band(capsule ? 3.4 : 3.8);

        StreamGeometry Band(double width)
        {
            var band = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (var path = band.Open())
            {
                void Add(List<LiquidPoint> points, double x, double y) { path.BeginFigure(new Point(x + points[0].X, y + points[0].Y), true, true); path.PolyLineTo([.. points.Skip(1).Select(point => new Point(x + point.X, y + point.Y))], true, false); }
                if (capsule) { var (outer, inner) = model.CapsuleRing(-model.Width / 2, model.Width / 2, width); foreach (var ring in new[] { outer, inner }) Add(ring, box.X + box.Width / 2, box.Y + box.Height / 2); }
                else Add(model.NotchBand(width), box.X, box.Y);
            }
            band.Freeze(); return band;
        }
    }
}

// What a notice moves over the island's body: the ripples along its edge with their beads, and the line of light just inside it,
// drawn by the real notice's own painter (IslandNotice.LiquidOverlay); with the rebound the light alone, at any width.
internal sealed class DemoNoticeLiquid : Canvas
{
    private readonly IslandNotice.ReboundBackdrop _edge = DemoNoticeLight.Backdrop();
    private readonly List<IslandLiquid.Circle> _beads = [];
    private IslandNotice.LiquidOverlay? _overlay;
    private IslandLiquid? _model;
    private Rect _box;
    private double[] _outs = [];

    public DemoNoticeLiquid() { Children.Add(_edge); RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); Visibility = Visibility.Collapsed; }

    public void Show(DemoIsland island, Rect box, double t)
    {
        double lit = island.Light is null || island.Open || island.IsLine ? 0 : IslandLiquid.GlowAt(t);
        bool ripples = !island.IsLine && !island.Open && t > 0 && (island.Liquid || lit > 0 && island.Notice != NoticeShapeMotion.Rebound);
        var form = DemoNoticeLight.Form(island); var look = DemoIslandView.Look; var light = look.ColorOf("textPrimary");
        if (ripples)
        {
            if (_model is null || _box != box || _model.Form != form || _model.Liquid != island.Liquid) { _model = new IslandLiquid(form, box.Width, box.Height, liquid: island.Liquid, corner: island.Far, shoulder: island.Shoulder); _overlay = null; _box = box; _outs = new double[_model.OutlinePoints.Length]; }
            ripples = t < Math.Max(_model.Settled, IslandLiquid.GlowLength);
        }
        Visibility = ripples || lit > 0 ? Visibility.Visible : Visibility.Collapsed; _edge.Visibility = ripples ? Visibility.Collapsed : Visibility.Visible;
        if (ripples)
        {
            if (_overlay is null) { var rim = (SolidColorBrush)look.RimBrush(); _overlay = new(new(_model!, DemoNoticeLight.Dpi, 1, island.Shoulder, look.ColorOf("surface"), rim.Color, rim.Opacity, look.Current.Effects.RimWidth, Color.FromRgb(light.R, light.G, light.B))); }
            _model!.EdgeOuts(t, _outs); _model.Beads(t, _beads); _overlay.Paint(_outs, lit, _beads); InvalidateVisual();
        }
        else
        {
            if (_overlay is not null) { _overlay = null; _model = null; InvalidateVisual(); }
            if (lit <= 0) return;
            _edge.Update(box.X, box.Y, box.Width, box.Height, DemoNoticeLight.Dpi, null, 0, false, 0, null, null, ReboundSlices.GetEdge(form, box.Height, island.Shoulder, DemoNoticeLight.Corners(island), 1, DemoNoticeLight.Dpi, Color.FromRgb(light.R, light.G, light.B)), true, null, null, (_, _, _, _, _) => { });
            _edge.SetOpacities(0, 0, lit);
        }
    }

    protected override void OnRender(DrawingContext drawing) => _overlay?.Draw(drawing, _box);
}

// A notice's icon, words and buttons, taken from the real one (scripts/readme-media, DemoFaces.Notices.cs). Its picture's parts:
// one of a single frame is the words that are too long for the island, which scroll through that place at Rate DIPs a second; one
// of several is a call's ringing time; one of none is where the mark of a ringing call goes, whose ring keeps spreading.
internal sealed class DemoNoticeFace : Canvas, IDemoLive
{
    // How long words rest at either end, and how long the notice takes to come before they start (IslandNotice.Scroll).
    private const double Hold = 1.2;
    private readonly DemoPictures.Entry _entry;
    private readonly BitmapSource _picture;
    private readonly BitmapSource?[] _parts;
    private readonly List<Action<double?>> _rings = [];
    private double _age = -1;

    public static DemoFace Of(string name) { var entry = DemoPictures.Of(name); return new(name, new Size(entry.W, entry.H), () => new DemoNoticeFace(name)); }

    private DemoNoticeFace(string name)
    {
        _entry = DemoPictures.Of(name); _picture = DemoPictures.Read(name); IsHitTestVisible = false; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        _parts = [.. (_entry.Films ?? []).Select((part, i) => part.Frames > 0 ? DemoPictures.Read($"{name}.{i}") : null)];
        foreach (var part in _entry.Films ?? []) if (part.Frames == 0) { var mark = CompactStacks.Ringing(part.W, 1, DemoIslandView.Look, out var ring); _rings.Add(ring); SetLeft(mark, part.X); SetTop(mark, part.Y); Children.Add(mark); }
    }

    public void At(double seconds) { double age = Math.Max(0, seconds - DemoNoticeMotion.Leaves); if (age == _age) return; _age = age; if (_parts.Length > 0) InvalidateVisual(); foreach (var ring in _rings) ring(age); }

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawImage(_picture, new Rect(0, 0, _entry.W, _entry.H));
        for (int i = 0; i < _parts.Length; i++)
        {
            if (_parts[i] is not { } sheet) continue;
            var part = _entry.Films![i]; var place = new Rect(part.X, part.Y, part.W, part.H); double unit = part.H / sheet.PixelHeight, wide = sheet.PixelWidth * unit, age = Math.Max(0, _age);
            double gone = part.W * Math.Min(part.Frames - 1, (int)(age * part.Rate));
            if (part.Frames == 1) { double travel = wide - part.W, carried = travel / part.Rate; gone = Math.Clamp((age % (2 * Hold + carried) - Hold) * part.Rate, 0, travel); }
            drawing.PushClip(new RectangleGeometry(place)); drawing.DrawImage(sheet, new Rect(part.X - gone, part.Y, wide, part.H)); drawing.Pop();
        }
    }
}
