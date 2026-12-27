using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// Puts the children of a panel in order. A child is dragged by its handle, or by itself; it follows the pointer, the others make
// room as it passes, and it settles in the place it is let go at. The keyboard moves it too. The children may have any sizes, one
// under another or, with wraps, in lines that wrap. During a drag only transforms change, so the mouse stays captured; the panel's
// children take the new order as the child is let go.
internal sealed class SettingsSorting
{
    private const double Threshold = 4, ScrollEdge = 36;
    private readonly Panel _list;
    private readonly bool _wraps;
    // Runs after the order changed: true. After a press or a drag that changed nothing: false.
    private readonly Action<bool> _ended;
    private readonly Dictionary<FrameworkElement, long> _motions = [];
    private long _motion;
    private Drag? _drag { get; set { field = value; if (value is not null) s_dragging = this; else if (s_dragging == this) s_dragging = null; } }
    // One item is dragged at a time, as there is one pointer. A press counts, before anything moves.
    private static SettingsSorting? s_dragging;
    public static bool Underway => s_dragging is not null;
    public static event Action? Ended;
    private readonly DispatcherTimer _follow;

    private sealed class Drag(FrameworkElement item, FrameworkElement handle, Point start, Vector grab)
    {
        public FrameworkElement Item { get; } = item;
        public FrameworkElement Handle { get; } = handle;
        // Where it was pressed, and where in the item that is. A press alone moves nothing.
        public Point Start { get; } = start;
        public Vector Grab { get; } = grab;
        public bool Moving { get; set; }
        public FrameworkElement[] Items { get; set; } = [];
        public Point[] Home { get; set; } = [];
        public int From { get; set; }
        public int Target { get; set; }
    }

    public SettingsSorting(Panel list, bool wraps, Action<bool> ended)
    {
        _list = list; _wraps = wraps; _ended = ended;
        _follow = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        _follow.Tick += (_, _) => { ScrollNearEdge(); Follow(Mouse.GetPosition(_list)); };
        list.Unloaded += (_, _) => End(false, animate: false);
    }

    public bool Dragging => _drag is not null;
    // How far an item can be dragged past the edges of the panel.
    public double Overhang { get; init; } = 8;
    // An item that always stands first and cannot be moved.
    private FrameworkElement? _lead;
    // Said when an item is lifted (true) and once it has settled (false), which another move of the list brings forward.
    public Action<FrameworkElement, bool>? Lifted { get; init; }

    // keys: the element whose keys move the item: the arrow keys on an item that holds nothing else, Alt with Up or Down (alt) in
    // one with controls of its own.
    public void Attach(FrameworkElement item, FrameworkElement handle, FrameworkElement keys, bool alt)
    {
        item.RenderTransform = new TranslateTransform();
        handle.MouseLeftButtonDown += (_, e) =>
        {
            handle.Focus(); // Commits what is being edited before the drag begins.
            Press(item, handle, e.GetPosition(_list));
            if (handle.CaptureMouse()) e.Handled = true; else _drag = null;
        };
        handle.MouseMove += (_, e) => { if (_drag?.Handle == handle && handle.IsMouseCaptured) Follow(e.GetPosition(_list)); };
        handle.MouseLeftButtonUp += (_, e) => { if (_drag?.Handle != handle) return; End(true); e.Handled = true; };
        handle.LostMouseCapture += (_, _) => { if (_drag?.Handle == handle) End(false); };
        keys.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _drag is not null) { End(false); e.Handled = true; return; }
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (_drag is not null || Keyboard.Modifiers != (alt ? ModifierKeys.Alt : ModifierKeys.None)) return;
            int step = key switch { Key.Up => -1, Key.Down => 1, Key.Left when !alt => -1, Key.Right when !alt => 1, _ => 0 };
            if (step == 0) return;
            Step(item, step); e.Handled = true;
        };
    }

    // Gives the children this order after lead, those already there gliding to their new places.
    public void Arrange(IReadOnlyList<FrameworkElement> order, FrameworkElement? lead)
    {
        if (lead == _lead) { Arrange(order); return; }
        End(false, animate: false);
        Rearrange(order, () => { if (_lead is not null) _list.Children.Remove(_lead); if (lead is not null) _list.Children.Insert(0, lead); _lead = lead; });
    }
    public void Arrange(IReadOnlyList<FrameworkElement> order)
    {
        End(false, animate: false);
        // Items added after the others move nothing.
        if (order.Take(Items().Length).SequenceEqual(Items())) { Place(order); return; }
        Rearrange(order, null);
    }
    private void Rearrange(IReadOnlyList<FrameworkElement> order, Action? first)
    {
        Settled();
        var before = new Dictionary<FrameworkElement, Point>();
        bool visible = _list.IsLoaded && _list.IsVisible && _list.ActualWidth > 0;
        if (visible) { var items = Items(); var places = Places(items); for (int i = 0; i < items.Length; i++) before[items[i]] = places[i] + Offset(items[i]); }
        first?.Invoke(); Place(order);
        if (!visible) return;
        _list.UpdateLayout();
        Glide(order, before);
    }

    internal void Step(FrameworkElement item, int step)
    {
        var order = Items().ToList(); int from = order.IndexOf(item), to = from + step;
        if (from < 0) return;
        if (to < 0 || to >= order.Count) { Announce(item, to < 0 ? Loc.T("已在最前", "Already first") : Loc.T("已在最后", "Already last")); return; }
        order.RemoveAt(from); order.Insert(to, item);
        Arrange(order); _ended(true);
        Announce(item, Loc.T($"已移到第 {to + 1} 位，共 {order.Count} 项", $"Moved to position {to + 1} of {order.Count}"));
        (Keyboard.FocusedElement as FrameworkElement ?? item).BringIntoView();
    }
    private static void Announce(FrameworkElement item, string text)
    {
        var from = Keyboard.FocusedElement as UIElement ?? item;
        (UIElementAutomationPeer.FromElement(from) ?? UIElementAutomationPeer.CreatePeerForElement(from))?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, text, "BrimDeck.Reorder");
    }

    // ---- Dragging, with the pointer where it is in the panel ----
    internal void Press(FrameworkElement item, FrameworkElement handle, Point pointer)
    {
        End(false, animate: false);
        var items = Items(); int at = Array.IndexOf(items, item);
        if (at >= 0) _drag = new Drag(item, handle, pointer, pointer - (Places(items)[at] + Offset(item)));
    }
    internal void Follow(Point pointer)
    {
        if (_drag is not { } drag) return;
        if (!drag.Moving)
        {
            var moved = pointer - drag.Start;
            if (Math.Abs(_wraps ? moved.X : 0) < Threshold && Math.Abs(moved.Y) < Threshold) return;
            drag.Moving = true; drag.Items = Items(); drag.Home = Places(drag.Items); drag.From = drag.Target = Array.IndexOf(drag.Items, drag.Item);
            if (drag.From < 0) { End(false, animate: false); return; }
            Settled(); Panel.SetZIndex(drag.Item, 2); Lifted?.Invoke(drag.Item, true); _follow.Start();
        }
        var at = pointer - drag.Grab;
        at = new Point(_wraps ? Math.Clamp(at.X, -Overhang, Math.Max(-Overhang, _list.ActualWidth - drag.Item.ActualWidth + Overhang)) : 0,
            Math.Clamp(at.Y, -Overhang, Math.Max(-Overhang, _list.ActualHeight - drag.Item.ActualHeight + Overhang)));
        Put(drag.Item, at - drag.Home[drag.From]);
        // The place whose spot is nearest to where the item is now, one on the same line before one on another.
        int target = drag.Target; double nearest = double.MaxValue;
        for (int to = 0; to < drag.Items.Length; to++)
        {
            var away = Places(Moved(drag.Items, drag.From, to))[to] - at; if (_wraps) away.Y *= 6;
            if (away.LengthSquared < nearest - .01) { nearest = away.LengthSquared; target = to; }
        }
        if (target == drag.Target) return;
        drag.Target = target;
        var order = Moved(drag.Items, drag.From, target); var places = Places(order);
        for (int i = 0; i < order.Length; i++)
            if (order[i] != drag.Item) Move(order[i], places[i] - drag.Home[Array.IndexOf(drag.Items, order[i])]);
    }

    public void End(bool commit, bool animate = true)
    {
        if (_drag is not { } drag) return;
        _drag = null; _follow.Stop(); Ended?.Invoke();
        if (drag.Handle.IsMouseCaptured) drag.Handle.ReleaseMouseCapture();
        if (!drag.Moving) { _ended(false); return; }
        bool changed = commit && drag.Target != drag.From;
        var before = new Dictionary<FrameworkElement, Point>();
        for (int i = 0; i < drag.Items.Length; i++) before[drag.Items[i]] = drag.Home[i] + Offset(drag.Items[i]);
        var order = changed ? Moved(drag.Items, drag.From, drag.Target) : drag.Items;
        if (changed) Place(order);
        Glide(order, before, drag.Item, animate);
        _ended(changed);
    }

    // A pointer held near the edge of the scrolled area brings more of it into view.
    private void ScrollNearEdge()
    {
        DependencyObject? at = _list; while (at is not null and not ScrollViewer) at = VisualTreeHelper.GetParent(at);
        if (at is not ScrollViewer scroll || scroll.ScrollableHeight <= 0) return;
        double y = Mouse.GetPosition(scroll).Y, past = y < ScrollEdge ? y - ScrollEdge : y > scroll.ViewportHeight - ScrollEdge ? y - scroll.ViewportHeight + ScrollEdge : 0;
        if (past != 0) { scroll.ScrollToVerticalOffset(scroll.VerticalOffset + Math.Clamp(past / 3, -12, 12)); scroll.UpdateLayout(); }
    }

    // ---- The order to save ----
    // The whole list as it is saved, once its rows (each tagged with its item's key) were put in another order. Only the items that have
    // a row change places, among themselves: one without a row, not made yet or not shown, stays in the list and where it is.
    public static List<T> Reorder<T, TKey>(IReadOnlyList<T> whole, Func<T, TKey> key, Panel rows) where TKey : notnull
        => Reorder(whole, key, [.. rows.Children.OfType<FrameworkElement>().Select(row => row.Tag).OfType<TKey>()]);
    public static List<T> Reorder<T, TKey>(IReadOnlyList<T> whole, Func<T, TKey> key, IReadOnlyList<TKey> order) where TKey : notnull
    {
        var items = whole.DistinctBy(key).ToDictionary(key); var shown = order.Where(items.ContainsKey).Distinct().ToList();
        var next = new Queue<TKey>(shown); var moving = shown.ToHashSet();
        return [.. whole.Select(item => moving.Remove(key(item)) ? items[next.Dequeue()] : item)];
    }

    // ---- Where the items are ----
    private FrameworkElement[] Items() => [.. _list.Children.OfType<FrameworkElement>().Where(item => item != _lead)];
    private static FrameworkElement[] Moved(FrameworkElement[] items, int from, int to)
    { var list = items.ToList(); var item = list[from]; list.RemoveAt(from); list.Insert(to, item); return [.. list]; }
    private Point[] Places(IReadOnlyList<FrameworkElement> order)
    {
        var all = _lead is null ? order : [_lead, .. order];
        return Places([.. all.Select(item => item.DesiredSize)], _wraps ? _list.ActualWidth : null)[(all.Count - order.Count)..];
    }
    // Where items of these sizes stand, as a StackPanel and a WrapPanel (wrap: its width) lay them out.
    internal static Point[] Places(IReadOnlyList<Size> sizes, double? wrap)
    {
        var places = new Point[sizes.Count]; double x = 0, y = 0, line = 0;
        for (int i = 0; i < sizes.Count; i++)
        {
            var size = sizes[i];
            if (wrap is not { } width) { places[i] = new(0, y); y += size.Height; continue; }
            if (x > 0 && x + size.Width > width + .01) { x = 0; y += line; line = 0; }
            places[i] = new(x, y); x += size.Width; line = Math.Max(line, size.Height);
        }
        return places;
    }
    // Only the children out of place are taken out and put back; the keyboard focus in one of them returns to it.
    private void Place(IReadOnlyList<FrameworkElement> order)
    {
        var focused = Keyboard.FocusedElement as UIElement; bool inside = focused is not null && _list.IsAncestorOf(focused);
        int start = _lead is null ? 0 : 1;
        for (int i = _list.Children.Count - 1; i >= start; i--) if (!order.Contains(_list.Children[i])) _list.Children.RemoveAt(i);
        for (int i = 0; i < order.Count; i++)
        {
            int at = start + i;
            if (at < _list.Children.Count && _list.Children[at] == order[i]) continue;
            _list.Children.Remove(order[i]); _list.Children.Insert(at, order[i]);
        }
        if (inside && !focused!.IsKeyboardFocused && _list.IsAncestorOf(focused)) focused.Focus();
    }

    // ---- Motion ----
    private static Vector Offset(FrameworkElement item) => item.RenderTransform is TranslateTransform at ? new(at.X, at.Y) : default;
    private void Glide(IReadOnlyList<FrameworkElement> order, Dictionary<FrameworkElement, Point> before, FrameworkElement? dropped = null, bool animate = true)
    {
        Settled(); _dropped = dropped; var places = Places(order);
        for (int i = 0; i < order.Count; i++)
        {
            var item = order[i]; if (!before.TryGetValue(item, out var from)) continue;
            Put(item, from - places[i]);
            Move(item, default, item != dropped ? null : Settled, animate);
        }
    }
    // The item let go of, until it is in its place.
    private FrameworkElement? _dropped;
    private void Settled() { if (_dropped is not { } item) return; _dropped = null; Panel.SetZIndex(item, 0); Lifted?.Invoke(item, false); }
    private void Put(FrameworkElement item, Vector offset)
    {
        _motions[item] = ++_motion;
        if (item.RenderTransform is not TranslateTransform at) return;
        at.BeginAnimation(TranslateTransform.XProperty, null); at.BeginAnimation(TranslateTransform.YProperty, null);
        at.X = offset.X; at.Y = offset.Y;
    }
    private void Move(FrameworkElement item, Vector to, Action? done = null, bool animate = true)
    {
        var from = Offset(item);
        // A new animation starts on the next frame; the base value stays the present place, so that frame does not show the target.
        Put(item, from);
        if (!animate || !Soft.Enabled || (from - to).Length < .1 || item.RenderTransform is not TranslateTransform at) { Put(item, to); done?.Invoke(); return; }
        long motion = _motions[item];
        DoubleAnimation Along(double start, double end) => new(start, end, TimeSpan.FromMilliseconds(Soft.Choose)) { EasingFunction = Soft.Out };
        var last = Along(from.Y, to.Y);
        last.Completed += (_, _) => { if (_motions.GetValueOrDefault(item) != motion) return; Put(item, to); done?.Invoke(); };
        at.BeginAnimation(TranslateTransform.XProperty, Along(from.X, to.X)); at.BeginAnimation(TranslateTransform.YProperty, last);
    }
}

// An item dragged by itself, holding nothing else: a Border that reads as one of a list.
internal class SortItem : Border
{
    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.ListItem, () => AutomationProperties.GetName(this));
}
