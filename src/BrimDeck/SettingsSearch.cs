using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The search field above the list of pages. It finds pages, sections, pages below them and single rows by their names, their choices,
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
            var title = TextLine("", 13, TextPrimary, FontWeights.SemiBold); int at = hit.Title.IndexOf(text, StringComparison.CurrentCultureIgnoreCase);
            if (at < 0) title.Text = hit.Title;
            else { title.Inlines.Add(hit.Title[..at]); title.Inlines.Add(new Run(hit.Title.Substring(at, text.Length)) { Foreground = UI.Brush(_palette.Link) }); title.Inlines.Add(hit.Title[(at + text.Length)..]); }
            var path = TextLine(hit.Path, 12, TextSecondary); path.Margin = new Thickness(0, 1, 0, 0); path.TextTrimming = TextTrimming.CharacterEllipsis;
            var words = new StackPanel(); words.Children.Add(title); words.Children.Add(path);
            var button = new Button { Style = (Style)FindResource("SettingsHit"), Content = words, Focusable = false }; AutomationProperties.SetName(button, hit.Title + ", " + hit.Path);
            button.Click += (_, _) => { CloseHits(); RootVisual.Focus(); hit.Go(); };
            list.Children.Add(button);
        }
        if (found.Count == 0) { var none = TextLine(Loc.T($"没有找到“{text}”", $"Nothing found for “{text}”"), 12.5, TextSecondary); none.HorizontalAlignment = HorizontalAlignment.Center; none.Margin = new Thickness(12, 24, 12, 24); list.Children.Add(none); }
        var origin = _searchBox.IsLoaded || _searchBox.IsDescendantOf(RootVisual) ? _searchBox.TranslatePoint(new Point(0, _searchBox.ActualHeight + 6), RootVisual) : new Point(12, 114);
        _hits = new Border { Child = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false },
            Width = 400, MaxHeight = Math.Max(160, Math.Min(430, RootVisual.ActualHeight - origin.Y - 16)), Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(5) };
        _hits.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = .22 };
        Canvas.SetLeft(_hits, origin.X); Canvas.SetTop(_hits, origin.Y); _sourceLayer.Children.Add(_hits);
        PickHit(0);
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
        foreach (var page in _pages.Values)
        {
            Add(page.Title, page.Words, page.Group.Length > 0 ? page.Group : Loc.T("设置", "Settings"), () => Go(new(page.Id)), 12);
            foreach (var section in page.Sections) if (section.Title.Length > 0 && section.Shown?.Invoke(S) != false) Add(section.Title, section.Words, page.Title, () => Go(new(page.Id, section.Id)), 6);
            foreach (var (id, title) in page.Subs.Select(sub => (sub.Id, sub.Title)).Concat(page.MadeSubs?.Invoke() ?? []))
                Add(title, [], page.Title, () => Go(new(page.Id, Sub: id)), 4);
        }
        foreach (var row in _rows.Values.ToList())
        {
            if (!row.Searched || row.Title.Length == 0 || row.Sub is { } below && FindSub(_pages[row.Page], below) is null) continue;
            var page = _pages[row.Page]; string? section = page.Sections.FirstOrDefault(one => one.Id == row.Section)?.Title;
            string path = string.Join(" › ", new[] { page.Title, section, KindOf(row) }.Where(part => !string.IsNullOrEmpty(part)).Distinct());
            if (row.Shown?.Invoke(S) == false && row.ShownNeed is { } need) path += " · " + ReasonOf(need);
            Add(row.SearchTitle ?? row.TitleNow?.Invoke() ?? row.Title, [.. row.WordList, .. row.OptionWords, row.HelpText?.Invoke() ?? "", row.NoteText ?? ""], path, () => Go(new(row.Page, Row: row.Id)), 0);
        }
        foreach (var more in _alsoFound) foreach (var (title, words, path, go) in more()) Add(title, words, path, go, 14);
        return [.. hits.OrderByDescending(hit => hit.Score).Take(30)];
    }
}
