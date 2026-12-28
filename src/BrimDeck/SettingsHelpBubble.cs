using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace BrimDeck;

// The description of an info mark (ⓘ) in the settings: one pop-up for the whole window, which shows the words of the mark the pointer
// or the keyboard is on. It looks as the settings' tooltips do and lies where a tooltip of the mark would. A tooltip takes no click,
// and the words can hold names of settings that lead to them (LinkedText), so this is a pop-up of its own.
//
// Words without a name in them behave as the tooltip did: the pop-up lets the pointer through to what lies under it, and goes at
// once as the pointer leaves the mark or the focus does. With a name the pop-up takes the pointer: it stays while the pointer is on
// the mark, on the pop-up or on the narrow way between them. Off them it stays a short while longer (GraceTime), for the pointer to
// come back or to arrive; while the pointer moves on toward any part of the pop-up, that while starts anew with each move, so a slow
// way across to a name is not cut short. Another mark under the pointer takes the pop-up at once.
//
// With the keyboard it shows while the mark or one of its names has the focus; Tab goes from the mark through the names and on to
// what follows the mark, Enter opens a name, Esc closes the pop-up. There is one pop-up, so the words of a mark under the pointer
// take the place of those of the mark with the focus, which come back as the pointer leaves.
//
// A pop-up is a window of its own. It does not follow the settings window and lies over every other one, so it closes as that
// window moves, changes its size or is left for another, as another page opens, at a turn of the wheel and at a press anywhere else
// in the window, and as the page scrolls the mark out of view. What happens in a pop-up that has no parent is not passed on to the mark or to the settings window (Popup's
// IgnoreModelParentBuildRoute): the keys and the pointer in it are handled on the frame and the names themselves.
internal sealed class HelpBubble
{
    public const double MaxWidth = 320;

    // ---- How the pop-up answers the pointer when its words have a name in them. All of it is here, to be tuned in one place.
    // How long the words stay after the pointer left the mark, the pop-up and the way between them, in milliseconds: time to come
    // back to them or to reach the pop-up by a way that is not straight. As long as editors and component libraries wait before
    // they hide a hover that can be pointed at (250 to 300), and short enough for the words to be gone when the pointer has
    // stopped somewhere else. On the way to the pop-up it counts from the pointer's last move.
    internal const int GraceTime = 300;
    // Half the side of the square that the point where the pointer left counts as, in pixels of the screen: the pointer's place
    // comes in whole pixels, and a way told in them is not to be taken for another one near its start (Toward).
    internal const double Slack = 1;
    // Where the pop-up lies from the mark's lower left corner, as a tooltip did: so far to the left and so far below.
    private const double Aside = -4, Below = 4;

    private readonly Func<SettingsPalette> _palette;
    private readonly Action<TextBlock, LinkedText> _write;
    // Null for a check, which lays the frame out in a window of its own that is never shown: a pop-up's window comes onto the screen.
    private readonly Popup? _popup;
    private readonly List<Hyperlink> _links = [];
    private readonly ScrollChangedEventHandler _scrolled;
    private FrameworkElement? _mark;
    private Window? _host;
    // The window the words last showed in: a click on a name in them brings it to the front.
    private Window? _window;
    private LinkedText? _shown;
    // The pointer opened it or has been on it: it goes when the pointer is on neither the mark nor the pop-up.
    private bool _pointer;
    // Where the pointer last was on the mark, the pop-up or the way between them, on the screen: off them, it is on its way to the
    // pop-up while it lies between that point and the pop-up.
    private Point? _left;
    // Where the pointer was when it last moved.
    private Point? _at;
    // Runs while the pointer is off the mark, the pop-up and the way between them: the words go when it ends.
    private readonly DispatcherTimer _grace = new() { Interval = TimeSpan.FromMilliseconds(GraceTime) };
    // The focus goes back to the mark without showing its words again, and without scrolling the page to it.
    private bool _quiet;
    // The mark that has the focus, or one of whose names has, and what shows its words: they come back after those of another mark.
    private (FrameworkElement Mark, Action Show)? _keys;
    // Esc closed the words of the mark with the focus: they stay away until the focus comes to it anew.
    private bool _dismissed;

    public Border Frame { get; }
    public BrowserLabel Words { get; }
    public IReadOnlyList<Hyperlink> Links => _links;
    public FrameworkElement? Mark => _mark;

    // write: puts words into a line of text with the names in them as links (SettingsWindow.Write).
    public HelpBubble(Func<SettingsPalette> palette, Action<TextBlock, LinkedText> write, bool window = true)
    {
        _palette = palette; _write = write;
        Words = new BrowserLabel { TextWrapping = TextWrapping.Wrap, MaxWidth = MaxWidth };
        // As the settings' tooltips are drawn (BrimDeckToolTip in App.xaml, with the colors of SettingsResources.xaml). The lines keep
        // the font's own height: the 16 of that style reaches only a tooltip that is a string, not a label put into one, as these were.
        // The arrow is set outright, whatever pointer the mark has.
        Frame = new Border { Child = Words, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(2), SnapsToDevicePixels = true, Cursor = Cursors.Arrow };
        TextElement.SetFontSize(Frame, 11.5);
        if (window)
        {
            _popup = new Popup { Child = Frame, AllowsTransparency = true, StaysOpen = true, PopupAnimation = PopupAnimation.None, Placement = PlacementMode.Bottom, HorizontalOffset = Aside, VerticalOffset = Below };
            _popup.Opened += (_, _) => LetPointerThrough();
        }
        // The settings window hears nothing of the pointer over the pop-up, so the frame follows it there.
        Frame.MouseEnter += (_, _) => { _pointer = true; PointerMoved(); };
        Frame.MouseMove += (_, _) => PointerMoved();
        Frame.MouseLeave += (_, _) => PointerMoved();
        _grace.Tick += (_, _) => { _grace.Stop(); PointerMoved(ended: true); };
        // The wheel is for the page under the pop-up, which leaves the mark with it.
        Frame.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (_mark is not { } mark) return;
            Close();
            var first = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            mark.RaiseEvent(first);
            if (!first.Handled) mark.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        _scrolled = Scrolled;
    }

    // What an info mark does for its words. words: asked each time they show. font: the family the mark was made for; null for the
    // window's own, as its resources give it then.
    public void Attach(FrameworkElement mark, Func<LinkedText> words, FontFamily? font)
    {
        void Show(bool pointer) => this.Show(mark, words(), font, pointer);
        // An explicit help target responds at once, also when the pointer goes from one mark to the next.
        mark.MouseEnter += (_, _) => Show(true);
        mark.MouseLeave += (_, _) => { if (ReferenceEquals(_mark, mark)) PointerMoved(); };
        // Only what is the mark's own: where the frame lies inside a mark (a check without a pop-up), what happens on a name passes
        // through the mark as well and is the name's to answer.
        mark.GotKeyboardFocus += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, mark)) return;
            _keys = (mark, () => Show(false));
            if (!_quiet) { _dismissed = false; Show(false); }
        };
        mark.LostKeyboardFocus += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, mark)) return;
            if (ReferenceEquals(_mark, mark)) FocusMoved(e.NewFocus);
            else if (ReferenceEquals(_keys?.Mark, mark)) { _keys = null; _dismissed = false; }
        };
        mark.PreviewKeyDown += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, mark)) return;
            bool shown = ReferenceEquals(_mark, mark);
            // Esc closes what shows, also the words of another mark that the pointer is on, and keeps this mark's own away.
            if (e.Key == Key.Escape) { _dismissed = true; Close(); e.Handled = true; }
            else if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None)
            {
                // The words of another mark, under the pointer, took the pop-up, or the window moved: Tab still reaches the names.
                if (!shown && !_dismissed && words().Names.Length > 0 && InView(mark)) { Show(false); shown = ReferenceEquals(_mark, mark); }
                if (shown && _links.Count > 0) e.Handled = _links[0].Focus();
            }
        };
        // The focus that Close gives back to the mark leaves the page where it is: it may have scrolled the mark away.
        mark.RequestBringIntoView += (_, e) => { if (_quiet && ReferenceEquals(e.OriginalSource, mark)) e.Handled = true; };
        mark.Unloaded += (_, _) => { if (ReferenceEquals(_mark, mark)) Close(); if (ReferenceEquals(_keys?.Mark, mark)) { _keys = null; _dismissed = false; } };
        mark.IsVisibleChanged += (_, _) => { if (ReferenceEquals(_mark, mark) && !mark.IsVisible) Close(); };
    }

    public bool ShownFor(FrameworkElement mark) => ReferenceEquals(_mark, mark);

    public void Show(FrameworkElement mark, LinkedText words, FontFamily? font, bool pointer)
    {
        if (!mark.IsVisible || PresentationSource.FromVisual(mark) is null) return;
        if (ShownFor(mark))
        {
            // Back on the mark: the time the pointer had off it is over.
            if (pointer) { _pointer = true; _left = _at = Pointer(); _grace.Stop(); }
            if (!Same(words, _shown)) { Fill(words, font ?? mark.TryFindResource("FontPanel") as FontFamily); LetPointerThrough(); }
            return;
        }
        Close();
        // Shown for the focus with the pointer resting on the mark, the words are the pointer's as well.
        _mark = mark; _pointer = pointer || mark.IsMouseOver; _left = _pointer ? Pointer() : null;
        // As a tooltip's text is drawn like that of what it opens from (PanelTheme.Text).
        TextClarity.Follow(Frame, mark);
        Fill(words, font ?? mark.TryFindResource("FontPanel") as FontFamily);
        if (Window.GetWindow(mark) is { } host)
        {
            _host = _window = host;
            host.LocationChanged += HostChanged; host.SizeChanged += HostResized; host.StateChanged += HostChanged; host.Deactivated += HostChanged; host.Closed += HostChanged;
            host.PreviewMouseMove += HostPointer; host.MouseLeave += HostPointer; host.PreviewMouseDown += HostPressed; host.PreviewMouseWheel += HostWheel; host.AddHandler(ScrollViewer.ScrollChangedEvent, _scrolled, true);
        }
        if (_popup is not null) { _popup.PlacementTarget = mark; _popup.IsOpen = true; }
    }

    public void Close()
    {
        if (_host is { } host)
        {
            host.LocationChanged -= HostChanged; host.SizeChanged -= HostResized; host.StateChanged -= HostChanged; host.Deactivated -= HostChanged; host.Closed -= HostChanged;
            host.PreviewMouseMove -= HostPointer; host.MouseLeave -= HostPointer; host.PreviewMouseDown -= HostPressed; host.PreviewMouseWheel -= HostWheel; host.RemoveHandler(ScrollViewer.ScrollChangedEvent, _scrolled);
            _host = null;
        }
        // The focus on one of the names goes back to the mark, without showing the words again: left in a pop-up that is gone, it
        // would be nowhere in the window.
        var mark = _mark; bool within = _links.Any(link => link.IsKeyboardFocused);
        _mark = null; _pointer = false; _shown = null; _left = _at = null; _grace.Stop();
        if (within && mark is { IsVisible: true }) { _quiet = true; try { mark.Focus(); } finally { _quiet = false; } }
        if (_popup is not null) { _popup.IsOpen = false; _popup.PlacementTarget = null; }
    }

    // The frame's colors and the words, with the names in them as links. Also what a check draws without opening the pop-up.
    public void Fill(LinkedText words, FontFamily? font)
    {
        var palette = _palette();
        Frame.Background = UI.Brush(palette.Popup); Frame.BorderBrush = UI.Brush(palette.Border); TextElement.SetForeground(Frame, UI.Brush(palette.Primary));
        if (font is null) Frame.ClearValue(TextElement.FontFamilyProperty); else TextElement.SetFontFamily(Frame, font);
        _links.Clear(); _shown = words;
        if (words.Names.Length == 0) { Words.Text = words.Text; return; }
        _write(Words, words);
        foreach (var link in Words.Inlines.OfType<Hyperlink>())
        {
            _links.Add(link);
            // After the link's own click, which has gone to the setting, and may have closed the words on its way to another page.
            link.Click += (_, _) => { Close(); if (_window is { IsActive: false, IsVisible: true } window) window.Activate(); };
            link.LostKeyboardFocus += (_, e) => { if (_links.Contains(link)) FocusMoved(e.NewFocus); };
            link.PreviewKeyDown += (_, e) => LinkKey(link, e);
        }
    }

    private static bool Same(LinkedText a, LinkedText? b) => b is not null && a.Text == b.Text && a.Names.AsSpan().SequenceEqual(b.Names);

    // Tab goes on through the names and then to what follows the mark in the window; Shift+Tab goes back, to the mark at last.
    private void LinkKey(Hyperlink link, KeyEventArgs e)
    {
        int at = _links.IndexOf(link);
        if (at < 0 || _mark is not { } mark) return;
        if (e.Key == Key.Escape) { e.Handled = true; _dismissed = true; Close(); }
        else if (e.Key == Key.Tab && (Keyboard.Modifiers & ~ModifierKeys.Shift) == ModifierKeys.None)
        {
            e.Handled = true;
            if (Keyboard.Modifiers == ModifierKeys.Shift) { if (at > 0) _links[at - 1].Focus(); else mark.Focus(); }
            else if (at + 1 < _links.Count) _links[at + 1].Focus();
            else if (!mark.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next))) mark.Focus();
        }
    }

    // The focus left the mark or one of the names for something else. Words without a name go with it, as a tooltip did; those with
    // one stay while the pointer holds them.
    private void FocusMoved(IInputElement? to)
    {
        if (_mark is not { } mark || ReferenceEquals(to, mark) || to is Hyperlink link && _links.Contains(link)) return;
        if (ReferenceEquals(_keys?.Mark, mark)) { _keys = null; _dismissed = false; }
        if (_links.Count == 0 || !PointerHolds()) Close();
    }

    // The pointer moved, or the time it had off the words ended (ended). Words without a name go as it leaves the mark, as a tooltip
    // did. Those with one stay while it is on the mark, the pop-up or the way between them; off them they stay for GraceTime. That
    // time starts anew with each move that keeps the pointer between where it left and the pop-up, which every straight way to a
    // name does, and runs on through any other move, so the words do not stay over what the pointer went to instead.
    private void PointerMoved(bool ended = false)
    {
        if (_mark is not { } mark) return;
        // However they came to show, as a tooltip closed whenever the pointer left.
        if (_links.Count == 0) { if (!mark.IsMouseOver) Leave(); return; }
        if (!_pointer) return;
        if (Pointer() is not { } at || OnScreen(mark) is not { } from || OnScreen(Frame) is not { } to) { Leave(); return; }
        bool on = Within(from, to, at);
        if (on || KeysHold())
        {
            _left = _at = at; _grace.Stop();
            // On a pixel of theirs that takes no pointer (a round corner, the far edge, the gap) outside the settings window, nothing
            // tells of the pointer's next move: its place is looked at again in a while.
            if (on && !mark.IsMouseOver && !Frame.IsMouseOver && _host is not { IsMouseOver: true }) _grace.Start();
            return;
        }
        if (ended) { Leave(); return; }
        // What only repeats the pointer's place is not a move.
        bool onward = _at != at && _left is { } left && Toward(left, to, at);
        _at = at;
        if (onward) _grace.Stop();
        if (!_grace.IsEnabled) _grace.Start();
    }

    // The pointer left: the words go, and those of the mark that has the focus come back if these were another's.
    private void Leave()
    {
        var left = _mark;
        Close();
        if (_keys is { } keys && !_dismissed && !ReferenceEquals(keys.Mark, left) && keys.Mark.IsKeyboardFocused && InView(keys.Mark)) keys.Show();
    }

    // The mark or one of its names has the focus, and Esc has not sent the words away.
    private bool KeysHold() => _mark is { } mark && (mark.IsKeyboardFocused && !_dismissed || _links.Any(link => link.IsKeyboardFocused));

    private bool PointerHolds()
    {
        if (!_pointer || _mark is not { } mark) return false;
        if (_links.Count == 0) return mark.IsMouseOver;
        return _grace.IsEnabled || OnScreen(mark) is { } from && OnScreen(Frame) is { } to && Pointer() is { } at && Within(from, to, at);
    }

    private static Point? Pointer() => GetCursorPos(out var at) ? new Point(at.X, at.Y) : null;

    private void HostPointer(object sender, MouseEventArgs e) { if (_pointer && _links.Count > 0) PointerMoved(); }
    // A press anywhere else in the window. One on the pop-up does not come here.
    private void HostPressed(object sender, MouseButtonEventArgs e)
    {
        for (var node = e.OriginalSource as DependencyObject; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (ReferenceEquals(node, _mark)) return;
        Close();
    }
    // The wheel scrolls the page, and the mark with it. Words without a name whose mark is under the pointer go as it leaves the
    // pointer, as a tooltip did.
    private void HostWheel(object sender, MouseWheelEventArgs e) { if (_links.Count > 0 || _mark is not { IsMouseOver: true }) Close(); }
    private void HostChanged(object? sender, EventArgs e) => Close();
    private void HostResized(object sender, SizeChangedEventArgs e) => Close();

    // The page moved under the pop-up otherwise than by the wheel. It follows a mark that has the focus (the page scrolls to the one
    // Tab came to) or still lies under the pointer, and goes with any other, and with one that left the view.
    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (_mark is not { } mark || e.VerticalChange == 0 && e.HorizontalChange == 0 || e.OriginalSource is not ScrollViewer scroll || !scroll.IsAncestorOf(mark)) return;
        bool held = mark.IsKeyboardFocused || _links.Any(link => link.IsKeyboardFocused)
            || _pointer && OnScreen(mark) is { } box && Pointer() is { } at && box.Contains(at);
        if (!held || !InView(mark)) { Close(); return; }
        // A pop-up is placed again when its offset changes.
        if (_popup is not null) { double x = _popup.HorizontalOffset; _popup.HorizontalOffset = x + 1; _popup.HorizontalOffset = x; }
    }

    // Some of the mark shows in every scrolling part it lies in.
    private static bool InView(FrameworkElement mark)
    {
        for (var node = VisualTreeHelper.GetParent(mark); node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollContentPresenter view && !Shows(mark.TransformToAncestor(view).TransformBounds(new Rect(mark.RenderSize)), new Rect(view.RenderSize))) return false;
        return true;
    }

    // Some of a box lies inside a view: one that only touches its edge shows nothing.
    internal static bool Shows(Rect box, Rect view)
    {
        box.Intersect(view);
        return !box.IsEmpty && box.Width > 0 && box.Height > 0;
    }

    // In device pixels, as the pointer's place is.
    private static Rect? OnScreen(FrameworkElement element) => element.IsVisible && PresentationSource.FromVisual(element) is not null
        ? new Rect(element.PointToScreen(new Point()), element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight))) : null;

    // Whether a point is on the mark, on the pop-up, or on the way between them: the pop-up lies a little off the mark, above or
    // below it, and the way is what lies between their facing edges within the lines that join their sides.
    internal static bool Within(Rect mark, Rect bubble, Point at)
    {
        if (mark.Contains(at) || bubble.Contains(at)) return true;
        double from, to;
        if (bubble.Top >= mark.Bottom) { from = mark.Bottom; to = bubble.Top; }
        else if (bubble.Bottom <= mark.Top) { from = mark.Top; to = bubble.Bottom; }
        else return false;
        if (at.Y < Math.Min(from, to) || at.Y > Math.Max(from, to)) return false;
        double along = to == from ? 0 : (at.Y - from) / (to - from);
        return at.X >= mark.Left + (bubble.Left - mark.Left) * along && at.X <= mark.Right + (bubble.Right - mark.Right) * along;
    }

    // Whether a pointer that left the mark, the pop-up or the way between them at one point is on its way to the pop-up at another:
    // it lies within what the first point and the pop-up span, as every point of a straight way from there to any part of the pop-up
    // does. What lies along the mark's own row is outside it. The first point counts as a small square (Slack).
    internal static bool Toward(Point from, Rect bubble, Point at)
    {
        // The shares of the way at which the square, grown that far into the pop-up, takes the point in.
        double low = 0, high = 1;
        return Span(from.X, bubble.Left, bubble.Right, at.X, ref low, ref high) && Span(from.Y, bubble.Top, bubble.Bottom, at.Y, ref low, ref high);
    }

    // Keeps the shares s for which (from - Slack) + s (near - (from - Slack)) <= at <= (from + Slack) + s (far - (from + Slack)).
    private static bool Span(double from, double near, double far, double at, ref double low, ref double high)
    {
        double past = at - (from - Slack), toNear = near - (from - Slack);
        if (toNear > 0) high = Math.Min(high, past / toNear); else if (toNear < 0) low = Math.Max(low, past / toNear); else if (past < 0) return false;
        double before = at - (from + Slack), toFar = far - (from + Slack);
        if (toFar > 0) low = Math.Max(low, before / toFar); else if (toFar < 0) high = Math.Min(high, before / toFar); else if (before > 0) return false;
        return low <= high;
    }

    // Without a name to click, the pop-up's window passes the pointer on to what lies under it, as a tooltip's does.
    private void LetPointerThrough()
    {
        if (_popup is not { IsOpen: true } || PresentationSource.FromVisual(Frame) is not HwndSource source) return;
        nint style = GetWindowLongPtr(source.Handle, ExStyle), wanted = _links.Count == 0 ? style | Transparent : style & ~Transparent;
        if (wanted != style) SetWindowLongPtr(source.Handle, ExStyle, wanted);
    }

    private const int ExStyle = -20;
    private const nint Transparent = 0x20; // WS_EX_TRANSPARENT
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
