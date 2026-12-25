using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// What a demonstration plays, described apart from how it is drawn: the choices it compares, and for each the steps, one moment
// of a small desktop after another. DemoStage moves from one step to the next; a new demonstration needs only its steps
// (SettingsDemos.*.cs). All places are in the stage's own DIPs (DemoStage.W by DemoStage.H).
internal sealed record Demo(IReadOnlyList<DemoOption> Options)
{
    // The dialog's title where the row's own does not say what is shown.
    public string? Title { get; init; }
    // The choice shown first where the setting's value is none of the choices.
    public int Start { get; init; }
    // Whether the choice shown can be set from the dialog.
    public bool Applies { get; init; } = true;
}

// Value: what the row's setting takes, null for an example that is not one value of it.
// Now: whether the setting is on this choice, where its value does not say so by itself.
internal sealed record DemoOption(object? Value, string Name, string Note, IReadOnlyList<DemoStep> Steps) { public Func<bool>? Now { get; init; } }

internal enum DemoAct { None, Click, DoubleClick, Press, WheelUp, WheelDown }

internal sealed record DemoStep(string Caption, DemoIsland Island)
{
    public Point? Pointer { get; init; }
    public DemoAct Act { get; init; }
    // The pointer takes what it holds along: the pointer, the windows and the island move together.
    public bool Drags { get; init; }
    // The files the pointer carries are drawn beside it, with what letting go will do to them.
    public string? Carries { get; init; }
    public DemoWindow? Window { get; init; }
    public DemoWindow? Second { get; init; }
    // The shortcut pressed at this step.
    public string? Keys { get; init; }
    // The volume Windows shows, in percent.
    public double? Volume { get; init; }
    // Lines beside an enlarged island that say what is seen on it.
    public IReadOnlyList<(string Label, string Value)>? Card { get; init; }
    // How long the step stays before the next one, in seconds; 0 for what its kind needs.
    public double Seconds { get; init; }

    public double Length => Seconds > 0 ? Seconds : Act switch
    {
        DemoAct.DoubleClick => 1, DemoAct.Click => .9, DemoAct.Press => .75, DemoAct.WheelUp or DemoAct.WheelDown => 1.3, _ => Drags ? 1.1 : Island.Open ? 1.5 : 1
    };
    // The moment that shows the step best when it stands still: the light at its brightest, everything else arrived.
    public double Still => Island.Light is not null || Island.Liquid ? .42 + Island.EffectsAt : Island.Pulse ? .06 : Length;
}

internal sealed record DemoFace(string Key, Func<FrameworkElement> Make);

// A face that changes with the time since its step began: words that scroll, a lyric being sung.
internal interface IDemoLive { void At(double seconds); }

internal enum DemoGrip { None, End, Panel, Right, Bottom }

internal sealed record DemoIsland(CompactStyle Style, Rect Box)
{
    public ScreenEdge Edge { get; init; } = ScreenEdge.Top;
    public DemoFace? Face { get; init; }
    public bool Open { get; init; }
    // How many times its usual size it is drawn, for a look at its content.
    public double Scale { get; init; } = 1;
    public double Opacity { get; init; } = 1;
    // A notice's effects as it arrives at this step.
    public Color? Light { get; init; }
    public bool Liquid { get; init; }
    public bool Springs { get; init; }
    // It takes this shape for the notice, whose effects then wait for the shape.
    public bool Forms { get; init; }
    public double EffectsAt => Forms && !Springs ? .24 : Springs ? NoticeRebound.GlowDelay : 0;
    public bool Pulse { get; init; }
    // Move mode's outline and icon.
    public bool Moving { get; init; }
    public DemoGrip Grip { get; init; }
    // The part under the pointer is framed, as before opening on its page.
    public bool Frames { get; init; }

    // The usual height of a collapsed island here, and the share of the real one's that is.
    public const double Thickness = 28, LineThickness = 5, Share = Thickness / CollapsedLimits.BaseHeight, PanelRadius = 20;

    public bool Upright => Edge is ScreenEdge.Left or ScreenEdge.Right;
    private double Across => Upright ? Box.Width : Box.Height;
    // An open panel, or a capsule, away from the screen's edge has all its corners.
    private bool Hangs => Style == CompactStyle.Notch && !Open || Open && Edge switch
    {
        ScreenEdge.Top => Box.Y < 1, ScreenEdge.Bottom => Box.Bottom > DemoStage.Desktop - 1, _ => true
    };
    public double Shoulder => Style == CompactStyle.Notch && !Open ? CollapsedLimits.NotchShoulder * Share * Scale : 0;
    public double Near => Hangs ? 0 : Far;
    public double Far => Open ? PanelRadius : Style == CompactStyle.Notch ? CollapsedLimits.NotchCorner * Share * Scale : Across / 2;

    // A collapsed island at the middle of an edge. away: how far it stands off that edge.
    public static DemoIsland Rest(CompactStyle style, DemoFace? face, double length = 0, ScreenEdge edge = ScreenEdge.Top, double away = double.NaN)
    {
        double thick = style == CompactStyle.Line ? LineThickness : Thickness;
        double across = style switch { CompactStyle.Line => 66, CompactStyle.Capsule => 140, _ => 158 };
        if (length > 0) across = length;
        if (double.IsNaN(away)) away = style == CompactStyle.Notch ? 0 : 5;
        bool upright = edge is ScreenEdge.Left or ScreenEdge.Right;
        double w = upright ? thick : across, h = upright ? across : thick, middle = DemoStage.Desktop / 2;
        var at = edge switch
        {
            ScreenEdge.Left => new Point(away, middle - h / 2), ScreenEdge.Right => new Point(DemoStage.W - away - w, middle - h / 2),
            ScreenEdge.Bottom => new Point((DemoStage.W - w) / 2, DemoStage.H - away - h), _ => new Point((DemoStage.W - w) / 2, away)
        };
        return new(style, new Rect(at, new Size(w, h))) { Edge = edge, Face = style == CompactStyle.Line ? null : face };
    }

    // The panel this island opens. x: the middle it opens around where that is not the island's own.
    public DemoIsland Opened(DemoFace face, double width = 460, double height = 150, double? x = null)
    {
        double left = Math.Clamp((x ?? Box.X + Box.Width / 2) - width / 2, 0, DemoStage.W - width);
        var at = Edge switch
        {
            ScreenEdge.Left => new Point(0, Box.Y + Box.Height / 2 - height / 2), ScreenEdge.Right => new Point(DemoStage.W - width, Box.Y + Box.Height / 2 - height / 2),
            // Over the taskbar it opens from the screen's edge, above the taskbar from the taskbar's.
            ScreenEdge.Bottom => new Point(left, (Box.Bottom > DemoStage.Desktop + 1 ? DemoStage.H : DemoStage.Desktop) - height),
            _ => new Point(left, Style == CompactStyle.Capsule && Box.Y > CollapsedHover.BridgeMaxGap ? Box.Y - CollapsedGeometry.CapsulePanelLift(Box.Height) : 0)
        };
        return this with { Box = new Rect(at, new Size(width, height)), Face = face, Open = true, Style = Style == CompactStyle.Line ? CompactStyle.Notch : Style, Light = null, Liquid = false, Springs = false, Pulse = false, Grip = DemoGrip.None, Frames = false };
    }

    public DemoIsland Widened(double width) => this with { Box = new Rect(Box.X + (Box.Width - width) / 2, Box.Y, width, Box.Height) };
    public DemoIsland Hidden => this with { Opacity = 0 };

    // Where the pointer rests on it: right of what stands in its middle, which is where the
    // panel's clock comes, and in the panel's margin at a side edge.
    public Point On(double dx = double.NaN, double dy = 0) => double.IsNaN(dx) ? On(Style == CompactStyle.Line || Upright ? 22 : 54, dy) : Upright && !Open ? new(Edge == ScreenEdge.Left ? 4 : DemoStage.W - 14, Box.Y + Box.Height / 2 + dx) : new(Box.X + Box.Width / 2 + dx, Box.Y + Box.Height / 2 + dy);
}

internal enum DemoWindowKind { Document, Video, Folder, Settings, Chat }

internal sealed record DemoWindow(DemoWindowKind Kind, string Title, Rect Box)
{
    // Covers the island rather than lying under it.
    public bool Above { get; init; }
    // A click has landed in it at this step.
    public bool Hit { get; init; }
    public int Files { get; init; }

    public const double Bar = 26;
    // Maximized or full screen: no title bar in full screen, and no round corners in either.
    public bool Maximized => Box.Width >= DemoStage.W;
    public bool Full => Box.Height >= DemoStage.H;

    public static readonly Rect Usual = new(104, 84, 320, 196), Max = new(0, 0, DemoStage.W, DemoStage.Desktop), Screen = new(0, 0, DemoStage.W, DemoStage.H);
    public Point TitleBar => new(Box.X + 70, Box.Y + Bar / 2);
    public Point MaximizeButton => new(Box.Right - 42, Box.Y + Bar / 2);
    public DemoWindow At(double x, double y) => this with { Box = new Rect(x, y, Box.Width, Box.Height) };
}
