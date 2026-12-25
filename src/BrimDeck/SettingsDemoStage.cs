using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The small desktop a demonstration is played on: a wallpaper, up to two windows, the taskbar, the island or its panel, and over
// them the pointer and what goes with it. Show draws any moment of the way from one step to the next from the two steps alone, so
// a moment looks the same however it is reached; Play runs through the steps once.
internal sealed class DemoStage : Border
{
    public const double W = 680, H = 340, Taskbar = 28, Desktop = H - Taskbar;

    private readonly DemoIslandView _island;
    private readonly DemoWindowView _window, _second;
    private readonly DemoPointer _pointer;
    private readonly DemoTaskbar _taskbar;
    private IReadOnlyList<DemoStep> _steps = [];
    private long _began;
    private bool _running, _single;

    public DemoStage(bool dark, string accent, FontFamily font)
    {
        var ink = new DemoInk(dark, accent, font);
        Width = W; Height = H; IsHitTestVisible = false;
        var scene = new Canvas { Width = W, Height = H, Clip = SmoothCorners.Outline(new Rect(0, 0, W, H), 8), Background = Wallpaper(dark) };
        _window = new(ink); _second = new(ink); _taskbar = new(ink); _island = new(); _pointer = new(ink);
        foreach (UIElement layer in new UIElement[] { _window, _second, _taskbar, _island, _pointer }) scene.Children.Add(layer);
        Panel.SetZIndex(_taskbar, 20); Panel.SetZIndex(_island, 40); Panel.SetZIndex(_pointer, 90);
        Child = scene;
        Unloaded += (_, _) => { Stop(); _gone = true; }; Loaded += (_, _) => _gone = false;
    }

    public int Index { get; private set; }
    public bool Playing { get; private set; }
    // The step or whether it plays has changed.
    public event Action? Changed;

    public void Load(IReadOnlyList<DemoStep> steps)
    {
        Stop(); _steps = steps; _island.Forget(); Index = 0; Show(0, 0); Prepare(steps);
    }

    // The steps' contents are made one by one while nothing else is to be done, so that no step has to wait for its own.
    private bool _gone;
    private async void Prepare(IReadOnlyList<DemoStep> steps)
    {
        foreach (var step in steps)
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (_gone || !ReferenceEquals(steps, _steps)) return;
            _island.Prepare(step.Island);
        }
    }

    // From this step to the last one, then rests there.
    public void Play(int from)
    {
        Index = Math.Clamp(from, 0, _steps.Count - 1); Playing = true; _single = false; Begin();
    }
    // One step alone, as a click on its dot shows it.
    public void Go(int index)
    {
        Index = Math.Clamp(index, 0, _steps.Count - 1); Playing = false; _single = true; Begin();
    }
    public void Pause()
    {
        Playing = false; Stop(); Show(Index, _steps[Index].Length); Changed?.Invoke();
    }
    public void Stop()
    {
        if (_running) { CompositionTarget.Rendering -= Frame; _running = false; }
        Playing = false;
    }

    private void Begin()
    {
        _began = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!_running) { CompositionTarget.Rendering += Frame; _running = true; }
        Draw(0); Changed?.Invoke();
    }

    private void Frame(object? sender, EventArgs e)
    {
        double t = System.Diagnostics.Stopwatch.GetElapsedTime(_began).TotalSeconds, length = _steps[Index].Length;
        // Standing still, a step needs time to be looked at.
        if (!Soft.Enabled) length = Math.Max(length, 1.6);
        if (t < length) { Draw(t); return; }
        Draw(length);
        if (_single || Index == _steps.Count - 1) { Stop(); Changed?.Invoke(); return; }
        Index++; Begin();
    }
    private void Draw(double t) => Show(Index, Soft.Enabled ? t : _steps[Index].Still);

    // The moment t seconds into a step.
    public void Show(int index, double t)
    {
        var step = _steps[index]; var from = index > 0 ? _steps[index - 1] : step;
        double way = step.Drags ? Soft.InOut.Ease(Math.Clamp((t - .1) / .75, 0, 1)) : Soft.Out.Ease(Math.Clamp(t / .28, 0, 1));
        _window.Show(from.Window, step.Window, way, t); _second.Show(from.Second, step.Second, way, t);
        Panel.SetZIndex(_window, step.Window switch { { Above: true } => 60, { Full: true } => 30, _ => 10 });
        Panel.SetZIndex(_second, step.Second is { Above: true } ? 61 : 15);
        // Words that scroll go on over the steps that show them.
        double age = t; for (int i = index - 1; i >= 0 && step.Island.Face is { } face && _steps[i].Island.Face?.Key == face.Key; i--) age += _steps[i].Length;
        var now = _island.Show(from.Island, step.Island, step.Drags ? way : null, t, age);
        _pointer.Show(from, step, now, step.Drags ? way : null, t);
    }

    private static DrawingBrush Wallpaper(bool dark)
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRectangle(Slope(dark ? "#46586B" : "#8FA8BE", dark ? "#1E2834" : "#BCCDDA", new Point(0, 0), new Point(1, 1)), null, new Rect(0, 0, W, H));
            context.DrawGeometry(Slope(dark ? "#3A4C5F" : "#A3B9CB", dark ? "#26323F" : "#C6D5E0", new Point(0, 0), new Point(.8, 1)), null, Geometry.Parse("M0,250 C120,170 230,262 360,176 C480,98 560,150 680,70 V340 H0Z"));
            context.DrawGeometry(Slope(dark ? "#2F4052" : "#B4C7D6", dark ? "#1B2530" : "#D3DFE8", new Point(0, 0), new Point(1, 1)), null, Geometry.Parse("M0,306 C140,236 250,300 380,250 C500,204 590,226 680,170 V340 H0Z"));
        }
        var brush = new DrawingBrush(drawing) { Viewbox = new Rect(0, 0, W, H), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill }; brush.Freeze();
        return brush;
    }
    private static LinearGradientBrush Slope(string from, string to, Point start, Point end) => new((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), start, end);

    internal static double Mix(double from, double to, double share) => from + (to - from) * share;
    internal static Rect Mix(Rect from, Rect to, double share) => new(Mix(from.X, to.X, share), Mix(from.Y, to.Y, share), Mix(from.Width, to.Width, share), Mix(from.Height, to.Height, share));
}

// The colors of the desktop around the island, which belongs to Windows and not to the panel's theme.
internal sealed class DemoInk(bool dark, string accent, FontFamily font)
{
    public bool Dark => dark;
    public Brush Accent { get; } = UI.Brush(accent);
    public Brush Paper { get; } = UI.Brush(dark ? "#2A2C32" : "#FCFCFD");
    public Brush Bar { get; } = UI.Brush(dark ? "#363941" : "#E9EDF2");
    public Brush Edge { get; } = UI.Brush(dark ? "#4A4E58" : "#BCC6D1");
    public Brush Text { get; } = UI.Brush(dark ? "#ECEDF1" : "#24272E");
    public Brush Quiet { get; } = UI.Brush(dark ? "#A6AAB4" : "#5E6470");
    public Brush Lines { get; } = UI.Brush(dark ? "#434751" : "#DDE2E9");
    public Brush Tray { get; } = UI.Brush(dark ? "#EE20242B" : "#EEF1F4F8");
    public Brush Icons { get; } = UI.Brush(dark ? "#6B7280" : "#A3AFBD");
    public Brush Shade { get; } = UI.Brush("#0B000000");
    private readonly Typeface _plain = new(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), _bold = new(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public double Write(DrawingContext drawing, Visual owner, string text, double size, Brush brush, double x, double middle, bool bold = false)
        => CompactText.Draw(drawing, owner, text, bold ? _bold : _plain, size, brush, x, middle, VisualTreeHelper.GetDpi(owner).PixelsPerDip);
    public double Wide(Visual owner, string text, double size, bool bold = false) => CompactText.Width(text, bold ? _bold : _plain, size, VisualTreeHelper.GetDpi(owner).PixelsPerDip);

    // A box that floats over the desktop, with a soft shadow.
    public void Card(DrawingContext drawing, Rect box, double radius)
    {
        for (int i = 4; i >= 1; i--) { var around = box; around.Inflate(i * 1.5, i * 1.5); around.Offset(0, 2); drawing.DrawRoundedRectangle(Shade, null, around, radius + i * 1.5, radius + i * 1.5); }
        drawing.DrawRoundedRectangle(Paper, new Pen(Edge, 1), Rect.Inflate(box, -.5, -.5), radius, radius);
    }
}

internal sealed class DemoTaskbar : RasterTextElement
{
    private readonly DemoInk _ink;
    public DemoTaskbar(DemoInk ink) { _ink = ink; Width = DemoStage.W; Height = DemoStage.Taskbar; Canvas.SetTop(this, DemoStage.Desktop); }

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawRectangle(_ink.Tray, null, new Rect(0, 0, Width, Height));
        drawing.DrawRectangle(_ink.Edge, null, new Rect(0, 0, Width, .5));
        for (int i = 0; i < 5; i++)
        {
            double x = Width / 2 - 61 + i * 26;
            if (i == 0) { foreach (var (dx, dy) in new[] { (0d, 0d), (8.5, 0), (0, 8.5), (8.5, 8.5) }) drawing.DrawRoundedRectangle(_ink.Accent, null, new Rect(x + dx, 6 + dy, 7.5, 7.5), 1, 1); }
            else drawing.DrawRoundedRectangle(_ink.Icons, null, new Rect(x, 6, 16, 16), 4, 4);
        }
        _ink.Write(drawing, this, "15:04", 11, _ink.Text, Width - 14 - _ink.Wide(this, "15:04", 11), Height / 2);
    }
}

// A window on the desktop. It glides from its place at one step to its place at the next, and fades where it opens or closes.
internal sealed class DemoWindowView : RasterTextElement
{
    private readonly DemoInk _ink;
    private DemoWindow? _shown;
    private double _bar = DemoWindow.Bar, _hit;
    public DemoWindowView(DemoInk ink) { _ink = ink; IsHitTestVisible = false; Visibility = Visibility.Collapsed; }

    public void Show(DemoWindow? from, DemoWindow? to, double way, double t)
    {
        bool opens = from is null || to is null;
        var window = to ?? from;
        double shown = to is null ? from is null ? 0 : 1 - Math.Clamp(t / .16, 0, 1) : opens ? Math.Clamp(t / .2, 0, 1) : 1;
        if (window is null || shown <= 0) { Visibility = Visibility.Collapsed; _shown = null; return; }
        Visibility = Visibility.Visible; Opacity = shown;
        var box = opens ? window.Box : DemoStage.Mix(from!.Box, to!.Box, way);
        double bar = DemoStage.Mix((opens ? window : from!).Full ? 0 : DemoWindow.Bar, window.Full ? 0 : DemoWindow.Bar, way), hit = window.Hit ? Math.Clamp((t - .15) / .12, 0, 1) : 0;
        Canvas.SetLeft(this, box.X); Canvas.SetTop(this, box.Y);
        if (window == _shown && bar == _bar && hit == _hit && Width == box.Width && Height == box.Height) return;
        _shown = window; _bar = bar; _hit = hit; Width = box.Width; Height = box.Height; InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_shown is not { } window) return;
        double w = Width, h = Height; bool maximized = w >= DemoStage.W - .5; double radius = maximized ? 0 : 8;
        var all = new Rect(0, 0, w, h);
        if (maximized) drawing.DrawRectangle(_ink.Paper, null, all); else _ink.Card(drawing, all, radius);
        drawing.PushClip(new RectangleGeometry(maximized ? all : Rect.Inflate(all, -1, -1), Math.Max(0, radius - 1), Math.Max(0, radius - 1)));
        drawing.DrawRectangle(_ink.Bar, null, new Rect(0, 0, w, _bar));
        if (_bar > 18)
        {
            _ink.Write(drawing, this, window.Title, 12, _ink.Text, 12, _bar / 2);
            var pen = new Pen(_ink.Quiet, 1); double middle = Math.Round(_bar / 2) + .5;
            if (window.Kind != DemoWindowKind.Settings)
            {
                drawing.DrawLine(pen, new Point(w - 72, middle), new Point(w - 63, middle));
                drawing.DrawRectangle(null, pen, new Rect(Math.Round(w - 47) + .5, middle - 4, 8, 8));
            }
            drawing.DrawLine(pen, new Point(w - 22, middle - 4), new Point(w - 14, middle + 4)); drawing.DrawLine(pen, new Point(w - 14, middle - 4), new Point(w - 22, middle + 4));
        }
        Content(drawing, window, new Rect(0, _bar, w, Math.Max(0, h - _bar)));
        drawing.Pop();
        if (_hit > 0) { drawing.PushOpacity(_hit); drawing.DrawRoundedRectangle(null, new Pen(_ink.Accent, 3), Rect.Inflate(all, -1.5, -1.5), radius, radius); drawing.Pop(); }
    }

    private void Content(DrawingContext drawing, DemoWindow window, Rect area)
    {
        void Line(double y, double share, Brush? brush = null) => drawing.DrawRoundedRectangle(brush ?? _ink.Lines, null, new Rect(area.X + 18, area.Y + y, Math.Max(0, area.Width - 36) * share, 7), 3.5, 3.5);
        switch (window.Kind)
        {
            case DemoWindowKind.Video:
            {
                drawing.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2B, 0x3A, 0x55), Color.FromRgb(0xC9, 0x82, 0x6B), 90), null, area);
                drawing.DrawEllipse(UI.Brush("#F2C48A"), null, new Point(area.X + area.Width * .68, area.Y + area.Height * .58), area.Height * .1, area.Height * .1);
                Hills(drawing, area, "#3A3550", .66); Hills(drawing, area, "#221F33", .8);
                double y = area.Bottom - 14;
                drawing.DrawRoundedRectangle(UI.Brush("#55FFFFFF"), null, new Rect(area.X + 16, y, area.Width - 32, 3), 1.5, 1.5);
                drawing.DrawRoundedRectangle(UI.Brush("#FFFFFF"), null, new Rect(area.X + 16, y, (area.Width - 32) * .36, 3), 1.5, 1.5);
                break;
            }
            case DemoWindowKind.Folder:
                for (int i = 0; i < window.Files; i++) File(drawing, new Point(area.X + 24 + i * 52, area.Y + 20));
                break;
            case DemoWindowKind.Settings:
            {
                string row = Loc.T("立即置顶一次", "Raise once"), act = Loc.T("置顶", "Raise");
                double wide = _ink.Wide(this, act, 12) + 24, middle = area.Y + area.Height / 2;
                _ink.Write(drawing, this, row, 12.5, _ink.Text, 16, middle);
                drawing.DrawRoundedRectangle(_ink.Paper, new Pen(_ink.Edge, 1), new Rect(area.Right - 16 - wide, middle - 14, wide, 28), 6, 6);
                _ink.Write(drawing, this, act, 12, _ink.Text, area.Right - 16 - wide + 12, middle);
                break;
            }
            case DemoWindowKind.Chat:
            {
                drawing.DrawRectangle(_ink.Bar, null, new Rect(area.X, area.Y, 96, area.Height));
                for (int i = 0; i < 3; i++) { drawing.DrawEllipse(i == 0 ? _ink.Accent : _ink.Lines, null, new Point(area.X + 22, area.Y + 26 + i * 38), 10, 10); drawing.DrawRoundedRectangle(_ink.Lines, null, new Rect(area.X + 40, area.Y + 22 + i * 38, 42, 7), 3.5, 3.5); }
                string said = DemoFaces.Said; double wide = _ink.Wide(this, said, 12.5);
                drawing.DrawRoundedRectangle(_ink.Bar, null, new Rect(area.X + 112, area.Y + 18, wide + 24, 32), 8, 8);
                _ink.Write(drawing, this, said, 12.5, _ink.Text, area.X + 124, area.Y + 34);
                break;
            }
            default:
                Line(20, .7); Line(40, .9); Line(60, .55); Line(92, .82); Line(112, .64); Line(132, .9); Line(164, .74); Line(184, .5);
                break;
        }
    }

    private static void Hills(DrawingContext drawing, Rect area, string color, double from)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            Point At(double x, double y) => new(area.X + area.Width * x, area.Y + area.Height * y);
            path.BeginFigure(At(0, from + .06), true, true);
            path.BezierTo(At(.2, from - .16), At(.34, from + .12), At(.5, from), true, false); path.BezierTo(At(.68, from - .12), At(.8, from + .1), At(1, from - .04), true, false);
            path.LineTo(At(1, 1), true, false); path.LineTo(At(0, 1), true, false);
        }
        shape.Freeze(); drawing.DrawGeometry(UI.Brush(color), null, shape);
    }

    // A file's page, 28 by 34 from its top left corner.
    public static void File(DrawingContext drawing, Point at)
    {
        drawing.PushTransform(new TranslateTransform(at.X, at.Y));
        drawing.DrawGeometry(UI.Brush("#FFFFFF"), new Pen(UI.Brush("#8A97A6"), 1.2) { LineJoin = PenLineJoin.Round }, Page);
        drawing.DrawGeometry(null, new Pen(UI.Brush("#8A97A6"), 1.2) { LineJoin = PenLineJoin.Round }, Fold);
        for (int i = 0; i < 3; i++) drawing.DrawRoundedRectangle(UI.Brush("#6FA0F2"), null, new Rect(6, 15 + i * 5, i == 2 ? 10 : 16, 2), 1, 1);
        drawing.Pop();
    }
    private static readonly Geometry Page = Frozen("M3,0 H18 L28,10 V31 A3,3 0 0 1 25,34 H3 A3,3 0 0 1 0,31 V3 A3,3 0 0 1 3,0Z"), Fold = Frozen("M18,0 V7 A3,3 0 0 0 21,10 H28");
    internal static Geometry Frozen(string data) { var shape = Geometry.Parse(data); shape.Freeze(); return shape; }
}

// What the island is at one moment, for what is drawn around it.
internal readonly record struct DemoPose(Rect Box, double Shoulder, double Near, double Far);

// The island or its panel, drawn with the panel's own surface, rim and shadow (IslandBorder) and a notice's own ripples, light and
// spring (IslandLiquid, NoticeRebound), here at the demonstration's size.
internal sealed class DemoIslandView : Canvas
{
    private readonly Canvas _shadow = new(), _faces = new();
    private readonly IslandBorder _cast = new() { Inset = 1, MaterialOpacity = 1 }, _body = new() { MaterialOpacity = 1 };
    private readonly DemoNoticeLight _wide = new(true), _core = new(false);
    private readonly DemoNoticeLiquid _liquid = new();
    private readonly DemoMoveMark _mark = new();
    private readonly Dictionary<string, FrameworkElement> _made = [];

    public DemoIslandView()
    {
        IsHitTestVisible = false;
        var glow = new DropShadowEffect { Direction = 270 }; PanelTheme.Dress(glow); glow.Freeze(); _shadow.Effect = glow; _shadow.Children.Add(_cast);
        PanelTheme.Dress(_cast); PanelTheme.Dress(_body);
        _wide.Effect = new BlurEffect { Radius = 16, KernelType = KernelType.Gaussian }; _core.Effect = new BlurEffect { Radius = 5, KernelType = KernelType.Gaussian };
        PanelTheme.Text(_faces);
        foreach (UIElement layer in new UIElement[] { _shadow, _wide, _core, _body, _liquid, _faces, _mark }) Children.Add(layer);
    }

    // The faces of another choice, whose keys may stand for other content.
    public void Forget() { _faces.Children.Clear(); _made.Clear(); }

    // dragged: how far a drag has come, which the island then follows. age: how long the content has been showing.
    public DemoPose Show(DemoIsland from, DemoIsland to, double? dragged, double t, double age)
    {
        double arrive = to.Open && !from.Open ? .4 : .3, way = dragged ?? Soft.Out.Ease(Math.Clamp(t / arrive, 0, 1));
        var box = DemoStage.Mix(from.Box, to.Box, way);
        if (to.Springs || from.Springs && !to.Open)
        {
            double wide = (to.Springs ? NoticeRebound.Enter(from.Box.Width, to.Box.Width, 0, DemoIsland.Share) : NoticeRebound.Return(from.Box.Width, to.Box.Width, 0, DemoIsland.Share)).At(t).Width;
            box = new Rect(to.Box.X + (to.Box.Width - wide) / 2, to.Box.Y, wide, to.Box.Height);
        }
        if (to.Pulse) box.Inflate(NoticeRebound.PulseDip * DemoIsland.Share * NoticeRebound.PulseAt(t), 0);
        double shoulder = DemoStage.Mix(from.Shoulder, to.Shoulder, way), near = DemoStage.Mix(from.Near, to.Near, way), far = DemoStage.Mix(from.Far, to.Far, way);
        // A line and what it becomes: the shape takes the surface's color as soon as it is thicker than a line.
        double thread = DemoStage.Mix(from.Style == CompactStyle.Line && !from.Open ? 1 : 0, to.Style == CompactStyle.Line && !to.Open ? 1 : 0, Math.Clamp(way * 2, 0, 1));
        Opacity = DemoStage.Mix(from.Opacity, to.Opacity, Math.Clamp(t / .22, 0, 1));
        Visibility = Opacity > 0 ? Visibility.Visible : Visibility.Collapsed;

        bool line = to.Style == CompactStyle.Line && !to.Open;
        var color = Blend(PanelTheme.ColorOf("surface"), PanelTheme.ColorOf("indicator"), thread);
        if (line && to.Light is { } lit) color = Blend(color, lit, IslandLiquid.BreathAt(t) * .85);
        var frame = Frame(to.Edge, box);
        double across = to.Upright ? box.Height : box.Width, deep = to.Upright ? box.Width : box.Height;
        // In a frame whose top is the edge the island hangs from.
        var corners = new CornerRadius(near, near, far, far);
        foreach (var shape in new[] { _cast, _body })
        {
            shape.Width = across; shape.Height = deep; shape.ShoulderRadius = shoulder; shape.CornerRadius = corners; shape.RenderTransform = frame;
            shape.MaterialOpacity = 1 - thread; shape.Background = Solid(color);
        }
        _shadow.Visibility = line ? Visibility.Collapsed : Visibility.Visible;

        double since = t - to.EffectsAt; _wide.Show(to, since); _core.Show(to, since); _liquid.Show(to, since);
        var outline = IslandBorder.BuildOutline(across, deep, shoulder, corners).Clone(); outline.Transform = frame; outline.Freeze();
        _faces.Clip = outline;
        Faces(from, to, box, t, age);
        _mark.Show(to.Moving ? outline : null, box, from.Moving ? 1 : Math.Clamp(t / .15, 0, 1));
        return new(box, shoulder, near, far);
    }

    // From a frame whose top edge is the screen's edge to where the island is.
    private static MatrixTransform Frame(ScreenEdge edge, Rect box)
    {
        var frame = new MatrixTransform(edge switch
        {
            ScreenEdge.Bottom => new Matrix(1, 0, 0, -1, box.X, box.Bottom), ScreenEdge.Left => new Matrix(0, 1, 1, 0, box.X, box.Y),
            ScreenEdge.Right => new Matrix(0, 1, -1, 0, box.Right, box.Y), _ => new Matrix(1, 0, 0, 1, box.X, box.Y)
        });
        frame.Freeze(); return frame;
    }

    private void Faces(DemoIsland from, DemoIsland to, Rect box, double t, double age)
    {
        bool same = from.Face?.Key == to.Face?.Key;
        foreach (var made in _made.Values) made.Visibility = Visibility.Hidden;
        // The old content leaves first; the new one fades in once the island has begun to take its new shape.
        if (!same && from.Face is { } old && t < .12) Place(old, from, from.Box.Size, box, 1 - t / .12, t, null);
        if (to.Face is { } face) Place(face, to, same ? box.Size : to.Box.Size, box, same ? 1 : Math.Clamp((t - .08) / .2, 0, 1), t, age);
    }

    private FrameworkElement Made(DemoFace face)
    {
        if (!_made.TryGetValue(face.Key, out var element)) { _made[face.Key] = element = face.Make(); _faces.Children.Add(element); }
        return element;
    }
    public void Prepare(DemoIsland island)
    {
        if (island.Face is not { } face || _made.ContainsKey(face.Key)) return;
        var element = Made(face); element.Visibility = Visibility.Hidden; element.Width = island.Box.Width; element.Height = island.Box.Height;
    }

    private void Place(DemoFace face, DemoIsland island, Size size, Rect box, double shown, double t, double? age)
    {
        var element = Made(face);
        element.Visibility = shown > 0 ? Visibility.Visible : Visibility.Hidden; element.Opacity = shown;
        element.Width = size.Width; element.Height = size.Height;
        // Against the edge the island hangs from, and in its middle along it.
        double x = island.Edge switch { ScreenEdge.Left => box.X, ScreenEdge.Right => box.Right - size.Width, _ => box.X + (box.Width - size.Width) / 2 };
        double y = island.Edge switch { ScreenEdge.Bottom => box.Bottom - size.Height, ScreenEdge.Top => box.Y, _ => box.Y + (box.Height - size.Height) / 2 };
        SetLeft(element, x); SetTop(element, y);
        foreach (var part in Within(element))
        {
            if (part is IDemoLive live && age is { } since) live.At(since);
            if (part is DemoPartFrame frame) frame.Opacity = !island.Frames ? 0 : age is null ? 1 : Math.Clamp((t - .28) / .14, 0, 1);
        }
    }
    private static IEnumerable<DependencyObject> Within(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) foreach (var below in Within(child)) yield return below;
    }

    internal static Color Blend(Color from, Color to, double share) => Color.FromArgb((byte)Math.Round(from.A + (to.A - from.A) * share), (byte)Math.Round(from.R + (to.R - from.R) * share),
        (byte)Math.Round(from.G + (to.G - from.G) * share), (byte)Math.Round(from.B + (to.B - from.B) * share));
    internal static SolidColorBrush Solid(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }
}

// A notice's light around the island, brightest over its middle: a wide soft layer and a bright one close to the edge. The line's
// is a bloom that breathes with it.
internal sealed class DemoNoticeLight(bool wide) : FrameworkElement
{
    private DemoIsland? _shown;
    public void Show(DemoIsland island, double t)
    {
        bool line = island.Style == CompactStyle.Line;
        double lit = island.Light is null ? 0 : line ? IslandLiquid.BreathAt(t) * .8 : IslandLiquid.GlowAt(t);
        Visibility = lit > 0 ? Visibility.Visible : Visibility.Collapsed; Opacity = lit;
        if (lit > 0 && island != _shown) { _shown = island; InvalidateVisual(); }
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_shown is not { Light: { } color } island) return;
        var box = island.Box; double k = DemoIsland.Share * island.Scale;
        if (island.Style == CompactStyle.Line) { var around = Rect.Inflate(box, wide ? 7 : 3, wide ? 7 : 3); drawing.DrawRoundedRectangle(DemoIslandView.Solid(color), null, around, around.Height / 2, around.Height / 2); return; }
        bool capsule = island.Style == CompactStyle.Capsule;
        var model = new IslandLiquid(capsule ? IslandForm.Capsule : IslandForm.Notch, box.Width / k, box.Height / k, liquid: false);
        var band = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var path = band.Open())
        {
            void Add(List<LiquidPoint> points, double x, double y)
            {
                if (points.Count < 3) return;
                path.BeginFigure(new Point(x + points[0].X * k, y + points[0].Y * k), true, true);
                path.PolyLineTo([.. points.Skip(1).Select(point => new Point(x + point.X * k, y + point.Y * k))], true, false);
            }
            if (capsule) { var (outer, inner) = model.CapsuleRing(-model.Width / 2, model.Width / 2, wide ? 10 : 3.4); double x = box.X + box.Width / 2, y = box.Y + box.Height / 2; Add(outer, x, y); Add(inner, x, y); }
            else Add(model.NotchBand(wide ? 12 : 3.8), box.X, box.Y);
        }
        band.Freeze();
        var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(box.X, 0), EndPoint = new Point(box.Right, 0) };
        foreach (var (at, alpha) in new[] { (0d, .6), (.12, .78), (.3, 1), (.7, 1), (.88, .78), (1, .6) }) brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 255), color.R, color.G, color.B), at));
        brush.Freeze(); drawing.DrawGeometry(brush, null, band);
    }
}

// The ripples a notice sends along the island's edge, and the line of light just inside it.
internal sealed class DemoNoticeLiquid : FrameworkElement
{
    private DemoIsland? _shown;
    private IslandLiquid? _model;
    private double[] _outs = [];
    private double _time;
    public void Show(DemoIsland island, double t)
    {
        bool shows = island.Style != CompactStyle.Line && !island.Open && (island.Liquid || island.Light is not null) && t is > 0 and < 1.8;
        Visibility = shows ? Visibility.Visible : Visibility.Collapsed;
        if (!shows) return;
        if (island != _shown)
        {
            double k = DemoIsland.Share * island.Scale; _shown = island;
            _model = new IslandLiquid(island.Style == CompactStyle.Capsule ? IslandForm.Capsule : IslandForm.Notch, island.Box.Width / k, island.Box.Height / k, liquid: island.Liquid);
        }
        _time = t; InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_shown is not { } island || _model is not { } model) return;
        double k = DemoIsland.Share * island.Scale; var box = island.Box;
        var outline = model.OutlinePoints; if (outline.Length < 3) return;
        if (_outs.Length < outline.Length) _outs = new double[outline.Length];
        if (island.Liquid) model.EdgeOuts(_time, _outs); else Array.Clear(_outs);
        Point At(in IslandLiquid.EdgePoint point, double off) => new(box.X + (point.X + point.Nx * off) * k, box.Y + (point.Y + point.Ny * off) * k);
        bool capsule = island.Style == CompactStyle.Capsule;
        StreamGeometry Along(double off, bool filled)
        {
            var points = model.OutlinePoints; var shape = new StreamGeometry();
            using (var path = shape.Open())
            {
                path.BeginFigure(At(points[0], _outs[0] + off), filled, filled || capsule);
                var rest = new Point[points.Length - 1];
                for (int i = 1; i < points.Length; i++) rest[i - 1] = At(points[i], _outs[i] + off);
                path.PolyLineTo(rest, true, true);
            }
            shape.Freeze(); return shape;
        }
        var fill = UI.Brush(PanelTheme.Hex("surface"));
        if (island.Liquid)
        {
            drawing.DrawGeometry(fill, null, Along(0, true));
            var beads = new List<IslandLiquid.Circle>(); model.Beads(_time, beads);
            foreach (var bead in beads) drawing.DrawEllipse(fill, null, new Point(box.X + bead.X * k, box.Y + bead.Y * k), bead.R * k, bead.R * k);
        }
        double lit = island.Light is null || island.Springs ? 0 : IslandLiquid.GlowAt(_time);
        if (lit > 0 && island.Light is { } color)
        {
            drawing.PushOpacity(lit * .9);
            drawing.DrawGeometry(null, new Pen(DemoIslandView.Solid(color), 1.4), Along(-1.9, false));
            drawing.Pop();
        }
    }
}

// Move mode over the island: its lit outline and the move icon (MoveLook).
internal sealed class DemoMoveMark : FrameworkElement
{
    private Geometry? _outline; private Rect _box; private double _shown;
    public void Show(Geometry? outline, Rect box, double shown) { if (outline is null && _outline is null) return; _outline = outline; _box = box; _shown = shown; InvalidateVisual(); }
    protected override void OnRender(DrawingContext drawing)
    {
        if (_outline is null) return;
        MoveLook.Surface(drawing, _outline, _shown, veil: true); MoveLook.Outline(drawing, _outline, _shown, hangs: true);
        MoveLook.Icon(drawing, new Point(_box.X + _box.Width / 2, _box.Y + _box.Height / 2), MoveLook.IconSize(_box.Height), _shown);
    }
}

// The pointer, its clicks, and what else lies over everything: the grips it is at, the shortcut pressed, Windows' volume and the
// lines beside an enlarged island.
internal sealed class DemoPointer : RasterTextElement
{
    private static readonly Geometry Arrow = DemoWindowView.Frozen("M0,0 V17.2 L4,13.4 L6.7,19.6 L9.6,18.3 L7,12.3 H12.4Z");
    private readonly DemoInk _ink;
    private DemoStep _from = null!, _step = null!;
    private DemoPose _pose;
    private double? _dragged;
    private double _t;
    public DemoPointer(DemoInk ink) { _ink = ink; Width = DemoStage.W; Height = DemoStage.H; IsHitTestVisible = false; }

    public void Show(DemoStep from, DemoStep step, DemoPose pose, double? dragged, double t) { _from = from; _step = step; _pose = pose; _dragged = dragged; _t = t; InvalidateVisual(); }

    private const double Travel = .42;

    protected override void OnRender(DrawingContext drawing)
    {
        if (_step is null) return;
        Grips(drawing);
        if (_step.Card is { } card) Card(drawing, card);
        if (_step.Keys is { } keys) Keys(drawing, keys);
        if (_step.Volume is { } volume) Volume(drawing, DemoStage.Mix(_from.Volume ?? volume, volume, Soft.Out.Ease(Math.Clamp(_t / .3, 0, 1))));
        if (_step.Pointer is not { } to) return;
        var start = _from.Pointer ?? to; bool moves = start != to;
        double way = _dragged ?? (moves ? Soft.InOut.Ease(Math.Clamp(_t / Travel, 0, 1)) : 1);
        var at = start + (to - start) * way;
        // A click comes once the pointer has arrived.
        double pressed = _t - (moves && _dragged is null ? Travel + .06 : .12);
        if (_step.Act is DemoAct.Click or DemoAct.DoubleClick) { Ring(drawing, at, pressed); if (_step.Act == DemoAct.DoubleClick) Ring(drawing, at, pressed - .2); }
        bool holding = _from != _step && (_from.Act == DemoAct.Press || _from.Drags), held = _step.Act == DemoAct.Press && (pressed > 0 || holding) || _step.Drags;
        if (held) { drawing.PushOpacity(.35); drawing.DrawEllipse(_ink.Accent, null, at, 10, 10); drawing.Pop(); }
        if (_step.Carries is { } does) Carried(drawing, at, does);
        drawing.PushTransform(new TranslateTransform(at.X, at.Y));
        drawing.DrawGeometry(Brushes.White, new Pen(UI.Brush("#1B1D22"), 1.2) { LineJoin = PenLineJoin.Round }, Arrow);
        drawing.Pop();
        if (_step.Act is DemoAct.WheelUp or DemoAct.WheelDown) Wheel(drawing, new Point(at.X + 22, at.Y + 4), _step.Act == DemoAct.WheelDown);
    }

    private void Ring(DrawingContext drawing, Point at, double t)
    {
        if (t is <= 0 or >= .45) return;
        double share = Soft.Out.Ease(t / .45);
        drawing.PushOpacity(1 - share);
        drawing.DrawEllipse(null, new Pen(_ink.Accent, 2.4), at, 4 + 15 * share, 4 + 15 * share);
        drawing.Pop();
    }

    private void Carried(DrawingContext drawing, Point at, string does)
    {
        DemoWindowView.File(drawing, new Point(at.X + 12, at.Y + 14));
        double wide = _ink.Wide(this, does, 11) + 14;
        _ink.Card(drawing, new Rect(at.X + 44, at.Y + 24, wide, 22), 5);
        _ink.Write(drawing, this, does, 11, _ink.Text, at.X + 51, at.Y + 35);
    }

    // A mouse whose wheel turns, with an arrow the way it turns.
    private void Wheel(DrawingContext drawing, Point at, bool down)
    {
        drawing.DrawRoundedRectangle(Brushes.White, new Pen(UI.Brush("#1B1D22"), 1.4), new Rect(at.X, at.Y, 18, 28), 9, 9);
        double turn = _t / .55 % 1, y = down ? turn : 1 - turn;
        drawing.PushOpacity(Math.Sin(Math.PI * turn) * .75 + .25);
        drawing.DrawRoundedRectangle(_ink.Accent, null, new Rect(at.X + 7.25, at.Y + 5 + 6 * y, 3.5, 7), 1.75, 1.75);
        drawing.Pop();
        double x = at.X + 27, middle = at.Y + 14, tip = down ? 1 : -1;
        var arrow = new StreamGeometry();
        using (var path = arrow.Open())
        {
            path.BeginFigure(new Point(x, middle - 7 * tip), false, false); path.LineTo(new Point(x, middle + 7 * tip), true, false);
            path.BeginFigure(new Point(x - 4, middle + 3 * tip), false, false); path.LineTo(new Point(x, middle + 7 * tip), true, true); path.LineTo(new Point(x + 4, middle + 3 * tip), true, true);
        }
        arrow.Freeze();
        // White under dark, so that it shows on the panel and on the desktop.
        foreach (var (color, thick) in new[] { ("#1B1D22", 4.4), ("#FFFFFF", 2d) }) drawing.DrawGeometry(null, new Pen(UI.Brush(color), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, arrow);
    }

    private void Grips(DrawingContext drawing)
    {
        var grip = _step.Island.Grip; if (grip == DemoGrip.None) return;
        var box = _pose.Box; double shown = _from.Island.Grip != DemoGrip.None ? 1 : Math.Clamp((_t - Travel * .7) / .16, 0, 1);
        if (shown <= 0) return;
        string accent = ResizeGripLayer.AccentOf(PanelTheme.Main); var glow = UI.Brush(accent); var quiet = UI.Brush(PanelTheme.Hex("textTertiary"));
        void Bar(double x, double y, double wide, double high, bool lit)
        {
            var bar = new Rect(x - wide / 2, y - high / 2, wide, high); double round = Math.Min(wide, high) / 2;
            drawing.PushOpacity(shown * (lit ? 1 : .6));
            if (lit) for (int i = 3; i >= 1; i--) { var halo = Rect.Inflate(bar, i * 1.6, i * 1.6); drawing.PushOpacity(.09 * (4 - i)); drawing.DrawRoundedRectangle(glow, null, halo, round + i * 1.6, round + i * 1.6); drawing.Pop(); }
            drawing.DrawRoundedRectangle(lit ? glow : quiet, new Pen(UI.Brush(PanelTheme.Hex("surface")), 1), bar, round, round);
            drawing.Pop();
        }
        if (grip == DemoGrip.End) { Bar(box.Right + 7, box.Y + box.Height / 2, 4, box.Height * .62, true); return; }
        double middle = box.Y + 20 + (box.Height - 20) / 2;
        Bar(box.X + 7, middle, 4, 34, false); Bar(box.Right - 7, middle, 4, grip == DemoGrip.Right ? 48 : 34, grip == DemoGrip.Right);
        Bar(box.X + box.Width / 2, box.Bottom - 7, grip == DemoGrip.Bottom ? 48 : 34, 4, grip == DemoGrip.Bottom);
    }

    private void Keys(DrawingContext drawing, string keys)
    {
        double shown = _from.Keys == keys ? 1 : Math.Clamp(_t / .14, 0, 1), wide = _ink.Wide(this, keys, 13, true) + 32;
        var box = new Rect((DemoStage.W - wide) / 2, DemoStage.Desktop - 58, wide, 36);
        drawing.PushOpacity(shown);
        _ink.Card(drawing, box, 8);
        drawing.DrawRoundedRectangle(_ink.Edge, null, new Rect(box.X + 1, box.Bottom - 4, box.Width - 2, 3), 2, 2);
        _ink.Write(drawing, this, keys, 13, _ink.Text, box.X + 16, box.Y + 17, true);
        drawing.Pop();
    }

    private void Volume(DrawingContext drawing, double volume)
    {
        double shown = _from.Volume is null ? Math.Clamp(_t / .16, 0, 1) : 1;
        var box = new Rect((DemoStage.W - 200) / 2, DemoStage.Desktop - 56, 200, 42); double middle = box.Y + 21;
        drawing.PushOpacity(shown);
        _ink.Card(drawing, box, 8);
        drawing.PushTransform(new TranslateTransform(box.X + 13, middle - 8));
        drawing.DrawGeometry(null, new Pen(_ink.Text, 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Speaker);
        drawing.Pop();
        var track = new Rect(box.X + 40, middle - 2, 116, 4);
        drawing.DrawRoundedRectangle(_ink.Lines, null, track, 2, 2); drawing.DrawRoundedRectangle(_ink.Accent, null, new Rect(track.X, track.Y, track.Width * volume / 100, 4), 2, 2);
        string number = Math.Round(volume).ToString("0"); _ink.Write(drawing, this, number, 12, _ink.Text, box.Right - 14 - _ink.Wide(this, number, 12), middle);
        drawing.Pop();
    }
    private static readonly Geometry Speaker = DemoWindowView.Frozen("M2.5,6.2 V9.8 H5 L8.5,12.8 V3.2 L5,6.2 Z M11,5.6 A3.4,3.4 0 0 1 11,10.4 M13,3.8 A6,6 0 0 1 13,12.2");

    private void Card(DrawingContext drawing, IReadOnlyList<(string Label, string Value)> lines)
    {
        const double size = 13.5, row = 26;
        double label = lines.Max(line => _ink.Wide(this, line.Label, size)), value = lines.Max(line => _ink.Wide(this, line.Value, size, true)), wide = label + 28 + value + 36;
        var box = new Rect((DemoStage.W - wide) / 2, 176, wide, lines.Count * row + 20);
        _ink.Card(drawing, box, 10);
        for (int i = 0; i < lines.Count; i++)
        {
            double middle = box.Y + 10 + row * (i + .5);
            _ink.Write(drawing, this, lines[i].Label, size, _ink.Quiet, box.X + 18, middle);
            _ink.Write(drawing, this, lines[i].Value, size, _ink.Text, box.Right - 18 - _ink.Wide(this, lines[i].Value, size, true), middle, true);
        }
    }
}
