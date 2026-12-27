using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The search field on the title bar. It finds pages, sections, pages below them and single rows by their names, their choices,
// their explanations and the words listed with them (earlier names among them), and leads to what is chosen.
public sealed partial class SettingsWindow
{
    internal sealed record SearchHit(string Title, string Path, Action Go, int Score);
    // More to find, from pages whose lists are not rows (a tool of the agents page): title, words, path, how to get there.
    private readonly List<Func<IEnumerable<(string Title, string[] Words, string Path, Action Go)>>> _alsoFound = [];
    private TextBox _searchBox = null!;
    private Border? _hits;

    private Grid BuildSearch()
    {
        CloseHits();
        var field = SearchField(Loc.T("搜索设置", "Search settings"), out _searchBox); field.Height = 32; _searchBox.Height = 32;
        AutomationProperties.SetAutomationId(_searchBox, "settings-search");
        var box = _searchBox;
        box.TextChanged += (_, _) => ShowHits();
        box.GotKeyboardFocus += (_, _) => { if (_hits is null) ShowHits(); };
        box.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (!box.IsKeyboardFocusWithin && _hits?.IsKeyboardFocusWithin != true) CloseHits(); });
        box.PreviewKeyDown += (_, e) =>
        {
            var buttons = HitButtons();
            if (e.Key == Key.Escape && box.Text.Length > 0) { box.Clear(); e.Handled = true; }
            else if (e.Key is Key.Down or Key.Up && buttons.Count > 0) { PickHit((_hit + (e.Key == Key.Down ? 1 : -1) + buttons.Count) % buttons.Count); e.Handled = true; }
            else if (e.Key == Key.Enter && _hit >= 0 && _hit < buttons.Count) { buttons[_hit].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); e.Handled = true; }
        };
        return field;
    }
    private void FocusSearch() { _searchBox.Focus(); _searchBox.SelectAll(); }

    private int _hit;
    private List<Button> HitButtons() => _hits?.Child is ScrollViewer { Content: StackPanel list } ? [.. list.Children.OfType<Button>()] : [];
    private void PickHit(int index)
    {
        var buttons = HitButtons();
        for (int i = 0; i < buttons.Count; i++) buttons[i].Tag = i == index ? "Picked" : null;
        _hit = index;
        if (index >= 0 && index < buttons.Count) { buttons[index].BringIntoView(); AutomationProperties.SetItemStatus(_searchBox, AutomationProperties.GetName(buttons[index])); }
    }
    private void CloseHits() { if (_hits is null) return; if (_hits.Parent is Panel layer) layer.Children.Remove(_hits); _hits = null; }

    private void ShowHits()
    {
        CloseHits();
        string text = _searchBox.Text.Trim();
        if (text.Length == 0) return;
        using var fonts = OwnFonts();
        var found = Find(text); var list = new StackPanel();
        foreach (var hit in found)
        {
            var title = TextLine("", 13, TextPrimary, FontWeights.SemiBold); var (at, length) = Shelf.MatchesIn(hit.Title, text).FirstOrDefault();
            if (length == 0) title.Text = hit.Title;
            else { title.Inlines.Add(hit.Title[..at]); title.Inlines.Add(new Run(hit.Title.Substring(at, length)) { Foreground = UI.Brush(_palette.Link) }); title.Inlines.Add(hit.Title[(at + length)..]); }
            var path = TextLine(hit.Path, 12, TextSecondary); path.Margin = new Thickness(0, 1, 0, 0); path.TextTrimming = TextTrimming.CharacterEllipsis;
            var words = new StackPanel(); words.Children.Add(title); words.Children.Add(path);
            var button = new Button { Style = (Style)FindResource("SettingsHit"), Content = words, Focusable = false }; AutomationProperties.SetName(button, hit.Title + ", " + hit.Path);
            button.Click += (_, _) => { CloseHits(); RootVisual.Focus(); hit.Go(); };
            list.Children.Add(button);
        }
        if (found.Count == 0) { var none = TextLine(Loc.T($"没有找到“{text}”", $"Nothing found for “{text}”"), 12.5, TextSecondary); none.HorizontalAlignment = HorizontalAlignment.Center; none.Margin = new Thickness(12, 24, 12, 24); list.Children.Add(none); }
        _hits = new Border { Child = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false },
            Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(5) };
        _hits.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = .22 };
        PlaceHits(); _sourceLayer.Children.Add(_hits);
        PickHit(0);
    }
    // Under the field and as wide; under a short one, in a narrow window, wider by as much on either side. The field moves with the
    // window's width, and what was found with it.
    private void PlaceHits()
    {
        if (_hits is null) return;
        var origin = _searchBox.TranslatePoint(new Point(0, _searchBox.ActualHeight + 6), _sourceLayer);
        _hits.Width = Math.Max(400, _searchBox.ActualWidth); _hits.MaxHeight = Math.Max(160, Math.Min(430, _sourceLayer.ActualHeight - origin.Y - 16));
        Canvas.SetLeft(_hits, origin.X - (_hits.Width - _searchBox.ActualWidth) / 2); Canvas.SetTop(_hits, origin.Y);
    }

    // Every word typed has to be found; a name counts for more than an explanation.
    internal List<SearchHit> Find(string text)
    {
        string[] asked = [.. text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        var hits = new List<SearchHit>();
        if (asked.Length == 0) return hits;
        void Add(string title, IEnumerable<string> words, string path, Action go, int more)
        {
            string name = title.ToLowerInvariant(); var others = words.Select(word => word.ToLowerInvariant()).ToList(); int score = 0;
            foreach (var word in asked)
            {
                int one = name == word ? 100 : name.StartsWith(word, StringComparison.Ordinal) ? 80 : others.Contains(word) ? 70 : name.Contains(word, StringComparison.Ordinal) ? 60 : others.Any(other => other.Contains(word, StringComparison.Ordinal)) ? 30 : 0;
                if (one == 0) return;
                score += one;
            }
            hits.Add(new(title, path, go, score + more));
        }
        var subs = new Dictionary<(SettingsPage, string), string>();
        foreach (var page in _pages.Values)
        {
            foreach (var (id, title) in page.Subs.Select(sub => (sub.Id, sub.Title)).Concat(page.SubsOpen ? DescribeMade(page, again: false).Select(one => (one.Key, one.Value)) : [])) subs[(page.Id, id)] = title;
            Add(page.Title, page.Words, page.Group.Length > 0 ? page.Group : Loc.T("设置", "Settings"), () => Go(new(page.Id)), 12);
            foreach (var section in page.Sections) if (section.Title.Length > 0 && section.Shown?.Invoke(S) != false) Add(section.Title, [.. section.Words, .. EarlierNames(page.Id + "/" + section.Id)], page.Title, () => Go(new(page.Id, section.Id)), 6);
            foreach (var ((_, id), title) in subs.Where(one => one.Key.Item1 == page.Id))
                Add(title, [], page.Title, () => Go(new(page.Id, Sub: id)), 4);
        }
        foreach (var row in _rows.Values.ToList())
        {
            string? sub = null;
            if (!row.Searched || row.Title.Length == 0 || OutOfReach(row) || row.Sub is { } below && !subs.TryGetValue((row.Page, below), out sub)) continue;
            var page = _pages[row.Page]; string? section = page.Sections.FirstOrDefault(one => one.Id == row.Section)?.Title;
            string path = string.Join(" › ", new[] { page.Title, section, sub, row.Of }.Where(part => !string.IsNullOrEmpty(part)).Distinct());
            if (row.Shown?.Invoke(S) == false && row.ShownNeed is { } need) path += " · " + ReasonOf(need);
            Add(row.SearchTitle ?? row.TitleNow?.Invoke() ?? row.Title, [.. row.WordList, .. EarlierNames(row.Id), .. row.OptionWords, row.HelpText?.Invoke() ?? "", row.NoteText ?? ""], path, () => Go(new(row.Page, Row: row.Id)), 0);
        }
        foreach (var more in _alsoFound) foreach (var (title, words, path, go) in more()) Add(title, words, path, go, 14);
        // Two of the same name in the same place (one source added twice, for two accounts) are told apart by their order there.
        foreach (var same in hits.Select((hit, at) => (Hit: hit, At: at)).GroupBy(one => (one.Hit.Title, one.Hit.Path)).Where(same => same.Count() > 1).ToList())
        {
            int number = 0;
            foreach (var (hit, at) in same) { number++; hits[at] = hit with { Path = hit.Path + Loc.T($"（第 {number} 个）", $" (no. {number})") }; }
        }
        return [.. hits.OrderByDescending(hit => hit.Score).Take(30)];
    }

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
