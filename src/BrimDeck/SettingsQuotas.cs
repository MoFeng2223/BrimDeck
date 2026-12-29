using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// The list of the applications of the AI usage: each a row that opens its page, moved by its handle, with the switch that shows it in
// the panel; and the lists an application's quota source and usage source are chosen from.
public sealed partial class SettingsWindow
{
    private const double UsageAppHeight = 51;

    private RowSpec AppListRow() => new RowSpec("usageApps", "").Body(() =>
    {
        var list = new StackPanel(); var rows = new Dictionary<Guid, (Border Row, Action Update)>();
        var none = TextLine(Loc.T("还没有应用。单击“添加应用”，选择要显示额度的 AI 工具。", "No apps yet. Click Add app and choose an AI tool whose quota to show."), 13, TextSecondary);
        none.TextWrapping = TextWrapping.Wrap; none.TextAlignment = TextAlignment.Center; none.Margin = new Thickness(0, 18, 0, 18);
        // A row stays while its application does, so a change made elsewhere takes nothing away from the others. A long list is made a few
        // rows at a time, its whole height kept from the start.
        var rest = new RestOfList(this, Next, () => UpdateDividers(list)); _live.Add(Fill); return list;
        void Fill()
        {
            foreach (var gone in rows.Keys.Except(S.Apps.Select(app => app.InstanceId)).ToList()) rows.Remove(gone);
            foreach (var made in rows.Values) made.Update();
            List<UIElement> wanted = S.Apps.Count == 0 ? [none] : [.. S.Apps.Where(app => rows.ContainsKey(app.InstanceId)).Select(app => rows[app.InstanceId].Row)];
            if (!list.Children.Cast<UIElement>().SequenceEqual(wanted)) { list.Children.Clear(); foreach (var row in wanted) list.Children.Add(row); UpdateDividers(list); }
            list.MinHeight = S.Apps.Count * UsageAppHeight;
            if (rows.Count < S.Apps.Count) rest.Go();
        }
        bool Next()
        {
            int at = S.Apps.FindIndex(app => !rows.ContainsKey(app.InstanceId)); if (at < 0) return false;
            var made = rows[S.Apps[at].InstanceId] = UsageAppRow(S.Apps[at], () => list); made.Update(); list.Children.Insert(at, made.Row);
            return rows.Count < S.Apps.Count;
        }
    });

    private (Border Row, Action Update) UsageAppRow(AppEntry app, Func<Panel> list)
    {
        var id = app.InstanceId; string key = id.ToString("N");
        var line = new Grid { Background = Brushes.Transparent };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var handle = new GripHandle { Width = 20, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, Child = Grip(TextTertiary), Margin = new Thickness(-6, 0, 2, 0) }; line.Children.Add(handle);

        var icon = new Border { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false }; // As Stroke: a picture 27.5 pixels high stood off the middle.
        var name = TextLine("", 14); name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(12, 0, 9, 0);
        var dot = new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false, SnapsToDevicePixels = false };
        var state = TextLine("", 12.5, TextSecondary); state.VerticalAlignment = VerticalAlignment.Center; state.Margin = new Thickness(12, 0, 10, 0);
        var arrow = Stroke("M 1,1 L 5,5 L 1,9", 6, 10, TextSecondary);
        var content = new Grid();
        // The name gives way to what stands beside it.
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) content.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var named = new DockPanel { LastChildFill = true, HorizontalAlignment = HorizontalAlignment.Left }; DockPanel.SetDock(dot, Dock.Right); named.Children.Add(dot); named.Children.Add(Inked(name));
        FrameworkElement[] parts = [icon, named, Inked(state), arrow]; for (int i = 0; i < parts.Length; i++) { Grid.SetColumn(parts[i], i); content.Children.Add(parts[i]); }
        var open = ActionButton("", () => Go(new(SettingsPage.Usage, "apps", key))); Lined(open, content); open.HorizontalContentAlignment = HorizontalAlignment.Stretch; open.Height = 42; open.Padding = new Thickness(8, 0, 10, 0); open.Margin = new Thickness(0, 0, 10, 0);
        AutomationProperties.SetAutomationId(open, "app-" + key); Grid.SetColumn(open, 1); line.Children.Add(open);

        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetAutomationId(toggle, "enabled-" + key);
        ToolTipService.SetShowOnDisabled(toggle, true); Grid.SetColumn(toggle, 2); line.Children.Add(toggle);
        bool filling = false;
        void Switch(object sender, RoutedEventArgs e) { if (!filling) Change(s => { if (s.Entry(id) is { } now) now.Enabled = toggle.IsChecked == true; }); }
        toggle.Checked += Switch; toggle.Unchecked += Switch;

        var row = new Border { Child = line, Height = UsageAppHeight, BorderBrush = UI.Brush(_palette.RowDivider), Tag = id, RenderTransform = new TranslateTransform() };
        AttachDrag(handle, app.Name, list, UsageAppHeight, rows => Change(s => s.Apps = SettingsSorting.Reorder(s.Apps, one => one.InstanceId, rows)));
        ProviderId? drawn = null;
        return (row, () =>
        {
            if (S.Entry(id) is not { } now) return;
            if (drawn != now.QuotaSource) { drawn = now.QuotaSource; icon.Child = SourceIcon(now.QuotaSource, 22); }
            name.Text = now.Name; name.ToolTip = null; dot.Fill = UI.Brush(PanelTheme.AppTheme(now)); state.Text = Lacking(now);
            AutomationProperties.SetName(open, now.Name + (state.Text.Length > 0 ? Loc.T("，", ", ") + state.Text : "")); AutomationProperties.SetName(toggle, Loc.T("显示 ", "Show ") + now.Name);
            bool blocked = !now.Enabled && S.ShownAppsFull;
            filling = true; toggle.IsChecked = now.Enabled; filling = false; toggle.IsEnabled = !blocked; toggle.ToolTip = blocked ? TooManyApps.Text : null;
        });
    }

    // What an application still needs before its quota can be read, in a word.
    private string Lacking(AppEntry app)
    {
        bool login = ProviderCatalog.HasLogin(app.QuotaSource), key = !ProviderCatalog.IsBuiltIn(app.QuotaSource) && app.QuotaSource != ProviderId.Custom;
        if (_browserLogins.ContainsKey(app.InstanceId)) return Loc.T("正在登录", "Signing in");
        if (key && ProviderCatalog.NeedsSite(app.QuotaSource) && app.Site.Length == 0) return Loc.T("未填写站点地址", "No site address");
        if (key && app.SecretRevision != Guid.Empty || app.QuotaSource == ProviderId.Copilot || login && SignedIn(app) != false) return "";
        return login ? Loc.T("未登录", "Not signed in") : key ? Loc.T("未填写密钥", "No key") : "";
    }

    // ---- Adding one ----
    private DropDownButton? _addApp;
    private FrameworkElement AddAppButton()
    {
        string text = Loc.T("添加应用", "Add app");
        var button = _addApp = new DropDownButton { Style = (Style)FindResource("SettingsOutlineButton"), FontSize = 12.5, Height = 30, Padding = new Thickness(13, 0, 13, 0) }; Lined(button, PlusMark(text));
        AutomationProperties.SetName(button, text); button.Click += (_, _) => { if (button.CloseMenu is { } close) close(); else OpenAddMenu(null); };
        return button;
    }
    // The sources to choose the new application from. offered: the one a search led here for, which Enter adds.
    private void OpenAddMenu(ProviderId? offered)
    {
        if (_addApp is not { IsLoaded: true, IsEnabled: true } button) return;
        using var fonts = OwnFonts();
        var search = new SourceSearch(ProviderCatalog.Sources, AppPresets.Name); var added = S.Apps.Select(app => app.QuotaSource).ToHashSet();
        var (items, options) = SourceOptions(ProviderCatalog.Sources, AppPresets.Name, quota: true, null, source => { button.CloseMenu?.Invoke(); PopupMotion.AfterClose(() => AddUsageApp(source)); },
            source => string.Join(Loc.T("。", ". "), new[] { AboutSource(source), added.Contains(source) ? Loc.T("已添加，可以再添加一个账号", "Added; another account can be added") : null }.OfType<string>()) is { Length: > 0 } about ? about : null, icons: true);
        var first = offered is { } asked ? options[asked] : null;
        if (first is not null) first.Background = UI.Brush(Inset);
        SearchMenu(button, Loc.T("搜索应用", "Search apps"), 300, items, first, text => search.Find(text).Select(source => options[source]), offered: first)();
    }
    // Leads to the list the application is added from, with it in view.
    private void OfferApp(ProviderId source)
    {
        Go(new(SettingsPage.Usage, "apps"));
        // A menu closes as the page under it scrolls, so the page stands at its top first.
        WhenShown(() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (_at.Page != SettingsPage.Usage || _at.Sub is not null) return; StopScroll(); _scroll.ScrollToTop(); _scroll.UpdateLayout(); OpenAddMenu(source); }));
    }
    // Adds an application and opens its page, where it is signed in to. With the AI usage off, its page in the panel is switched on.
    private void AddUsageApp(ProviderId source)
    {
        // Past the display limit a new app is added switched off.
        bool off = !Features.IsOn(S, SettingsPage.Usage), full = S.ShownAppsFull; string name = AppPresets.Name(source);
        var app = new AppEntry { QuotaSource = source, UsageSource = ProviderCatalog.UsageBeside(source), Enabled = !full, LoginRevision = ProviderCatalog.HasLogin(source) ? Guid.NewGuid() : Guid.Empty, Script = source == ProviderId.Custom ? ProviderScripts.Example : "" };
        var id = app.InstanceId; string sub = id.ToString("N");
        Change(s => { if (off) s.UsagePage = true; s.Apps.Add(app); });
        Go(new(SettingsPage.Usage, "apps", sub));
        Toast((off ? Loc.T($"已开启 AI 用量，并添加“{name}”", $"AI usage turned on and {name} added") : Loc.T($"已添加“{name}”", $"{name} added"))
            + (full ? Loc.T($"。已显示 {AppPresets.MaximumShownApps} 个应用，它暂不显示", $". {AppPresets.MaximumShownApps} apps are shown already, so it is not shown for now") : ""), () =>
        {
            if (S.Entry(id) is null) return;
            CancelSignIn(id); if (_at.Page == SettingsPage.Usage && _at.Sub == sub) Go(new(SettingsPage.Usage, "apps"));
            Change(s => { s.Apps.RemoveAll(one => one.InstanceId == id); if (off) s.UsagePage = false; });
        });
    }

    // What the search finds of the applications: those added, then every source not added yet. A source that is no application
    // here but counts the usage of one is in use: it is found where it is that, at the application's usage source.
    private IEnumerable<Findable> FindableApps()
    {
        string place = Loc.T("应用", "Apps"); bool off = !Features.IsOn(S, SettingsPage.Usage); string? unused = off ? OffWords(SettingsPage.Usage) : null;
        foreach (var app in S.Apps)
        {
            var id = app.InstanceId; var source = app.QuotaSource; bool full = !app.Enabled && S.ShownAppsFull;
            yield return new(app.Name, SettingsPage.Usage, FoundKind.Thing, place, () => Go(new(SettingsPage.Usage, "apps", id.ToString("N"))))
            {
                Id = id.ToString("N"), Words = [AppPresets.Name(source), .. SourceSearch.Aliases(source).Except(Former(source))], Earlier = Former(source), Icon = () => SourceIcon(source, 24), More = 2,
                State = () => unused ?? (full ? TooManyApps.Text : Lacking(app)),
                Switch = new(Loc.T("显示 ", "Show ") + app.Name, () => app.Enabled, on => Change(s => { if (s.Entry(id) is { } now) now.Enabled = on; }), () => !off && !full)
            };
        }
        string usage = Loc.T("用量来源", "Usage source");
        foreach (var source in ProviderCatalog.Sources.Except(S.Apps.Select(app => app.QuotaSource)))
        {
            var counted = S.Apps.Where(app => app.UsageSource == source).ToList();
            foreach (var app in counted)
            {
                string row = AppRowId(app.InstanceId, "use");
                yield return new(AppPresets.Name(source), SettingsPage.Usage, FoundKind.Thing, string.Join(" › ", place, app.Name, usage), () => Go(new(SettingsPage.Usage, Row: row)))
                { Id = row, Words = [.. SourceSearch.Aliases(source).Except(Former(source))], Earlier = Former(source), Icon = () => SourceIcon(source, 24), More = 1, State = () => unused };
            }
            if (counted.Count > 0) continue;
            yield return new(AppPresets.Name(source), SettingsPage.Usage, FoundKind.Thing, place, () => OfferApp(source))
            {
                Words = [.. SourceSearch.Aliases(source).Except(Former(source))], Earlier = Former(source), Icon = () => SourceIcon(source, 24), More = 1,
                State = () => Loc.T("未添加", "Not added") + (unused is null ? "" : Loc.T("，", ", ") + unused), Button = (off ? Loc.T("开启并添加", "Turn on and add") : Loc.T("添加", "Add"), () => AddUsageApp(source))
            };
        }
    }

    // What a source was called before: found by it, and said to be its earlier name.
    private static string[] Former(ProviderId source) => source == ProviderId.Cursor ? ["Cursor"] : [];

    private FrameworkElement SourceIcon(ProviderId source, double size)
    {
        string name = ProviderCatalog.Name(source);
        return _app.Notices is { } center ? NoticeAppIcon(name, AgentIcons.For(source), size, center) : NoticeLetter.Plate(name, size, (Color)ColorConverter.ConvertFromString(_palette.Accent), iconRef: AgentIcons.For(source));
    }

    // ---- Where the quota and the usage come from ----
    private (DropDownButton Button, Action Update) SourceSelector(AppEntry app, bool quota)
    {
        var id = app.InstanceId; string title = quota ? Loc.T("额度来源", "Quota source") : Loc.T("用量来源", "Usage source");
        ProviderId Selected() => (S.Entry(id) ?? app) is var now && quota ? now.QuotaSource : now.UsageSource;
        string Label(ProviderId source) => quota ? AppPresets.Name(source) : ProviderCatalog.UsageName(source);
        var label = TextLine("", 12.5); label.TextTrimming = TextTrimming.CharacterEllipsis; label.VerticalAlignment = VerticalAlignment.Center;
        var select = PickButton(title, label); AutomationProperties.SetAutomationId(select, (quota ? "quota-" : "usage-") + id.ToString("N"));
        // The list has dozens of entries: made when it is first opened, and again for another choice.
        Action? open = null; ProviderId made = default;
        select.Click += (_, _) =>
        {
            if (select.CloseMenu is { } close) { close(); return; }
            var selected = Selected();
            if (open is null || made != selected) using (OwnFonts()) open = BuildSourceMenu(select, id, quota, made = selected, Label);
            open();
        };
        void Update() { var selected = Selected(); label.Text = Label(selected); select.ToolTip = quota ? ProviderCatalog.QuotaTip(selected) : ProviderCatalog.UsageTip(selected); }
        Update(); return (select, Update);
    }

    private Action BuildSourceMenu(DropDownButton select, Guid app, bool quota, ProviderId selected, Func<ProviderId, string> label)
    {
        var sources = quota ? ProviderCatalog.Sources : ProviderCatalog.UsageSources;
        var search = new SourceSearch(sources, label);
        var (items, options) = SourceOptions(sources, label, quota, selected, source => { select.CloseMenu?.Invoke(); PopupMotion.AfterClose(() => ChooseSource(app, quota, source)); }, source => quota ? AboutSource(source) : null);
        // Rank across quota groups while searching.
        return SearchMenu(select, quota ? Loc.T("搜索额度来源", "Search quota sources") : Loc.T("搜索用量来源", "Search usage sources"), 260, items, options.GetValueOrDefault(selected),
            text => search.Find(text).Select(source => options[source]));
    }
    // Two names say little about what is read, so a line under them does.
    private static string? AboutSource(ProviderId source) => source switch { ProviderId.Muse => Loc.T("Meta 个人助手，不包含 Muse Code", "Meta's personal agent, without Muse Code"), ProviderId.Cursor => Loc.T("读取桌面版登录的账户，CLI 使用同一账户时共享额度", "Reads the desktop app's account; the CLI shares its quota"), _ => null };

    // The sources as the entries of a list, the quota's under their two headings. about: a line under the name.
    private (StackPanel Items, Dictionary<ProviderId, Button> Options) SourceOptions(IEnumerable<ProviderId> sources, Func<ProviderId, string> label, bool quota, ProviderId? selected, Action<ProviderId> choose, Func<ProviderId, string?> about, bool icons = false)
    {
        var items = new StackPanel();
        var options = new Dictionary<ProviderId, Button>();
        string? group = null;
        foreach (var source in sources)
        {
            if (quota && ProviderCatalog.Group(source) != group)
            {
                group = ProviderCatalog.Group(source);
                if (items.Children.Count > 0) items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(4, 5, 4, 3) });
                var header = TextLine(group, 11, TextTertiary); header.Margin = new Thickness(10, 4, 10, 3); items.Children.Add(header);
            }
            var item = MenuEntry(label(source), "", true, source == selected);
            if (about(source) is { } words)
            {
                var name = (FrameworkElement)item.Content; item.Content = null;
                var note = TextLine(words, 11, TextTertiary); note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 2, 0, 0);
                var lines = new StackPanel(); lines.Children.Add(name); lines.Children.Add(note); item.Content = lines; item.Padding = new Thickness(9, 4, 9, 4);
            }
            if (icons)
            {
                var text = (FrameworkElement)item.Content; item.Content = null; text.VerticalAlignment = VerticalAlignment.Center;
                var icon = SourceIcon(source, 20); icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(0, 0, 10, 0);
                var line = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); line.Children.Add(icon); line.Children.Add(text); item.Content = line;
            }
            options.Add(source, item);
            // Each option carries the same note as the selector shows once it is chosen.
            item.ToolTip = quota ? ProviderCatalog.QuotaTip(source) : ProviderCatalog.UsageTip(source);
            item.Click += (_, _) => choose(source);
            AutomationProperties.SetName(item, Loc.T("选择 ", "Select ") + label(source)); items.Children.Add(item);
        }
        return (items, options);
    }

    private void ChooseSource(Guid id, bool quota, ProviderId source)
    {
        if (S.Entry(id) is not { } app || (quota ? app.QuotaSource : app.UsageSource) == source) return;
        // A sign-in under way was to the source before, and so were the key and what is typed.
        if (quota) { CancelSignIn(id); _loginNotes.Remove(id); _sub?.SourceChanged?.Invoke(); }
        Change(s =>
        {
            if (s.Entry(id) is not { } now) return;
            if (!quota) { now.UsageSource = source; return; }
            now.LoginRevision = ProviderCatalog.HasLogin(source) ? Guid.NewGuid() : Guid.Empty;
            now.CopilotAccountId = "";
            now.QuotaSource = source; now.Site = ""; now.Script = source == ProviderId.Custom ? ProviderScripts.Example : ""; now.SecretRevision = Guid.Empty;
        });
    }
}
