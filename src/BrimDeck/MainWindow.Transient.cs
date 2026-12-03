using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;

namespace BrimDeck;

// Temporary modules share the island's geometry tracks and the existing page hand-over.
// The compact frame is latched for the session, so content or names cannot resize it.
public partial class MainWindow
{
    private sealed record TransientPage(FrameworkElement Content, double Width, double Height, bool Closing = false);
    private sealed record TransientNotice(string Text, bool Success);
    private TransientPage? _transient;
    private TransientNotice? _transientNotice, _pendingTransientNotice;
    private CollapsedShape? _transientCompactShape;
    private PageHandover? _transientHandover;
    private PromptTimer? _transientTimer;
    private int _transientVersion;
    private long _noticeAppeared;
    private void LatchTransientFrame()
    {
        if (_transientCompactShape is not null) return;
        var normal = ShapeFor(NormalEffectiveStyle);
        // A line opens into the selector and settles directly into a readable result capsule,
        // instead of first shrinking to a line and immediately growing a second time.
        _transientCompactShape = normal.Style == CompactStyle.Line
            ? CollapsedGeometry.Resolve(Settings, CompactStyle.Capsule, MonitorBoundsDip, WorkDip, _pixelsPerDip) : normal;
    }

    private void ShowTransient(FrameworkElement content, double width, double height)
    {
        StopTransientTimer(); _transientHandover?.Drop();
        LatchTransientFrame(); ResetTransientFeedback();
        _pendingTransientNotice = _transientNotice = null;
        _hover.Stop(); _leave.Stop(); _pageSwitchHold.Stop(); _handover.Drop();
        _detailPopup?.Close(); CloseSourceMenu(); _openCentre = null;
        _transient = new(content, width, height);
        TransientContent.Width = width; TransientContent.Height = height;
        TransientContent.Children.Clear(); TransientContent.Children.Add(content);
        TransientContent.Visibility = Visibility.Visible;
        ContentCanvas.Visibility = Visibility.Hidden; Toolbar.Visibility = Visibility.Hidden; ModuleControlHost.Visibility = Visibility.Collapsed;
        ApplySettings(); RenderCompact();
        SetExpanded(true, transientRequest: true);
    }

    private void EndTransient()
    {
        if (_transient is null || _transient.Closing) return;
        _transient = _transient with { Closing = true };
        if (_pendingTransientNotice is { } notice) PresentTransientNotice(notice);
        SetExpanded(false, transientRequest: true);
        int duration = Soft.Enabled ? Settings.AnimationDuration : 0;
        if (duration == 0) FinishTransient();
        else AfterTransient(duration, FinishTransient);
    }

    private void FinishTransient()
    {
        _transient = null; TransientContent.Children.Clear(); TransientContent.Visibility = Visibility.Collapsed;
        ContentCanvas.Visibility = Visibility.Visible; Toolbar.Visibility = Visibility.Visible; ApplyModuleControlsVisibility();
        // The collapse has already placed the surface. Applying all settings here used to
        // cancel those clocks and replace content in a single frame.
        if (_pendingTransientNotice is { } notice)
        {
            _pendingTransientNotice = null;
            if (_transientNotice != notice) PresentTransientNotice(notice);
            HoldTransientNotice();
        }
        else RestoreTransientContent(animate: true);
        UpdateGrips();
    }

    private void ShowTransientNotice(string text, bool success)
    {
        var notice = new TransientNotice(text, success);
        if (_transient is { } page)
        {
            _pendingTransientNotice = notice;
            // Prepare confirmed feedback during the collapse, so the normal compact arrival
            // reveals it. Do not restart the geometry or its completion timer.
            if (page.Closing) PresentTransientNotice(notice);
            return;
        }
        LatchTransientFrame(); PresentTransientNotice(notice);
        SetExpanded(false, transientRequest: true);
        HoldTransientNotice();
    }

    private void PresentTransientNotice(TransientNotice notice)
    {
        var leaving = _transient is null ? PageHandover.Capture(Compact) : null;
        _transientHandover ??= new(TransientLeavingContent);
        _transientHandover.Drop();
        _transientNotice = notice; _noticeAppeared = Environment.TickCount64;
        AutomationProperties.SetName(TransientFeedback, notice.Text);
        RenderCompact();
        if (leaving is not null) _transientHandover.Send(leaving, new Thickness(0), TransientFeedback, Handover.Morph);
        else PageHandover.Appear(TransientFeedback);
    }

    private void HoldTransientNotice()
    {
        int arrival = Soft.Enabled ? (int)Math.Max(0, Soft.Short - (Environment.TickCount64 - _noticeAppeared)) : 0;
        AfterTransient(arrival + 650, () => RestoreTransientContent(animate: true));
    }

    private void RestoreTransientContent(bool animate)
    {
        StopTransientTimer();
        var leaving = animate ? PageHandover.Capture(Compact) : null;
        _transientHandover ??= new(TransientLeavingContent);
        _transientHandover.Drop();
        _pendingTransientNotice = _transientNotice = null;
        ResetTransientFeedback(); RenderCompact();
        var arriving = ModuleActivityTakesRow ? (FrameworkElement)ModuleCompact : CompactRings;
        if (leaving is not null && Soft.Enabled) _transientHandover.Send(leaving, new Thickness(0), arriving, Handover.Morph);
        else if (animate) PageHandover.Appear(arriving);
        void ReleaseFrame()
        {
            _transientCompactShape = null;
            UpdateCollapsedGeometry(); RenderCompact();
            SetExpanded(_expanded, transientRequest: true); UpdateGrips();
        }
        if (animate && Soft.Enabled) AfterTransient(Soft.Short, ReleaseFrame);
        else ReleaseFrame();
    }

    private void ResetTransientFeedback()
    {
        SetImmediate(TransientFeedback, OpacityProperty, 1d);
        TransientFeedback.Text = ""; TransientFeedback.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(TransientFeedback, "");
    }

    private void ClearTransientPresentation()
    {
        bool hadPresentation = _transient is not null || _transientNotice is not null || _transientCompactShape is not null;
        StopTransientTimer(); _transientHandover?.Drop();
        _pendingTransientNotice = _transientNotice = null; _transientCompactShape = null;
        ResetTransientFeedback();
        _transient = null; TransientContent.Children.Clear(); TransientContent.Visibility = Visibility.Collapsed;
        ContentCanvas.Visibility = Visibility.Visible; Toolbar.Visibility = Visibility.Visible; ApplyModuleControlsVisibility();
        RenderCompact();
        if (hadPresentation) SetExpanded(false, transientRequest: true);
    }

    private void StopTransientTimer() { _transientVersion++; _transientTimer?.Stop(); _transientTimer = null; }
    private void AfterTransient(int milliseconds, Action action)
    {
        StopTransientTimer(); int version = _transientVersion;
        _transientTimer = new PromptTimer(Dispatcher, () =>
        {
            if (version != _transientVersion) return;
            _transientTimer?.Stop(); _transientTimer = null; action();
        }) { Interval = TimeSpan.FromMilliseconds(Math.Max(1, milliseconds)) };
        _transientTimer.Start();
    }
}
