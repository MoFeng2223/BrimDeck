using System.Windows;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The collapsed panel that has not been used for a while (DeckSettings.Idle, IdleRest): it becomes more see-through, turns into the
// indicator or is hidden, and comes back once it is used.
// It comes last: hiding by the user or by a profile rule, then the window rules, then the pointer's rule (MainWindow.PointerDodge.cs)
// decide the style, and this applies to what they leave on screen. So a use brings back the style they call for at that moment
// (AwakeStyle), and a new answer of theirs ends it and shows at once (FollowIdle). Hidden by any of them, nothing is counted.
// What counts as a use: opening the panel, by the pointer or a shortcut, a notice, the pointer coming onto the surface, and moving or
// resizing it. The counting starts once that is over. Mouse pass-through leaves the pointer out of it, as it does everywhere.
public partial class MainWindow
{
    private readonly IdleRest _idle = new();
    private PromptTimer? _idleTimer;
    // How often it is asked whether the panel is in use, in milliseconds. A use is noted as it begins; asked meanwhile, the counting
    // starts from its end, late by this much at most: a twentieth of the time to wait for.
    private int IdleCheck => Math.Clamp(Settings.IdleAfter * 50, 250, 5000);

    // What applies now because the panel has gone unused.
    private IdleBehavior IdleNow => _idle.Active && !_preview ? Settings.Idle : IdleBehavior.Normal;
    // Hidden for that alone: the pointer coming to its place, a notice or a shortcut brings it back.
    private bool IdleHidden => IdleNow == IdleBehavior.Hide && !NoticePeeking && !HiddenByOthers;
    internal bool IsIdleHidden => IdleHidden;
    // Hidden whether or not it is used.
    private bool HiddenByOthers => _hidden.Hides(Hiding & ~PanelHiding.Idle);

    private bool IdleApplies => Settings.Idle != IdleBehavior.Normal && !_preview && !_poweringOff && !_retiring && !DisplayPower.Unseen && !HiddenByOthers
        && !(Settings.Idle == IdleBehavior.Line && (Settings.Style == CompactStyle.Line || RuleAnswer == WindowBehavior.Line));

    // Everything that decides what shows, apart from the panel going unused.
    private object ShownBy() => (RuleAnswer, _app.UserHidden, _app.RuleHidesAll && _lead is null, Settings.ClickThrough, Profile ?? Settings.CurrentProfile, Settings.Style, Settings.Idle);
    // One of them has changed: what they call for now shows. Returns whether the panel had gone unused until then.
    private bool FollowIdle()
    {
        if (!_idle.Follow(ShownBy(), Environment.TickCount64)) return false;
        PlannerTrace.Note($"no longer idle: rule {RuleAnswer}, style {Settings.Style}");
        return true;
    }

    // Nothing is counted: the panel is hidden, cannot be seen or shows a preview. The counting starts anew after that.
    private bool _idleSuspended;
    // The panel is on its way back to another edge than the indicator's, since it was last asked (WakeIdle).
    private bool _wakingAcross;

    // Starts, moves or stops the timer by what holds now. A preview counts as a use: the surface is back when it ends. One that has gone
    // unused before the display went off stays so.
    private void UpdateIdle()
    {
        if (_preview) _idle.Use(Environment.TickCount64);
        if (!IdleApplies) { _idleSuspended = true; _idleTimer?.Stop(); return; }
        if (_idleSuspended) { _idleSuspended = false; if (!_idle.Active) _idle.Use(Environment.TickCount64); }
        if (_idle.Active) { _idleTimer?.Stop(); return; }
        _idleTimer ??= new(Dispatcher, CheckIdle);
        WaitForIdle(_idle.Left(Settings.IdleAfter, Environment.TickCount64));
        if (!_idleTimer.IsEnabled) _idleTimer.Start();
    }
    private void WaitForIdle(long left) => _idleTimer!.Interval = TimeSpan.FromMilliseconds(Math.Clamp(left, 1, IdleCheck));

    private void CheckIdle()
    {
        if (!IdleApplies || _idle.Active) { UpdateIdle(); return; }
        long now = Environment.TickCount64;
        bool used = InUse;
        // The title of a new song is no use, but the island does not change under it.
        if (!used && (NoticeInTheWay || _trackShown)) { WaitForIdle(IdleCheck); return; }
        if (!_idle.Rest(used, Settings.IdleAfter, now)) { WaitForIdle(_idle.Left(Settings.IdleAfter, now)); return; }
        _idleTimer?.Stop();
        PlannerTrace.Note($"idle for {Settings.IdleAfter} s: {Settings.Idle}");
        _hover.Stop(); _leave.Stop();
        if (Settings.Idle == IdleBehavior.Fade) FadeForPassThrough(); else ApplySettings(true);
    }

    private bool InUse => _expanded || IslandFromLine || _dodge.Active || NoticePeeking || _noticeWindow is { Item.IsNotice: true } || _noticeAfterBoot is { IsNotice: true }
        || Resizing || Lifting || MovingIsland || BootHoldsPointer || PointerOnSurface();
    private bool PointerOnSurface()
    {
        if (ClickThrough || !IsVisible) return false;
        var cursor = WindowsHost.Cursor();
        return CompactHoverScreenRect().Contains(cursor) && !CoveredThere(cursor);
    }
    private bool CoveredThere(Point cursor) => !KeepsAbove && WindowsHost.CoveredAt(this, cursor);

    // The panel is used: it shows as the rules call for now, and the counting starts anew. False while it is still on its way to the
    // edge that style is on; again then runs once it is there. glide: a see-through surface fades back rather than being opaque at once.
    private bool WakeIdle(Action? again = null, bool glide = true)
    {
        var effect = IdleNow;
        if (_idle.Use(Environment.TickCount64) && effect != IdleBehavior.Normal)
        {
            PlannerTrace.Note($"used again after {effect}");
            if (effect == IdleBehavior.Fade) { if (glide) FadeForPassThrough(); else ApplySurface(); }
            else ApplySettings(true);
            if (effect == IdleBehavior.Line) HoldNoticesForReturn();
            UpdateIdle();
            _wakingAcross = _edgeClearing;
        }
        // Another shortcut pressed on the way waits as the first one does.
        if (!_wakingAcross || !_edgeClearing) return true;
        _edgeArrived += again;
        return false;
    }
    // A notice covers the island the rules call for, so it waits (HoldsNotices) until the indicator has turned back into it.
    private void HoldNoticesForReturn()
    {
        if (Animates && !_edgeClearing) _collapseEnds = Math.Max(_collapseEnds, Environment.TickCount64 + PanelMotion.Length(Settings.AnimationDuration, closing: false, keyboard: false));
    }

    // The hide shortcut with the panel hidden for going unused: it shows, rather than being hidden by the user as well. False when it
    // is not (App.ToggleHidden).
    internal bool ShowFromIdle()
    {
        if (!IdleHidden) return false;
        WakeIdle();
        return true;
    }

    // A notice arrives for this panel, whether or not it can show there.
    internal void WakeForNotice() => WakeIdle(glide: false);
    // A use that lasted is over; the counting starts now rather than when that is next asked (IdleCheck).
    private void UseEnded() { if (!_idle.Active) _idle.Use(Environment.TickCount64); }

    // From TrackPointer, collapsed and with no notice on the island. on: the pointer is on the surface or on one of its grips. Returns
    // whether the check ends here, the surface having just changed.
    private bool TrackIdle(Point cursor, Rect area, bool on)
    {
        if (!on) return false;
        // Only looking through it at what a dragged window passes over is no use.
        if (_idle.Active && _app.WindowDrags.Active) return false;
        if (IdleNow is IdleBehavior.Normal or IdleBehavior.Fade) { WakeIdle(); return false; }
        WakeAtPointer(cursor, area);
        return true;
    }

    // From TrackPointer: hidden for going unused, the panel has its place still, and the pointer coming there brings it back.
    private bool TrackIdleHidden(Point cursor)
    {
        if (!IdleHidden) return false;
        HideHoverFrame(); TrackDropHelper(default, tracking: false);
        var area = CompactHoverScreenRect();
        if (ClickThrough || area.IsEmpty) return true;
        double dx = Math.Max(0, Math.Max(area.Left - cursor.X, cursor.X - area.Right)), dy = Math.Max(0, Math.Max(area.Top - cursor.Y, cursor.Y - area.Bottom));
        _pointerTrack.Interval = TimeSpan.FromMilliseconds(TrackWait(dx, dy));
        if (area.Contains(cursor) && !_app.WindowDrags.Active && !CoveredThere(cursor)) WakeAtPointer(cursor, area);
        return true;
    }

    // The pointer's own rule comes before this one: with it the surface is the indicator while the pointer is there, without showing
    // its own style first. It counts as having come from the surface's own place, wherever the indicator stands. A file dragged here
    // finds the surface itself (TrackDodge).
    private void WakeAtPointer(Point cursor, Rect area)
    {
        var effect = IdleNow;
        PlannerTrace.Note($"used again by the pointer after {effect}");
        _idle.Use(Environment.TickCount64);
        if (DodgeApplies && AwakeStyle != CompactStyle.Line && !DragArriving)
        {
            _dodge.Take(Place(_ownArea is { } own && own.Basis.Equals(OwnAreaBasis()) ? own.Place : area));
            DodgeChanged(cursor);
        }
        else
        {
            ApplySettings(true);
            if (effect == IdleBehavior.Line) HoldNoticesForReturn();
        }
        _wakingAcross = _edgeClearing;
        UpdateIdle();
    }
}
