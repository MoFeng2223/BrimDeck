using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The small desktop a demonstration is played on: a wallpaper, up to two windows, the taskbar, the island or its panel, and over
// them the pointer and what goes with it. Everything on it has its real size and the whole is shown smaller. Show draws any moment
// of the way from one step to the next from the two steps alone, so a moment looks the same however it is reached; Play runs
// through the steps once. It is the same for everyone, whatever this BrimDeck and this Windows are set to.
internal sealed class DemoStage : Border
{
    // A screen of 1920 by 1080 at 171 percent, with Windows' taskbar.
    public const double W = 1120, H = 630, Taskbar = 48, Desktop = H - Taskbar;
    // The widest it is shown.
    public const double Widest = 880;

    private readonly Canvas _scene;
    private readonly DemoIslandView _island;
    private readonly DemoWindowView _window = new(), _second = new(), _over = new(casts: false);
    private readonly DemoPointer _pointer;
    private readonly DemoVolume _volume = new();
    private readonly DemoTaskbar _taskbar = new();
    private IReadOnlyList<DemoStep> _steps = [];
    private long _began;
    private bool _running, _single;
    // How far the paused step has come, in seconds.
    private double _reached;

    // tall: Demo.Tall.
    public DemoStage(double width, double tall = 1)
    {
        Width = width; Height = Math.Round(width * H / W * tall); IsHitTestVisible = false;
        _scene = new Canvas { Width = W, Height = H }; _island = new(); _pointer = new(width / Widest) { Width = Width, Height = Height };
        foreach (UIElement layer in new UIElement[] { new DemoWallpaper(), _window, _second, _over, _taskbar, _island, _volume }) _scene.Children.Add(layer);
        Panel.SetZIndex(_taskbar, 20); Panel.SetZIndex(_island, 40); Panel.SetZIndex(_volume, 80); Panel.SetZIndex(_over, 61);
        Child = new Canvas { Width = Width, Height = Height, Clip = SmoothCorners.Outline(new Rect(0, 0, Width, Height), 8), Children = { _scene, _pointer } };
        Unloaded += (_, _) => { Stop(); _gone = true; }; Loaded += (_, _) => _gone = false;
    }

    public int Index { get; private set; }
    public bool Playing { get; private set; }
    public bool Paused { get; private set; }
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
    // It stays at the moment it has reached, and goes on from there.
    public void Pause()
    {
        _reached = System.Diagnostics.Stopwatch.GetElapsedTime(_began).TotalSeconds; Stop(); Paused = true; Changed?.Invoke();
    }
    public void Resume() { Playing = true; Begin(_reached); }
    public void Stop()
    {
        if (_running) { CompositionTarget.Rendering -= Frame; _running = false; }
        Playing = Paused = false;
    }

    private void Begin(double at = 0)
    {
        _began = System.Diagnostics.Stopwatch.GetTimestamp() - (long)(at * System.Diagnostics.Stopwatch.Frequency); Paused = false;
        if (!_running) { CompositionTarget.Rendering += Frame; _running = true; }
        Draw(Math.Min(at, _steps[Index].Length)); Changed?.Invoke();
    }

    private void Frame(object? sender, EventArgs e)
    {
        double t = System.Diagnostics.Stopwatch.GetElapsedTime(_began).TotalSeconds, length = _steps[Index].Length;
        // Standing still, a step needs time to be looked at.
        if (!Soft.Enabled) length = Math.Max(length - _steps[Index].Waits, 1.6);
        if (t < length) { Draw(t); return; }
        Draw(length);
        if (_single || Index == _steps.Count - 1) { Stop(); Changed?.Invoke(); return; }
        Index++; Begin();
    }
    private void Draw(double t) => Show(Index, Soft.Enabled ? t : _steps[Index].Still);

    // The moment t seconds into a step.
    public void Show(int index, double t)
    {
        Index = index;
        var step = _steps[index]; var from = index > 0 ? _steps[index - 1] : step;
        // Until a shortcut has been pressed the desktop stands as the last step left it; done: how long what this step does has gone on.
        var now = t < step.Waits ? from : step; double done = Math.Max(0, t - step.Waits), way = step.Drags ? step.Dragged(t) : Soft.Out.Ease(Math.Clamp(done / .28, 0, 1));
        var view = step.View; double k = Width / view.Width;
        _scene.RenderTransform = new MatrixTransform(k, 0, 0, k, -view.X * k, -view.Y * k);
        _taskbar.Show(now.Window, now.Second); _window.Show(from.Window, now.Window, way, done);
        Panel.SetZIndex(_window, now.Window switch { { Above: true } => 60, { Full: true } => 30, _ => 10 });
        Layers(from.Second, now.Second, way, done);
        // What moves in the content goes on over the steps that show it.
        double age = t; for (int i = index - 1; i >= 0 && now.Island.Face is { } face && _steps[i].Island.Face?.Key == face.Key; i--) age += _steps[i].Length;
        // The island follows a drag that holds it, but takes its own time once a dragged window has come to it or left it.
        double? met = step.Drags && from.Window is { } held && step.Window is { } put && held.Box != put.Box ? Met(step, held.Box, put.Box, from.Island.Box) : null;
        _island.Show(from.Island, t < met ? from.Island : now.Island, step.Drags && met is null ? way : null, met is { } since ? Math.Max(0, t - since) : done, age, step.Drags && from.Pointer is { } start && step.Pointer is { } end ? at => start + (end - start) * step.Dragged(at) : null);
        _volume.Show(from.Volume, now.Volume, done);
        // The ring of a click just before this step goes on over it.
        double pressed = t - DemoPointer.Presses(from, step), before = index > 0 ? t + from.Length - DemoPointer.Presses(index > 1 ? _steps[index - 2] : from, from) : double.MaxValue;
        _pointer.Show(from, step, view, step.Drags ? way : null, t, pressed, before);
    }

    // Where the second window comes above the island or falls behind it, what comes to the front is lifted for a moment and covers the
    // other gradually: a layer that only changed would not be noticed.
    private void Layers(DemoWindow? from, DemoWindow? to, double way, double t)
    {
        const double lifts = .5; bool above = to is { Above: true }, turns = from is not null && to is not null && from.Above != to.Above && t < lifts;
        double lift = turns ? Math.Sin(Math.PI * t / lifts) : 0, covers = Soft.InOut.Ease(Math.Clamp((t - .1) / .22, 0, 1));
        _second.Show(from, to, way, t, turns && above ? lift : 0); Panel.SetZIndex(_second, above && !turns ? 61 : 15);
        // The same window once more, over the island, which it covers as far as this one shows.
        if (turns) { _over.Show(from, to, way, t, above ? lift : 0); _over.Opacity = above ? covers : 1 - covers; } else _over.Show(null, null, 1, 0);
        double grows = turns && !above ? 1 + .06 * lift : 1;
        _island.RenderTransform = grows == 1 ? Transform.Identity : new ScaleTransform(grows, grows, W / 2, 0);
    }

    // When a dragged window first covers part of the island, or no longer covers any of it; the end of the drag where neither happens.
    private static double Met(DemoStep step, Rect from, Rect to, Rect island)
    {
        bool Covers(double t) { var both = Rect.Intersect(Mix(from, to, step.Dragged(t)), island); return !both.IsEmpty && both.Width > 0 && both.Height > 0; }
        bool before = Covers(0);
        for (double at = 0; at < step.DragEnds; at += 1 / 120d) if (Covers(at) != before) return at;
        return step.DragEnds;
    }
    internal static double Mix(double from, double to, double share) => from + (to - from) * share;
    internal static Rect Mix(Rect from, Rect to, double share) => new(Mix(from.X, to.X, share), Mix(from.Y, to.Y, share), Math.Max(0, Mix(from.Width, to.Width, share)), Math.Max(0, Mix(from.Height, to.Height, share)));
}

// The island or its panel: its content's pictures inside the panel's own surface, rim and shadow (IslandBorder), changing its form
// on the panel's own tracks and curves (MainWindow.LayoutExpansion), with the panel's own grips and move mode (ResizeGripLayer) and a notice's
// ripples, light and spring (IslandLiquid, NoticeRebound).
internal sealed class DemoIslandView : Canvas
{
    // BrimDeck's default theme, whatever theme is chosen.
    public static readonly PanelLook Look = PanelLook.Of(PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!));

    // All of it but what sinks into the edge it leaves (DemoLeaving), which stays in full while this rises out of the other one.
    private readonly Canvas _here = new(), _shadow = new(), _faces = new();
    private readonly IslandBorder _cast = new() { Inset = 1, MaterialOpacity = 1 }, _body = new() { MaterialOpacity = 1 };
    private readonly DemoNoticeLight _light = new();
    private readonly DemoNoticeLiquid _liquid = new();
    private readonly ResizeGripLayer _grips = new();
    private readonly DemoLeaving _leaving = new();
    private readonly Dictionary<string, FrameworkElement> _made = [];

    public DemoIslandView()
    {
        IsHitTestVisible = false; PanelLook.Set(this, Look);
        var glow = new DropShadowEffect { Direction = 270 }; Look.Dress(glow); glow.Freeze(); _shadow.Effect = glow; _shadow.Children.Add(_cast);
        Look.Dress(_cast); Look.Dress(_body);
        foreach (UIElement layer in new UIElement[] { _shadow, _light, _body, _liquid, _faces, _grips }) _here.Children.Add(layer);
        Children.Add(_leaving); Children.Add(_here);
    }

    // The faces of another choice, whose keys may stand for other content.
    public void Forget() { _faces.Children.Clear(); _made.Clear(); _leaving.Show(null); }

    // The default opening, one asked for by a shortcut, and the shares of it that closing and turning into another form take.
    private const double Opening = .36, Morphing = Opening * 1.3, DropFade = .17;
    private static readonly double Closing = PanelMotion.Length(360, closing: true, keyboard: false) / 1000d, ByKeys = PanelMotion.Length(360, closing: false, keyboard: true) / 1000d;

    // dragged: how far a drag has come, which the island then follows. age: how long the content has been showing. pointer: where the
    // drag has the pointer so many seconds into its step.
    public void Show(DemoIsland from, DemoIsland to, double? dragged, double t, double age, Func<double, Point>? pointer = null)
    {
        bool opens = to.Open && !from.Open, closes = from.Open && !to.Open, reshapes = from.Open && to.Open, morphs = !from.Open && !to.Open && from.Style != to.Style;
        double length = opens && to.ByKeys ? ByKeys : opens || reshapes ? Opening : closes ? Closing : morphs ? Morphing : Opening;
        double On(double start, double end, IEasingFunction ease) => dragged ?? ease.Ease(Math.Clamp((t / length - start) / (end - start), 0, 1));

        double way = opens ? On(0, 1, to.ByKeys ? Soft.Out : Soft.Bounce) : closes ? On(PanelMotion.CloseSurfaceDelay, to.IsLine ? .92 : 1, Soft.Drawer) : morphs ? On(0, 1, Soft.Follow) : On(0, 1, Soft.InOut);
        var box = DemoStage.Mix(from.Box, to.Box, way);
        // Dragged to another edge it does not cross the screen, as the notch and the line do not while they are moved (DemoMove).
        var on = to; DemoMove.Docked? left = null; double sunk = 0, risen = 1;
        if (dragged is not null && pointer is not null && !from.Open && !to.Open && from.Edge != to.Edge)
        {
            (var here, left) = DemoMove.At(from, to, pointer, t);
            if (left is not null)
            {
                double moved = Soft.Follow.Ease(Math.Clamp((t - here.Since) / MoveGhost.FillSeconds, 0, 1));
                (risen, sunk) = (Soft.Out.Ease(moved), Soft.Out.Ease(1 - moved));
            }
            on = to with { Edge = here.Edge }; box = here.Box(risen, to.IsLine);
        }
        _leaving.Show(to, left, sunk);
        bool rebounds = from.Notice == NoticeShapeMotion.Rebound && to.Notice is null && !to.Open;
        if (to.Springs || rebounds)
        {
            double wide = (to.Springs ? NoticeRebound.Enter(from.Box.Width, to.Box.Width, 0, 1) : NoticeRebound.Return(from.Box.Width, to.Box.Width, 0, 1)).At(t).Width;
            box = new Rect(to.Box.X + (to.Box.Width - wide) / 2, to.Box.Y, wide, to.Box.Height);
        }
        if (to.Pulse) box.Inflate(NoticeRebound.PulseDip * NoticeRebound.PulseAt(t), 0);
        // Between forms the corners turn early, and the shoulders and the round top take turns.
        bool flares = morphs && to.Shoulder > 0, folds = morphs && !flares && from.Shoulder > 0;
        double turned = folds ? On(.3, .7, Soft.Out) : morphs ? On(0, .4, Soft.Out) : opens ? On(0, 1, Soft.Out) : Math.Clamp(way, 0, 1);
        double shoulder = Math.Max(0, DemoStage.Mix(from.Shoulder, to.Shoulder, flares ? On(.4, 1, Soft.Follow) : folds ? On(0, .3, Soft.Follow) : turned));
        double near = DemoStage.Mix(from.Near, to.Near, turned), far = DemoStage.Mix(from.Far, to.Far, turned);
        // The indicator's color shows only at the line's size, and its surface has no rim.
        double line = to.IsLine ? from.IsLine ? 1 : morphs ? On(.65, 1, Soft.InOut) : On(.85, 1, Soft.InOut) : 0;
        double rim = to.IsLine ? from.IsLine ? 0 : 1 - On(.2, .7, Soft.Out) : from.IsLine ? On(.2, .5, Soft.Out) : 1;
        // For a notice the indicator becomes the notch or the capsule and goes back on a way of its own.
        bool pops = to.Forms || from.Notice is not null && !from.IsLine && to.IsLine;
        if (pops) { (box, shoulder, near, far, line) = DemoNoticeMotion.Between(from, to, t); rim = 1 - line; }
        // Rising out of an edge it is faint at first, as the one that sinks is at last (MoveGhost.DrawDocked).
        Opacity = DemoStage.Mix(from.Opacity, to.Opacity, Math.Clamp(t / .22, 0, 1)); _here.Opacity = Math.Clamp(risen * 1.5, 0, 1);
        Visibility = Opacity > 0 ? Visibility.Visible : Visibility.Collapsed;

        var color = Blend(Look.ColorOf("surface"), Look.ColorOf("indicator"), line);
        if (to.IsLine && to.Light is { } lit) color = Blend(color, DemoNoticeLight.OnLine(lit), IslandLiquid.BreathAt(t - to.EffectsAt) * .85);
        var frame = Frame(on.Edge, box);
        // In a frame whose top is the edge the island hangs from.
        var corners = new CornerRadius(near, near, far, far); var laid = on.Across ? new Size(box.Height, box.Width) : box.Size;
        foreach (var shape in new[] { _cast, _body })
        {
            shape.Width = laid.Width; shape.Height = laid.Height; shape.ShoulderRadius = shoulder; shape.CornerRadius = corners; shape.RenderTransform = frame;
            shape.MaterialOpacity = rim; shape.Background = Solid(color);
        }
        // Only the collapsed notch and capsule cast a shadow.
        static double Casts(DemoIsland island) => island.Open || island.IsLine ? 0 : 1;
        _shadow.Opacity = DemoStage.Mix(Casts(from), Casts(to), opens ? On(0, .3, Soft.Out) : morphs ? On(.2, .9, Soft.Out) : On(.5, 1, Soft.Out));

        if (pops) _shadow.Opacity = to.Forms ? Math.Clamp((t - DemoNoticeMotion.Popup) / .1, 0, 1) : 0;

        double since = t - to.EffectsAt; _light.Show(to, box, since); _liquid.Show(to, box, since);
        var outline = IslandBorder.BuildOutline(laid.Width, laid.Height, shoulder, corners).Clone(); var own = outline.Clone(); outline.Transform = frame; outline.Freeze();
        _faces.Clip = outline;
        Faces(from, to, box, On, t, age);
        Grips(from, to, on, own, box, t, risen);
    }

    // From a frame whose top edge is the edge the island is on, as EdgeFrame has it, to where the island is.
    internal static MatrixTransform Frame(ScreenEdge edge, Rect box)
    {
        var frame = new MatrixTransform(edge switch
        {
            ScreenEdge.Bottom => new Matrix(1, 0, 0, -1, box.X, box.Bottom), ScreenEdge.Left => new Matrix(0, 1, 1, 0, box.X, box.Y), ScreenEdge.Right => new Matrix(0, 1, -1, 0, box.Right, box.Y), _ => new Matrix(1, 0, 0, 1, box.X, box.Y)
        });
        frame.Freeze(); return frame;
    }

    private void Faces(DemoIsland from, DemoIsland to, Rect box, Func<double, double, IEasingFunction, double> on, double t, double age)
    {
        bool same = from.Face?.Key == to.Face?.Key;
        foreach (var made in _made.Values) { made.Visibility = Visibility.Hidden; (made as DemoPicture)?.Turn(1, 0, 1, 0); }
        if (same) { if (to.Face is { } kept) Place(kept, to, box, 1, 1, t, age); return; }
        // Another page of the open panel takes over as PageHandover has it: the header stays, spread over the panel's width, the old page
        // leaves to the left, shrinking to the new page's size, and the new one comes from the right.
        if (from.Open && to.Open && from.Face is { } before && to.Face is { } after && Made(before) is DemoPicture leaving && Made(after) is DemoPicture arriving)
        {
            double gone = Soft.Follow.Ease(Math.Clamp(t / .2, 0, 1)), here = Soft.Follow.Ease(Math.Clamp(t / (Soft.Short / 1000d), 0, 1)), fit = Math.Min(1, Math.Min(after.Size.Width / before.Size.Width, after.Size.Height / before.Size.Height));
            leaving.Turn(1 - gone, -PageHandover.Travel * gone, DemoStage.Mix(1, fit, gone), null); arriving.Turn(here, PageHandover.Travel * (1 - here), 1, (box.Width - after.Size.Width) / 2);
            if (gone < 1) Place(before, from, box, 1, 1, t, null); Place(after, to, box, 1, 1, t, age);
            return;
        }
        bool opens = to.Open && !from.Open, closes = from.Open && !to.Open, morphs = !from.Open && !to.Open && from.Style != to.Style;
        // The tracks of the panel: the collapsed row leaves quickly and the page follows the surface; closing, the page leaves first and
        // the row lands last.
        double leaves = opens ? on(0, .15, Soft.Out) : closes ? on(0, .3, Soft.Out) : to.IsLine ? on(0, .35, Soft.Out) : morphs ? 1 : on(0, .3, Soft.Out);
        double comes = opens ? on(.12, .8, Soft.Out) : closes ? on(.62, 1, Soft.Out) : morphs ? on(.55, 1, Soft.Out) : on(.15, .7, Soft.Out);
        // A notice's words and the island's own take turns, by their opacity alone.
        bool notice = from.Notice is not null || to.Notice is not null;
        if (notice) (leaves, comes) = opens ? (1, comes) : DemoNoticeMotion.Turns(from, to, t);
        // Lifted to be moved it shows the move icon alone, which takes the row's place as it appears (Grips), however far the drag has come.
        if (to.Moving && to.Face is null) leaves = Math.Clamp(t / Eased.Hover, 0, 1);
        if (from.Face is { } old && leaves < 1) Place(old, from, box, 1 - leaves, from.Open || notice ? 1 : DemoStage.Mix(1, Soft.Shrunk, leaves), t, null);
        if (to.Face is { } face) Place(face, to, box, comes, to.Open || notice || !closes && !morphs ? 1 : DemoStage.Mix(Soft.Shrunk, 1, comes), t, age);
    }

    private FrameworkElement Made(DemoFace face)
    {
        if (!_made.TryGetValue(face.Key, out var element)) { _made[face.Key] = element = face.Make(); element.Width = face.Size.Width; element.Height = face.Size.Height; _faces.Children.Add(element); }
        return element;
    }
    public void Prepare(DemoIsland island) { if (island.Face is { } face && !_made.ContainsKey(face.Key)) Made(face).Visibility = Visibility.Hidden; }

    private void Place(DemoFace face, DemoIsland island, Rect box, double shown, double scale, double t, double? age)
    {
        var element = Made(face); var size = face.Size;
        element.Visibility = shown > 0 ? Visibility.Visible : Visibility.Hidden; element.Opacity = shown;
        // Against the edge the island hangs from, and in its middle along it; the collapsed row in the middle both ways.
        double x = box.X + (box.Width - size.Width) / 2, y = !island.Open ? box.Y + (box.Height - size.Height) / 2 : island.Edge == ScreenEdge.Bottom ? box.Bottom - size.Height : box.Y;
        SetLeft(element, x); SetTop(element, y); (element as IDemoFitted)?.Fit(box.Size);
        element.RenderTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale, size.Width / 2, size.Height / 2);
        if (age is { } since) foreach (var part in Within(element)) if (part is IDemoLive live) live.At(since);
    }
    private static IEnumerable<DependencyObject> Within(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) foreach (var below in Within(child)) yield return below;
    }

    // on: the island on the edge it is on at this moment. risen: how far a moved island is out of the edge it came to, which its icon waits for as on the panel (MoveGhost.DrawDocked).
    private void Grips(DemoIsland from, DemoIsland to, DemoIsland on, Geometry outline, Rect box, double t, double risen = 1)
    {
        // The layer draws in the frame of the edge the island hangs from, as on the panel: at the bottom, upside down about the island's middle.
        var place = on.Across ? new DipRect(0, 0, box.Height, box.Width) : new DipRect(box.X, box.Y, box.Width, box.Height);
        // Let go, the look of being moved fades over the island's own content, as the overlay does (MoveOverlay.FadeOut).
        double fades = from.Moving && !to.Moving && !to.Open ? 1 - Soft.Out.Ease(Math.Clamp(t / DropFade, 0, 1)) : 0;
        _grips.RenderTransform = on.Across ? Frame(on.Edge, box) : (to.Moving || fades > 0) && on.Edge == ScreenEdge.Bottom ? new MatrixTransform(1, 0, 0, -1, 0, box.Y + box.Bottom) : Transform.Identity;
        if (fades > 0) { _grips.PoseMove(place, outline, to.Hangs, fades, to.IsLine); return; }
        if (to.Moving) { _grips.PoseMove(place, outline, to.Hangs, from.Moving ? 1 : Math.Clamp(t / Eased.Hover, 0, 1), to.IsLine, to.IsLine ? risen : Math.Clamp(risen * 2 - 1, 0, 1)); return; }
        // Once the pointer has come to them.
        double shown = to.Grip == DemoGrip.None ? 0 : from.Grip != DemoGrip.None ? 1 : Math.Clamp((t - DemoPointer.Travel * .7) / Eased.Hover, 0, 1);
        double turned = Math.Clamp((t - DemoPointer.Travel * .7) / Eased.Hover, 0, 1);
        double Lit(DemoGrip grip) => DemoStage.Mix(from.Grip == grip ? 1 : 0, to.Grip == grip ? 1 : 0, turned);
        // The handle above the clock shows by itself: the pointer that is near it is in the header, away from the sides and the bottom.
        bool top = to.Grip == DemoGrip.Top;
        _grips.Pose(to.Open ? ResizeGripLayer.Form.Panel : ResizeGripLayer.Form.Compact, place, PanelHeader.ToolbarFor(to.Box.Height), to.Far, to.IsLine, to.Grip == DemoGrip.End || top ? 0 : shown, Lit(DemoGrip.Right) + (to.Open ? 0 : Lit(DemoGrip.End)), Lit(DemoGrip.Bottom), to.Sized ? $"{box.Width:0} × {box.Height:0}" : "",
            top ? shown : 0, Lit(DemoGrip.Top));
    }

    internal static Color Blend(Color from, Color to, double share) => Color.FromArgb((byte)Math.Round(from.A + (to.A - from.A) * share), (byte)Math.Round(from.R + (to.R - from.R) * share),
        (byte)Math.Round(from.G + (to.G - from.G) * share), (byte)Math.Round(from.B + (to.B - from.B) * share));
    internal static SolidColorBrush Solid(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }
}

// The notch or the line while it is dragged from one edge to another, worked out as MoveGhost has it: it follows the pointer along its
// edge until the pointer is nearer another one (CollapsedMove.NearestEdge), then sinks into its edge where it is while it rises out of
// the other one under the pointer, and takes the size it has there. By the taskbar it hangs from the screen's edge while the pointer is
// over the taskbar, else from the taskbar's inner edge. The fills move from rest over MoveGhost.FillSeconds (an Eased, which is
// Soft.Follow) and are drawn eased once more. Two things are left out, which a demonstration should keep clear of: the edge's middle does
// not hold it, and it leaves only one edge at a time.
internal static class DemoMove
{
    // Along: where its middle is along the edge; Line: the line it hangs from; Gap: how far it stands off that; Since: when it came to this edge.
    internal readonly record struct Docked(ScreenEdge Edge, double Along, double Line, double Gap, double Length, double Depth, double Since)
    {
        public bool Across => Edge is ScreenEdge.Left or ScreenEdge.Right;
        // This far out of its edge (MoveGhost.DrawDocked): this much of its depth, and from three quarters of its length to all of it; the
        // line keeps its distance from the edge and grows thicker.
        public Rect Box(double fill, bool line)
        {
            double length = Length * (.75 + .25 * fill), depth = Math.Max(.5, Depth * fill), near = Gap + (line ? (Depth - depth) / 2 : 0);
            var box = new EdgeFrame(Edge, DemoStage.W, DemoStage.H, Line).ToScreen(new DipRect(Along - length / 2, near, length, depth));
            return new(box.X, box.Y, box.Width, box.Height);
        }
    }

    // Where it is t seconds into a drag, and how it left its last edge; null while it is on its first one.
    public static (Docked Now, Docked? Left) At(DemoIsland from, DemoIsland to, Func<double, Point> pointer, double t)
    {
        var work = new DipRect(0, 0, DemoStage.W, DemoStage.Desktop); double Line(ScreenEdge edge, bool over) => CollapsedMove.Line(edge, over, DemoStage.W, DemoStage.H, work);
        double Gap(DemoIsland island) { var box = new EdgeFrame(island.Edge, DemoStage.W, DemoStage.H, Line(island.Edge, island.OverTaskbar)).FromScreen(new DipRect(island.Box.X, island.Box.Y, island.Box.Width, island.Box.Height)); return box.Y; }
        double gap = Gap(from), held = from.Middle - CollapsedMove.Along(from.Edge, pointer(0).X, pointer(0).Y);
        var home = new Docked(from.Edge, from.Middle, Line(from.Edge, from.OverTaskbar), gap, from.Length, from.Depth, 0); Docked? left = null;
        // In steps of the same length however far it goes, so that a moment is the same however it is reached.
        const double step = 1 / 240d; int steps = (int)Math.Round(t / step);
        for (int i = 1; i <= steps; i++)
        {
            double at = i * step; var (x, y) = (pointer(at).X, pointer(at).Y); var edge = CollapsedMove.NearestEdge(x, y, DemoStage.W, DemoStage.H, home.Edge);
            bool over = CollapsedMove.AnchorAt(edge, x, y, DemoStage.W, DemoStage.H, work) == EdgeAnchor.Screen; double line = Line(edge, over), along = CollapsedMove.Along(edge, x, y);
            // It comes at the length it had, on an edge that runs the other way with the depth of its height setting, and takes the size it has there (MoveGhost.SizeOn).
            if (edge != home.Edge)
            {
                left = home; held = 0; home = home with { Edge = edge, Along = along, Line = line, Length = from.Length, Since = at };
                home = home with { Depth = from.IsLine || home.Across == from.Across ? from.Depth : from.NotchHeight };
            }
            var island = edge == to.Edge ? to : from; double half = home.Length / 2, span = CollapsedMove.Span(edge, DemoStage.W, DemoStage.H);
            // How much of what is left it makes up in a step (MoveGhost.Follow, Resize).
            double follows = 1 - Math.Exp(-step / MoveGhost.Follow), sizes = 1 - Math.Exp(-step / MoveGhost.Resize);
            home = home with
            {
                Along = DemoStage.Mix(home.Along, Math.Clamp(along + held, half, span - half), follows), Line = DemoStage.Mix(home.Line, line, follows),
                Length = DemoStage.Mix(home.Length, island.Length, sizes), Depth = DemoStage.Mix(home.Depth, island.Depth, sizes)
            };
        }
        return (home, left);
    }
}

// The notch or the line on the edge it has been dragged away from, sinking into it as it is drawn while it is moved (MoveGhost).
internal sealed class DemoLeaving : FrameworkElement
{
    private DemoIsland? _island;
    private DemoMove.Docked? _left;
    private double _fill;

    public DemoLeaving() => IsHitTestVisible = false;

    // island: what is moved; left: how it was on the edge it leaves; fill: how much of it is still out of that edge.
    public void Show(DemoIsland? island, DemoMove.Docked? left = null, double fill = 0)
    {
        if (fill < .01) left = null;
        if (left is null && _left is null) return;
        (_island, _left, _fill) = (island, left, fill); InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_island is not { } island || _left is not { } left) return;
        var look = PanelLook.Of(this); var place = left.Box(_fill, island.IsLine); double size = MoveLook.IconSize(island.IsLine ? 28 : Math.Min(left.Length, left.Depth));
        // In the frame of the edge.
        var box = left.Across ? new Size(place.Height, place.Width) : place.Size;
        Geometry outline = island.IsLine ? new RectangleGeometry(new Rect(box), box.Height / 2, box.Height / 2) : IslandBorder.BuildOutline(box.Width, box.Height, island.Shoulder, new CornerRadius(island.Near, island.Near, island.Far, island.Far), 0);
        drawing.PushTransform(DemoIslandView.Frame(left.Edge, place)); drawing.PushOpacity(Math.Clamp(_fill * 1.5, 0, 1));
        MoveLook.Surface(drawing, outline, 1, veil: false, look: look); MoveLook.Outline(drawing, outline, 1, island.Hangs, look: look);
        // The line is too thin to hold the icon, which shows just past it.
        if (island.IsLine) MoveLook.Icon(drawing, new Point(box.Width / 2, box.Height + 4 + size / 2), size, _fill, look: look);
        else MoveLook.Icon(drawing, new Point(box.Width / 2, box.Height / 2), size, Math.Clamp(_fill * 2 - 1, 0, 1), look: look);
        drawing.Pop(); drawing.Pop();
    }
}

// The pointer, its clicks, and what else lies over everything: what it carries, the shortcut pressed and the lines beside an
// enlarged island. They keep their size however close the desktop is shown. unit: how large the stage is against its widest.
internal sealed class DemoPointer(double unit) : FrameworkElement
{
    public const double Travel = .42;
    private static readonly Geometry Arrow = DemoInk.Frozen("M0,0 V17.2 L4,13.4 L6.7,19.6 L9.6,18.3 L7,12.3 H12.4Z"),
        Hand = DemoInk.Frozen("M6.2,0 C7.3,0 8.1,.8 8.1,1.9 V7.6 C8.4,7 9.1,6.7 9.8,6.8 C10.7,6.9 11.3,7.5 11.4,8.3 C11.8,7.9 12.4,7.7 13,7.9 C13.8,8.1 14.3,8.7 14.4,9.5 C14.8,9.2 15.4,9.1 15.9,9.3 C16.7,9.6 17,10.2 17,11 V15 C17,18.6 14.8,21 11.2,21 H9.8 C7.4,21 6,20 4.8,18.2 L.6,12.2 C0,11.2 .2,10.2 1,9.6 C1.8,9 2.8,9.2 3.5,10 L4.3,11 V1.9 C4.3,.8 5.1,0 6.2,0Z"),
        Across = DemoInk.Frozen("M-11,0 L-6,-5 V-1.4 H6 V-5 L11,0 L6,5 V1.4 H-6 V5Z"),
        Around = DemoInk.Frozen("M0,-11 L4,-7 H1.3 V-1.3 H7 V-4 L11,0 L7,4 V1.3 H1.3 V7 H4 L0,11 L-4,7 H-1.3 V1.3 H-7 V4 L-11,0 L-7,-4 V-1.3 H-1.3 V-7 H-4Z");
    private DemoStep _from = null!, _step = null!;
    private Rect _view;
    private double? _dragged;
    private double _t, _pressed, _before;

    // pressed, before: how long ago this step's click and the last step's came, in seconds.
    public void Show(DemoStep from, DemoStep step, Rect view, double? dragged, double t, double pressed, double before) { _from = from; _step = step; _view = view; _dragged = dragged; _t = t; _pressed = pressed; _before = before; InvalidateVisual(); }

    // When in its step a click comes: once the pointer has arrived, or at the end where the next step shows what it does
    // (DemoStep.Leads). The second click of two comes Twice later.
    private const double Twice = .2, Answers = .14;
    public static double Presses(DemoStep from, DemoStep step)
    {
        double ready = from.Pointer is { } start && step.Pointer is { } end && start != end && !step.Drags ? Travel + .06 : .12;
        return step.Leading ? Math.Max(ready, step.Length - Answers - (step.Act == DemoAct.DoubleClick ? Twice : 0)) : ready;
    }

    // From the desktop to here, in units.
    private Point Here(Point at) => new((at.X - _view.X) / _view.Width * Width / unit, (at.Y - _view.Y) / _view.Width * Width / unit);

    protected override void OnRender(DrawingContext drawing)
    {
        if (_step is null) return;
        drawing.PushTransform(new ScaleTransform(unit, unit));
        if (_step.Card is { } card) Card(drawing, card);
        if (_step.Keys is { } keys) Keys(drawing, keys);
        Headlines(drawing);
        if (_step.Pointer is { } to) Pointer(drawing, to);
        drawing.Pop();
    }

    private void Pointer(DrawingContext drawing, Point to)
    {
        var start = _from.Pointer ?? to; bool moves = start != to;
        double way = _dragged ?? (moves ? Soft.InOut.Ease(Math.Clamp(_t / Travel, 0, 1)) : 1);
        var at = Here(start + (to - start) * way);
        if (_from != _step && _from.Pointer is not null) Rings(drawing, Here(start), _from.Act, _before);
        Rings(drawing, at, _step.Act, _pressed);
        bool holding = _from != _step && (_from.Act == DemoAct.Press || _from.Drags), held = _step.Act == DemoAct.Press && (_pressed > 0 || holding) || _step.Drags;
        if (held) { drawing.PushOpacity(.35); drawing.DrawEllipse(DemoInk.Accent, null, at, 11, 11); drawing.Pop(); Circle(drawing, at, 11, 1.6); }
        if (_step.Carries is { } does) Carried(drawing, at, does);
        if (_step.Tip is { } tip) Tip(drawing, at, tip, Math.Clamp((_t - Travel - .12) / .12, 0, 1));
        var cursor = way < .7 && _dragged is null ? _from.Cursor : _step.Cursor;
        var shape = cursor switch { DemoCursor.Hand => Hand, DemoCursor.SizeAcross or DemoCursor.SizeDown => Across, DemoCursor.Move => Around, _ => Arrow };
        drawing.PushTransform(new TranslateTransform(at.X - (cursor == DemoCursor.Hand ? 6 : 0), at.Y));
        if (cursor == DemoCursor.SizeDown) drawing.PushTransform(new RotateTransform(90));
        // Windows' pointer: white in a thin black outline, over a soft shadow.
        drawing.PushTransform(new TranslateTransform(1.2, 1.6)); drawing.PushOpacity(.22); drawing.DrawGeometry(Brushes.Black, new Pen(Brushes.Black, 2) { LineJoin = PenLineJoin.Round }, shape); drawing.Pop(); drawing.Pop();
        drawing.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.1) { LineJoin = PenLineJoin.Round }, shape);
        if (cursor == DemoCursor.SizeDown) drawing.Pop();
        drawing.Pop();
        if (_step.Act is DemoAct.WheelUp or DemoAct.WheelDown) Wheel(drawing, new Point(at.X + 24, at.Y + 4), _step.Act == DemoAct.WheelDown);
    }

    private static void Rings(DrawingContext drawing, Point at, DemoAct act, double t)
    {
        if (act is DemoAct.Click or DemoAct.DoubleClick) Ring(drawing, at, t);
        if (act == DemoAct.DoubleClick) Ring(drawing, at, t - Twice);
    }
    private static void Ring(DrawingContext drawing, Point at, double t)
    {
        if (t is <= 0 or >= .45) return;
        double share = Soft.Out.Ease(t / .45);
        drawing.PushOpacity(1 - share); Circle(drawing, at, 4 + 17 * share, 2.6); drawing.Pop();
    }
    // The accent between two white lines, so that it shows on the dark island as it does on the light desktop.
    private static void Circle(DrawingContext drawing, Point at, double radius, double thick)
    {
        drawing.DrawEllipse(null, new Pen(Brushes.White, thick + 2.4), at, radius, radius); drawing.DrawEllipse(null, new Pen(DemoInk.Accent, thick), at, radius, radius);
    }

    // The file as Windows carries it, faint, and BrimDeck's word beside the pointer.
    private static void Carried(DrawingContext drawing, Point at, string does)
    {
        drawing.PushOpacity(.85); DemoInk.File(drawing, new Rect(at.X + 10, at.Y + 14, 34, 42)); drawing.Pop();
        double wide = DemoInk.Wide(does, 12) + 18; var box = new Rect(at.X + 48, at.Y + 26, wide, 24);
        DemoInk.Card(drawing, box, 6); DemoInk.Write(drawing, does, 12, DemoInk.Text, box.X + 9, box.Y + 12);
    }

    private static void Tip(DrawingContext drawing, Point at, string words, double shown)
    {
        if (shown <= 0) return;
        var box = new Rect(at.X + 14, at.Y + 20, DemoInk.Wide(words, 13) + 20, 28);
        drawing.PushOpacity(shown); DemoInk.Card(drawing, box, 5); DemoInk.Write(drawing, words, 13, DemoInk.Text, box.X + 10, box.Y + 14); drawing.Pop();
    }

    // A mouse whose wheel turns, with an arrow the way it turns.
    private void Wheel(DrawingContext drawing, Point at, bool down)
    {
        drawing.DrawRoundedRectangle(Brushes.White, new Pen(UI.Brush("#1B1D22"), 1.4), new Rect(at.X, at.Y, 20, 31), 10, 10);
        double turn = _t / .55 % 1, y = down ? turn : 1 - turn;
        drawing.PushOpacity(Math.Sin(Math.PI * turn) * .75 + .25);
        drawing.DrawRoundedRectangle(DemoInk.Accent, null, new Rect(at.X + 8, at.Y + 5 + 7 * y, 4, 8), 2, 2);
        drawing.Pop();
        double x = at.X + 30, middle = at.Y + 15.5, tip = down ? 1 : -1;
        var arrow = new StreamGeometry();
        using (var path = arrow.Open())
        {
            path.BeginFigure(new Point(x, middle - 8 * tip), false, false); path.LineTo(new Point(x, middle + 8 * tip), true, false);
            path.BeginFigure(new Point(x - 4.5, middle + 3.5 * tip), false, false); path.LineTo(new Point(x, middle + 8 * tip), true, true); path.LineTo(new Point(x + 4.5, middle + 3.5 * tip), true, true);
        }
        arrow.Freeze();
        // White over dark, so that it shows on the panel and on the desktop.
        foreach (var (color, thick) in new[] { ("#1B1D22", 4.6), ("#FFFFFF", 2.1) }) drawing.DrawGeometry(null, new Pen(UI.Brush(color), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, arrow);
    }

    // The keys pressed, each on a cap of its own ("Ctrl+Alt+B" is three), after the words before them, if any ("words|keys").
    private void Keys(DrawingContext drawing, string keys)
    {
        const double size = 14, high = 30, gap = 6;
        var parts = keys.Split('|'); string words = parts.Length > 1 ? parts[0] : ""; var caps = parts[^1].Split('+'); double lead = words.Length > 0 ? DemoInk.Wide(words, size) + 14 : 0;
        var wides = caps.Select(cap => Math.Max(high, DemoInk.Wide(cap, size, true) + 20)).ToArray(); double wide = lead + wides.Sum() + gap * (caps.Length - 1) + 28;
        var box = new Rect((DemoStage.Widest - wide) / 2, DemoStage.Widest * DemoStage.H / DemoStage.W - 38 - 24 - high, wide, high + 20);
        double shown = Math.Clamp((_t - DemoStep.KeysShow) / .14, 0, 1), down = Math.Clamp((_t - DemoStep.KeysPressed) / .08, 0, 1);
        if (shown <= 0) return;
        // Pressed, the caps sink into their edge and light up, and stay so.
        var edge = DemoIslandView.Solid(DemoIslandView.Blend(Color.FromRgb(0xC3, 0xC9, 0xD2), Color.FromRgb(0x00, 0x67, 0xC0), down)); var fill = DemoIslandView.Solid(DemoIslandView.Blend(Colors.White, Color.FromRgb(0xCC, 0xE4, 0xF9), down));
        drawing.PushOpacity(shown); DemoInk.Card(drawing, box, 10);
        double x = box.X + 14, middle = box.Y + box.Height / 2;
        if (lead > 0) DemoInk.Write(drawing, words, size, DemoInk.Text, x, middle); x += lead;
        for (int i = 0; i < caps.Length; i++)
        {
            var cap = new Rect(x, middle - high / 2 + 3 * down, wides[i], high - 2);
            drawing.DrawRoundedRectangle(edge, null, new Rect(x, middle - high / 2 + 2, wides[i], high), 6, 6); drawing.DrawRoundedRectangle(fill, new Pen(edge, 1), cap, 6, 6);
            DemoInk.Write(drawing, caps[i], size, DemoInk.Text, x + (wides[i] - DemoInk.Wide(caps[i], size, true)) / 2, cap.Y + cap.Height / 2, true); x += wides[i] + gap;
        }
        drawing.Pop();
    }

    // In the middle of the desktop left free under a panel 200 DIPs high. One goes before the next comes.
    private void Headlines(DrawingContext drawing)
    {
        bool stays = _from != _step && _from.Headline == _step.Headline;
        if (_from != _step && !stays && _from.Headline is { } old) Headline(drawing, old, 1 - Math.Clamp(_t / .14, 0, 1));
        if (_step.Headline is { } now) Headline(drawing, now, stays ? 1 : Soft.Out.Ease(Math.Clamp((_t - .14) / .22, 0, 1)));
    }
    private static void Headline(DrawingContext drawing, (string Words, string? Under) line, double shown)
    {
        if (shown <= 0) return;
        const double size = 34, small = 19, middle = 352;
        drawing.PushOpacity(shown);
        // Bold rather than semibold: Chinese has no weight between, and Latin letters among it would look thin.
        var words = DemoInk.Words(line.Words, size, DemoInk.Text, true); words.SetFontWeight(FontWeights.Bold);
        drawing.DrawText(words, new Point((DemoStage.Widest - words.Width) / 2, (line.Under is null ? middle : middle - 16) - words.Height / 2));
        if (line.Under is { } under) DemoInk.Write(drawing, under, small, DemoInk.Text, (DemoStage.Widest - DemoInk.Wide(under, small)) / 2, middle + 24);
        drawing.Pop();
    }

    private static void Card(DrawingContext drawing, IReadOnlyList<(string Label, string Value)> lines)
    {
        const double size = 15, row = 30;
        double label = lines.Max(line => DemoInk.Wide(line.Label, size)), value = lines.Max(line => DemoInk.Wide(line.Value, size, true)), wide = label + 32 + value + 40;
        var box = new Rect((DemoStage.Widest - wide) / 2, 172, wide, lines.Count * row + 20);
        DemoInk.Card(drawing, box, 10);
        for (int i = 0; i < lines.Count; i++)
        {
            double middle = box.Y + 10 + row * (i + .5);
            DemoInk.Write(drawing, lines[i].Label, size, DemoInk.Quiet, box.X + 20, middle);
            DemoInk.Write(drawing, lines[i].Value, size, DemoInk.Text, box.Right - 20 - DemoInk.Wide(lines[i].Value, size, true), middle, true);
        }
    }
}
