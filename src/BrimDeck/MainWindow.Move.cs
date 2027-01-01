using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// Moving the collapsed notch, line or capsule by dragging it, when a double click on one of its ends is set to do that
// (DeckSettings.GripDoubleClick). The double click starts move mode: the surface's outline lights in the accent color and a move
// icon covers its content (ResizeGripLayer.Form.Move). Pressing the surface and dragging moves the island's own window with the
// pointer (DirectMove), snapping to the places CollapsedMove gives; the notch and the line move to the edge nearest the pointer.
// The island stays visible and shows its real content throughout: there is no extra overlay or stand-in picture. On an edge
// change the surface at the old edge sinks back into it, then the panel lays itself out for the new edge (ApplySettings) and the
// surface rises out of that edge, as the overlay's stand-in did before (MoveOverlay); the drag continues from there. Released,
// the place is saved like any setting and EndMoveMode finishes the gesture.
// Move mode ends with the drop, Esc, a right click, a press anywhere else, or once the pointer has stayed away from the surface for
// MoveIdle; a click that does not drag keeps it. While it lasts the panel does not open, and afterwards it opens only once the
// pointer has left the surface and come back, as after a window drag.
// The open panel has a handle above its clock (ResizeGripLayer, ResizeEdges.Top) for the same move without the double click:
// dragging it closes the panel, and once the panel has closed the surface lifts with its centre under the pointer and goes on as
// above. Released before the panel has closed, the surface still goes to where the button came up.
public partial class MainWindow
{
    private bool _moveArmed, _movePressed, _moveDragging;
    // A switch of edge while dragging: the surface at the edge it leaves sinks back into that edge, then the island is laid out
    // on the edge the pointer is nearest and rises out of that one, as the overlay's stand-in did (MoveOverlay).
    // Sinking and rising are stepped on the rendering clock; the layout between them (_edgeSinking and _edgeRising both false,
    // while _edgeBlank drains and SwitchEdgeAndRise runs) must never be stepped: resizing the layered window there raises
    // Rendering again on this thread, and a tick that mistook that for the rise's own end cleared the blank frame and ended the
    // switch before the window had moved.
    private bool _edgeSwitching, _edgeSinking, _edgeRising;
    // After the sink, a few rendering ticks pass with the window cleared before it is moved to the new edge: Windows shows a
    // layered window's last picture at its new place and size until the next frame is drawn, so moving it with a picture still
    // pending flashed the old island there (the residue ClearBeforeMoving avoids the same way, MainWindow.Edge.cs).
    private int _edgeBlank;
    private const int EdgeBlankFrames = 3;
    private Eased _edgeFill;
    private TimeSpan _edgeFrameTime;
    private Point _dragPointer;
    // How long a surface takes to sink into an edge or rise out of one, in seconds (the overlay's FillSeconds).
    private const double EdgeFillSeconds = .2;
    private CompactStyle _moveStyle;
    private Point _movePress;
    private long _moveAway;
    private DirectMove? _direct;
    private MoveStart? _moveStart;
    private PointerPressObserver? _movePresses;
    private (double Width, double Height, double Shoulder, CornerRadius Corners, bool OpenTop, Geometry Outline)? _moveOutline;
    // While dragging, the island reads its location from a temporary settings copy so the window can follow the pointer without
    // rebuilding the row or saving on every frame; the copy is committed on release (or dropped on CancelMove).
    private DeckSettings? _dragSettings;
    // The official current profile when the drag began: a profile switched mid-drag (NextProfile) cancels the drop, so the
    // place is not filed under the wrong identity.
    private Guid _dragProfile;
    private (Rect Bounds, double Scale) _moveMonitor;
    private Point _dragRest;                                // surface top-left on screen at the current edge's rest place
    private (double Left, double Top, double Scale) _dragOrigin; // _unshifted at that rest place
    private double _dragBaseOffset;
    // How far the pointer moves with the button down, in device pixels, before the surface lifts; how far from the surface, in
    // DIPs, it still counts as on it; how long, in ms, it may stay farther away before move mode ends.
    private const double MoveThreshold = 4, MoveSlack = 24;
    private const int MoveIdle = 3000;

    private static bool Movable(CompactStyle style) => Enum.IsDefined(style);

    // The handle above the clock is pressed and the pointer has not yet moved far enough; the panel is closing for the move; the
    // button came up meanwhile.
    private bool _liftPress, _lifting, _liftReleased;
    private long _liftSince;
    private System.Windows.Threading.DispatcherTimer? _liftWait;
    private bool Lifting => _liftPress || _lifting;
    // The longest the move waits for the panel to close, in ms.
    private const int LiftWaitMost = 2000;

    private void BeginLiftPress()
    {
        _liftPress = true; _liftReleased = false; _movePress = WindowsHost.Cursor();
        SetHoverEdge(ResizeEdges.Top);
        _grips.Light(ResizeEdges.Top, true, "");
        _grips.CaptureMouse();
    }

    // Past the same distance a surface needs to lift, the panel closes; the move starts once it has.
    private void LiftDrag()
    {
        if (!_liftPress) return;
        var cursor = WindowsHost.Cursor();
        if (Math.Abs(cursor.X - _movePress.X) < MoveThreshold && Math.Abs(cursor.Y - _movePress.Y) < MoveThreshold) return;
        _liftPress = false; _lifting = true; _liftSince = Environment.TickCount64;
        _hover.Stop(); _leave.Stop(); _pointerInside = false;
        // As quickly as a hotkey closes it: the pointer is already on its way.
        SetExpanded(false, keyboard: true);
        WaitForLift();
    }

    // The closing, and a change of width that carries it on, take until these ticks; the line that opened the panel turns back first.
    private void WaitForLift()
    {
        long left = Math.Max(_collapseEnds, _contentResizeEnds) - Environment.TickCount64;
        _liftWait ??= new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal, Dispatcher);
        _liftWait.Stop();
        _liftWait.Interval = TimeSpan.FromMilliseconds(Math.Max(16, left));
        _liftWait.Tick -= LiftWaited; _liftWait.Tick += LiftWaited;
        _liftWait.Start();
    }

    private void LiftWaited(object? sender, EventArgs e)
    {
        _liftWait?.Stop();
        if (!_lifting) return;
        long now = Environment.TickCount64;
        if ((now < Math.Max(_collapseEnds, _contentResizeEnds) || IslandFromLine) && now - _liftSince < LiftWaitMost) { WaitForLift(); return; }
        _lifting = false;
        bool released = _liftReleased;
        _liftReleased = false;
        _hoverEdge = ResizeEdges.None; _grips.Light(ResizeEdges.None, false, "");
        // Something else opened the panel again, hid it or turned on pass-through meanwhile: no move.
        if (_expanded || _preview || ClickThrough || IsSuppressed || !IsVisible || _poweringOff || Resizing)
        {
            if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
            _grips.Cursor = null;
            return;
        }
        EnterMoveMode();
        _movePressed = true; _movePress = WindowsHost.Cursor();
        if (!released && !_grips.IsMouseCaptured) _grips.CaptureMouse();
        StartDirectMove(grabCentre: true);
        if (released)
        {
            // The button came up while the panel was still closing: the drop is where the pointer is now, not where the
            // surface happened to sit when the drag started.
            DragTo(OnMonitor(WindowsHost.Cursor()));
            EndMovePress();
        }
    }

    // The button came up on the handle above the clock: a press that did not drag does nothing; during the closing, the surface goes
    // to where it came up once it lifts.
    private void LiftReleased()
    {
        if (_liftPress)
        {
            _liftPress = false;
            if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
            _grips.Light(ResizeEdges.None, false, "");
            SetHoverEdge(_grips.EdgeAt(Mouse.GetPosition(_grips)));
            return;
        }
        _liftReleased = true;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
    }

    // While the notch or the line is dragged, the edge and anchor it is on: the island lays itself out there (ApplySettings)
    // before the drag continues from that edge.
    private (ScreenEdge Edge, bool OverTaskbar)? _dockOverride;
    private (ScreenEdge Edge, bool OverTaskbar) Dock(CompactStyle style)
    {
        if (_dockOverride is { } dragged && _moveDragging && style == _moveStyle) return dragged;
        // The notch the line opens into hangs where the line does (MainWindow.Peek.cs).
        if (style == CompactStyle.Notch && NotchFromLine) return Settings.Dock(CompactStyle.Line);
        return style == CompactStyle.Capsule && CapsuleBottomDock() is { } bottom ? bottom : Settings.Dock(style);
    }
    // Kept for the layout passes that report the collapsed shape while a move is in progress.
    private void ReportMoveShape() { }

    // Whether a taskbar takes part of this panel's display along an edge (the settings offer what to hang from there).
    internal bool TaskbarOn(ScreenEdge edge)
    {
        var (bounds, work, scale) = WindowsHost.MonitorScreen(MonitorHandle) ?? WindowsHost.PrimaryScreen();
        if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
        var screenWork = new DipRect((work.Left - bounds.Left) / scale, (work.Top - bounds.Top) / scale, work.Width / scale, work.Height / scale);
        return CollapsedMove.HasTaskbar(edge, bounds.Width / scale, bounds.Height / scale, screenWork);
    }

    private void EnterMoveMode()
    {
        RestoreFullWindowSize();
        _moveArmed = true; RowLayer.Check(this); _movePressed = false; _moveAway = 0; _moveStyle = EffectiveStyle;
        // A notice that shows on the island leaves it and waits for the move to end (HoldsNotices), as one that arrives meanwhile does.
        if (_noticeWindow?.Item is { } shown) { _noticeWindow.HandOver(); ShowAfterBoot(shown); }
        else if (NoticeCovering) _noticeWindow?.Abort();
        // The island itself will follow the pointer; keep it visible.
        FollowPixelShift();
        _hover.Stop(); _pointerInside = false;
        SetHoverEdge(ResizeEdges.None);
        _grips.Cursor = Cursors.SizeAll;
        _movePresses ??= new PointerPressObserver(Dispatcher, MovePressed);
        _escapeDismissal?.SetEnabled(true);
        UpdateGrips();
    }

    private void EndMoveMode()
    {
        if (!_moveArmed) return;
        _moveArmed = false; _movePressed = false; _moveAway = 0;
        _movePresses?.Dispose(); _movePresses = null;
        _escapeDismissal?.SetEnabled(HoldsEscape);
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        _grips.Cursor = null;
        _dragHold = true; _cursorInCompact = false;
        UpdateGrips();
        // Only the final (or restored) surface should decide whether another window overlaps it.
        if (IsVisible && !_poweringOff) _host.Poll();
    }

    // Leaves move mode at once, the surface back where it was if it was being dragged.
    private void CancelMove()
    {
        bool dragged = _moveDragging;
        EndEdgeSwitch();
        _moveDragging = false; _dragSettings = null; _direct = null; _moveStart = null;
        if (_dockOverride is not null || dragged) { _dockOverride = null; ApplySettings(); }
        _grips.HideDragDecor();
        EndMoveMode();
        if (dragged) ShowAfterMove();
    }

    private void ShowAfterMove()
    {
        if (IsVisible && !IsSuppressed && !_hiding && !_edgeArriving && !_edgeClearing) SetImmediate(HoverZone, OpacityProperty, 1d);
    }

    // The panel opened, hid, turned into another form or became a preview: move mode gives way.
    private bool MoveOvertaken => _expanded || _preview || ClickThrough || IsSuppressed || !IsVisible || _poweringOff || EffectiveStyle != _moveStyle;
    private void CheckMoveOvertaken() { if (_moveArmed && MoveOvertaken) CancelMove(); }

    // The outline the highlight follows: the island's own at rest. openTop leaves out the straight side along the frame's
    // edge, which is the side the island hangs from (a notch) or sits close to (the line): nothing of the glow is drawn there.
    private Geometry MoveOutline(DipRect box, bool openTop = false)
    {
        var key = (box.Width, box.Height, Island.ShoulderRadius, Island.CornerRadius, openTop);
        if (_moveOutline is { } cached && (cached.Width, cached.Height, cached.Shoulder, cached.Corners, cached.OpenTop) == key) return cached.Outline;
        var outline = IslandBorder.BuildOutline(box.Width, box.Height, Island.ShoulderRadius, Island.CornerRadius, 0, openTop: openTop);
        _moveOutline = (box.Width, box.Height, Island.ShoulderRadius, Island.CornerRadius, openTop, outline);
        return outline;
    }

    // From UpdateGrips: the highlight while armed, nothing once the island itself is moving.
    private void ShowMoveGrips()
    {
        if (_moveDragging) { _grips.Show(ResizeGripLayer.Form.None, default, 0, 0, false); return; }
        var box = IslandBox();
        _grips.ShowMove(box, MoveOutline(box), Collapsed.Style == CompactStyle.Notch, Collapsed.Style == CompactStyle.Line);
    }

    // From TrackPointer while armed: move mode ends once the pointer has stayed away long enough.
    private void TrackMove(Point cursor)
    {
        _pointerTrack.Interval = TimeSpan.FromMilliseconds(TrackNear);
        UpdateGrips();
        if (_movePressed) { _moveAway = 0; return; }
        if (NearMoveSurface(cursor, MoveSlack)) { _moveAway = 0; return; }
        if (_moveAway == 0) _moveAway = Environment.TickCount64;
        else if (Environment.TickCount64 - _moveAway >= MoveIdle) EndMoveMode();
    }

    private bool NearMoveSurface(Point screen, double slack)
    {
        var box = ScreenBounds(Island);
        if (box.IsEmpty) return false;
        box.Inflate(slack * _pixelsPerDip, slack * _pixelsPerDip);
        return box.Contains(screen);
    }

    // A press anywhere but on the surface ends move mode; the press itself goes on to wherever it was made.
    private void MovePressed(Point screen)
    {
        if (!_moveArmed || _movePressed || _moveDragging || NearMoveSurface(screen, 6)) return;
        EndMoveMode();
    }

    private void BeginMovePress()
    {
        _movePressed = true; _movePress = WindowsHost.Cursor();
        _grips.CaptureMouse();
    }

    private void MoveDrag()
    {
        var cursor = WindowsHost.Cursor();
        if (!_moveDragging)
        {
            if (Math.Abs(cursor.X - _movePress.X) < MoveThreshold && Math.Abs(cursor.Y - _movePress.Y) < MoveThreshold) return;
            if (MoveOvertaken) { CancelMove(); return; }
            StartDirectMove();
        }
        DragTo(OnMonitor(cursor));
    }

    private void EndMovePress()
    {
        if (!_movePressed) return;
        _movePressed = false;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        if (_moveDragging) FinishDirectMove();
    }

    // The pointer in DIPs relative to the monitor's top-left corner.
    private Point OnMonitor(Point screen)
    {
        var (bounds, scale) = _moveMonitor;
        return new Point((screen.X - bounds.Left) / scale, (screen.Y - bounds.Top) / scale);
    }

    private MoveStart MakeStart(Point grab, DipRect shown, double otherDepth)
    {
        var (bounds, work, scale) = WindowsHost.MonitorScreen(MonitorHandle) ?? WindowsHost.PrimaryScreen();
        if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
        var screenWork = new DipRect((work.Left - bounds.Left) / scale, (work.Top - bounds.Top) / scale, work.Width / scale, work.Height / scale);
        // On the left and right edges the surface's length runs down the screen, so its screen box is the depth by the length.
        double length = _frame.Across ? shown.Height : shown.Width, depth = _frame.Across ? shown.Width : shown.Height;
        return new MoveStart(_moveStyle, bounds.Width / scale, bounds.Height / scale, screenWork, shown, _frame.Edge,
            Dock(_moveStyle).OverTaskbar, _moveStyle == CompactStyle.Line ? Settings.LineAnchor : Settings.NotchAnchor,
            length, depth, otherDepth, Collapsed.Shoulder, Collapsed.BottomRadius,
            _moveStyle == CompactStyle.Line ? shown.Y : 0, grab);
    }

    // The surface lifts: the island's own window starts following the pointer. All of its content stays drawn, and no second
    // window is created; only the window's position changes on each pointer move.
    private void StartDirectMove(bool grabCentre = false)
    {
        EndEdgeSwitch();
        var (bounds, work, scale) = WindowsHost.MonitorScreen(MonitorHandle) ?? WindowsHost.PrimaryScreen();
        if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
        _moveMonitor = (bounds, scale);
        var shown = _frame.ToScreen(Collapsed.Surface);
        var grab = grabCentre ? new Point(shown.X + shown.Width / 2, shown.Y + shown.Height / 2) : OnMonitor(_movePress);
        double otherDepth = _moveStyle == CompactStyle.Line ? shown.Height : OtherDepth();
        var start = MakeStart(grab, shown, otherDepth);
        _moveStart = start; _direct = new DirectMove(start, grabCentre);
        _moveDragging = true; _dragSettings = null;
        _dragProfile = _app.Settings.CurrentProfile;
        _dragRest = new Point(shown.X, shown.Y);
        _dragOrigin = _unshifted is { } origin ? origin : (bounds.Left / scale, bounds.Top / scale, scale);
        _dragBaseOffset = _windowOffset;
        UpdateGrips();
        DragTo(grab);
    }

    // A change of edge or taskbar anchor: lay the island out there once, then continue the drag from that edge's rest place.
    private void ApplyDragDock(MovePlacement pose, bool over)
    {
        _dragSettings = SettingsAt(pose, _moveStart);
        _dockOverride = (pose.Edge, over);
        ApplySettings();
        // A side edge lays the notch out as a column whose content only asks for its size once the row has been built (ApplyFrame
        // cleared the asks above). Lay it out again at the shape it really takes, at once rather than through the fit's closing
        // animation, so the window is placed for the surface it shows and the drag follows that shape.
        for (int pass = 0; pass < 3; pass++)
        {
            var shape = CollapsedNow();
            if (shape.Equals(Collapsed)) break;
            Collapsed = shape;
            ApplySettings();
        }
        var shown = _frame.ToScreen(Collapsed.Surface);
        _dragRest = new Point(shown.X, shown.Y);
        _dragOrigin = _unshifted ?? (0, 0, 1);
        _dragBaseOffset = _windowOffset;
        var start = MakeStart(OnMonitor(WindowsHost.Cursor()), shown, _moveStyle == CompactStyle.Line ? shown.Height : OtherDepth());
        _moveStart = start;
        _direct?.Rebase(start);
    }

    // A change of edge, the way the overlay's stand-in animated it: the surface at the edge it leaves stays where it is and sinks
    // back into that edge (its depth shrinks to nothing and it fades, as the stand-in's fill did). Once it has gone the island is
    // laid out on the edge the pointer is nearest and rises out of that edge the same way. The real window stays attached to the
    // pointer on the new edge throughout the rise; only the clip and opacity of its content are stepped, on the display's clock.
    private bool BeginEdgeSink()
    {
        if (!Animates || Settings.AnimationDuration <= 0 || _moveStyle == CompactStyle.Capsule) return false;
        _edgeSwitching = true; _edgeSinking = true; _edgeRising = false; _edgeBlank = 0; _edgeFrameTime = TimeSpan.Zero;
        _edgeFill = new Eased(1, EdgeFillSeconds);
        _edgeFill.Set(0, true);
        CompositionTarget.Rendering -= EdgeSwitchFrame;
        CompositionTarget.Rendering += EdgeSwitchFrame;
        ApplyEdgeFill(1);
        return true;
    }

    private void EdgeSwitchFrame(object? sender, EventArgs e) => TickEdgeSwitch(e);

    private void TickEdgeSwitch(EventArgs? e = null)
    {
        if (!_edgeSwitching) return;
        // WPF may raise Rendering more than once for one frame.
        if (e is RenderingEventArgs args)
        {
            if (args.RenderingTime == _edgeFrameTime) return;
            _edgeFrameTime = args.RenderingTime;
        }
        if (_edgeBlank > 0)
        {
            if (--_edgeBlank > 0) return;
            SwitchEdgeAndRise();
            return;
        }
        double now = Eased.Now;
        if (_edgeSinking)
        {
            double fill = Soft.Out.Ease(Math.Clamp(_edgeFill.At(now), 0, 1));
            ApplyEdgeFill(fill);
            if (_edgeFill.Moving(now)) return;
            // It has sunk into the edge it leaves. The cleared frame goes to the display first; only then is the island laid
            // out on the new edge and the window moved there. If the pointer came back meanwhile, what sank rises out of the
            // same edge again.
            _edgeSinking = false;
            ApplyEdgeFill(0);
            _edgeBlank = EdgeBlankFrames;
            return;
        }
        // Between the sink and the rise (blank frames, and the layout SwitchEdgeAndRise runs) a tick changes nothing; a nested
        // Rendering raised by the window's resize during that layout lands here and returns, so the blank frame is not painted
        // over and the switch is not ended before the rise has begun.
        if (!_edgeRising) return;
        double shown = Soft.Out.Ease(Math.Clamp(_edgeFill.At(now), 0, 1));
        ApplyEdgeFill(shown);
        if (!_edgeFill.Moving(now)) EndEdgeSwitch();
    }

    // The window has been blank for long enough: lay the island out on the edge the pointer is nearest and bring it out of
    // that one, or out of the edge it sank into if the pointer came back there meanwhile.
    private void SwitchEdgeAndRise()
    {
        if (_direct is null || !_moveDragging) { EndEdgeSwitch(); return; }
        var (pose, over) = _direct.At(_dragPointer);
        if (_moveStyle != CompactStyle.Capsule && (pose.Edge != _frame.Edge || over != Dock(_moveStyle).OverTaskbar))
        {
            ApplyDragDock(pose, over);
            (pose, over) = _direct.At(_dragPointer, _frame.Edge);
            CommitDragPlacement(pose);
        }
        _edgeFill = new Eased(0, EdgeFillSeconds);
        _edgeFill.Set(1, true);
        _edgeRising = true;
        ApplyEdgeFill(0);
    }

    // The pointer came back to the edge the surface was leaving while it sank: the fill turns and it rises out of that edge again.
    private void CancelEdgeSink()
    {
        _edgeSinking = false; _edgeBlank = 0;
        _edgeFill = new Eased(Math.Clamp(_edgeFill.At(Eased.Now), 0, 1), EdgeFillSeconds);
        _edgeFill.Set(1, true);
        _edgeRising = true;
    }

    private void FinishEdgeRise() => EndEdgeSwitch();

    private void EndEdgeSwitch()
    {
        if (_edgeSwitching)
        {
            _edgeSwitching = false; _edgeSinking = false; _edgeRising = false; _edgeBlank = 0;
            CompositionTarget.Rendering -= EdgeSwitchFrame;
        }
        ClearEdgeFill();
    }

    // The surface's fill, as the stand-in drew it: the island's depth shrinks toward its edge (the line's thickness toward its
    // middle) and the surface fades in as the fill comes up.
    private void ApplyEdgeFill(double fill)
    {
        if (!_edgeSwitching || !_moveDragging) { ClearEdgeFill(); return; }
        fill = Math.Clamp(fill, 0, 1);
        Stage.Opacity = Math.Clamp(fill * 1.5, 0, 1);
        var box = IslandBox();
        if (fill >= .999 || box.Width <= 0 || box.Height <= 0)
        {
            if (Stage.Clip is not null) Stage.Clip = null;
            return;
        }
        Rect reveal;
        if (_moveStyle == CompactStyle.Line)
        {
            double inset = box.Height * (1 - fill) / 2;
            reveal = new Rect(-100000, box.Y + inset, 200000, Math.Max(0, box.Height - 2 * inset));
        }
        else reveal = new Rect(-100000, box.Y, 200000, box.Height * fill);
        Stage.Clip = new RectangleGeometry(reveal);
    }

    private void ClearEdgeFill()
    {
        if (Stage.Clip is not null) Stage.Clip = null;
        if (Stage.Opacity != 1) Stage.Opacity = 1;
    }

    private double OtherDepth() => CollapsedGeometry.SurfaceHeight(CompactStyle.Notch, Settings.NotchHeight, MonitorBoundsDip, WorkDip, _scale);

    // One pointer update: compute the target place with the usual snapping, then move the real window by the difference from the
    // current edge's rest place. Collapsed and the row it built stay untouched, so no content is rebuilt while dragging.
    private void DragTo(Point pointer)
    {
        if (_direct is null || _moveStart is null) return;
        _dragPointer = pointer;
        if (_edgeSwitching)
        {
            if (_edgeBlank > 0)
            {
                // The old surface has gone and the cleared frame is on its way to the display: the window stays where it is. If
                // the pointer is back on the edge it left, what sank rises out of that edge again instead.
                var (back, backOver) = _direct.At(pointer);
                if (_moveStyle != CompactStyle.Capsule && (back.Edge != _frame.Edge || backOver != Dock(_moveStyle).OverTaskbar)) return;
                // The blank frame is the sink's last stage: rising out of the edge again turns the fill the same way,
                // and has to enter the rising state or the frames keep returning and the window stays blank.
                CancelEdgeSink();
                var (same, _) = _direct.At(pointer, _frame.Edge);
                CommitDragPlacement(same);
                ApplyEdgeFill(Soft.Out.Ease(Math.Clamp(_edgeFill.At(Eased.Now), 0, 1)));
                return;
            }
            if (_edgeSinking)
            {
                // The surface at the edge it leaves is sinking; the fill on the display's clock finishes it (TickEdgeSwitch). If
                // the pointer is back on that edge the sink is called off and the surface rises out of it again.
                var (back, backOver) = _direct.At(pointer);
                if (_moveStyle == CompactStyle.Capsule || (back.Edge == _frame.Edge && backOver == Dock(_moveStyle).OverTaskbar))
                    CancelEdgeSink();
                else return;
            }
            else
            {
                // Rising on the new edge: a pointer already on another edge finishes the rise first, so the next sink starts
                // from a whole surface.
                var (want, wantOver) = _direct.At(pointer);
                if (_moveStyle != CompactStyle.Capsule && (want.Edge != _frame.Edge || wantOver != Dock(_moveStyle).OverTaskbar))
                    FinishEdgeRise();
            }
        }
        var (pose, over) = _direct.At(pointer, _edgeSinking ? _frame.Edge : null);
        if (!_edgeSwitching && _moveStyle != CompactStyle.Capsule && (pose.Edge != _frame.Edge || over != Dock(_moveStyle).OverTaskbar))
        {
            if (BeginEdgeSink()) return;
            // Without animation the island is laid out on the new edge at once and the drag goes on from there.
            ApplyDragDock(pose, over);
            (pose, over) = _direct.At(pointer, _frame.Edge);
        }
        CommitDragPlacement(pose);
        if (_edgeSwitching) ApplyEdgeFill(Soft.Out.Ease(Math.Clamp(_edgeFill.At(Eased.Now), 0, 1)));
    }

    // Puts the place that holds the dragged surface into the temporary settings and moves the real window to it: the rest place
    // of the current edge plus the offset between the surface there and where it is now.
    private void CommitDragPlacement(MovePlacement pose)
    {
        if (_direct is null || _moveStart is not { } start) return;
        _dragSettings = SettingsAt(pose, start);
        var target = _frame.ToScreen(ShapeFor(_moveStyle).Surface);
        double dx = target.X - _dragRest.X, dy = target.Y - _dragRest.Y;
        MoveDragWindow((_dragOrigin.Left + dx, _dragOrigin.Top + dy, _dragOrigin.Scale));
        // Stage coordinates follow the window along the edge; HoverZoneOnStage subtracts it.
        _windowOffset = _dragBaseOffset + (_frame.Across ? dy : dx);
        ShowDragDecor(dx, dy);
    }

    // The settings copy with this place applied, without laying the island out for it. Read from the real settings, not the
    // drag's own copy (`Settings` returns while dragging): only the place fields travel into the drop, so anything changed
    // elsewhere during the drag — a profile switch, another window's edit — is kept instead of being reverted by the drop.
    private DeckSettings SettingsAt(MovePlacement pose, MoveStart? start)
    {
        var moved = _app.SettingsFor(Profile).Copy();
        if (_moveStyle == CompactStyle.Capsule)
        {
            var surface = start?.Surface ?? Collapsed.Surface;
            (moved.CapsuleOffsetX, moved.CapsuleTop) = CollapsedMove.CapsulePlace(pose.X, pose.Y, surface.Width, start?.Work ?? WorkDip);
        }
        else if (_moveStyle == CompactStyle.Line)
        {
            moved.LineEdge = pose.Edge; moved.LineOffsetX = pose.Offset;
            if (pose.Anchor is { } anchor) moved.LineAnchor = anchor;
        }
        else
        {
            moved.NotchEdge = pose.Edge; moved.NotchOffsetX = pose.Offset;
            if (pose.Anchor is { } anchor) moved.NotchAnchor = anchor;
        }
        return moved;
    }

    // The dragged island's own luminous rim and its snap/centre guides (the old overlay's guides, now drawn on the real window).
    // Offsets from the surface's real screen place go through the edge frame's linear part into this layer's coordinates.
    private void ShowDragDecor(double dx, double dy)
    {
        if (_direct is null || _grips is null) return;
        var box = IslandBox();
        if (box.Width <= 0 || box.Height <= 0) return;
        var actual = new DipRect(_dragRest.X + dx, _dragRest.Y + dy, box.Width, box.Height);
        Rect? guideA = null, guideB = null;
        const double reach = 32;
        if (_moveStyle == CompactStyle.Capsule)
        {
            if (_direct.GuideX is { } gx)
                guideA = new Rect(box.X + (gx - actual.X) - .75, box.Y - reach, 1.5, box.Height + 2 * reach);
            if (_direct.GuideY is { } gy)
                guideB = new Rect(box.X - reach, box.Y + (gy - actual.Y) - .75, box.Width + 2 * reach, 1.5);
        }
        else if (_direct.GuideAlong is { } along)
        {
            double x = box.X + (_frame.Across ? along - actual.Y : along - actual.X);
            guideA = new Rect(x - .75, 0, 1.5, box.Bottom + reach);
        }
        // The notch and the line hang from a screen edge: the glow leaves out the side along that edge, which already lies
        // on the screen edge; the capsule floats free and glows all round.
        _grips.ShowDragDecor(box, MoveOutline(box, openTop: _moveStyle != CompactStyle.Capsule), guideA, guideB);
    }

    // The place under the pointer is final: commit the temporary settings once, and let the normal layout settle there.
    private void FinishDirectMove()
    {
        // The profile switched while the island was dragged (NextProfile): the drop would file the place into the settings
        // snapshot of the wrong identity, so the drag is cancelled instead — the island returns to its saved place.
        if (_app.Settings.CurrentProfile != _dragProfile) { CancelMove(); return; }
        if (_dragSettings is null)
        {
            // The drag only got as far as starting an edge sink, so no place was committed yet: resolve the place under the
            // pointer nearest its edge and end the switch here, so the drop still saves a place and ends the drag.
            if (_direct is not null && _moveStart is not null)
            {
                var (pose, _) = _direct.At(_dragPointer);
                _dragSettings = SettingsAt(pose, _moveStart);
            }
            EndEdgeSwitch();
        }
        if (_dragSettings is null) return;
        if (_edgeSwitching)
        {
            // Let go before the island was laid out on the new edge: the place the pointer is nearest is saved, and the normal
            // settings apply (which clears the surface before moving it) lays the island out there. Rising on the new edge, the
            // layout is already the right one.
            if ((_edgeSinking || _edgeBlank > 0) && _direct is not null)
            {
                var (pose, over) = _direct.At(_dragPointer);
                if (_moveStyle != CompactStyle.Capsule && (pose.Edge != _frame.Edge || over != Dock(_moveStyle).OverTaskbar))
                    _dragSettings = SettingsAt(pose, _moveStart);
            }
            EndEdgeSwitch();
        }
        if (_dragSettings is not { } moved) return;
        _dragSettings = null; _dockOverride = null; _moveDragging = false;
        _direct = null; _moveStart = null;
        _grips.HideDragDecor();
        _app.UpdateSettingsFor(Profile, moved);
        EndMoveMode();
        ShowAfterMove();
    }

    // The move shortcut (KeyboardMove): one step of the collapsed surface, saved like a drop. The open panel and a surface being
    // dragged or resized are left alone.
    internal void MoveFromKeyboard(int arrow)
    {
        if (_expanded || _preview || !IsVisible || IsSuppressed || _poweringOff || Resizing || _moveDragging || IslandFromLine) return;
        var style = EffectiveStyle;
        var (along, down) = KeyboardMove.Delta(arrow, style, _frame.Edge);
        double height = style switch { CompactStyle.Capsule => Settings.CapsuleHeight, CompactStyle.Line => Settings.LineThickness, _ => Settings.NotchHeight };
        var ranges = CurrentCollapsedRanges(style, Collapsed.Surface.Width / _scale, height);
        var moved = Settings.Copy();
        bool changed = false;
        // A direction the key does not move in keeps its saved value, which may lie past this monitor's limits on purpose.
        double Step(double current, double delta, double min, double max)
        {
            if (delta == 0) return current;
            double next = KeyboardMove.Next(current, delta, min, max);
            if (next != Math.Clamp(current, min, Math.Max(min, max))) changed = true;
            return next;
        }
        switch (style)
        {
            case CompactStyle.Capsule:
                moved.CapsuleOffsetX = Step(Settings.CapsuleOffsetX, along, ranges.OffsetMin, ranges.OffsetMax);
                moved.CapsuleTop = Step(Settings.CapsuleTop, down, ranges.TopMin, ranges.TopMax);
                break;
            case CompactStyle.Line: moved.LineOffsetX = Step(Settings.LineOffsetX, along, ranges.OffsetMin, ranges.OffsetMax); break;
            default: moved.NotchOffsetX = Step(Settings.NotchOffsetX, along, ranges.OffsetMin, ranges.OffsetMax); break;
        }
        // At a limit nothing moves and nothing is saved, so a key held there costs nothing.
        if (changed) _app.UpdateSettingsFor(Profile, moved);
    }

    // A double click on an end of the collapsed surface: move mode, or the auto width turned on or off (the line returns to its
    // usual length). Turned off, the surface keeps the width it shows.
    private void GripDoubleClicked(CompactStyle style)
    {
        if (Settings.GripDoubleClick == GripDoubleClick.Move && Movable(style)) { EnterMoveMode(); return; }
        var fitted = Settings.Copy();
        if (style == CompactStyle.Line) fitted.LineLength = CollapsedLimits.LineLengthDefault;
        else if (fitted.CompactAutoWidth(style)) { fitted.SetCompactWidth(style, Collapsed.Surface.Width / _scale); fitted.SetCompactAutoWidth(style, false); }
        else fitted.SetCompactAutoWidth(style, true);
        _app.UpdateSettingsFor(Profile, fitted);
    }
}
