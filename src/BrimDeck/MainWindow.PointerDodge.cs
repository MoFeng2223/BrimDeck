using System.Windows;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The collapsed notch or capsule that turns into the indicator as the pointer comes onto it (DeckSettings.PointerOver, PointerDodge),
// so that what it covered can be clicked. It is the panel itself that changes its style (RestStyle), as for a window rule: the shape
// morphs as it does then, clicks around the indicator go to the window beneath (PassAroundSurface), and pointing at the indicator or
// clicking it opens the panel, or the capsule or the notch, as the indicator does anywhere (MainWindow.Peek.cs). The pointer checks
// of TrackPointer decide; there is no timer of its own.
// The window rules come first: one that shows the indicator already, hides the panel or lets clicks through leaves this one nothing
// to do. A file dragged onto the surface, a window dragged past it and a notice on it find it as they do with the rule off.
public partial class MainWindow
{
    private readonly PointerDodge _dodge = new();
    // A notice came up at the indicator while the pointer was at work on what lies beneath: a pointer that has stayed there does not
    // rest on the notice (IslandNotice.PointerEntered), so the panel does not open in its way. A click on the notice counts as ever.
    private bool _noticeUnderDodge;
    internal bool NoticeIgnoresPointer => _noticeUnderDodge;

    private bool DodgeApplies => Settings.PointerOver == WindowBehavior.Line && Settings.Style != CompactStyle.Line
        && !_preview && !HiddenByRules && !ClickThrough;
    // The indicator shows because of the pointer alone, not by a window rule.
    private bool Dodging => _dodge.Active && !_preview && RuleAnswer != WindowBehavior.Line;

    // On its way to the indicator's place on another edge: the island is cleared, and Collapsed is still the surface it leaves
    // (ClearBeforeMoving), so nothing there takes the mouse.
    private bool DodgeCrossing => _dodge.Active && _edgeClearing;
    // The display and the place on it the surface had as it turned. Shown elsewhere since (a display rule, another profile), it does
    // not go by a place that is no longer its own.
    // The profile stands for its size, which goes by what the profile shows there.
    private (Guid, Rect, double, CompactStyle, (ScreenEdge, bool), double, double) _dodgePlace;
    private (Guid, Rect, double, CompactStyle, (ScreenEdge, bool), double, double) DodgePlace()
    {
        var (bounds, _, scale) = WindowsHost.MonitorScreen(MonitorHandle) ?? WindowsHost.PrimaryScreen();
        bool capsule = Settings.Style == CompactStyle.Capsule;
        return (Profile ?? Settings.CurrentProfile, bounds, scale, Settings.Style, Settings.Dock(Settings.Style), capsule ? Settings.CapsuleOffsetX : Settings.NotchOffsetX, capsule ? Settings.CapsuleTop : 0);
    }
    private bool DodgePlaceGone => _dodge.Active && _dodgePlace != DodgePlace();
    // A mouse button is held, and it went down on what lies beneath: a browser tab being dragged, say, not a file on its way here.
    // _dodgeOver: the last check found the pointer there, so that one carried in with the button down between two checks does not count.
    private bool _dodgeHeld, _dodgePressBeneath, _dodgeOver;
    // The rule ends here: the button may be let go and pressed anew before the next check.
    private bool ResetDodge() { _dodgeHeld = _dodgePressBeneath = _dodgeOver = false; return _dodge.Reset(); }

    // From TrackPointer, collapsed and with no notice on the island. area: the sensing area of the surface shown now. Returns whether
    // the check ends here: the surface has just changed, or the pointer on it is to do nothing.
    private bool TrackDodge(Point cursor, Rect area, Func<bool> covered)
    {
        // A notice may still wait for the closing panel before it shows.
        if (DodgeApplies && NoticeInTheWay) TrackNoticeUnderDodge(cursor); else _noticeUnderDodge = false;
        if (!DodgeApplies)
        {
            if (!ResetDodge()) return false;
            DodgeChanged(cursor);
            return true;
        }
        // The capsule or the notch the indicator opened into is left by the peek's own delay (EndPeek), also on its way to its edge.
        if (IslandFromLine) return false;
        // Its places are the ones it leaves until the surface has moved to the other edge.
        if (_edgeClearing)
        {
            _cursorInCompact = false;
            if (_pointerInside) PointerChanged(false);
            return true;
        }
        bool on = area.Contains(cursor) && !covered();
        bool here = on || _dodge.Active && _dodge.Covers(cursor.X, cursor.Y), held = DragArriving;
        if (held != _dodgeHeld) { _dodgeHeld = held; _dodgePressBeneath = held && _dodge.Active && here && _dodgeOver; }
        _dodgeOver = here;
        if (_dodge.Active)
        {
            // A notice at the indicator is still going back into it, or about to come up there: its place is not the indicator's, and
            // the pointer on it opens nothing.
            if (NoticeInTheWay)
            {
                _cursorInCompact = on;
                if (_pointerInside) PointerChanged(false);
                return true;
            }
            // A file dragged this way from elsewhere finds the surface itself.
            if (held && !_dodgePressBeneath && !on) { ResetDodge(); DodgeChanged(cursor); return true; }
        }
        else
        {
            // A window rule shows the indicator.
            if (RestStyle == CompactStyle.Line) return false;
            if (!_dodge.Resting)
            {
                if (!on || _app.WindowDrags.Active || held && !_dodgePressBeneath) return false;
                // A notice is about to show or is still going back into the island: the surface turns once that is over.
                if (NoticeInTheWay) return true;
            }
        }
        if (_dodge.Check(cursor.X, cursor.Y, Place(area), on, mayBegin: true, _pixelsPerDip, Environment.TickCount64))
        {
            DodgeChanged(cursor);
            return true;
        }
        if (!_dodge.Resting) return false;
        _cursorInCompact = on;
        return true;
    }

    private bool NoticeInTheWay => NoticePeeking || _islandCovered || _noticeAfterBoot is not null || _noticeWindow is { Item: not null } or { Leaving: true };
    private static DipRect Place(Rect area) => area.IsEmpty ? default : new(area.X, area.Y, area.Width, area.Height);

    // _cursorInCompact stays as it was: a pointer that has just arrived counts as an entry where the indicator is, and one that was
    // there already (a notice has ended under it) has to leave the indicator first.
    private void DodgeChanged(Point cursor)
    {
        _hover.Stop(); _leave.Stop();
        _pointerInside = false; _islandPressed = false;
        UseEnded();
        HideHoverFrame();
        if (_dodge.Active) _dodgePlace = DodgePlace();
        ApplySettings(true);
        if (System.Windows.Input.Mouse.Captured is null) PassAroundSurface(!_expanded && (DodgeCrossing || !CompactHoverScreenRect().Contains(cursor)));
        _pointerTrack.Interval = TimeSpan.FromMilliseconds(TrackNear);
    }

    // From SetExpanded, just before the open panel closes: with the pointer still on the collapsed surface's place it closes to the
    // indicator, and otherwise to the surface's own style. Neither counts as an entry, so the panel does not open again at once.
    private void DodgeBeforeClosing(Point cursor)
    {
        // Opened over what hides it, the panel goes straight back to hidden (HiddenPanel).
        if (!DodgeApplies || Hiding != PanelHiding.None || PresentationSource.FromVisual(Stage) is null) return;
        bool changed;
        // The panel is lifted to be moved: what is moved is the surface in its own style.
        if (Lifting) changed = _dodge.Rest();
        else
        {
            var area = _dodge.Active ? LineReachOnScreen() : CompactHoverScreenRect();
            bool mayBegin = RestStyle != CompactStyle.Line && !NoticeInTheWay && !_app.WindowDrags.Active && !DragArriving;
            changed = _dodge.Closing(cursor.X, cursor.Y, Place(area), area.Contains(cursor), mayBegin, _pixelsPerDip);
            if (_dodge.Active) _cursorInCompact = true;
        }
        if (!changed) return;
        if (_dodge.Active) _dodgePlace = DodgePlace();
        ApplySettings(true);
    }

    // The capsule or the notch the indicator opened into turns back: with the pointer gone from the surface's place too, straight into
    // the surface's own style rather than into the indicator first.
    private void DodgeAfterPeek()
    {
        if (!_dodge.Active) return;
        var cursor = WindowsHost.Cursor(); var line = LineReachOnScreen();
        _dodge.Closing(cursor.X, cursor.Y, Place(line), line.Contains(cursor), mayBegin: false, _pixelsPerDip);
    }

    // Where the indicator senses the pointer, in device pixels on the screen.
    private Rect LineReachOnScreen()
    {
        var reach = LineOnScreen().Reach;
        return new(_monitorOriginPx.X + reach.X * _pixelsPerDip, _monitorOriginPx.Y + reach.Y * _pixelsPerDip, reach.Width * _pixelsPerDip, reach.Height * _pixelsPerDip);
    }

    // The surface is moved or resized by a shortcut, or enters move mode: it takes its own style back and keeps it until the pointer
    // has left it. False while it is still on its way to another edge; again then runs once it is there.
    private bool KeepOwnStyle(Action? again = null)
    {
        if (!WakeIdle(again)) return false;
        if (!DodgeApplies) return true;
        if (_dodge.Rest()) { _hover.Stop(); _leave.Stop(); _cursorInCompact = true; ApplySettings(true); }
        if (_edgeClearing) _edgeArrived += again;
        return !_edgeClearing;
    }

    // From TrackPointer while a notice covers the island: the pointer has left the surface's place, so it counts for the notice again.
    private void TrackNoticeUnderDodge(Point cursor)
    {
        if (_noticeUnderDodge && !_dodge.Holds(cursor.X, cursor.Y, _pixelsPerDip)) _noticeUnderDodge = false;
    }
}
