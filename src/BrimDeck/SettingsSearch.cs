using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The search field on the title bar. It finds pages, sections, pages below them and single rows by their names, their choices,
// their explanations and the words listed with them (earlier names among them), and leads to what is chosen. What a page lists that is
// no row is found as well, there or not: an application not added, a mailbox not connected. A result has its switch or the button that
// adds it beside it, so nothing has to be looked for a second time.
public sealed partial class SettingsWindow
{
    internal enum FoundKind { Thing, Below, Page, Section, Row }
    // Something the search can lead to. Place: where on its page it stands. State: how it is now, or what keeps it from being used.
    internal sealed record Findable(string Title, SettingsPage Page, FoundKind Kind, string Place, Action Go)
    {
        public IReadOnlyList<string> Words { get; init; } = [];
        public Func<string>? Help { get; init; }
        public Func<string?>? State { get; init; }
        // 24 DIP; without one, the page's own icon.
        public Func<FrameworkElement?>? Icon { get; init; }
        public FoundSwitch? Switch { get; init; }
        public (string Text, Action Do)? Button { get; init; }
        // What it is known by where others may have its name.
        public string? Id { get; init; }
        // Among results found equally well, those with more of it stand first.
        public int More { get; init; }
    }
    // On: null while it is not known or cannot be changed, which leaves the switch out.
    internal sealed record FoundSwitch(string Name, Func<bool?> On, Action<bool> Set, Func<bool>? Usable = null);
    // Related: found only by a word listed with it, and shown after what has a fitting name. Number: which of several of one name in one place.
    internal sealed record SearchHit(Findable Thing, SearchWords.Match Match, bool Related = false, int Number = 0)
    {
        public string Title => Thing.Title;
        public Action Go => Thing.Go;
        public double Rank => Match.Score + Thing.More;
        // Two lists whose results agree in this look the same but for their switches and states.
        public object Shape => (Same, Thing.Title, Related, Number, Thing.Switch is null, Thing.Button?.Text);
        // What it is, however the list is ordered.
        public object Same => (Thing.Page, Thing.Kind, Thing.Place, Thing.Id ?? Thing.Title);
    }
    // What the pages list that is no row, by the page's own description of it.
    private readonly List<Func<IEnumerable<Findable>>> _alsoFound = [];
    private TextBox _searchBox = null!;

    private Grid BuildSearch()
    {
        // The list kept from before was made in the colours, the fonts and the language of before.
        ForgetHits();
        var field = SearchField(Loc.T("搜索设置", "Search settings"), out _searchBox); field.Height = 32; _searchBox.Height = 32;
        AutomationProperties.SetAutomationId(_searchBox, "settings-search");
        var box = _searchBox;
        box.TextChanged += (_, _) => ShowHits();
        box.GotKeyboardFocus += (_, _) => { ReadUnreadAgents(); ReadSignedIn(); if (_hits is null) ShowHits(); if (_hits is null) ListAhead(); };
        box.LostKeyboardFocus += (_, _) => LeftSearch();
        box.PreviewKeyDown += (_, e) => SearchKey(e);
        return field;
    }
    private void FocusSearch() { _searchBox.Focus(); _searchBox.SelectAll(); }
    // The first search of a window describes the pages of everything the user added (DescribeMade) and asks every page what it has
    // to find for the first time, which together takes many times as long as a search after it. Both are done as the field gets the
    // keyboard, before the first letter: a little at a time, so that a letter typed meanwhile is not kept waiting, and no further
    // once there is a search, which does what is left itself, once the pages are described again (DescribePages, which leaves what
    // was being listed behind), or in a window closed meanwhile. described: the pages done here, which may have no rows to know them
    // by. What is listed at the end is not kept: a search lists it as it is then.
    private void ListAhead()
    {
        int asked = ++_listingAhead; var pages = _pages; var described = new HashSet<(SettingsPage, string)>(); IEnumerator<Findable>? listed = null;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, Some);
        void Some()
        {
            if (asked != _listingAhead || pages != _pages || _hits is not null || PresentationSource.FromVisual(_searchBox) is null) { listed?.Dispose(); return; }
            long began = Stopwatch.GetTimestamp(); bool Spent() => Stopwatch.GetElapsedTime(began).TotalMilliseconds >= 6;
            using var fonts = OwnFonts();
            if (listed is null)
            {
                foreach (var page in _pages.Values.Where(page => page.SubsOpen))
                {
                    if (page.MakeSub is not { } make || page.MadeSubs is not { } list) continue;
                    var known = _rows.Values.Where(row => row.Page == page.Id && row.Sub is not null).Select(row => row.Sub!).ToHashSet(StringComparer.Ordinal);
                    foreach (var (id, _) in list().ToList())
                    {
                        if (known.Contains(id) || _sub?.Id == id && _at.Page == page.Id || !described.Add((page.Id, id))) continue;
                        if (make(id) is { } sub) Index(page, sub);
                        if (Spent()) { Dispatcher.BeginInvoke(DispatcherPriority.Background, Some); return; }
                    }
                }
                listed = Findables().GetEnumerator();
            }
            while (listed.MoveNext()) if (Spent()) { Dispatcher.BeginInvoke(DispatcherPriority.Background, Some); return; }
            listed.Dispose();
        }
    }
    private int _listingAhead;
    private void LeftSearch() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (!_searchBox.IsKeyboardFocusWithin && _hits?.IsKeyboardFocusWithin != true) CloseHits(); });

    // The arrows choose a result and Enter opens it; Tab goes to the switch or the button of the one chosen, and Shift+Tab back.
    private void SearchKey(KeyEventArgs e)
    {
        bool typing = _searchBox.IsKeyboardFocused; var modifiers = Keyboard.Modifiers;
        if (e.Key == Key.Escape && _searchBox.Text.Length > 0) { _searchBox.Clear(); _searchBox.Focus(); }
        else if (e.Key is Key.Down or Key.Up && _found.Count > 0) { _searchBox.Focus(); PickHit((_hit + (e.Key == Key.Down ? 1 : -1) + _found.Count) % _found.Count, show: true); }
        else if (e.Key == Key.Enter && typing && _hit >= 0 && _hit < _lines.Count) _lines[_hit].Open.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        else if (e.Key == Key.Tab && typing && modifiers == ModifierKeys.None && _hit >= 0 && _hit < _lines.Count && _lines[_hit].Act is { IsVisible: true, IsEnabled: true } act) { act.Focusable = true; act.Focus(); }
        else if (e.Key == Key.Tab && !typing) _searchBox.Focus();
        else return;
        e.Handled = true;
    }

    // ---- The list ----
    // One line of the list. It stays for whatever is found next in its place, and only what differs is written again: a letter typed
    // or deleted costs the changed words, not a list made anew. Whole: the line with the heading over it. Act: the switch or the button
    // of what it shows, which takes the keyboard only from Tab: a press on it leaves the field its own. Show: what it stands for from
    // now on, under which heading; anew: nothing it showed before counts. Fill: how that is now. Hide: it stands for nothing, out of
    // sight, until it is shown again. Quiet: nothing in it is called by what it shows, as in a closed list.
    private sealed class HitLine(FrameworkElement whole, Button open)
    {
        public FrameworkElement Whole => whole;
        public Button Open => open;
        public Control? Act { get; set; }
        public Action<SearchHit, string?, bool> Show { get; set; } = null!;
        public Action<SearchHit> Fill { get; set; } = null!;
        public Action Hide { get; set; } = null!;
        public Action Quiet { get; set; } = null!;
    }
    // HitsAtOnce: the lines filled as the words change, the rest following, and those that stay with a closed list. HitsKept: the
    // lines an open list keeps although the results need fewer.
    private const int HitsAtOnce = 12, HitsKept = 4 * HitsAtOnce;
    // _hits: the list while it is open. _hitFrame: the same list, kept hidden in the window while it is closed, so that the field
    // shows it again at once when it gets the keyboard back with words in it. It goes with the window, and when the window is built
    // again.
    private Border? _hits, _hitShade, _hitFrame;
    private StackPanel _hitList = null!;
    // What is said over the results: that nothing was found, or for which other word they are.
    private readonly List<UIElement> _hitNotes = [];
    private List<SearchHit> _found = [];
    // _made: every line there is, in their order in the list. _lines: the first of them, which show the results; the others are hidden.
    private readonly List<HitLine> _made = [], _lines = [];
    private int _hit, _showing;
    private bool _hitsAnew;
    private string _searched = "";
    // Where the pointer was as the list came up: under one at rest nothing is chosen.
    private Point _restingAt;

    private void PickHit(int index, bool show = false)
    {
        MakeHits(index + 1);
        for (int i = 0; i < _lines.Count; i++) _lines[i].Open.Tag = i == index ? "Picked" : null;
        _hit = index;
        if (index < 0 || index >= _lines.Count) { AutomationProperties.SetItemStatus(_searchBox, ""); return; }
        if (show) { if (index == 0) ((ScrollViewer)_hits!.Child).ScrollToTop(); else _lines[index].Open.BringIntoView(); }
        TellHit();
    }
    // Screen readers hear the result chosen while the keyboard stays in the field.
    private void TellHit() { if (_hit >= 0 && _hit < _lines.Count) AutomationProperties.SetItemStatus(_searchBox, AutomationProperties.GetName(_lines[_hit].Open)); }
    // The list stays in the window, hidden: shown again, it has nothing to lay out but what changed, where one taken out and put
    // back is laid out as a new one is. A long one gives up its lines but the first few, a few at a time: taking them all out at
    // once takes as long as making them did. Not if it is shown again meanwhile. What is hidden can still be found by a program
    // that reads the window, so the lines kept are not called by their results, and nothing in a closed list acts (MakeLine).
    private void CloseHits()
    {
        if (_hits is not { } hits) return;
        hits.Visibility = _hitShade!.Visibility = Visibility.Collapsed;
        _hits = null; _found = []; _lines.Clear(); int showing = ++_showing; AutomationProperties.SetItemStatus(_searchBox, "");
        for (int i = 0; i < Math.Min(_made.Count, HitsAtOnce); i++) _made[i].Quiet();
        if (_made.Count > HitsAtOnce) Dispatcher.BeginInvoke(DispatcherPriority.Background, Shorten);
        void Shorten()
        {
            if (showing != _showing || _hitFrame != hits) return;
            long began = Stopwatch.GetTimestamp();
            while (_made.Count > HitsAtOnce)
            {
                DropLines(Math.Max(HitsAtOnce, _made.Count - 8));
                if (Stopwatch.GetElapsedTime(began).TotalMilliseconds >= 6) { Dispatcher.BeginInvoke(DispatcherPriority.Background, Shorten); return; }
            }
        }
    }
    private void ForgetHits()
    {
        CloseHits();
        if (_hitFrame?.Parent is Panel layer) { layer.Children.Remove(_hitFrame); layer.Children.Remove(_hitShade); }
        _hitFrame = _hitShade = null; _hitList = null!; _hitNotes.Clear(); _made.Clear();
    }
    // The last lines go until so many are left; the notes stand before the lines.
    private void DropLines(int left)
    {
        if (_made.Count <= left) return;
        _hitList.Children.RemoveRange(_hitNotes.Count + left, _made.Count - left); _made.RemoveRange(left, _made.Count - left);
    }

    private void ShowHits(int pick = 0, double top = 0)
    {
        string text = _searchBox.Text.Trim();
        if (text.Length == 0) { CloseHits(); return; }
        using var fonts = OwnFonts();
        var things = Findables().ToList(); var found = Find(text, things); _searched = text; string? near = null;
        if (found.Count == 0 && SearchWords.Near(text, things.Select(one => one.Title)) is { } meant) { near = meant; found = Find(meant, things); }
        bool opened = _hits is null; var hits = _hits = _hitFrame ??= MakeHitFrame(); var scroll = (ScrollViewer)hits.Child;
        foreach (var note in _hitNotes) _hitList.Children.Remove(note);
        _hitNotes.Clear();
        if (near is not null)
        {
            _searched = near;
            var said = TextLine(Loc.T($"没有找到“{text}”，以下是“{near}”的结果", $"Nothing found for “{text}”. These are the results for “{near}”"), 12.5, TextSecondary); said.TextWrapping = TextWrapping.Wrap;
            _hitNotes.Add(new Border { Child = said, Padding = new Thickness(11, 8, 11, 9), Margin = new Thickness(0, 0, 0, 4), BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, 1) });
        }
        if (found.Count == 0) { var none = TextLine(Loc.T($"没有找到“{text}”", $"Nothing found for “{text}”"), 12.5, TextSecondary); none.HorizontalAlignment = HorizontalAlignment.Center; none.Margin = new Thickness(12, 24, 12, 24); _hitNotes.Add(none); }
        for (int i = 0; i < _hitNotes.Count; i++) _hitList.Children.Insert(i, _hitNotes[i]);
        _found = found; _restingAt = Mouse.GetPosition(this); _lines.Clear(); _hitsAnew = opened; int showing = ++_showing;
        MakeHits(Math.Max(HitsAtOnce, pick + 1));
        for (int i = _lines.Count; i < _made.Count; i++) _made[i].Hide();
        PlaceHits();
        if (opened)
        {
            // A list closed before is in the window, hidden (CloseHits). Opened while something else is open in its layer (a menu),
            // it is put in again, to be over that as the later of the two.
            var layer = _sourceLayer.Children;
            if (hits.Parent is not null && layer[^1] != hits) { layer.Remove(_hitShade); layer.Remove(hits); }
            hits.Visibility = _hitShade!.Visibility = Visibility.Visible;
            if (hits.Parent is null) { layer.Add(_hitShade); layer.Add(hits); }
        }
        PickHit(Math.Min(pick, found.Count - 1));
        if (top > 0) { hits.UpdateLayout(); scroll.ScrollToVerticalOffset(top); } else scroll.ScrollToTop();
        if (Unfinished()) Dispatcher.BeginInvoke(DispatcherPriority.Background, Rest);
        bool Unfinished() => _lines.Count < _found.Count || _made.Count > Math.Max(_found.Count, HitsKept);
        // The rest of a long list, a few at a time, so that it does not hold up the typing; then the lines a longer list left behind go.
        void Rest()
        {
            if (_hits is null || showing != _showing) return;
            long began = Stopwatch.GetTimestamp(); bool Spent() => Stopwatch.GetElapsedTime(began).TotalMilliseconds >= 6;
            using (OwnFonts()) while (_lines.Count < _found.Count) { MakeHits(_lines.Count + 1); if (Spent()) break; }
            for (int left = Math.Max(_found.Count, HitsKept); _lines.Count == _found.Count && _made.Count > left && !Spent();) DropLines(Math.Max(left, _made.Count - 8));
            if (Unfinished()) Dispatcher.BeginInvoke(DispatcherPriority.Background, Rest);
        }
    }
    private Border MakeHitFrame()
    {
        _hitList = new StackPanel();
        var scroll = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = _hitList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var hits = new Border { Child = scroll, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(5) };
        // The shadow is a plate of its own behind the list: an effect on what holds the words has them drawn in grayscale.
        var shade = _hitShade = new Border { Background = hits.Background, CornerRadius = hits.CornerRadius, IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = .22 } };
        hits.SizeChanged += (_, _) => { shade.Width = hits.ActualWidth; shade.Height = hits.ActualHeight; };
        hits.LostKeyboardFocus += (_, _) => LeftSearch();
        hits.PreviewKeyDown += (_, e) => SearchKey(e);
        return hits;
    }
    // Under the field and as wide; under a short one, in a narrow window, wider by as much on either side. The field moves with the
    // window's width, and what was found with it.
    private void PlaceHits()
    {
        if (_hits is null) return;
        var origin = _searchBox.TranslatePoint(new Point(0, _searchBox.ActualHeight + 6), _sourceLayer);
        _hits.Width = Math.Max(400, _searchBox.ActualWidth); _hits.MaxHeight = Math.Max(160, Math.Min(520, _sourceLayer.ActualHeight - origin.Y - 16));
        Canvas.SetLeft(_hits, origin.X - (_hits.Width - _searchBox.ActualWidth) / 2); Canvas.SetTop(_hits, origin.Y);
        Canvas.SetLeft(_hitShade!, Canvas.GetLeft(_hits)); Canvas.SetTop(_hitShade!, origin.Y);
    }

    // Brings the open list up to date after a change, of a switch in it or anywhere else. It is made again only where other results are due.
    private void RefreshHits()
    {
        if (_hits is not { } hits || _searchBox.Text.Trim().Length == 0) return;
        var now = Find(_searched);
        if (now.Select(hit => hit.Shape).SequenceEqual(_found.Select(hit => hit.Shape))) { _found = now; for (int i = 0; i < _lines.Count; i++) _lines[i].Fill(now[i]); TellHit(); return; }
        bool focused = hits.IsKeyboardFocusWithin; if (focused) _searchBox.Focus();
        // The one chosen stays chosen where it has moved to.
        int pick = _hit >= 0 && _hit < _found.Count ? now.FindIndex(hit => hit.Same.Equals(_found[_hit].Same)) : -1;
        ShowHits(pick >= 0 ? pick : Math.Max(0, _hit), ((ScrollViewer)hits.Child).VerticalOffset);
    }

    private void MakeHits(int count)
    {
        for (int i = _lines.Count; i < Math.Min(count, _found.Count); i++)
        {
            var hit = _found[i];
            if (i == _made.Count) { var made = MakeLine(i); _made.Add(made); _hitList.Children.Add(made.Whole); }
            var line = _made[i];
            line.Show(hit, i == 0 || GroupOf(hit) != GroupOf(_found[i - 1]) ? GroupOf(hit) : null, _hitsAnew);
            line.Open.Tag = i == _hit ? "Picked" : null; _lines.Add(line);
        }
    }
    private string GroupOf(SearchHit hit) => hit.Related ? Loc.T("相关的页面和设置", "Related pages and settings") : _pages[hit.Thing.Page].Title;

    private HitLine MakeLine(int index)
    {
        var path = TextLine("", 12, TextSecondary); path.Margin = new Thickness(0, 1, 0, 0); path.TextTrimming = TextTrimming.CharacterEllipsis;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(path);
        // The row's height is its content's: a padding above and below would be rounded to different pixels.
        var content = new DockPanel { MinHeight = 46 }; var place = new Border { Width = 26, Height = 26, Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(place, Dock.Left); content.Children.Add(place); content.Children.Add(words);
        var open = new Button { Style = (Style)FindResource("SettingsFound"), Content = content, Focusable = false };
        // The button is the whole row, its switch over it, so a press beside the switch, or on one that cannot be used, opens the result.
        var row = new Grid { MinHeight = 48 }; row.Children.Add(open);
        var whole = new StackPanel(); whole.Children.Add(row);
        var line = new HitLine(whole, open);
        SearchHit? now = null; bool filling = false;
        // What stands in the line now, to tell what a new result changes of it. The switch and the button are made when first needed
        // and as wide as they were measured then: hidden, they measure nothing.
        Border? head = null; TextBlock? heading = null; CheckBox? toggle = null; Button? button = null; double toggleWidth = 0, buttonWidth = 0;
        string? named = null, pressed = null; IReadOnlyList<(int Start, int Length)> marked = []; object? pictured = null, stood = null;
        // Nothing in a closed list acts: it is hidden, not gone.
        void Lead(Action? go) { if (go is null || _hits is null) return; CloseHits(); RootVisual.Focus(); go(); }
        open.Click += (_, _) => Lead(now?.Thing.Go);
        row.MouseMove += (_, e) => { if (e.GetPosition(this) != _restingAt && _hit != index) { _restingAt = default; PickHit(index); } };
        void Turn(object sender, RoutedEventArgs e) { if (filling || _hits is null || now?.Thing.Switch is not { } turned) return; turned.Set(toggle!.IsChecked == true); RefreshHits(); }
        double Added(Control act)
        {
            act.Focusable = false; act.HorizontalAlignment = HorizontalAlignment.Right; act.VerticalAlignment = VerticalAlignment.Center; act.Margin = new Thickness(0, 0, 11, 0);
            act.LostKeyboardFocus += (_, _) => act.Focusable = false;
            act.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); row.Children.Add(act);
            return act.DesiredSize.Width;
        }
        void Show(SearchHit hit, string? group, bool anew)
        {
            var thing = hit.Thing; string name = thing.Title;
            // The switch of another thing is where that one's is, at once; only a change of the same one slides. A press held on
            // the line, its switch or its button was on what stood there: let go over another thing, it does nothing.
            bool same = !anew && hit.Same.Equals(stood); stood = hit.Same;
            if (!same && Mouse.Captured is { } held && (held == open || held == toggle || held == button)) Mouse.Capture(null);
            if (group is not null && head is null)
            {
                bool first = index == 0; heading = TextLine(group, 12, TextSecondary);
                head = new Border { Child = heading, Padding = new Thickness(11, first ? 5 : 9, 11, 3), Margin = new Thickness(0, first ? 0 : 5, 0, 0), BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
                whole.Children.Insert(0, head);
            }
            if (head is not null) { head.Visibility = group is null ? Visibility.Collapsed : Visibility.Visible; if (group is not null) heading!.Text = group; }
            var marks = new SearchWords(_searched).Marks(name);
            if (name != named || !marks.SequenceEqual(marked))
            {
                // Written into a line of its own: one written before keeps something of what stood in it.
                var title = TextLine("", 14); title.TextTrimming = TextTrimming.CharacterEllipsis; int at = 0;
                foreach (var (start, length) in marks)
                {
                    title.Inlines.Add(name[at..start]); title.Inlines.Add(new Run(name.Substring(start, length)) { Foreground = UI.Brush(_palette.Link) }); at = start + length;
                }
                title.Inlines.Add(name[at..]);
                if (named is not null) words.Children.RemoveAt(0);
                words.Children.Insert(0, title); named = name; marked = marks;
            }
            // A page's own picture stays while the line stands for something of that page. A picture of the thing itself is made
            // for every search, as it may be another by now (a source of notices that sent a new icon).
            object? picture = thing.Icon is null ? thing.Page : null;
            if (anew || picture is null || !picture.Equals(pictured))
            {
                var icon = thing.Icon?.Invoke() ?? PageIcon(thing.Page); icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
                place.Child = icon; pictured = picture;
            }
            Control? act = null;
            if (thing.Switch is { } turned)
            {
                if (toggle is null)
                {
                    toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0) };
                    toggle.Checked += Turn; toggle.Unchecked += Turn; toggleWidth = Added(toggle);
                }
                AutomationProperties.SetName(act = toggle, turned.Name);
            }
            else if (thing.Button is { } offered)
            {
                if (button is null || pressed != offered.Text)
                {
                    if (button is not null) row.Children.Remove(button);
                    button = OutlineButton(pressed = offered.Text, () => Lead(now?.Thing.Button?.Do)); button.Height = 28; buttonWidth = Added(button);
                }
                AutomationProperties.SetName(act = button, offered.Text + " " + name);
            }
            // One that is not this result's is out of sight, and is not called by the name of the result it was for.
            if (toggle is not null && act != toggle) { toggle.Visibility = Visibility.Collapsed; AutomationProperties.SetName(toggle, ""); }
            if (button is not null && act != button) { button.Visibility = Visibility.Collapsed; AutomationProperties.SetName(button, ""); } else if (button is not null) button.Visibility = Visibility.Visible;
            line.Act = act; whole.Visibility = Visibility.Visible;
            Fill(hit, slides: same);
        }
        void Fill(SearchHit hit, bool slides)
        {
            now = hit; path.Text = PathOf(hit); AutomationProperties.SetName(open, hit.Thing.Title + Loc.T("，", ", ") + path.Text);
            if (toggle is not null && hit.Thing.Switch is { } state)
            {
                bool? on = state.On(); filling = true;
                if (slides) toggle.IsChecked = on == true; else SettingsMotion.Put(toggle, on == true);
                filling = false;
                toggle.Visibility = on is null ? Visibility.Collapsed : Visibility.Visible; toggle.IsEnabled = toggle.IsHitTestVisible = state.Usable?.Invoke() != false;
            }
            content.Margin = new Thickness(0, 0, line.Act is { Visibility: Visibility.Visible } act ? (act == toggle ? toggleWidth : buttonWidth) + 12 : 0, 0);
        }
        void Quiet()
        {
            AutomationProperties.SetName(open, "");
            if (toggle is not null) AutomationProperties.SetName(toggle, "");
            if (button is not null) AutomationProperties.SetName(button, "");
        }
        void Hide()
        {
            if (now is null) return;
            now = null; stood = null; whole.Visibility = Visibility.Collapsed; line.Act = null; open.Tag = null; Quiet();
        }
        line.Show = Show; line.Fill = hit => Fill(hit, slides: true); line.Hide = Hide; line.Quiet = Quiet;
        return line;
    }
    private FrameworkElement PageIcon(SettingsPage page) => page == SettingsPage.Features ? FeaturesIcon() : Stroke(_pages[page].Icon, 16, 16, TextSecondary);

    // The line under a result's name: where it stands, how it is, and by what it was found where that is not its name.
    private string PathOf(SearchHit hit)
    {
        var thing = hit.Thing; string page = _pages[thing.Page].Title;
        string where = thing.Kind == FoundKind.Page ? Loc.T("页面", "Page") : hit.Related ? thing.Place.Length > 0 ? page + " › " + thing.Place : page : thing.Kind == FoundKind.Section ? Loc.T("分组", "Section") : thing.Place;
        if (hit.Number > 0) where += Loc.T($"（第 {hit.Number} 个）", $" (no. {hit.Number})");
        string? by = hit.Match.By is { } word ? Loc.T($"相关词“{word}”", $"related to “{word}”") : hit.Match.InHelp ? Loc.T("说明中提到", "mentioned in its explanation") : null;
        return string.Join(" · ", new[] { where, thing.State?.Invoke(), by }.Where(part => !string.IsNullOrEmpty(part)));
    }

    // ---- What there is to find ----
    // Results with a fitting name come first, by page: a name that is what was typed, then one that has it; among those the pages keep the
    // order of the list at the left. What was found only by a word with it follows in a group of its own, unless there is nothing else.
    internal List<SearchHit> Find(string text) => Find(text, Findables());
    private List<SearchHit> Find(string text, IEnumerable<Findable> things)
    {
        var asked = new SearchWords(text); if (asked.IsEmpty) return [];
        var hits = new List<SearchHit>();
        foreach (var thing in things) if (asked.Find(thing.Title, thing.Words, thing.Help?.Invoke() ?? "") is { } match) hits.Add(new(thing, match));
        // Two of the same name in the same place (one source added twice, for two accounts) are told apart by their order there.
        foreach (var same in hits.Select((hit, at) => (Hit: hit, At: at)).GroupBy(one => (one.Hit.Thing.Title, one.Hit.Thing.Page, one.Hit.Thing.Kind, one.Hit.Thing.Place)).Where(same => same.Count() > 1).ToList())
        {
            int number = 0; foreach (var (hit, at) in same) hits[at] = hit with { Number = ++number };
        }
        bool named = hits.Any(hit => hit.Match.Named);
        hits = [.. hits.Select(hit => hit with { Related = named && !hit.Match.Named && hit.Thing.Kind != FoundKind.Thing })];
        var pages = _pages.Keys.Select((page, at) => (page, at)).ToDictionary(one => one.page, one => one.at);
        static int Fit(double score) => score >= 100 ? 2 : score >= 60 ? 1 : 0;
        var fits = hits.Where(hit => !hit.Related).GroupBy(hit => hit.Thing.Page).ToDictionary(group => group.Key, group => group.Max(hit => Fit(hit.Match.Score)));
        return
        [
            .. hits.Where(hit => !hit.Related).OrderByDescending(hit => fits[hit.Thing.Page]).ThenBy(hit => pages[hit.Thing.Page]).ThenByDescending(hit => hit.Rank),
            .. hits.Where(hit => hit.Related).OrderBy(hit => pages[hit.Thing.Page]).ThenBy(hit => hit.Thing.Kind is FoundKind.Page or FoundKind.Section ? 0 : 1).ThenByDescending(hit => hit.Rank)
        ];
    }

    private IEnumerable<Findable> Findables()
    {
        foreach (var more in _alsoFound) foreach (var thing in more()) yield return thing;
        var subs = new Dictionary<(SettingsPage, string), string>(); var made = _pages.Values.Where(page => page.SubsOpen).ToDictionary(page => page.Id, page => DescribeMade(page, again: false));
        var sections = _rows.Values.Where(row => row.Sub is not null).DistinctBy(row => (row.Page, row.Sub)).ToDictionary(row => (row.Page, row.Sub!), row => row.Section);
        foreach (var page in _pages.Values)
        {
            yield return new(page.Title, page.Id, FoundKind.Page, "", () => Go(new(page.Id)))
            { Words = page.Words, More = 6, State = () => page.Feature is { } feature && !Features.IsOn(S, feature) ? feature == page.Id ? Loc.T("已关闭", "Off") : OffWords(feature) : null };
            foreach (var section in page.Sections)
                if (section.Title.Length > 0 && section.Shown?.Invoke(S) != false)
                    yield return new(section.Title, page.Id, FoundKind.Section, "", () => Go(new(page.Id, section.Id))) { Words = [.. section.Words, .. EarlierNames(page.Id + "/" + section.Id)], More = 3 };
            var own = made.GetValueOrDefault(page.Id) ?? [];
            foreach (var (id, title) in page.Subs.Select(sub => (sub.Id, sub.Title)).Concat(own.Select(one => (one.Key, one.Value))))
            {
                subs[(page.Id, id)] = title;
                if (page.SubsListed && own.ContainsKey(id)) continue;
                string place = sections.GetValueOrDefault((page.Id, id)) is { } under ? page.Sections.FirstOrDefault(section => section.Id == under)?.Title ?? "" : "";
                yield return new(title, page.Id, FoundKind.Below, place, () => Go(new(page.Id, Sub: id))) { Id = id, Icon = () => page.SubIcon?.Invoke(id) };
            }
        }
        foreach (var row in _rows.Values.ToList())
        {
            string? sub = null;
            if (!row.Searched || row.Title.Length == 0 || OutOfReach(row) || row.Sub is { } below && !subs.TryGetValue((row.Page, below), out sub)) continue;
            // A feature's switches are found with the feature.
            var page = _pages[row.Page]; var feature = FeatureSwitches.GetValueOrDefault(row.Id);
            string place = feature is not null ? page.Title
                : string.Join(" › ", new[] { page.Sections.FirstOrDefault(one => one.Id == row.Section)?.Title, sub, row.Of }.Where(part => !string.IsNullOrEmpty(part)).Distinct());
            yield return new(row.SearchTitle ?? row.TitleNow?.Invoke() ?? row.Title, feature?.Settings ?? row.Page, FoundKind.Row, place, () => Go(new(row.Page, Row: row.Id)))
            {
                Id = row.Id,
                Words = [.. row.WordList, .. EarlierNames(row.Id), .. row.OptionWords], Help = () => row.HelpText?.Invoke() + "\n" + row.NoteText, More = feature is null ? 0 : 2,
                State = () => (Hidden() ? row.ShownNeed : Blocked(row)) is { } need ? ReasonOf(First(need)).Text : null,
                Switch = row.IsSwitch ? new(row.Title, () => Hidden() || Blocked(row) is not null ? null : ValueOf(row) is true, on => { if (!on || row.Ask?.Invoke() != false) Choose(row, on); }) : null
            };
            bool Hidden() => row.Shown?.Invoke(S) == false && row.ShownNeed is not null;
        }
    }
    // The feature whose switch a row is, by the row's id; of two features with one row, the first.
    private static readonly Dictionary<string, Features.Feature> FeatureSwitches = SwitchesOfFeatures();
    private static Dictionary<string, Features.Feature> SwitchesOfFeatures()
    {
        var rows = new Dictionary<string, Features.Feature>(StringComparer.Ordinal);
        foreach (var one in Features.All) { rows.TryAdd(InBar(one.Part), one); if (one.Page is { } inPanel) rows.TryAdd(InPanel(inPanel), one); }
        return rows;
    }
    private string OffWords(SettingsPage feature) => Loc.T($"“{_pages[feature].Title}”已关闭", $"{_pages[feature].Title} is off");

    // What rows (and, as page/section, sections) were called before, where the name shares no words with what they say now.
    private static string[] EarlierNames(string place) => place switch
    {
        "in.Weather" => ["在“收起外观”中添加天气", "Add weather in Collapsed view"], "pageOrder" => ["Pages shown"],
        "through-keyboard" => ["Panel takes keyboard input"], "window-capture" => ["Allow window capture"], "rightClick" => ["Right-click opens settings"],
        "hk.Hide" => ["Hide/show notch, capsule or bar"], "hk.Expand" => ["Expand/collapse panel"], "hk.PinExpand" => ["Expand and pin/collapse panel"],
        "hk.CycleStyle" => ["Switch notch, capsule or bar"], "hk.LineStyle" => ["Switch between bar and notch or capsule"], "hk.Move" => ["Move notch, capsule or bar"],
        "hk.ClickThrough" => ["Mouse pass-through on/off"], "hk.HoldClickThrough" => ["Temporary mouse pass-through"], "hk.OpenSettings" => ["Open/close settings"],
        "nAuto" or "cAuto" or "lLength" => ["Reset to default size"], "themeEdit" => ["Undo all changes"], "prices" => ["Search models"], "agIo" => ["Export and import"],
        "mxOrder" => ["读取帧率需要授权", "Reading the frame rate needs permission"], "mxMode" => ["Layout mode"], "mxItems" => ["What the page shows"], "cores" => ["Core display"],
        "sensorService" => ["当前读数", "Reading now"], "w.Monitor" => ["系统监控尺寸", "System monitor size"], "eqAlways" => ["Collapsed equalizer shown"],
        "swWheel" => ["Switch by turning the wheel over the side strip"], "dragRemove" => ["Remove from transfer after a move to a copy-only target"],
        "w.Notices" => ["通知页的宽度与高度", "Width and height of the notices page"], "nPop" => ["Pop up notices on the indicator or when hidden"], "levels" => ["Send an example"],
        "cliPath" => ["Copy command line path"], "cliApps" => ["已选出的来源", "Manage sources"], "mailImages" => ["Load email images"],
        "Agents/tools" => ["工具列表", "Tool list"], "Agents/moments" => ["＋ 新建样式", "＋ New style", "样式标签页", "使用此样式的工具", "Tools using this style"],
        "mo.start" => ["Working on a prompt"], "mo.approval" => ["Waiting for approval"], "mo.question" => ["It waits for your answer"],
        _ => []
    };
}
