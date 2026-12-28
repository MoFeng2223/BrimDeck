using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// Choosing the panel's theme: the basic themes, the built-in extensions, and the user's own (the files in the themes folder), which can
// be made, renamed and deleted here. Each card shows the collapsed capsule in its theme, a fixed miniature that does not follow later
// changes to the panel. Choosing a card applies it at once and holds the panel open as a preview; what the user changed under the
// theme being left is kept for it (ThemeChoices).
public sealed partial class SettingsWindow
{
    private FileSystemWatcher? _themeWatcher;
    private DispatcherTimer? _themeReload;
    // A stamp no folder has, so the next check reads the folder.
    private const string UnknownStamp = "?";
    // The themes folder as last read (file names, sizes and times), so an event that changed nothing reads nothing.
    private string _themeStamp = UnknownStamp;
    // Each card's miniature, kept while its theme looks the same (Look: PanelLook.Signature).
    private readonly Dictionary<string, (string Look, FrameworkElement Preview)> _themePreviews = [];

    // Reads the themes folder again if it changed since it was last read, or always. The files are read away from the UI thread, and
    // the page shows the themes it has until then. Of several reads under way only the last one counts.
    private int _themeReading;
    private sealed record ThemesFolder(string Stamp, IReadOnlyList<PanelThemeInfo> Themes);
    private async Task ReadThemes(bool always = false)
    {
        if (always) _themeStamp = UnknownStamp;
        int turn = ++_themeReading; string known = _themeStamp;
        if (await Task.Run(() => ReadThemesFolder(known)) is { } read && turn == _themeReading) TakeThemes(read);
    }
    private static ThemesFolder? ReadThemesFolder(string known)
    {
        // The stamp is taken just before the read, so a write during the read still differs from it.
        string stamp = ThemeFolderStamp();
        if (stamp == known) return null;
        var themes = PanelTheme.ReadFolder();
        // What the cards ask of each theme first is worked out here too.
        foreach (var theme in themes) if (theme.Usable) PanelLook.Signature(theme, PanelThemes.Resolve(theme));
        return new(stamp, themes);
    }
    private void TakeThemes(ThemesFolder read) { _themeStamp = read.Stamp; _app.ThemesRead(read.Themes); RefreshRows(); }

    // Changes a file of the themes folder and reads the folder again, both away from the UI thread. False if it could not be changed,
    // which the page then says.
    private async Task<bool> ChangeThemes(Action change, string failed)
    {
        // A read begun before the change would bring back what was there.
        _themeReading++;
        try { TakeThemes(await Task.Run(() => { change(); return ReadThemesFolder(UnknownStamp)!; })); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { SaveStatus(failed + ex.Message, true); return false; }
        SaveStatus(""); return true;
    }

    // The theme shown. Kept: the chosen file has an error now, and its last good version stays. Missing: the chosen one cannot be found
    // or used (Broken: its file is there, with an error), and the dark theme stands in. Neither can be edited.
    private readonly record struct ThemeNow(string Chosen, PanelThemeInfo Theme, bool Kept, bool Missing, PanelThemeInfo? Broken) { public bool CanEdit => !Kept && !Missing; }
    private ThemeNow ShownTheme()
    {
        string chosen = PanelThemes.NormalizeId(S.PanelTheme); bool kept = PanelTheme.KeptLastGood; var users = PanelTheme.UserThemes;
        bool missing = !kept && chosen != PanelThemes.SystemId && !PanelThemes.IsBuiltIn(chosen) && users.All(theme => !theme.Usable || theme.Id != chosen);
        // A file that carries the chosen id, or is named after it.
        var broken = kept || missing ? users.FirstOrDefault(theme => !theme.Usable && (PanelThemes.NormalizeId(theme.File.Id) == chosen || theme.Path is { } file && PanelThemes.NormalizeId(PanelThemes.FileName(file)) == chosen)) : null;
        return new(chosen, kept || chosen == PanelThemes.SystemId ? PanelTheme.ShownTheme : PanelTheme.Find(chosen), kept, missing, broken);
    }
    private static string ThemeName(string id) => id == PanelThemes.SystemId ? Loc.T("跟随系统", "System") : PanelThemes.IsBuiltIn(id) || PanelTheme.UserThemes.Any(theme => theme.Usable && theme.Id == id) ? PanelTheme.Find(id).DisplayName : id;

    // ---- The cards ----
    private RowSpec ThemeRow() => new RowSpec("panelTheme", Loc.T("面板主题", "Panel theme"))
    {
        Value = Bind(s => PanelThemes.NormalizeId(s.PanelTheme), ChooseTheme), OptionText = now => ThemeName((string)now!),
        OptionWords = [.. PanelThemes.BuiltIns.Select(theme => theme.DisplayName), Loc.T("跟随系统", "System")], Control = ThemeCards
    }.Stacked().Holds(() => PanelTheme.UserThemes.Where(theme => theme.Usable).Select(theme => new Held(theme.DisplayName, theme.Id))).Words("皮肤", "换肤", "浅色", "深色", "当前主题", "更多主题", "skin", "current theme", "more themes")
        .Buttons(Loc.T("重新加载", "Reload"), Loc.T("打开主题文件夹", "Open themes folder"));

    // Shows: what its card (Card) shows; null until it is made.
    private sealed class OwnPlace(Border element) { public Border Element { get; } = element; public object? Shows; public OptionCard? Card; }
    private RowControl ThemeCards(RowSpec row)
    {
        var panel = new StackPanel(); List<(string Id, OptionCard Card)> marks = [];
        CardGrid Cards(string title, FrameworkElement? action = null)
        {
            var head = new DockPanel { Height = 30, Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 6, 0, 0) };
            if (action is not null) { DockPanel.SetDock(action, Dock.Right); head.Children.Add(action); }
            var name = TextLine(title, 12, TextSecondary); name.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(Inked(name));
            var grid = new CardGrid { Row = OptionCardHeight, Margin = new Thickness(0, 4, 0, 2) }; panel.Children.Add(head); panel.Children.Add(grid); return grid;
        }
        OptionCard Make(string id, string name, PanelThemeInfo theme)
        {
            var card = Card("PanelTheme", name, ThemePreview(id, theme), () => { SetRow(row, id); ShowPreview(true); });
            KeepPreview(card.Button); AutomationProperties.SetName(card.Button, Loc.T("面板主题 ", "Panel theme ") + name); AutomationProperties.SetAutomationId(card.Button, "panel-theme-" + id);
            return card;
        }
        void Put(CardGrid grid, string id, string name) { var card = Make(id, name, PanelThemes.BuiltIn(id) ?? PanelTheme.ShownTheme); card.Mark(id == ShownTheme().Chosen); marks.Add((id, card)); grid.Children.Add(card.Element); }

        var basics = Cards(Loc.T("基础", "Basics"));
        Put(basics, PanelThemes.SystemId, Loc.T("跟随系统", "System"));
        foreach (var theme in PanelThemes.BuiltIns.Where(theme => theme.Kind == PanelThemeKind.Basic)) Put(basics, theme.Id, theme.DisplayName);
        var more = Cards(Loc.T("更多主题", "More themes"));
        foreach (var theme in PanelThemes.BuiltIns.Where(theme => theme.Kind == PanelThemeKind.Extension)) { more.Expected++; Later(() => Put(more, theme.Id, theme.DisplayName)); }

        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(ActionButton(Loc.T("重新加载", "Reload"), async () => { await ReadThemes(always: true); Toast(Loc.T("已重新加载主题文件", "Theme files reloaded")); }));
        actions.Children.Add(ActionButton(Loc.T("打开主题文件夹", "Open themes folder"), OpenThemeFolder));
        foreach (Button button in actions.Children) { button.FontSize = 12; button.VerticalAlignment = VerticalAlignment.Center; }
        ((Button)actions.Children[^1]).Margin = new Thickness(0, 0, -11, 0);
        ((Button)actions.Children[^1]).ToolTip = Loc.T("主题文件放在这里：*.json，或子文件夹中的 theme.json。", "Theme files live here: *.json, or theme.json in a subfolder.");
        var own = Cards(Loc.T("自定义", "Custom"), actions);
        var facts = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }; panel.Children.Add(facts);

        IReadOnlyList<PanelThemeInfo>? listed = null; object? told = null; int round = 0;
        // Each own theme keeps its place in the grid, by its file, and its card as long as it shows the same.
        var places = new Dictionary<string, OwnPlace>(StringComparer.OrdinalIgnoreCase); var adding = new Border { MinHeight = OptionCardHeight };
        static (string, string, string) Shown(PanelThemeInfo theme) => (theme.Id, theme.DisplayName, PanelLook.Signature(theme, PanelThemes.Resolve(theme)));
        void List(List<PanelThemeInfo> themes)
        {
            foreach (var gone in places.Keys.Except(themes.Select(theme => theme.Path!), StringComparer.OrdinalIgnoreCase).ToList()) { own.Children.Remove(places[gone].Element); places.Remove(gone); }
            var due = new Queue<(OwnPlace Place, PanelThemeInfo Theme, object Shows)>();
            for (int i = 0; i < themes.Count; i++)
            {
                if (!places.TryGetValue(themes[i].Path!, out var place)) places[themes[i].Path!] = place = new(new Border { MinHeight = OptionCardHeight });
                var shows = Shown(themes[i]); if (!shows.Equals(place.Shows)) due.Enqueue((place, themes[i], shows));
                if (i < own.Children.Count && own.Children[i] == place.Element) continue;
                own.Children.Remove(place.Element); own.Children.Insert(i, place.Element);
            }
            // The card that makes a theme stands at the end, where the new theme takes its place.
            if (adding.Parent is null) own.Children.Add(adding);
            // One card at a time, each with its miniature, between the frames: a folder can hold any number of themes. A card that changed
            // stays until the new one is there.
            int turn = ++round;
            void Next()
            {
                // The folder was read again meanwhile.
                if (turn != round) return;
                if (!due.TryDequeue(out var next)) { adding.Child ??= NewThemeCard(); return; }
                var (place, theme, shows) = next; bool focused = place.Element.IsKeyboardFocusWithin; if (focused) RememberFocus();
                var card = Make(theme.Id, theme.DisplayName, theme); card.Mark(theme.Id == ShownTheme().Chosen);
                place.Element.Child = OwnThemeCard(card.Button, theme); place.Shows = shows; place.Card = card; if (focused) RestoreFocus();
                Later(Next);
            }
            Later(Next);
            // Miniatures of themes no longer there are let go.
            var kept = themes.Select(theme => theme.Id).ToHashSet();
            foreach (var key in _themePreviews.Keys.Where(key => !PanelThemes.IsBuiltIn(key) && key != PanelThemes.SystemId && !kept.Contains(key)).ToList()) _themePreviews.Remove(key);
        }
        return new(panel, () =>
        {
            var users = PanelTheme.UserThemes;
            if (!ReferenceEquals(users, listed)) { listed = users; List([.. users.Where(theme => theme.Usable)]); }
            var now = ShownTheme();
            foreach (var (id, card) in marks) card.Mark(id == now.Chosen);
            foreach (var place in places.Values) if (place.Shows is (string id, string, string)) place.Card!.Mark(id == now.Chosen);
            var facing = (now, users, PanelTheme.DraftOf(now.Theme.Id)?.Count);
            if (facing.Equals(told)) return;
            told = facing; facts.Children.Clear();
            foreach (var line in ThemeFacts(now, users)) facts.Children.Add(line);
        });
    }

    // Choosing a theme, and what goes with it: what the user changed under the theme being left is kept for it, and the theme chosen
    // brings back what was changed under it, or else its own app colors and suggested clock (PanelThemes.SwitchTheme).
    private static void ChooseTheme(DeckSettings settings, string id)
        => PanelThemes.SwitchTheme(settings, settings.PanelTheme, PanelTheme.Current, id, PanelThemes.Resolve(PanelTheme.Find(id)));

    // A card's picture: the miniature at once where it was drawn before, else its place, which it fills a moment later.
    private Border ThemePreview(string card, PanelThemeInfo theme)
    {
        var place = new Border { Height = CompactStylePreview.ThemeHeight };
        bool system = card == PanelThemes.SystemId;
        var palette = PanelThemes.Resolve(system ? PanelThemes.BuiltIn(PanelThemes.Dark)! : theme);
        string look = PanelLook.Signature(theme, palette);
        if (_themePreviews.TryGetValue(card, out var kept) && kept.Look == look)
        {
            // The miniature may still belong to a card of the page this one replaces.
            if (kept.Preview.Parent is Border previous) previous.Child = null;
            place.Child = kept.Preview; return place;
        }
        // The collapsed capsule with its quota rings and clock, at its real size, and a corner of the open panel, in this theme's colors.
        Later(place, () =>
        {
            var preview = system ? CompactStylePreview.Theme(palette, PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Light)!)) : CompactStylePreview.Theme(palette);
            _themePreviews[card] = (look, preview); return preview;
        });
        return place;
    }

    // Under the cards: what is wrong with the chosen theme, what it is, where it comes from, and the files that cannot be used.
    private IEnumerable<FrameworkElement> ThemeFacts(ThemeNow now, IReadOnlyList<PanelThemeInfo> users)
    {
        var (_, theme, kept, missing, broken) = now; var file = theme.File;
        RowAction[] Fix() => broken?.Path is { } path ? [(Loc.T("打开主题文件", "Open the theme file"), () => OpenThemeFile(path))] : [(Loc.T("重新加载", "Reload"), () => _ = ReadThemes(always: true))];
        if (kept) yield return ThemeLine(MessageKind.Bad, Loc.T("主题文件有错误，面板暂时保留它上次正确的版本；修正并保存后即可恢复。", "The theme file has an error, and the panel keeps its last good version until the file is fixed and saved."), Fix());
        else if (missing && broken is not null) yield return ThemeLine(MessageKind.Bad, Loc.T("主题文件有错误，暂时显示为深色；修正并保存后即可恢复。", "The theme file has an error, and the dark theme is shown until the file is fixed and saved."), Fix());
        else if (missing) yield return ThemeLine(MessageKind.Bad, Loc.T($"找不到主题“{now.Chosen}”，暂时显示为深色。放回主题文件并重新加载后即可恢复。", $"The theme “{now.Chosen}” was not found, and the dark theme is shown meanwhile. Put the theme file back and reload to restore it."), Fix());
        if (PanelTheme.DraftOf(theme.Id) is { Count: var count } && now.CanEdit)
            yield return ThemeLine(MessageKind.Caution, Loc.T($"“{theme.DisplayName}”有 {count} 项修改尚未保存。", $"{theme.DisplayName}: {Unsaved(count)}."), (Loc.T("前往保存", "Go and save"), () => Go(new(SettingsPage.Look, Sub: "theme"))));
        if (now.Chosen == PanelThemes.SystemId)
            yield return ThemeLine(MessageKind.Plain, Loc.T($"跟随 Windows 的应用主题，在深色与浅色之间切换。当前：{theme.DisplayName}。", $"Follows the Windows app theme, switching between dark and light. Now: {theme.DisplayName}."));
        else if (!missing)
        {
            if (theme.DisplayDescription.Length > 0) yield return ThemeLine(MessageKind.Plain, theme.DisplayDescription);
            var links = new List<RowAction>();
            if (file.Homepage.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) links.Add(RowAction.Web(Loc.T("主页", "Homepage"), file.Homepage));
            // The file opens on this PC: no mark of leaving for the web.
            if (theme.Path is { } path) links.Add(new(Path.GetFileName(path), () => OpenThemeFile(path)) { Tip = path });
            if (file.Author.Length > 0 || links.Count > 0) yield return ThemeLine(MessageKind.Plain, file.Author.Length > 0 ? Loc.T("作者：", "By ") + file.Author : Loc.T("主题文件：", "Theme file:"), [.. links]);
        }
        // Values the file has wrong that are left out rather than refusing the theme (a hover style it does not know, say).
        foreach (var warning in PanelThemes.Warnings(file)) yield return ThemeLine(MessageKind.Caution, warning);
        foreach (var bad in users.Where(user => !user.Usable))
            yield return ThemeLine(MessageKind.Bad, (bad.Path is { } at ? PanelThemes.DisplayFileName(at) : bad.Id) + Loc.T(" 无法使用：", " cannot be used: ") + bad.Error, bad.Path is { } where && !ReferenceEquals(bad, broken) ? [(Loc.T("打开主题文件", "Open the theme file"), () => OpenThemeFile(where))] : []);
    }
    private WrapPanel ThemeLine(MessageKind kind, string text, params RowAction[] links)
    {
        var line = new WrapPanel();
        var words = TextLine(text, 12, TextSecondary); words.TextWrapping = TextWrapping.Wrap; words.LineHeight = 18; words.Margin = new Thickness(0, 0, text[^1] is ':' ? 6 : text[^1] is '：' ? 0 : 12, 3);
        if (kind != MessageKind.Plain) words.Foreground = UI.Brush(kind == MessageKind.Bad ? _palette.Negative : _palette.CautionText);
        line.Children.Add(words);
        foreach (var one in links) { var link = one.Url is { } url ? WebLink(one.Label, url, size: 12) : TextLink(one.Label, one.Do, 12); link.Margin = new Thickness(0, 0, 12, 3); if (one.Tip is { } tip) link.ToolTip = tip; line.Children.Add(link); }
        return line;
    }

    // The card with a plus. The new theme starts as a copy of the current one and is chosen at once.
    private Button NewThemeCard()
    {
        bool creating = false;
        var create = ActionButton("", async () =>
        {
            if (creating) return;
            creating = true;
            // The theme on screen, which is the last good version while the chosen file has an error.
            var current = PanelTheme.ShownTheme; string path = "";
            // A theme with a night look starts from its day look and carries its night look along, whichever is on screen.
            var palette = current.File.Night is null ? PanelTheme.Current : PanelThemes.Resolve(current);
            bool made = await ChangeThemes(() => path = PanelThemes.CreateFromTemplate(PanelTheme.Folder, palette, current.BuiltIn ? current.Id : null, current.File), Loc.T("无法创建主题文件：", "Could not create the theme file: "));
            creating = false; if (!made) return;
            // The new theme copies the current one, so it starts with what was changed under the current one.
            ChooseOwnTheme(path); Toast(Loc.T($"已创建并切换到“{PanelTheme.ShownTheme.DisplayName}”", $"{PanelTheme.ShownTheme.DisplayName} created and chosen"));
        });
        create.ToolTip = Loc.T("把当前主题的全部颜色写入一个新的自定义主题，并切换到它。", "Writes every color of the current theme into a new custom theme and switches to it.");
        create.Style = (Style)FindResource("SettingsAddCard"); create.Content = null;
        var name = CardName(Loc.T("以当前主题新建", "New from current theme")); name.Text.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextSecondary"); create.Tag = name;
        AutomationProperties.SetName(create, Loc.T("以当前主题新建主题", "New theme from current theme"));
        return create;
    }
    // Chooses a theme file just written to the folder, keeping what was changed under the theme being left. Its id, or null where the file
    // cannot be used.
    private string? ChooseOwnTheme(string path)
    {
        var id = PanelTheme.UserThemes.FirstOrDefault(t => t.Usable && string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase))?.Id;
        if (id is not null) Change(s => { var kept = ThemeChoices.From(s); ChooseTheme(s, id); kept.ApplyTo(s); });
        return id;
    }

    // A user theme's card with what only a user's theme has. Its name renames the theme when clicked: a text box takes its place, Enter
    // or leaving it renames the file's theme (its name only, PanelThemes.RenameFile), Esc keeps the name. Each card renames its own
    // file, so choosing another card meanwhile still renames this one. On the picture's top right corner, shown while the pointer is on
    // the card or the button has focus, a delete button asks first.
    private Grid OwnThemeCard(RadioButton card, PanelThemeInfo theme)
    {
        var path = theme.Path!;
        var cell = new Grid(); cell.Children.Add(card); card.Tag = null;
        var row = new Grid { Height = 30, VerticalAlignment = VerticalAlignment.Bottom };
        var line = CardName(theme.DisplayName); var label = line.Text;
        var name = new Button { Content = line, Style = (Style)FindResource("SettingsCrumb"), FocusVisualStyle = (Style)FindResource("SettingsCaptionFocus"), HorizontalAlignment = HorizontalAlignment.Center, Cursor = System.Windows.Input.Cursors.IBeam,
            ToolTip = Loc.T($"{theme.DisplayName}（单击重命名）", $"{theme.DisplayName} (click to rename)") };
        // As the names within the other cards: the primary color while the card is chosen or the pointer is on it.
        void Tint() => name.SetResourceReference(ForegroundProperty, card.IsChecked == true || cell.IsMouseOver ? "SettingsTextPrimary" : "SettingsTextSecondary");
        Tint(); card.Checked += (_, _) => Tint(); card.Unchecked += (_, _) => Tint(); cell.MouseEnter += (_, _) => Tint(); cell.MouseLeave += (_, _) => Tint();
        name.MouseEnter += (_, _) => label.TextDecorations = TextDecorations.Underline; name.MouseLeave += (_, _) => label.TextDecorations = null;
        AutomationProperties.SetName(name, Loc.T("重命名主题 ", "Rename theme ") + theme.DisplayName);
        // The text box, made when the name is clicked.
        TextBox? editing = null;
        void Finish(bool keep)
        {
            if (editing is not { } box) return;
            editing = null;
            string text = box.Text.Trim();
            row.Children.Remove(box); name.Visibility = Visibility.Visible;
            if (!keep || text.Length == 0 || text == theme.DisplayName) return;
            label.Text = text; _ = Rename();
            async Task Rename() { if (!await ChangeThemes(() => PanelThemes.RenameFile(path, text), Loc.T("无法重命名主题：", "Could not rename the theme: "))) label.Text = theme.DisplayName; }
        }
        name.Click += (_, _) =>
        {
            var box = editing = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 26, FontSize = 12, Padding = new Thickness(6, 0, 6, 0), TextAlignment = TextAlignment.Center, MaxLength = 60, Text = theme.DisplayName };
            AutomationProperties.SetName(box, Loc.T("主题名称", "Theme name"));
            box.KeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter) { Finish(true); card.Focus(); e.Handled = true; }
                else if (e.Key == System.Windows.Input.Key.Escape) { Finish(false); card.Focus(); e.Handled = true; }
            };
            box.LostKeyboardFocus += (_, _) => Finish(true);
            name.Visibility = Visibility.Collapsed; row.Children.Add(box); box.UpdateLayout();
            box.Focus(); box.SelectAll();
        };
        row.Children.Add(name); cell.Children.Add(row);

        var delete = GlyphButton("M 2,3.5 H 12 M 5.2,3.5 V 2 H 8.8 V 3.5 M 3.3,3.5 L 4,12 H 10 L 10.7,3.5", 14, 14, Loc.T("删除主题", "Delete theme"), () =>
        {
            if (Confirm(Loc.T("删除主题", "Delete theme"),
                Loc.T($"确定删除“{theme.DisplayName}”吗？主题文件会移到回收站，为它记住的配色也会一并清除。", $"Delete “{theme.DisplayName}”? The theme file goes to the Recycle Bin, and the colors remembered for it are cleared."),
                Loc.T("删除", "Delete")))
                _ = DeleteOwnTheme(theme);
        });
        AutomationProperties.SetName(delete, Loc.T("删除主题 ", "Delete theme ") + theme.DisplayName);
        var corner = new Border { Child = delete, Width = 28, Height = 28, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0), Opacity = 0 };
        void Show() => corner.Opacity = cell.IsMouseOver || delete.IsKeyboardFocused ? 1 : 0;
        cell.MouseEnter += (_, _) => Show(); cell.MouseLeave += (_, _) => Show();
        delete.GotKeyboardFocus += (_, _) => Show(); delete.LostKeyboardFocus += (_, _) => Show();
        cell.Children.Add(corner);
        return cell;
    }

    // A theme in its own folder (theme.json) takes the folder with it; a single file goes alone (PanelThemes.DeletionTarget). The theme in use gives way to the dark
    // theme first, and the theme's saved choices go with it.
    private async Task DeleteOwnTheme(PanelThemeInfo theme)
    {
        var path = theme.Path!;
        if (PanelThemes.DeletionTarget(PanelTheme.Folder, path) is not { } target || !await Task.Run(() => Native.RecycleBin.Send(target)))
        { SaveStatus(Loc.T("无法删除主题文件：", "Could not delete the theme file: ") + path, true); return; }
        string id = theme.Id;
        PanelTheme.Discard(id);
        Change(s =>
        {
            if (PanelThemes.NormalizeId(s.PanelTheme) == id) ChooseTheme(s, PanelThemes.Dark);
            PanelThemes.ForgetTheme(s, id);
        });
        SaveStatus(""); await ReadThemes(always: true); Toast(Loc.T("已把主题文件移到回收站", "The theme file is in the Recycle Bin"));
    }

    // ---- A theme with a night look ----
    // Whether it follows Windows' dark and light mode, and otherwise when its day begins and ends, in half hours. Both are one setting
    // (DeckSettings.ThemeDaylight). The theme's own choice is saved as no setting, so a later change to the theme's mode or hours still
    // reaches those who never moved them. While the theme follows Windows the hours stay listed but cannot be changed.
    private RowSpec[] DaylightRows()
    {
        PanelThemeFile File() => ShownTheme().Theme.File;
        bool OwnSystem() => PanelThemes.DaylightModeOf(File()) == DaylightMode.System;
        bool Follows(DeckSettings s) => PanelThemes.DaylightModeOf(File(), s.ThemeDaylight) == DaylightMode.System;
        bool Shown(DeckSettings s) => File().Night is not null;
        string why = Loc.T("只用于带有夜间外观的[主题]，例如“海岛假日”", "Only for a [theme] with a night look, such as Island Holiday");
        // The hours as listed: those last chosen while the theme follows Windows, to go back to.
        (PanelThemeFile File, TimeSpan Day, TimeSpan Night)? listed = null;
        (TimeSpan Day, TimeSpan Night) Hours()
        {
            var file = File();
            if (Follows(S) && listed is { } kept && ReferenceEquals(kept.File, file)) return (kept.Day, kept.Night);
            var hours = PanelThemes.DaylightHours(file, S.ThemeDaylight); listed = (file, hours.Day, hours.Night); return hours;
        }
        string Clock((TimeSpan Day, TimeSpan Night) hours) => !OwnSystem() && hours == PanelThemes.DaylightHours(File()) ? "" : PanelThemes.FormatDaylight(hours.Day, hours.Night);
        // Turned off by the user, the hours listed hold again; restored, the theme's own do. They are read before it is turned on, too: the
        // search turns it on without the page that lists them.
        var follow = SwitchRow("themeFollow", Loc.T("跟随系统深浅", "Follow Windows"), Follows, (s, on) => { var hours = Hours(); s.ThemeDaylight = on ? OwnSystem() ? "" : PanelThemes.SystemDaylight : Clock(hours); });
        string Said((TimeSpan Day, TimeSpan Night) hours) => PanelThemes.FormatTimeOfDay(hours.Day) + Loc.T(" 至 ", " to ") + PanelThemes.FormatTimeOfDay(hours.Night);
        return
        [
            new RowSpec("themeFollow", follow.Title)
            {
                IsSwitch = true, Control = _ => follow.Control!(follow),
                Value = Bind(Follows, (s, on) => s.ThemeDaylight = on ? OwnSystem() ? "" : PanelThemes.SystemDaylight : Clock(PanelThemes.DaylightHours(File())))
            }.ShowIf(Shown, "panelTheme", why).ChooseBy(on => SetRow(follow, on)).Words("夜间", "昼夜", "night look")
                .Help(Loc.T("Windows 使用深色模式时显示夜间外观，浅色模式时显示白天外观；切换时自动渐变。", "The night look is shown while Windows uses dark mode and the day look in light mode; it changes over with a slow fade.")),
            new RowSpec("daytime", Loc.T("白天时段", "Daytime"))
            {
                // Empty while the theme's own hours hold.
                Value = Bind(s => Follows(s) || PanelThemes.DaylightHours(File(), s.ThemeDaylight) == PanelThemes.DaylightHours(File()) ? "" : s.ThemeDaylight,
                    (s, hours) => s.ThemeDaylight = hours.Length > 0 ? hours : Follows(s) || s.ThemeDaylight.Length == 0 ? s.ThemeDaylight : Clock(PanelThemes.DaylightHours(File()))),
                OptionText = now => Said(PanelThemes.DaylightHours(File(), now as string)),
                Control = row => DaytimeControl(Hours, hours => { if (Clock(hours) != S.ThemeDaylight) Change(s => s.ThemeDaylight = Clock(hours)); })
            }.ShowIf(Shown, "panelTheme", why).Need(s => !Follows(s), "themeFollow").Words("夜间", "昼夜", "night look")
                .Help(Loc.T("在这段时间内使用白天外观，其余时间使用夜间外观；到点时自动渐变切换。", "The day look is shown between these times and the night look the rest of the day; it changes over by itself, with a slow fade."))
        ];
    }
    private RowControl DaytimeControl(Func<(TimeSpan Day, TimeSpan Night)> now, Action<(TimeSpan Day, TimeSpan Night)> choose)
    {
        var steps = Enumerable.Range(0, 48).Select(i => TimeSpan.FromMinutes(30 * i)).ToList(); bool filling = false;
        (ComboBox Box, Action<TimeSpan> Show, Func<TimeSpan> Get) Pick(string name)
        {
            // The time stands in the middle of its box and of the list; the list opens on the chosen time, a few rows down.
            var box = new ComboBox { Width = 84, Height = 30, Style = (Style)FindResource("SettingsCombo"), HorizontalContentAlignment = HorizontalAlignment.Center };
            box.DropDownOpened += (_, _) => box.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ShowChosen(box));
            AutomationProperties.SetName(box, name); PopupMotion.Attach(box);
            List<TimeSpan> times = [];
            return (box, value =>
            {
                // A time between the half hours (a theme file's 06:45) is listed as it is, so moving the other box does not round it.
                List<TimeSpan> next = steps.Contains(value) ? steps : [.. steps.Append(value).Order()];
                if (!next.SequenceEqual(times)) box.ItemsSource = (times = next).Select(PanelThemes.FormatTimeOfDay).ToList();
                box.SelectedIndex = times.IndexOf(value);
            }, () => times[Math.Max(0, box.SelectedIndex)]);
        }
        var from = Pick(Loc.T("白天开始", "Day begins")); var to = Pick(Loc.T("夜晚开始", "Night begins"));
        void Update() { filling = true; var (day, night) = now(); from.Show(day); to.Show(night); filling = false; }
        void Chosen()
        {
            if (filling) return;
            // A day of no length would never end.
            if (from.Get() == to.Get()) { Update(); Toast(Loc.T("开始时间和结束时间不能相同", "The day cannot begin and end at the same time")); return; }
            choose((from.Get(), to.Get()));
        }
        from.Box.SelectionChanged += (_, _) => Chosen(); to.Box.SelectionChanged += (_, _) => Chosen();
        var between = TextLine(Loc.T("至", "to"), 12.5, TextSecondary); between.Margin = new Thickness(8, 0, 8, 0); between.VerticalAlignment = VerticalAlignment.Center;
        var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(from.Box); line.Children.Add(Inked(between)); line.Children.Add(to.Box);
        return new(line, Update);
    }

    // Scrolls an open list so its chosen item stands about a third of the way down, with the times before it in view.
    private static void ShowChosen(ComboBox box)
    {
        if (box.ItemContainerGenerator.ContainerFromIndex(box.SelectedIndex) is not FrameworkElement item
            || FindParent<ScrollViewer>(item) is not { } scroll) return;
        double top = item.TransformToAncestor(scroll).Transform(new Point()).Y + scroll.VerticalOffset;
        scroll.ScrollToVerticalOffset(Math.Max(0, top - (scroll.ViewportHeight - item.ActualHeight) / 3));
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        for (var node = System.Windows.Media.VisualTreeHelper.GetParent(child); node is not null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
            if (node is T found) return found;
        return null;
    }

    // ---- The files ----
    private void OpenThemeFolder()
    {
        string folder = PanelTheme.Folder;
        OpenOutside(() => { Directory.CreateDirectory(folder); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true }); });
    }
    private void OpenThemeFile(string path) => OpenOutside(() =>
    {
        if (!File.Exists(path)) throw new FileNotFoundException(Loc.T("主题文件不存在：", "The theme file does not exist: ") + path);
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        // No program is set for .json files.
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = true }); }
    });
    // Opens something in another program, whose start the window does not wait for.
    private async void OpenOutside(Action open)
    {
        try { await Task.Run(open); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException) { SaveStatus(ex.Message, true); }
    }

    // The panel theme changed without this page, or Windows switched between light and dark (the line under the cards says which one holds). Other pages
    // that show theme colors (default color swatches, clock and collapsed previews) are built again.
    internal void PanelThemeChanged(bool onlyThemePage = false)
    {
        if (!IsLoaded) return;
        // The color choices of these two are made with the theme's own colors; every other page follows with its rows.
        if (!onlyThemePage && _at.Page is SettingsPage.Usage or SettingsPage.Monitor) Rebuild(); else SettingsChanged();
    }

    // Names, sizes and times of the files LoadFolder reads: a file's content cannot change without one of them changing.
    private static string ThemeFolderStamp()
    {
        try
        {
            var folder = new DirectoryInfo(PanelTheme.Folder);
            if (!folder.Exists) return "";
            return string.Join("|", folder.EnumerateFiles("*.json").Concat(folder.EnumerateDirectories().Select(dir => new FileInfo(Path.Combine(dir.FullName, "theme.json"))).Where(file => file.Exists))
                .OrderBy(file => file.FullName, StringComparer.OrdinalIgnoreCase).Select(file => $"{file.FullName}:{file.Length}:{file.LastWriteTimeUtc.Ticks}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Guid.NewGuid().ToString(); }
    }

    // Saving a theme file while the page is shown reloads the themes, so one can be edited with the panel beside it; editors write a file in several steps, so changes are
    // gathered for a moment first.
    private async void WatchThemeFolder(bool on)
    {
        _watchThemes = on;
        if (!on) { _themeWatcher?.Dispose(); _themeWatcher = null; _themeReload?.Stop(); return; }
        if (_themeWatcher is not null || _watchStarting) return;
        if (_themeReload is null)
        {
            _themeReload = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
            _themeReload.Tick += (_, _) => { _themeReload.Stop(); if (IsLoaded) _ = ReadThemes(); };
        }
        _watchStarting = true;
        var made = await Task.Run(MakeThemeWatcher);
        _watchStarting = false;
        // The page was left while the watcher was being made.
        if (_watchThemes) _themeWatcher = made; else made?.Dispose();
    }
    private bool _watchThemes, _watchStarting;
    private FileSystemWatcher? MakeThemeWatcher()
    {
        try
        {
            Directory.CreateDirectory(PanelTheme.Folder);
            void Restart() { _themeReload!.Stop(); if (_watchThemes) _themeReload.Start(); }
            var watcher = new FileSystemWatcher(PanelTheme.Folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
            void Changed(object? _, FileSystemEventArgs e)
            {
                if (!e.FullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && e.ChangeType != WatcherChangeTypes.Deleted && e.ChangeType != WatcherChangeTypes.Renamed) return;
                Dispatcher.BeginInvoke(Restart);
            }
            watcher.Changed += Changed; watcher.Created += Changed; watcher.Deleted += Changed; watcher.Renamed += Changed;
            // A burst of changes can overflow the watcher's buffer, and a removed folder stops it; a new one is made and
            // whatever was missed is read.
            watcher.Error += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (!ReferenceEquals(_themeWatcher, watcher)) return;
                _themeWatcher = null; watcher.Dispose(); _themeStamp = UnknownStamp;
                if (_at.Page == SettingsPage.Look) WatchThemeFolder(true);
                Restart();
            });
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
