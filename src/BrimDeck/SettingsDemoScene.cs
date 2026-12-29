using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// What a demonstration plays, described apart from how it is drawn: the choices it compares, and for each the steps, one moment
// of a small desktop after another. DemoStage moves from one step to the next; a new demonstration needs only its steps
// (SettingsDemos.*.cs). All places are in the DIPs of that desktop, a screen of DemoStage.W by DemoStage.H on which everything
// has its real size; the stage shows it smaller, or a part of it closer (DemoStep.View).
internal sealed record Demo(IReadOnlyList<DemoOption> Options)
{
    // The dialog's title where the row's own does not say what is shown.
    public string? Title { get; init; }
    // The choice shown first where the setting's value is none of the choices.
    public int Start { get; init; }
    // The share of each view's height that is shown, from its top: less than all of it where nothing happens further down.
    public double Tall { get; init; } = 1;
    // Whether the choice shown can be set from the dialog.
    public bool Applies { get; init; } = true;
}

// Value: what the row's setting takes, null for an example that is not one value of it.
// Now: whether the setting is on this choice, where its value does not say so by itself.
// Need: a setting the panel does what is shown only with, which the dialog names while it is not so.
internal sealed record DemoOption(object? Value, string Name, string Note, IReadOnlyList<DemoStep> Steps) { public Func<bool>? Now { get; init; } public RowNeed? Need { get; init; } }

internal enum DemoAct { None, Click, DoubleClick, Press, WheelUp, WheelDown }
internal enum DemoCursor { Arrow, Hand, SizeAcross, SizeDown, Move }

internal sealed record DemoStep(string Caption, DemoIsland Island)
{
    public Point? Pointer { get; init; }
    public DemoCursor Cursor { get; init; }
    public DemoAct Act { get; init; }
    // The pointer takes what it holds along: the pointer, the windows and the island move together.
    public bool Drags { get; init; }
    // When in its step the drag ends, in seconds; later for a long way.
    public double DragEnds { get; init; } = .85;
    // How far the drag has come t seconds into the step.
    public double Dragged(double t) => Soft.InOut.Ease(Math.Clamp((t - .1) / (DragEnds - .1), 0, 1));
    // The files the pointer carries are drawn beside it, with what letting go will do to them.
    public string? Carries { get; init; }
    // The words that appear beside the pointer once it rests on a button.
    public string? Tip { get; init; }
    public DemoWindow? Window { get; init; }
    public DemoWindow? Second { get; init; }
    // The shortcut pressed at this step. It is shown first, then pressed, and only then the desktop goes on from the last step to this
    // one, so that the shortcut is seen to be what does it. The pointer moves away before the shortcut shows; it must not rest on the island.
    public string? Keys { get; init; }
    // The volume Windows shows, in percent.
    public double? Volume { get; init; }
    // Lines beside an enlarged island that say what is seen on it.
    public IReadOnlyList<(string Label, string Value)>? Card { get; init; }
    // What matters at this step, large in the picture itself for whoever does not read the caption, with smaller words under it. It
    // stays in place while the next step has the same.
    public (string Words, string? Under)? Headline { get; init; }
    // What the click does comes with the next step: it lands just before that, so that nothing waits in between.
    // By default a click does so; a click that does its work within its own step does not.
    public bool? Leads { get; init; }
    public bool Leading => Leads ?? Act == DemoAct.Click;
    // The part of the desktop shown (DemoView), all of it by default. It is the same for all steps of a choice: a picture that grew
    // while the island changes would hide what the island does. scripts/readme-media checks it.
    public Rect View { get; init; } = DemoView.Whole;
    // When in its step a shortcut shows, when it is pressed, and when what it does begins, in seconds.
    public const double KeysShow = .45, KeysPressed = 1.65, KeysDone = 1.95;
    // How long the desktop still stands as the last step left it.
    public double Waits => Keys is null ? 0 : KeysDone;
    // How long the step stays before the next one, in seconds; 0 for what its kind needs. A shortcut's own time comes on top.
    public double Seconds { get; init; }

    public double Length => Waits + (Seconds > 0 ? Seconds : Act switch
    {
        DemoAct.DoubleClick => 1, DemoAct.Click => .9, DemoAct.Press => .75, DemoAct.WheelUp or DemoAct.WheelDown => 1.3, _ => Drags ? DragEnds + .25 : Island.Open ? 1.5 : 1
    });
    // The moment that shows the step best when it stands still: the light at its brightest, everything else arrived.
    public double Still => Island.Light is not null || Island.Liquid ? .42 + Island.EffectsAt : Island.Pulse ? .06 : Length;
}

// The parts of the desktop a demonstration can show closer, each as wide to high as the desktop.
internal static class DemoView
{
    public static readonly Rect Whole = new(0, 0, DemoStage.W, DemoStage.H);
    // The foot of the screen with the taskbar.
    public static readonly Rect Foot = new(DemoStage.W / 2 - 320, DemoStage.H - 360, 640, 360);
    // The middle of the screen's top edge, so many times as large as the whole desktop is shown.
    public static Rect Top(double times) => new(DemoStage.W * (1 - 1 / times) / 2, 0, DemoStage.W / times, DemoStage.H / times);
}

// What the island or the panel shows. Key: what it is, for a step to know it again. Size: its own, in the desktop's DIPs.
internal sealed record DemoFace(string Key, Size Size, Func<FrameworkElement> Make)
{
    // One of the pictures taken of the real panel (DemoPictures).
    public static DemoFace Picture(string name) { var entry = DemoPictures.Of(name); return new(name, new Size(entry.W, entry.H), () => new DemoPicture(name)); }
}

// A face that changes with the time since its step began: words that scroll, a lyric being sung.
internal interface IDemoLive { void At(double seconds); }
// A face that follows the size of the island around it. It keeps its own box, in the middle of the island's top.
internal interface IDemoFitted { void Fit(Size box); }

// Top: the handle above the clock, which moves the panel.
internal enum DemoGrip { None, End, Right, Bottom, Top }

internal sealed record DemoIsland(CompactStyle Style, Rect Box)
{
    // The edge it is on. On a side edge the notch stands, its content in a column; the panel opens in a demonstration only from the top and the bottom.
    public ScreenEdge Edge { get; init; } = ScreenEdge.Top;
    public DemoFace? Face { get; init; }
    public bool Open { get; init; }
    // It was opened by the shortcut, which is quicker and without the spring (PanelMotion).
    public bool ByKeys { get; init; }
    public double Opacity { get; init; } = 1;
    // The page came by going back in the page switch, so it enters from the left (Handover.Back).
    public bool Back { get; init; }
    // The height the notch is set to, which its content grows with; its face is a picture taken at that height.
    public double NotchHeight { get; init; } = CollapsedLimits.NotchHeightDefault;
    // The motion of the notice it shows; null while it shows its own content.
    public NoticeShapeMotion? Notice { get; init; }
    // A notice's effects as it arrives at this step.
    public Color? Light { get; init; }
    public bool Liquid { get; init; }
    public bool Springs { get; init; }
    // The indicator takes this shape for the notice, whose effects then wait for the shape.
    public bool Forms { get; init; }
    // The notice stays and plays again: with the rebound its ends spring (Pulse), and the light flashes between two of them.
    public bool Replays { get; init; }
    public bool Pulse { get; init; }
    // When a notice's light and ripples begin: once the island's own words have gone, as IslandNotice has it.
    public double EffectsAt => Springs ? NoticeRebound.GlowDelay : Pulse ? AttentionCoordinator.PersistentReplay.TotalSeconds / 2 : Replays ? 0 : Forms ? DemoNoticeMotion.Popup : DemoNoticeMotion.Leaves;
    // Move mode's outline and icon.
    public bool Moving { get; init; }
    public DemoGrip Grip { get; init; }
    // The grip is held, and the size shows beside it.
    public bool Sized { get; init; }
    // It lies over the taskbar, from the screen's own edge.
    public bool OverTaskbar { get; init; }

    // On a side edge. Length: along the edge; Depth: away from it; Middle: where its middle is along the edge.
    public bool Across => Edge is ScreenEdge.Left or ScreenEdge.Right;
    public double Length => Across ? Box.Height : Box.Width;
    public double Depth => Across ? Box.Width : Box.Height;
    public double Middle => Across ? Box.Y + Box.Height / 2 : Box.X + Box.Width / 2;

    public bool IsLine => Style == CompactStyle.Line && !Open;
    // Whether it hangs from the screen's or the taskbar's edge, where it then has no corners.
    public bool Hangs => Style == CompactStyle.Notch && !Open || Open && (Edge == ScreenEdge.Bottom || Box.Y < 1);
    public double Shoulder => Style == CompactStyle.Notch && !Open ? CollapsedLimits.NotchShoulder : 0;
    public double Near => Hangs ? 0 : Far;
    public double Far => Open ? PanelHeader.PanelRadius : Style == CompactStyle.Notch ? CollapsedLimits.NotchCorner : Box.Height / 2;

    // A collapsed island of the usual size where BrimDeck puts one, by its own geometry. width: along the edge, the face's own where
    // it is not given. top: how far it stands off its edge, where that is not the usual. high: NotchHeight.
    public static DemoIsland Rest(CompactStyle style, DemoFace? face, ScreenEdge edge = ScreenEdge.Top, bool overTaskbar = false, double width = 0, double? top = null, double high = CollapsedLimits.NotchHeightDefault)
    {
        var work = new DipRect(0, 0, DemoStage.W, DemoStage.Desktop);
        var frame = EdgeFrame.For(edge, DemoStage.W, DemoStage.H, work, overTaskbar); var settings = new DeckSettings { NotchHeight = high }; double scale = style == CompactStyle.Notch ? high / CollapsedLimits.BaseHeight : 1;
        if (top is { } away) { settings.CapsuleTop = away; settings.LineTop = away; }
        double inset = (style == CompactStyle.Capsule ? CollapsedLimits.CapsuleInset : CollapsedLimits.NotchInset) * scale, along = width > 0 ? width : (frame.Across ? face?.Size.Height : face?.Size.Width) ?? 0;
        // A column's picture is as wide as the notch is deep there.
        double? column = frame.Across && style == CompactStyle.Notch && face is not null ? face.Size.Width - 2 * CollapsedLimits.ColumnPad * scale : null;
        var shape = CollapsedGeometry.Resolve(settings, style, frame.Monitor, frame.FromScreen(work), 1, Math.Max(0, along - 2 * inset), column: column, lineOverTaskbar: overTaskbar);
        var box = frame.ToScreen(shape.Surface);
        return new(style, new Rect(box.X, box.Y, box.Width, box.Height)) { Edge = edge, OverTaskbar = overTaskbar, NotchHeight = high, Face = style == CompactStyle.Line ? null : face };
    }

    // The panel this island opens. x: the middle it opens around where that is not the island's own.
    public DemoIsland Opened(DemoFace face, double? x = null)
    {
        double width = face.Size.Width, height = face.Size.Height, left = Math.Clamp((x ?? Box.X + Box.Width / 2) - width / 2, 0, DemoStage.W - width);
        // Over the taskbar it opens from the screen's edge, above the taskbar from the taskbar's.
        double top = Edge == ScreenEdge.Bottom ? (OverTaskbar ? DemoStage.H : DemoStage.Desktop) - height : Style == CompactStyle.Capsule && Box.Y > CollapsedHover.BridgeMaxGap ? Box.Y - CollapsedGeometry.CapsulePanelLift(Box.Height) : 0;
        return Plain with { Box = new Rect(left, top, width, height), Face = face, Open = true, Style = Style == CompactStyle.Line ? CompactStyle.Notch : Style };
    }

    // As far along its edge, from where Rest puts it.
    public DemoIsland Along(double by) => this with { Box = Across ? Rect.Offset(Box, 0, by) : Rect.Offset(Box, by, 0) };
    // Another content, with the width that asks for (or the one given), about the same middle.
    public DemoIsland Showing(DemoFace face, double width = 0) => (this with { Face = face }).Widened(width > 0 ? width : face.Size.Width);
    public DemoIsland Widened(double width) => this with { Box = new Rect(Box.X + (Box.Width - width) / 2, Box.Y, width, Box.Height) };
    public DemoIsland Hidden => this with { Opacity = 0 };
    // Without a notice's effects, a grip or the look of being moved.
    public DemoIsland Plain => this with { Light = null, Liquid = false, Springs = false, Forms = false, Replays = false, Pulse = false, Notice = null, ByKeys = false, Grip = DemoGrip.None, Sized = false, Moving = false };

    // Where the pointer rests on it, from its middle.
    public Point On(double dx = 0, double dy = 0) => new(Box.X + Box.Width / 2 + dx, Box.Y + Box.Height / 2 + dy);
    // A place so far along the edge from its middle and so far from the edge it hangs from.
    public Point Off(double along, double away) => Edge switch
    {
        ScreenEdge.Bottom => new(Middle + along, Box.Bottom - away), ScreenEdge.Left => new(Box.X + away, Middle + along), ScreenEdge.Right => new(Box.Right - away, Middle + along), _ => new(Middle + along, Box.Y + away)
    };
}

internal enum DemoWindowKind { Document, Browser, Video, Folder, Settings, Chat }

internal sealed record DemoWindow(DemoWindowKind Kind, string Title, Rect Box)
{
    // Covers the island rather than lying under it.
    public bool Above { get; init; }
    // The pin on the little video window is on: it keeps itself above others.
    public bool Pinned { get; init; }
    // A click has landed in it at this step.
    public bool Hit { get; init; }
    public int Files { get; init; }

    public const double Bar = 32;
    // Narrower than this, a video is a little window of its own that stays above the others.
    public const double Little = 400;
    // Over the whole screen, without a title bar.
    public bool Full => Box.Height >= DemoStage.H;

    public static readonly Rect Usual = new(170, 130, 620, 390), Max = new(0, 0, DemoStage.W, DemoStage.Desktop), Screen = new(0, 0, DemoStage.W, DemoStage.H);
    // The caption buttons are 46 wide, as Windows draws them.
    public Point MaximizeButton => new(Box.Right - 46 * 1.5, Box.Y + Bar / 2);
    public Point PinButton => new(Box.Right - 67, Box.Y + Bar / 2);
    public DemoWindow At(double x, double y) => this with { Box = new Rect(x, y, Box.Width, Box.Height) };
}
