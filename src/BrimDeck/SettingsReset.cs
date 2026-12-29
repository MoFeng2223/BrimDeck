using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;

namespace BrimDeck;

// Restoring defaults: one row at once, a page or everything after a list of what will change. Each can be taken back. Rows that say
// so (RowSpec.Keeps: where data is kept, a paused sync) are left alone by a page's and by the whole restore.
public sealed partial class SettingsWindow
{
    private void ResetRow(RowSpec row)
    {
        if (row.OwnReset is { } own) { own(); return; }
        Restore([row], Loc.T($"已恢复“{row.TitleNow?.Invoke() ?? row.Title}”", $"{row.TitleNow?.Invoke() ?? row.Title} restored"));
    }

    // The rows on the open page that differ from their defaults, those of the pages below it included; on a page below, its own.
    private List<RowSpec> ChangedRows() => [.. RowsHere().Where(IsRestored)];
    private IEnumerable<RowSpec> RowsHere() => _sub is { } sub ? sub.Sections.SelectMany(section => section.Rows).Where(row => row.Value is not null) : RowsOf(_pages[_at.Page]);
    private bool IsRestored(RowSpec row) => IsChanged(row) && !(row.PartOf is { } whole && _rows.TryGetValue(whole, out var other) && IsChanged(other));
    // Every row with a value of its own.
    private IEnumerable<RowSpec> Everything() => _pages.Values.SelectMany(RowsOf);
    // A page's, those of the pages below it included. Pages of things the user added are described afresh, as they are not kept.
    private List<RowSpec> RowsOf(PageSpec page)
    {
        var made = DescribeMade(page, again: true);
        return [.. _rows.Values.Where(row => row.Page == page.Id && row.Value is not null && (row.Sub is not { } sub || made.ContainsKey(sub) || page.Subs.Any(one => one.Id == sub)))];
    }
    // The pages below that are made for what the user added, by id, with their titles; their rows join the others. again: also those
    // described before, except the one that is open.
    private Dictionary<string, string> DescribeMade(PageSpec page, bool again)
    {
        var made = new Dictionary<string, string>(StringComparer.Ordinal);
        if (page.MakeSub is not { } make || page.MadeSubs is not { } list) return made;
        var known = again ? [] : _rows.Values.Where(row => row.Page == page.Id && row.Sub is not null).Select(row => row.Sub!).ToHashSet(StringComparer.Ordinal);
        foreach (var (id, title) in list().ToList())
        {
            made[id] = title;
            if (!known.Contains(id) && (_sub?.Id != id || _at.Page != page.Id) && make(id) is { } sub) Index(page, sub, made.Keys);
        }
        return made;
    }

    private void ResetPage()
    {
        string title = _sub?.TitleNow?.Invoke() ?? _sub?.Title ?? _pages[_at.Page].Title;
        AskReset(Loc.T($"恢复“{title}”的默认设置", $"Restore the defaults of {title}"), RowsHere, _pages[_at.Page].Keeps, Loc.T("恢复默认", "Restore defaults"), everything: false);
    }
    internal void ResetEverything(string keeps) =>
        AskReset(Loc.T("全部恢复默认", "Restore all defaults"), Everything, keeps, Loc.T("全部恢复", "Restore all"), everything: true);

    // rows: what the restore covers, asked again once the question is answered: a rule may have switched profiles meanwhile.
    private void AskReset(string title, Func<IEnumerable<RowSpec>> rows, string? keeps, string action, bool everything)
    {
        (Guid Profile, List<ResetLine> Lines)? shown = null;
        while (true)
        {
            var covered = rows().ToList(); var changed = covered.Where(IsRestored).ToList();
            var plan = Plan(S, [.. changed.Where(row => row.KeepReason is null)], [.. covered.Where(row => row.KeepReason is null)], everything);
            string[] notes = [.. changed.Select(row => row.KeepReason).Append(keeps).OfType<string>().Distinct()];
            if (plan.Count == 0) { Toast(notes.FirstOrDefault() ?? Loc.T("全部设置均为默认值", "Every setting is at its default")); return; }
            var lines = LinesOf(plan, everything);
            if (shown is { } seen && seen.Profile == S.CurrentProfile && seen.Lines.SequenceEqual(lines)) { Restore(plan, Loc.T($"已恢复 {plan.Count} 项", plan.Count == 1 ? "1 setting restored" : $"{plan.Count} settings restored")); return; }
            if (shown is not null) notes = [Loc.T("设置刚刚发生了变化，请重新核对。", "The settings have just changed. Check the list again."), .. notes];
            shown = (S.CurrentProfile, lines);
            if (!Confirm(title, string.Join("\n", notes), action, danger: everything, subject: ResetList(lines))) return;
        }
    }
    // Whether another theme keeps application colors or a clock the user chose under it (ThemeChoices).
    private bool ThemesRemember(DeckSettings settings) => settings.ThemeChoices.Any(theme => theme.Key != PanelThemes.NormalizeId(settings.PanelTheme)
        && (theme.Value.Apps.Values.Any(app => app.Theme.Length + app.Warning.Length + app.Critical.Length > 0)
            || ThemeClock(new DeckSettings { PanelTheme = theme.Key }) is var own && (own.ClockStyle != theme.Value.ClockStyle || own.ClockColor != theme.Value.ClockColor
                || own.ClockColor == ClockColor.Custom && !string.Equals(own.ClockCustomColor, theme.Value.ClockCustomColor, StringComparison.OrdinalIgnoreCase))));

    // What a restore does. Rows: those that go back to their defaults; After: the settings once they have; Themes: what other themes
    // keep is forgotten too, or the theme gone back to would bring it back.
    internal sealed record ResetPlan(List<RowSpec> Rows, DeckSettings After, bool Themes) { public int Count => Rows.Count + (Themes ? 1 : 0); }
    // covered: the rows that may join: a default can follow another row (the clock's follow the theme, the words beside the quota rings
    // the rings' style), so a row at its default now may not be at the one it has by then.
    internal ResetPlan Plan(DeckSettings from, IReadOnlyList<RowSpec> rows, IReadOnlyList<RowSpec> covered, bool everything = false)
    {
        // A row that covers others (a size's presets) restores those.
        var all = rows.SelectMany(row => row.Value is not null ? [row] : row.Covers.Select(id => _rows.GetValueOrDefault(id)).OfType<RowSpec>()).Distinct().ToList();
        var after = from.Copy(); if (everything) after.ThemeChoices = [];
        for (var next = all.ToList(); ;)
        {
            foreach (var row in next) if (!row.Value!.Outside) row.Value.Set(after, DefaultIn(row, after));
            if (everything) after.ThemeChoices = [];
            after.Normalize();
            next = [.. covered.Where(row => row.Value is { Outside: false } && !all.Contains(row) && !RowValue.Same(row.Value.Get(after), DefaultIn(row, after)))];
            if (next.Count == 0) return new(all, after, everything && ThemesRemember(from));
            all.AddRange(next);
        }
    }
    private void Restore(IReadOnlyList<RowSpec> rows, string said) => Restore(Plan(S, rows, []), said);
    private void Restore(ResetPlan plan, string said)
    {
        var was = S; var outside = plan.Rows.Where(row => row.Value!.Outside).Select(row => (Row: row, Was: ValueOf(row))).ToList();
        WriteRows(plan.Rows, plan.After, [.. outside.Select(one => (one.Row, DefaultOf(one.Row)))]);
        var after = S;
        // A rule may have been among them. What it had done ends at once, so that the word below stands; that is not a part of the change.
        _app.SettleRules();
        // What came along with the rows (the warning level the low one pushed, the theme's own choices) goes back with them.
        Toast(said, () => WriteRows(plan.Rows, SettingsUndo.TakeBack(S, was, after, _app.HoldingRule?.ClickThrough == true), outside));
    }
    // One line of what a restore changes: the setting, its present value and its default; Page: what it is listed under, if anything.
    internal sealed record ResetLine(SettingsPage? Page, string What, string How);
    private List<ResetLine> LinesOf(ResetPlan plan, bool byPage)
    {
        // Every source has a page of its own: their titles are asked for once.
        var titles = plan.Rows.Where(row => row.Sub is not null).Select(row => row.Page).Distinct().ToDictionary(page => page, page => SubTitles(_pages[page]).DistinctBy(sub => sub.Id).ToDictionary(sub => sub.Id, sub => sub.Title));
        var lines = (byPage ? plan.Rows.OrderBy(row => row.Page) : plan.Rows.AsEnumerable()).Select(row =>
        {
            string kind = KindOf(row, _sub is not null && !byPage || row.Sub is not { } sub ? null : titles[row.Page].GetValueOrDefault(sub)), title = row.TitleNow?.Invoke() ?? row.Title;
            return new ResetLine(byPage ? row.Page : null, kind.Length > 0 ? kind + " › " + title : title, NowWords(row) + " → " + DefaultWords(row, plan.After));
        }).ToList();
        if (plan.Themes) lines.Add(new(null, Loc.T("其他面板主题中选择的应用颜色和时间样式", "App colors and clocks chosen under other panel themes"), Loc.T("已修改 → 主题自带", "Changed → the theme's own")));
        return lines;
    }
    internal FrameworkElement ResetList(IReadOnlyList<ResetLine> lines)
    {
        var panel = new StackPanel(); int count = lines.Count;
        var lead = TextLine(Loc.T($"以下 {count} 项会恢复为默认值：", count == 1 ? "This setting goes back to its default:" : $"These {count} settings go back to their defaults:"), 12.5, TextSecondary); lead.TextWrapping = TextWrapping.Wrap; lead.Margin = new Thickness(0, 0, 0, 8); panel.Children.Add(lead);
        var list = new StackPanel { Margin = new Thickness(0, 0, 8, 0) }; SettingsPage? page = null;
        void Add(ResetLine one)
        {
            using var fonts = OwnFonts();
            if (one.Page is { } under && page != under) { page = under; var heading = TextLine(_pages[under].Title, 12, TextTertiary); heading.Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 12, 0, 2); list.Children.Add(heading); }
            var line = new Grid { MinHeight = 34 }; line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 190 });
            var name = TextLine(one.What, 12.5); name.TextWrapping = TextWrapping.Wrap; name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(0, 6, 12, 6); line.Children.Add(Inked(name));
            var change = TextLine(one.How, 12, TextSecondary); change.TextWrapping = TextWrapping.Wrap; change.TextAlignment = TextAlignment.Right; change.VerticalAlignment = VerticalAlignment.Center; change.Margin = new Thickness(0, 6, 0, 6); Grid.SetColumn(change, 1); line.Children.Add(Inked(change));
            if (list.Children.Count > 0 && list.Children[^1] is Grid) list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            list.Children.Add(line);
        }
        // Hundreds of sources may have changed: what shows as the question opens, and the rest a few at a time while it is open.
        const int first = 24;
        void Rest(int from)
        {
            var spent = System.Diagnostics.Stopwatch.StartNew(); int at = from;
            while (at < lines.Count && spent.ElapsedMilliseconds < 6) Add(lines[at++]);
            if (at < lines.Count) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => Rest(at));
        }
        int now = IsVisible ? Math.Min(first, lines.Count) : lines.Count;
        for (int i = 0; i < now; i++) Add(lines[i]);
        if (now < lines.Count) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => Rest(now));
        panel.Children.Add(new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = list, MaxHeight = 260, Focusable = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        return panel;
    }

    private static IEnumerable<(string Id, string Title)> SubTitles(PageSpec page) => page.Subs.Select(sub => (sub.Id, sub.Title)).Concat(page.MadeSubs?.Invoke() ?? []);
    // What tells rows of the same name apart: the page below they are on, and the group within it.
    private static string KindOf(RowSpec row, string? below) => string.Join(" › ", new[] { below, row.Of }.Where(part => !string.IsNullOrEmpty(part)));
}
