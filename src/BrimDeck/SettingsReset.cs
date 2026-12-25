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
    private List<RowSpec> ChangedRows() => [.. Everything().Where(row => row.Page == _at.Page && (_sub is null || row.Sub == _sub.Id) && IsRestored(row))];
    private bool IsRestored(RowSpec row) => IsChanged(row) && !(row.PartOf is { } whole && _rows.TryGetValue(whole, out var other) && IsChanged(other));
    // Every row with a value of its own. Pages of things the user added are described afresh, as they are not kept.
    private IEnumerable<RowSpec> Everything()
    {
        foreach (var page in _pages.Values)
        {
            if (page.MakeSub is { } make && page.MadeSubs is { } made)
                foreach (var (id, _) in made())
                    if ((_sub?.Id != id || _at.Page != page.Id) && make(id) is { } sub) Index(page, sub);
        }
        var there = new Dictionary<(SettingsPage, string), bool>();
        bool There(RowSpec row)
        {
            if (row.Sub is not { } sub) return true;
            if (!there.TryGetValue((row.Page, sub), out bool found)) there[(row.Page, sub)] = found = FindSub(_pages[row.Page], sub) is not null;
            return found;
        }
        return _rows.Values.Where(row => row.Value is not null && There(row)).ToList();
    }

    private void ResetPage()
    {
        string title = _sub?.TitleNow?.Invoke() ?? _sub?.Title ?? _pages[_at.Page].Title;
        AskReset(Loc.T($"恢复“{title}”的默认设置", $"Restore the defaults of {title}"), ChangedRows(), _pages[_at.Page].Keeps, Loc.T("恢复默认", "Restore defaults"), everything: false);
    }
    internal void ResetEverything(string keeps) =>
        AskReset(Loc.T("全部恢复默认", "Restore all defaults"), [.. Everything().Where(IsRestored)], keeps, Loc.T("全部恢复", "Restore all"), everything: true);

    private void AskReset(string title, List<RowSpec> changed, string? keeps, string action, bool everything)
    {
        var rows = changed.Where(row => row.KeepReason is null).ToList(); bool themes = everything && ThemesRemember(); int count = rows.Count + (themes ? 1 : 0);
        string[] notes = [.. changed.Select(row => row.KeepReason).Append(keeps).OfType<string>().Distinct()];
        if (count == 0) { Toast(notes.FirstOrDefault() ?? Loc.T("全部设置均为默认值", "Every setting is at its default")); return; }
        if (!Confirm(title, string.Join("\n", notes), action, danger: everything, subject: ResetList(rows, everything, themes))) return;
        Restore(rows, Loc.T($"已恢复 {count} 项", count == 1 ? "1 setting restored" : $"{count} settings restored"), everything);
    }
    // Whether another theme keeps application colors or a clock the user chose under it (ThemeChoices).
    private bool ThemesRemember() => S.ThemeChoices.Any(theme => theme.Key != PanelThemes.NormalizeId(S.PanelTheme)
        && (theme.Value.Apps.Values.Any(app => app.Theme.Length + app.Warning.Length + app.Critical.Length > 0)
            || ThemeClock(new DeckSettings { PanelTheme = theme.Key }) is var own && (own.ClockStyle != theme.Value.ClockStyle || own.ClockColor != theme.Value.ClockColor
                || own.ClockColor == ClockColor.Custom && !string.Equals(own.ClockCustomColor, theme.Value.ClockCustomColor, StringComparison.OrdinalIgnoreCase))));

    // everything: what was changed under each theme is forgotten too, or the theme gone back to would bring it back.
    private void Restore(IReadOnlyList<RowSpec> rows, string said, bool everything = false)
    {
        // A row that covers others (a size's presets) restores those.
        var all = rows.SelectMany(row => row.Value is not null ? [row] : row.Covers.Select(id => _rows.GetValueOrDefault(id)).OfType<RowSpec>()).Distinct().ToList();
        var before = all.Select(row => (row, ValueOf(row))).ToList(); var was = S;
        Action<DeckSettings>? forget = everything ? s => s.ThemeChoices = [] : null;
        // A default can follow another row (the clock's follow the theme), so each is asked for as the settings stand by then.
        SetRows(all.Select(row => (row, (Func<DeckSettings, object?>)(s => DefaultIn(row, s)))), forget, forget);
        Toast(said, () => SetRows(before.Select(one => (one.row, (Func<DeckSettings, object?>)(_ => one.Item2))), after: s => PutBack(s, was, all)));
    }
    // What choosing a theme or a display brings along, as it was before a restore.
    internal static void PutBack(DeckSettings settings, DeckSettings was, IReadOnlyList<RowSpec> rows)
    {
        var kept = was.Copy(); settings.ThemeChoices = kept.ThemeChoices;
        if (rows.Any(row => row.Id == "panelTheme")) ThemeChoices.From(kept).ApplyTo(settings);
        if (rows.Any(row => row.Page == SettingsPage.Profiles)) { settings.Display = kept.Display; settings.DisplayMonitors = kept.DisplayMonitors; }
    }

    // What a restore changes, each with its present value and its default.
    // themes: what other themes keep (ThemesRemember) goes too.
    internal FrameworkElement ResetList(IReadOnlyList<RowSpec> rows, bool byPage, bool themes = false)
    {
        var panel = new StackPanel(); int count = rows.Count + (themes ? 1 : 0);
        var lead = TextLine(Loc.T($"以下 {count} 项会恢复为默认值：", count == 1 ? "This setting goes back to its default:" : $"These {count} settings go back to their defaults:"), 12.5, TextSecondary); lead.TextWrapping = TextWrapping.Wrap; lead.Margin = new Thickness(0, 0, 0, 8); panel.Children.Add(lead);
        var list = new StackPanel { Margin = new Thickness(0, 0, 8, 0) }; SettingsPage? page = null;
        void Line(string what, string how)
        {
            var line = new Grid { MinHeight = 34 }; line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 190 });
            var name = TextLine(what, 12.5); name.TextWrapping = TextWrapping.Wrap; name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(0, 6, 12, 6); line.Children.Add(name);
            var change = TextLine(how, 12, TextSecondary); change.TextWrapping = TextWrapping.Wrap; change.TextAlignment = TextAlignment.Right; change.VerticalAlignment = VerticalAlignment.Center; change.Margin = new Thickness(0, 6, 0, 6); Grid.SetColumn(change, 1); line.Children.Add(change);
            if (list.Children.Count > 0 && list.Children[^1] is Grid) list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            list.Children.Add(line);
        }
        foreach (var row in byPage ? rows.OrderBy(row => row.Page) : rows.AsEnumerable())
        {
            if (byPage && page != row.Page) { page = row.Page; var heading = TextLine(_pages[row.Page].Title, 12, TextTertiary); heading.Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 12, 0, 2); list.Children.Add(heading); }
            string kind = KindOf(row, inside: _sub is not null && !byPage), title = row.TitleNow?.Invoke() ?? row.Title;
            Line(kind.Length > 0 ? kind + " › " + title : title, NowWords(row) + " → " + DefaultWords(row));
        }
        if (themes) Line(Loc.T("其他面板主题中选择的应用颜色和时间样式", "App colors and clocks chosen under other panel themes"), Loc.T("已修改 → 主题自带", "Changed → the theme's own"));
        panel.Children.Add(new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = list, MaxHeight = 260, Focusable = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        return panel;
    }

    // What tells rows of the same name apart: the page below they are on, and the group within it.
    private string KindOf(RowSpec row, bool inside = false)
    {
        string? below = inside || row.Sub is null ? null : FindSub(_pages[row.Page], row.Sub)?.Title;
        return string.Join(" › ", new[] { below, row.Of }.Where(part => !string.IsNullOrEmpty(part)));
    }
}
