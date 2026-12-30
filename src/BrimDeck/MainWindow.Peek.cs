using System.Windows;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The indicator that opens into the capsule or the notch (DeckSettings.LineOpens, IndicatorPeek). Hovering the line, or clicking it
// with ClickToExpand, turns the panel's own surface into that style in the line's place: its content and size, read-only. The capsule
// sits against the line's edge (IndicatorCapsule); the notch hangs from where the line does, centred on it. A click on it opens the
// panel from it; leaving it, or closing the panel opened from it, turns it back into the line. The expand and the pin hotkeys take the
// same steps, one a press (BeginPeekFromHotkey, MainWindow.Hotkeys.cs). It is the panel itself that changes its
// style (EffectiveStyle), so the shape morphs as a window rule's does, and the window's order, the forced topmost mirror
// (TaskbarMirror) and the pointer checks all hold for it as they do for the line.
public partial class MainWindow
{
    private readonly IndicatorPeek _peek = new();
    // The area that keeps the capsule or the notch (IndicatorCapsule.Holds), in DIPs from the monitor's corner, as it was last placed.
    private DipRect _peekHolds;
    // The monitor's top-left corner in device pixels (UpdateCollapsedGeometry).
    private Point _monitorOriginPx;

    // The resting style stays independent of a temporary notice and the pointer's preview.
    private CompactStyle RestStyle => IdleNow == IdleBehavior.Line ? CompactStyle.Line : AwakeStyle;
    // The same without what applies to a panel that has gone unused (MainWindow.Idle.cs).
    private CompactStyle AwakeStyle => _preview ? _previewStyle ?? Settings.Style
        : RuleAnswer == WindowBehavior.Line || _dodge.Active ? CompactStyle.Line : Settings.Style;
    // The style the line shown opens into; null when it opens the panel. The line an unused panel shows turns back as it is used.
    private CompactStyle? LineIsland => _preview || AwakeStyle != CompactStyle.Line ? null
        : Settings.LineOpens switch { IndicatorOpens.Capsule => CompactStyle.Capsule, IndicatorOpens.Notch => CompactStyle.Notch, _ => null };
    private bool LineOpensIsland => LineIsland is not null;
    // The capsule or the notch shows in the line's place, or the panel opened from it.
    private bool IslandFromLine => _peek.Active && LineOpensIsland;
    // Notifications use the indicator's position without changing its hover/click state.
    private bool PositionedAtLine => IslandFromLine || NoticePeeking && RestStyle == CompactStyle.Line;
    private bool CapsuleFromLine => PositionedAtLine && EffectiveStyle == CompactStyle.Capsule;
    private bool NotchFromLine => PositionedAtLine && EffectiveStyle == CompactStyle.Notch;

    // Where a temporary notice (TemporaryNotice) comes from and goes back to, in the panel's frame: the indicator, or, where the
    // panel is hidden and leaves none, the edge it hangs from (NoticeReturn), over the same length. The line can be offset from
    // the notice, or vertical beside a horizontal capsule.
    internal (DipRect Place, bool Line) NoticeReturnPlace()
    {
        var (line, lineEdge, _) = LineOnScreen();
        if (!HiddenByRules) return (_frame.FromScreen(line), true);
        double length = lineEdge is ScreenEdge.Left or ScreenEdge.Right ? line.Height : line.Width;
        var shown = _frame.ToScreen(Collapsed.Surface);
        var strip = PositionedAtLine
            ? NoticeReturn.Strip(EdgeFrame.For(lineEdge, _screenMonitor.Width, _screenMonitor.Height, _screenWork, Settings.Dock(CompactStyle.Line).OverTaskbar), line, length)
            : NoticeReturn.Strip(Collapsed.Style == CompactStyle.Capsule ? NoticeReturn.Nearest(shown, _screenMonitor.Width, _screenMonitor.Height, _screenWork) : _frame, shown, length);
        return (_frame.FromScreen(strip), false);
    }

    // The capsule or the notch shows in the line's place, for the hotkeys (App.Hotkeys.cs): their next press opens the panel from it.
    internal bool ShowsIslandFromLine => IslandFromLine && !_expanded;
    // And a hotkey keeps it there (PeekHold), wherever the pointer has gone since.
    internal bool KeyHoldsIslandFromLine => ShowsIslandFromLine && !_peek.LeavesWithPointer;

    // The open delay ran out on the line, or the line was clicked: it turns into the capsule or the notch.
    private void BeginPeek()
    {
        if (!LineOpensIsland || _expanded || IsSuppressed || !IsVisible || _moveArmed || !_peek.Begin()) return;
        _hover.Stop(); _leave.Stop();
        ApplySettings(true);
    }
    // The expand hotkey, or the pin hotkey (pinned), with the panel closed: the line turns into the capsule or the notch as it does
    // for the pointer, and stays as the panel the hotkey opens stays (PeekHold). It takes no keyboard: it is read-only. False when
    // the hotkey opens the panel instead, as it did before the line could turn into anything: the capsule or the notch already
    // shows (the next step), the line is hidden, or it does not rest in its place — a notice stands there, or it is still arriving
    // (the boot), being moved or resized.
    private bool BeginPeekFromHotkey(bool pinned)
    {
        if (!LineOpensIsland || _expanded || IsSuppressed || !IsVisible || _poweringOff) return false;
        // The indicator stands for the notch or the capsule only while the pointer is there: the hotkey opens the panel from it as
        // it does from them (MainWindow.PointerDodge.cs).
        if (Dodging) return false;
        if (NoticePeeking || NoticeCovering || BootHoldsPointer || _moveArmed || Lifting || Resizing) return false;
        if (!_peek.Begin(pinned ? PeekHold.Pinned : PeekHold.Key)) return false;
        _hover.Stop(); _leave.Stop();
        ApplySettings(true);
        // The layout reads the screen's context anew: a window rule that has just stopped giving the line takes the capsule or
        // the notch away again (KeepPeekCurrent), and the hotkey then opens the panel by the rule that holds now.
        return IslandFromLine;
    }
    // Back to the line, which rests until the pointer has left it. left: the pointer has been away for the close delay, which
    // leaves the capsule or the notch a hotkey holds as it is.
    private void EndPeek(bool left = false)
    {
        if (!(left ? _peek.Leave() : _peek.End())) return;
        DodgeAfterPeek();
        _hover.Stop(); _leave.Stop();
        ApplySettings(true);
    }
    // The pointer has left the capsule or the notch: the close delay starts, unless a hotkey holds it (PeekHold).
    private void StartPeekLeave() { _leave.Stop(); if (!_peek.LeavesWithPointer) return; _leave.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Settings.CloseDelay)); _leave.Start(); }
    // A new setting, window rule or hiding the panels may take the capsule or the notch away; ApplySettings then lays out the line.
    private void KeepPeekCurrent()
    {
        if ((_peek.Active || _peek.Resting) && (!LineOpensIsland || IsSuppressed)) _peek.Reset();
    }
    // The panel opened from the capsule or the notch has closed (to it): the line comes back once that is laid out.
    private void PeekPanelClosed()
    {
        if (!_peek.Active) return;
        // A retired panel is closing for good (its monitor went away): laying it out again would show a closed window.
        Dispatcher.BeginInvoke(() => { if (!_expanded && !_retiring) EndPeek(); });
    }

    // The line as it would be placed, in DIPs from the monitor's corner (the screen's frame), with its edge and where it senses the
    // pointer (IndicatorCapsule.LineReach).
    private (DipRect Surface, ScreenEdge Edge, DipRect Reach) LineOnScreen()
    {
        var (edge, overTaskbar) = Settings.Dock(CompactStyle.Line);
        var frame = EdgeFrame.For(edge, _screenMonitor.Width, _screenMonitor.Height, _screenWork, overTaskbar);
        var monitor = new DipRect(MonitorBoundsDip.X, MonitorBoundsDip.Y, frame.Monitor.Width, frame.Monitor.Height);
        var line = CollapsedGeometry.Resolve(Settings, CompactStyle.Line, monitor, frame.FromScreen(_screenWork), _pixelsPerDip, null, 0, _scale, null, overTaskbar);
        return (frame.ToScreen(line.Surface), edge, IndicatorCapsule.LineReach(frame, line.Surface));
    }

    // The capsule in the line's place, in DIPs from the monitor's corner (the screen's frame): the capsule's own size (its width as
    // its content asks, with auto width), against the line's edge at the capsule's own distance from it.
    private CollapsedShape PeekCapsule(double? wanted, double required)
    {
        var own = CollapsedGeometry.Resolve(Settings, CompactStyle.Capsule, _screenMonitor, _screenWork, _pixelsPerDip, wanted, required, _scale);
        var (line, edge, reach) = LineOnScreen();
        var surface = IndicatorCapsule.Place(line, edge, own.Surface.Width, own.Surface.Height, Settings.CapsuleTop, _screenWork);
        _peekHolds = IndicatorCapsule.Holds(reach, surface);
        return own with { Surface = surface };
    }

    // The notch in the line's place, in the frame of the line's edge (Dock gives the notch the line's edge and anchor while it shows):
    // the notch's own size, centred on the line along the edge (IndicatorCapsule.Along).
    private CollapsedShape PeekNotch(double? wanted, double required, double column)
    {
        var notch = CollapsedGeometry.Resolve(Settings, CompactStyle.Notch, MonitorBoundsDip, WorkDip, _pixelsPerDip, wanted, required, _scale,
            ColumnFor(CompactStyle.Notch) ? double.IsNaN(column) ? 0 : column : null);
        var line = CollapsedGeometry.Resolve(Settings, CompactStyle.Line, MonitorBoundsDip, WorkDip, _pixelsPerDip, null, 0, _scale, null, Settings.Dock(CompactStyle.Line).OverTaskbar).Surface;
        var surface = notch.Surface with { X = IndicatorCapsule.Along(line.X + line.Width / 2, notch.Surface.Width, MonitorBoundsDip.Width) };
        _peekHolds = IndicatorCapsule.Holds(IndicatorCapsule.LineReach(_frame, line), _frame.ToScreen(surface));
        return notch with { Surface = surface };
    }

    // Whether the pointer (device pixels) is on the capsule or the notch, on the line's place or between them.
    private bool PointerOnPeek(Point cursor)
    {
        if (!IslandFromLine || !(_pixelsPerDip > 0)) return false;
        double x = (cursor.X - _monitorOriginPx.X) / _pixelsPerDip, y = (cursor.Y - _monitorOriginPx.Y) / _pixelsPerDip;
        return x >= _peekHolds.X && x <= _peekHolds.Right && y >= _peekHolds.Y && y <= _peekHolds.Bottom;
    }
}
