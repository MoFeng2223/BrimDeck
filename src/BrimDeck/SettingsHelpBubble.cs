using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace BrimDeck;

// The description of an info mark (ⓘ) in the settings: one pop-up for the whole window, which shows the words of the mark the pointer
// or the keyboard is on. It looks as the settings' tooltips do and lies where a tooltip of the mark would. A tooltip takes no click,
// and the words can hold names of settings that lead to them (LinkedText), so this is a pop-up of its own.
//
// Words without a name in them behave as the tooltip did: the pop-up lets the pointer through to what lies under it and goes as the
// pointer leaves the mark. With a name the pop-up takes the pointer: it stays while the pointer is on the mark, on the pop-up or on
// the way from one to the other, and goes once it is on none of them. With the keyboard it shows while the mark or one of its names
// has the focus; Tab goes from the mark through the names and on to what follows the mark, Enter opens a name, Esc closes the
// pop-up. A pop-up does not follow its window, and it lies over every other one, so it closes as the window moves, changes its size
// or is left for another, as the page scrolls the mark out of view, and at a press anywhere else in the window.
internal sealed class HelpBubble
{
    public const double MaxWidth = 320;

    private readonly Func<SettingsPalette> _palette;
    private readonly Action<TextBlock, LinkedText> _write;
    // Null for a check, which lays the frame out in a window of its own that is never shown: a pop-up's window comes onto the screen.
    private readonly Popup? _popup;
    private readonly List<Hyperlink> _links = [];
    private readonly ScrollChangedEventHandler _scrolled;
    private FrameworkElement? _mark;
    private Window? _host;
    private LinkedText? _shown;
    // The pointer opened it or has been on it: it goes when the pointer is on neither the mark nor the pop-up.
    private bool _pointer;
    // The focus goes back to the mark without showing its words again (Esc on a name).
    private bool _quiet;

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
        // The arrow is its own pointer: one asked of a pop-up goes on to what it was opened from, and the mark has the question mark.
        Frame = new Border { Child = Words, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(2), SnapsToDevicePixels = true, Cursor = Cursors.Arrow };
        TextElement.SetFontSize(Frame, 11.5);
        if (window)
        {
            _popup = new Popup { Child = Frame, AllowsTransparency = true, StaysOpen = true, PopupAnimation = PopupAnimation.None, Placement = PlacementMode.Bottom, HorizontalOffset = -4, VerticalOffset = 4 };
            _popup.Opened += (_, _) => LetPointerThrough();
        }
        Frame.MouseEnter += (_, _) => _pointer = true;
        Frame.MouseLeave += (_, _) => PointerMoved();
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
        // What happens in a pop-up reaches what it was opened from as well: the keys and the focus of a name pass through the mark
        // on their way, and are the name's to answer.
        mark.GotKeyboardFocus += (_, e) => { if (ReferenceEquals(e.OriginalSource, mark) && !_quiet) Show(false); };
        mark.LostKeyboardFocus += (_, e) => { if (ReferenceEquals(e.OriginalSource, mark) && ReferenceEquals(_mark, mark)) FocusMoved(e.NewFocus); };
        mark.PreviewKeyDown += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, mark)) return;
            bool shown = ReferenceEquals(_mark, mark);
            if (e.Key == Key.Escape) { if (shown) Close(); e.Handled = true; }
            else if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None && shown && _links.Count > 0) e.Handled = _links[0].Focus();
        };
        mark.Unloaded += (_, _) => { if (ReferenceEquals(_mark, mark)) Close(); };
        mark.IsVisibleChanged += (_, _) => { if (ReferenceEquals(_mark, mark) && !mark.IsVisible) Close(); };
    }

    public bool ShownFor(FrameworkElement mark) => ReferenceEquals(_mark, mark);

    public void Show(FrameworkElement mark, LinkedText words, FontFamily? font, bool pointer)
    {
        if (!mark.IsVisible || PresentationSource.FromVisual(mark) is null) return;
        if (ShownFor(mark))
        {
            _pointer |= pointer;
            if (!Same(words, _shown)) { Fill(words, font ?? mark.TryFindResource("FontPanel") as FontFamily); LetPointerThrough(); }
            return;
        }
        Close();
        _mark = mark; _pointer = pointer;
        Fill(words, font ?? mark.TryFindResource("FontPanel") as FontFamily);
        if (Window.GetWindow(mark) is { } host)
        {
            _host = host;
            host.LocationChanged += HostChanged; host.SizeChanged += HostResized; host.StateChanged += HostChanged; host.Deactivated += HostChanged; host.Closed += HostChanged;
            host.PreviewMouseMove += HostPointer; host.MouseLeave += HostPointer; host.PreviewMouseDown += HostPressed; host.AddHandler(ScrollViewer.ScrollChangedEvent, _scrolled, true);
        }
        if (_popup is not null) { _popup.PlacementTarget = mark; _popup.IsOpen = true; }
    }

    public void Close()
    {
        if (_host is { } host)
        {
            host.LocationChanged -= HostChanged; host.SizeChanged -= HostResized; host.StateChanged -= HostChanged; host.Deactivated -= HostChanged; host.Closed -= HostChanged;
            host.PreviewMouseMove -= HostPointer; host.MouseLeave -= HostPointer; host.PreviewMouseDown -= HostPressed; host.RemoveHandler(ScrollViewer.ScrollChangedEvent, _scrolled);
            _host = null;
        }
        // The focus on one of the names goes back to the mark, without showing the words again: left in a pop-up that is gone, it
        // would be nowhere in the window.
        var mark = _mark; bool within = _links.Any(link => link.IsKeyboardFocused);
        _mark = null; _pointer = false; _shown = null;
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
            // After the link's own click, which has gone to the setting.
            link.Click += (_, _) => { var host = _host; Close(); if (host is { IsActive: false, IsVisible: true }) host.Activate(); };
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
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        else if (e.Key == Key.Tab && (Keyboard.Modifiers & ~ModifierKeys.Shift) == ModifierKeys.None)
        {
            e.Handled = true;
            if (Keyboard.Modifiers == ModifierKeys.Shift) { if (at > 0) _links[at - 1].Focus(); else mark.Focus(); }
            else if (at + 1 < _links.Count) _links[at + 1].Focus();
            else if (!mark.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next))) mark.Focus();
        }
    }

    // The focus left the mark or one of the names: the pop-up stays for another of them, or for the pointer.
    private void FocusMoved(IInputElement? to)
    {
        if (_mark is null || ReferenceEquals(to, _mark) || to is Hyperlink link && _links.Contains(link)) return;
        if (!PointerHolds()) Close();
    }

    private void PointerMoved()
    {
        if (_mark is { } mark && !mark.IsKeyboardFocused && !_links.Any(link => link.IsKeyboardFocused) && !PointerHolds()) Close();
    }

    private bool PointerHolds()
    {
        if (!_pointer || _mark is not { } mark) return false;
        if (_links.Count == 0) return mark.IsMouseOver;
        return OnScreen(mark) is { } from && OnScreen(Frame) is { } to && GetCursorPos(out var at) && Within(from, to, new Point(at.X, at.Y));
    }

    private void HostPointer(object sender, MouseEventArgs e) { if (_pointer && _links.Count > 0) PointerMoved(); }
    // A press anywhere else in the window: what happens in the pop-up passes through the mark and the window too.
    private void HostPressed(object sender, MouseButtonEventArgs e)
    {
        for (var node = e.OriginalSource as DependencyObject; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (ReferenceEquals(node, Frame) || ReferenceEquals(node, _mark)) return;
        Close();
    }
    private void HostChanged(object? sender, EventArgs e) => Close();
    private void HostResized(object sender, SizeChangedEventArgs e) => Close();

    // The page moved under the pop-up. It follows a mark that has the focus (the page scrolls to the one Tab came to) or still lies
    // under the pointer, and goes with any other, and with one that left the view.
    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (_mark is not { } mark || e.VerticalChange == 0 && e.HorizontalChange == 0 || e.OriginalSource is not ScrollViewer scroll || !scroll.IsAncestorOf(mark)) return;
        bool held = mark.IsKeyboardFocused || _links.Any(link => link.IsKeyboardFocused)
            || _pointer && OnScreen(mark) is { } box && GetCursorPos(out var at) && box.Contains(new Point(at.X, at.Y));
        if (!held || !InView(mark)) { Close(); return; }
        // A pop-up is placed again when its offset changes.
        if (_popup is not null) { double x = _popup.HorizontalOffset; _popup.HorizontalOffset = x + 1; _popup.HorizontalOffset = x; }
    }

    private static bool InView(FrameworkElement mark)
    {
        for (var node = VisualTreeHelper.GetParent(mark); node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollContentPresenter view && !mark.TransformToAncestor(view).TransformBounds(new Rect(mark.RenderSize)).IntersectsWith(new Rect(view.RenderSize))) return false;
        return true;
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
