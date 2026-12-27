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
        CloseHits();
        var field = SearchField(Loc.T("搜索设置", "Search settings"), out _searchBox); field.Height = 32; _searchBox.Height = 32;
        AutomationProperties.SetAutomationId(_searchBox, "settings-search");
        var box = _searchBox;
        box.TextChanged += (_, _) => ShowHits();
        box.GotKeyboardFocus += (_, _) => { ReadUnreadAgents(); ReadSignedIn(); if (_hits is null) ShowHits(); };
        box.LostKeyboardFocus += (_, _) => LeftSearch();
        box.PreviewKeyDown += (_, e) => SearchKey(e);
        return field;
    }
    private void FocusSearch() { _searchBox.Focus(); _searchBox.SelectAll(); }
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
    // One result on screen. Act: its switch or its button, which takes the keyboard only from Tab: a press on it leaves the field its own.
    private sealed record HitLine(Button Open, Control? Act, Action<SearchHit> Fill);
    private const int HitsAtOnce = 12;
    private Border? _hits, _hitShade;
    private StackPanel _hitList = null!;
    private List<SearchHit> _found = [];
    private readonly List<HitLine> _lines = [];
    private int _hit;
    private string _searched = "";
    // Where the pointer was as the list came up: under one at rest nothing is chosen.
    private Point _restingAt;

    private void PickHit(int index, bool show = false)
    {
        MakeHits(index + 1);
        for (int i = 0; i < _lines.Count; i++) _lines[i].Open.Tag = i == index ? "Picked" : null;
        _hit = index;
        if (index < 0 || index >= _lines.Count) return;
        if (show) { if (index == 0) ((ScrollViewer)_hits!.Child).ScrollToTop(); else _lines[index].Open.BringIntoView(); }
        TellHit();
    }
    // Screen readers hear the result chosen while the keyboard stays in the field.
    private void TellHit() { if (_hit >= 0 && _hit < _lines.Count) AutomationProperties.SetItemStatus(_searchBox, AutomationProperties.GetName(_lines[_hit].Open)); }
    private void CloseHits()
    {
        if (_hits is null) return;
        if (_hits.Parent is Panel layer) { layer.Children.Remove(_hits); layer.Children.Remove(_hitShade); }
        _hits = null; _hitList = null!; _found = []; _lines.Clear(); AutomationProperties.SetItemStatus(_searchBox, "");
    }

    private void ShowHits(int pick = 0, double top = 0)
    {
        CloseHits();
        string text = _searchBox.Text.Trim();
        if (text.Length == 0) return;
        using var fonts = OwnFonts();
        var found = Find(text); _searched = text; _hitList = new StackPanel(); string? near = null;
        if (found.Count == 0 && SearchWords.Near(text, Findables().Select(one => one.Title)) is { } meant) { near = meant; found = Find(meant); }
        if (near is not null)
        {
            _searched = near;
            var said = TextLine(Loc.T($"没有找到“{text}”，以下是“{near}”的结果", $"Nothing found for “{text}”. These are the results for “{near}”"), 12.5, TextSecondary); said.TextWrapping = TextWrapping.Wrap;
            _hitList.Children.Add(new Border { Child = said, Padding = new Thickness(11, 8, 11, 9), Margin = new Thickness(0, 0, 0, 4), BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, 1) });
        }
        if (found.Count == 0) { var none = TextLine(Loc.T($"没有找到“{text}”", $"Nothing found for “{text}”"), 12.5, TextSecondary); none.HorizontalAlignment = HorizontalAlignment.Center; none.Margin = new Thickness(12, 24, 12, 24); _hitList.Children.Add(none); }
        var scroll = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = _hitList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var hits = _hits = new Border { Child = scroll, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(5) };
        // The shadow is a plate of its own behind the list: an effect on what holds the words has them drawn in grayscale.
        var shade = _hitShade = new Border { Background = hits.Background, CornerRadius = hits.CornerRadius, IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = .22 } };
        hits.SizeChanged += (_, _) => { shade.Width = hits.ActualWidth; shade.Height = hits.ActualHeight; };
        hits.LostKeyboardFocus += (_, _) => LeftSearch();
        hits.PreviewKeyDown += (_, e) => SearchKey(e);
        _found = found; _restingAt = Mouse.GetPosition(this);
        MakeHits(Math.Max(HitsAtOnce, pick + 1)); PlaceHits(); _sourceLayer.Children.Add(shade); _sourceLayer.Children.Add(hits);
        PickHit(Math.Min(pick, found.Count - 1));
        if (top > 0) { hits.UpdateLayout(); scroll.ScrollToVerticalOffset(top); }
        if (_lines.Count < found.Count) Dispatcher.BeginInvoke(DispatcherPriority.Background, Rest);
        // The rest of a long list, a few at a time, so that it does not hold up the typing.
        void Rest()
        {
            if (_hits != hits) return;
            long began = Stopwatch.GetTimestamp();
            using (OwnFonts()) do MakeHits(_lines.Count + 1); while (_lines.Count < _found.Count && Stopwatch.GetElapsedTime(began).TotalMilliseconds < 6);
            if (_lines.Count < _found.Count) Dispatcher.BeginInvoke(DispatcherPriority.Background, Rest);
        }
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
            if (i == 0 || GroupOf(hit) != GroupOf(_found[i - 1]))
            {
                var heading = TextLine(GroupOf(hit), 12, TextSecondary); bool first = i == 0;
                _hitList.Children.Add(new Border { Child = heading, Padding = new Thickness(11, first ? 5 : 9, 11, 3), Margin = new Thickness(0, first ? 0 : 5, 0, 0), BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) });
            }
            var (row, line) = MakeHit(hit, i); _lines.Add(line); _hitList.Children.Add(row);
        }
    }
    private string GroupOf(SearchHit hit) => hit.Related ? Loc.T("相关的页面和设置", "Related pages and settings") : _pages[hit.Thing.Page].Title;

    private (Grid Row, HitLine Line) MakeHit(SearchHit hit, int index)
    {
        var title = TextLine("", 14); title.TextTrimming = TextTrimming.CharacterEllipsis;
        string name = hit.Thing.Title; int at = 0;
        foreach (var (start, length) in new SearchWords(_searched).Marks(name))
        {
            title.Inlines.Add(name[at..start]); title.Inlines.Add(new Run(name.Substring(start, length)) { Foreground = UI.Brush(_palette.Link) }); at = start + length;
        }
        title.Inlines.Add(name[at..]);
        var path = TextLine("", 12, TextSecondary); path.Margin = new Thickness(0, 1, 0, 0); path.TextTrimming = TextTrimming.CharacterEllipsis;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(title); words.Children.Add(path);
        var icon = hit.Thing.Icon?.Invoke() ?? PageIcon(hit.Thing.Page); icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
        // The row's height is its content's: a padding above and below would be rounded to different pixels.
        var content = new DockPanel { MinHeight = 46 }; var place = new Border { Width = 26, Height = 26, Child = icon, Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(place, Dock.Left); content.Children.Add(place); content.Children.Add(words);
        var open = new Button { Style = (Style)FindResource("SettingsFound"), Content = content, Focusable = false };
        // The button is the whole row, its switch over it, so a press beside the switch, or on one that cannot be used, opens the result.
        var row = new Grid { MinHeight = 48 }; row.Children.Add(open);
        var now = hit; bool filling = false;
        void Lead(Action go) { CloseHits(); RootVisual.Focus(); go(); }
        open.Click += (_, _) => Lead(now.Thing.Go);
        row.MouseMove += (_, e) => { if (e.GetPosition(this) != _restingAt && _hit != index) { _restingAt = default; PickHit(index); } };
        Control? act = null; CheckBox? toggle = null;
        if (hit.Thing.Switch is { } turned)
        {
            act = toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0) }; AutomationProperties.SetName(toggle, turned.Name);
            void Turn(object sender, RoutedEventArgs e) { if (filling) return; now.Thing.Switch!.Set(toggle.IsChecked == true); RefreshHits(); }
            toggle.Checked += Turn; toggle.Unchecked += Turn;
        }
        else if (hit.Thing.Button is { } button)
        {
            act = OutlineButton(button.Text, () => Lead(now.Thing.Button!.Value.Do)); act.Height = 28; AutomationProperties.SetName(act, button.Text + " " + name);
        }
        if (act is not null)
        {
            act.Focusable = false; act.HorizontalAlignment = HorizontalAlignment.Right; act.VerticalAlignment = VerticalAlignment.Center; act.Margin = new Thickness(0, 0, 11, 0);
            act.LostKeyboardFocus += (_, _) => act.Focusable = false;
            act.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); row.Children.Add(act);
        }
        void Fill(SearchHit hit)
        {
            now = hit; path.Text = PathOf(hit); AutomationProperties.SetName(open, name + Loc.T("，", ", ") + path.Text);
            if (toggle is not null && hit.Thing.Switch is { } state)
            {
                bool? on = state.On(); filling = true; toggle.IsChecked = on == true; filling = false;
                toggle.Visibility = on is null ? Visibility.Collapsed : Visibility.Visible; toggle.IsEnabled = toggle.IsHitTestVisible = state.Usable?.Invoke() != false;
            }
            content.Margin = new Thickness(0, 0, act?.Visibility == Visibility.Visible ? act.DesiredSize.Width + 12 : 0, 0);
        }
        Fill(hit);
        return (row, new(open, act, Fill));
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
    internal List<SearchHit> Find(string text)
    {
        var asked = new SearchWords(text); if (asked.IsEmpty) return [];
        var hits = new List<SearchHit>();
        foreach (var thing in Findables()) if (asked.Find(thing.Title, thing.Words, thing.Help?.Invoke() ?? "") is { } match) hits.Add(new(thing, match));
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
            var page = _pages[row.Page]; var feature = Features.All.FirstOrDefault(one => InBar(one.Part) == row.Id || one.Page is { } inPanel && InPanel(inPanel) == row.Id);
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
