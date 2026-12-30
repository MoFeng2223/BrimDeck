using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// The list of the columns of the AI usage: each a row that opens its page, moved by its handle, with the switch that shows it in the
// panel; and the lists an account's quota source and usage source are chosen from.
public sealed partial class SettingsWindow
{
    private const double UsageAppHeight = 51;

    private RowSpec AppListRow() => new RowSpec("usageApps", "").Body(() =>
    {
        var list = new StackPanel(); var rows = new Dictionary<Guid, (Border Row, Action Update)>();
        var none = TextLine(Loc.T("还没有应用。单击“添加应用”，选择要显示额度的 AI 工具。", "No apps yet. Click Add app and choose an AI tool whose quota to show."), 13, TextSecondary);
        none.TextWrapping = TextWrapping.Wrap; none.TextAlignment = TextAlignment.Center; none.Margin = new Thickness(0, 18, 0, 18);
        // A row stays while its column does, so a change made elsewhere takes nothing away from the others. A long list is made a few
        // rows at a time, its whole height kept from the start.
        var rest = new RestOfList(this, Next, () => UpdateDividers(list)); _live.Add(Fill); return list;
        void Fill()
        {
            var columns = S.UsageColumns;
            foreach (var gone in rows.Keys.Except(columns.Select(column => column.Id)).ToList()) rows.Remove(gone);
            foreach (var made in rows.Values) made.Update();
            List<UIElement> wanted = columns.Count == 0 ? [none] : [.. columns.Where(column => rows.ContainsKey(column.Id)).Select(column => rows[column.Id].Row)];
            if (!list.Children.Cast<UIElement>().SequenceEqual(wanted)) { list.Children.Clear(); foreach (var row in wanted) list.Children.Add(row); UpdateDividers(list); }
            list.MinHeight = columns.Count * UsageAppHeight;
            if (rows.Count < columns.Count) rest.Go();
        }
        bool Next()
        {
            var columns = S.UsageColumns; int at = columns.FindIndex(column => !rows.ContainsKey(column.Id)); if (at < 0) return false;
            var made = rows[columns[at].Id] = UsageAppRow(columns[at], () => list); made.Update(); list.Children.Insert(at, made.Row);
            return rows.Count < columns.Count;
        }
    });

    private (Border Row, Action Update) UsageAppRow(UsageColumn column, Func<Panel> list)
    {
        var id = column.Id; string key = id.ToString("N");
        var line = new Grid { Background = Brushes.Transparent };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var handle = new GripHandle { Width = 20, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, Child = Grip(TextTertiary), Margin = new Thickness(-6, 0, 2, 0) }; line.Children.Add(handle);

        // One picture for each source the column shows.
        var icons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var name = TextLine("", 14); name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(12, 0, 9, 0);
        var dot = new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false, SnapsToDevicePixels = false };
        var state = TextLine("", 12.5, TextSecondary); state.VerticalAlignment = VerticalAlignment.Center; state.Margin = new Thickness(12, 0, 10, 0);
        var arrow = Stroke("M 1,1 L 5,5 L 1,9", 6, 10, TextSecondary);
        var content = new Grid();
        // The name gives way to what stands beside it.
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) content.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var named = new DockPanel { LastChildFill = true, HorizontalAlignment = HorizontalAlignment.Left }; DockPanel.SetDock(dot, Dock.Right); named.Children.Add(dot); named.Children.Add(Inked(name));
        FrameworkElement[] parts = [icons, named, Inked(state), arrow]; for (int i = 0; i < parts.Length; i++) { Grid.SetColumn(parts[i], i); content.Children.Add(parts[i]); }
        var open = ActionButton("", () => Go(new(SettingsPage.Usage, "apps", key))); Lined(open, content); open.HorizontalContentAlignment = HorizontalAlignment.Stretch; open.Height = 42; open.Padding = new Thickness(8, 0, 10, 0); open.Margin = new Thickness(0, 0, 10, 0);
        AutomationProperties.SetAutomationId(open, "app-" + key); Grid.SetColumn(open, 1); line.Children.Add(open);

        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetAutomationId(toggle, "enabled-" + key);
        ToolTipService.SetShowOnDisabled(toggle, true); Grid.SetColumn(toggle, 2); line.Children.Add(toggle);
        bool filling = false;
        void Switch(object sender, RoutedEventArgs e) { if (!filling) Change(s => { if (s.Column(id) is { } now) now.Enabled = toggle.IsChecked == true; }); }
        toggle.Checked += Switch; toggle.Unchecked += Switch;

        var row = new Border { Child = line, Height = UsageAppHeight, BorderBrush = UI.Brush(_palette.RowDivider), Tag = id, RenderTransform = new TranslateTransform() };
        AttachDrag(handle, ColumnName(column), list, UsageAppHeight, rows => Change(s => s.UsageColumns = SettingsSorting.Reorder(s.UsageColumns, one => one.Id, rows)));
        List<ProviderId> drawn = [];
        return (row, () =>
        {
            if (S.Column(id) is not { } now || S.AccountsOf(now) is not { Count: > 0 } accounts) return;
            var sources = accounts.Select(app => app.QuotaSource).Distinct().Take(4).ToList();
            if (!drawn.SequenceEqual(sources))
            {
                drawn = sources; icons.Children.Clear();
                // As Stroke: a picture 27.5 pixels high stood off the middle.
                foreach (var source in sources) icons.Children.Add(new Border { Width = 22, Height = 22, Margin = new Thickness(icons.Children.Count == 0 ? 0 : 5, 0, 0, 0), UseLayoutRounding = false, Child = SourceIcon(source, 22) });
            }
            int lacking = accounts.Count(app => Lacking(app).Length > 0);
            name.Text = Listed(accounts.Select(app => app.Name));
            state.Text = accounts.Count == 1 ? Standing(accounts[0]) : Loc.T($"{accounts.Count} 个账户", $"{accounts.Count} accounts") + (lacking == 0 ? "" : Loc.T($" · {lacking} 个需要登录或填写密钥", $" · {lacking} to sign in to or fill in"));
            dot.Visibility = accounts.Count == 1 ? Visibility.Visible : Visibility.Collapsed; dot.Fill = UI.Brush(PanelTheme.AppTheme(accounts[0]));
            AutomationProperties.SetName(open, name.Text + (state.Text.Length > 0 ? Loc.T("，", ", ") + state.Text : "")); AutomationProperties.SetName(toggle, Loc.T("显示 ", "Show ") + name.Text);
            bool blocked = !now.Enabled && S.ColumnsFull;
            filling = true; toggle.IsChecked = now.Enabled; filling = false; toggle.IsEnabled = !blocked; toggle.ToolTip = blocked ? TooManyColumns.Text : null;
        });
    }

    // What an account still needs before its quota can be read, in a word.
    private string Lacking(AppEntry app)
    {
        bool login = app.HasLogin, key = !ProviderCatalog.IsBuiltIn(app.QuotaSource) && app.QuotaSource != ProviderId.Custom;
        if (_browserLogins.ContainsKey(app.InstanceId)) return Loc.T("正在登录", "Signing in");
        if (key && ProviderCatalog.NeedsSite(app.QuotaSource) && app.Site.Length == 0) return Loc.T("未填写站点地址", "No site address");
        if (!(key && app.SecretRevision != Guid.Empty) && app.QuotaSource != ProviderId.Copilot && !(login && SignedIn(app) != false) && (login || key)) return login ? Loc.T("未登录", "Not signed in") : Loc.T("未填写密钥", "No key");
        return QuotasOf(app).SignInExpired ? ProviderSnapshot.Expired : "";
    }
    // That, after who the account is where there are several of its source.
    private string Standing(AppEntry app) => S.Apps.Count(one => one.QuotaSource == app.QuotaSource) > 1 || ReadBy(app).Count > 1 ? WhoAndState(app) : Lacking(app);

    // What the search finds of the accounts: those added, each where it shows, then every source not added yet. A source that is no
    // application here but counts the usage of one is in use: it is found where it is that, at the account's usage source.
    private IEnumerable<Findable> FindableApps()
    {
        string place = Loc.T("应用", "Apps"); bool off = !Features.IsOn(S, SettingsPage.Usage); string? unused = off ? OffWords(SettingsPage.Usage) : null;
        // As the list has them, then those no column shows.
        foreach (var app in S.UsageColumns.SelectMany(S.AccountsOf).Concat(S.Apps).Distinct())
        {
            var id = app.InstanceId; var source = app.QuotaSource; var columns = S.ColumnsOf(id); var column = columns.FirstOrDefault(); bool alone = columns.Count == 1 && column!.Accounts.Count == 1;
            bool full = alone && !column!.Enabled && S.ColumnsFull;
            void Open() { if (column is null) { Go(new(SettingsPage.Usage, "apps", AccountSub(id))); return; } _pickedAccounts[column.Id] = id; OpenColumn(column.Id); }
            yield return new(app.Name, SettingsPage.Usage, FoundKind.Thing, column is null ? place + " › " + AccountsTitle : alone || columns.Count > 1 ? place : place + " › " + ColumnName(column), Open)
            {
                Id = id.ToString("N"), Words = [AppPresets.Name(source), app.AccountUser, .. SourceSearch.Aliases(source).Except(Former(source))], Earlier = Former(source), Icon = () => SourceIcon(source, 24), More = 2,
                State = () => unused ?? (full ? TooManyColumns.Text : column is null ? WhoAndState(app, Loc.T("没有显示在面板中", "Not shown in the panel")) : Standing(app)),
                // An account that shares its column is not shown or hidden alone.
                Switch = !alone ? null : new(Loc.T("显示 ", "Show ") + app.Name, () => S.Column(column!.Id)?.Enabled == true, on => Change(s => { if (s.Column(column!.Id) is { } now) now.Enabled = on; }), () => !off && !full)
            };
        }
        string usage = Loc.T("用量来源", "Usage source");
        foreach (var source in ProviderCatalog.Sources.Except(S.Apps.Select(app => app.QuotaSource)))
        {
            var counted = S.Apps.Where(app => app.UsageSource == source).ToList();
            foreach (var app in counted)
            {
                string row = AppRowId(app.InstanceId, "use");
                yield return new(AppPresets.Name(source), SettingsPage.Usage, FoundKind.Thing, string.Join(" › ", place, app.Name, usage), () => ShowAccountRow(app.InstanceId, row))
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
    private static string[] Former(ProviderId source) => source == ProviderId.GrokBuild ? ["Cursor"] : [];

    private FrameworkElement SourceIcon(ProviderId source, double size)
    {
        string name = ProviderCatalog.Name(source);
        return _app.Notices is { } center ? NoticeAppIcon(name, AgentIcons.For(source), size, center) : NoticeLetter.Plate(name, size, (Color)ColorConverter.ConvertFromString(_palette.Accent), iconRef: AgentIcons.For(source));
    }

    // ---- Where the quota and the usage come from ----
    private (DropDownButton Button, Action Update) SourceSelector(AppEntry app, bool quota, Action<ProviderId> choose)
    {
        var id = app.InstanceId; string title = quota ? Loc.T("额度来源", "Quota source") : Loc.T("用量来源", "Usage source");
        // The choice shows on the button at once; the list then fades out undisturbed before the settings, the panel and the page take
        // it. Another quota source brings another account, so this page keeps the name until the new one is in its place.
        ProviderId? chosen = null;
        ProviderId Selected() => chosen ?? ((S.Entry(id) ?? app) is var now && quota ? now.QuotaSource : now.UsageSource);
        string Label(ProviderId source) => quota ? AppPresets.Name(source) : ProviderCatalog.UsageName(source);
        var label = TextLine("", 12.5); label.TextTrimming = TextTrimming.CharacterEllipsis; label.VerticalAlignment = VerticalAlignment.Center;
        var select = PickButton(title, label); AutomationProperties.SetAutomationId(select, (quota ? "quota-" : "usage-") + id.ToString("N"));
        // The list has dozens of entries: made when it is first opened, and again for another choice.
        Action? open = null; ProviderId made = default;
        select.Click += (_, _) =>
        {
            if (select.CloseMenu is { } close) { close(); return; }
            var selected = Selected(); CollectLater.Hold();
            if (open is null || made != selected) using (OwnFonts()) open = BuildSourceMenu(select, quota, made = selected, Label, Choose);
            open();
        };
        void Update() { var selected = Selected(); label.Text = Label(selected); select.ToolTip = quota ? ProviderCatalog.QuotaTip(selected) : ProviderCatalog.UsageTip(selected); }
        void Choose(ProviderId source)
        {
            chosen = source; Update(); CollectLater.Hold();
            // What the new page says of its account is looked for already: found later, it would push the rows below it down.
            if (quota) ReadLocalLogins(source);
            ApplyAfterLeaving(() => { CollectLater.Hold(); try { choose(source); } finally { if (!Coming) { chosen = null; Update(); } } });
        }
        Update(); return (select, Update);
    }

    private Action BuildSourceMenu(DropDownButton select, bool quota, ProviderId selected, Func<ProviderId, string> label, Action<ProviderId> choose)
    {
        var sources = quota ? ProviderCatalog.Sources : ProviderCatalog.UsageSources;
        var search = new SourceSearch(sources, label);
        var (items, options) = SourceOptions(sources, label, quota, selected, source => { select.CloseMenu?.Invoke(); if (source != selected) choose(source); });
        // Rank across quota groups while searching.
        return SearchMenu(select, quota ? Loc.T("搜索额度来源", "Search quota sources") : Loc.T("搜索用量来源", "Search usage sources"), 260, items, options.GetValueOrDefault(selected),
            text => search.Find(text).Select(source => options[source]));
    }

    // The sources as the entries of a list, the quota's under their three headings. about: a line under the name; what a source reads is told by its tooltip.
    private (StackPanel Items, Dictionary<ProviderId, Button> Options) SourceOptions(IEnumerable<ProviderId> sources, Func<ProviderId, string> label, bool quota, ProviderId? selected, Action<ProviderId> choose, Func<ProviderId, string?>? about = null, bool icons = false)
    {
        var items = new StackPanel();
        var options = new Dictionary<ProviderId, Button>();
        string? group = null;
        foreach (var source in sources)
        {
            if (quota && ProviderCatalog.Group(source) != group)
            {
                AddMenuHeading(items, group = ProviderCatalog.Group(source));
            }
            var item = MenuEntry(label(source), "", true, source == selected);
            Annotate(item, about?.Invoke(source) ?? "", icons ? source : null);
            options.Add(source, item);
            // Each option carries the same note as the selector shows once it is chosen.
            item.ToolTip = quota ? ProviderCatalog.QuotaTip(source) : ProviderCatalog.UsageTip(source);
            item.Click += (_, _) => choose(source);
            AutomationProperties.SetName(item, Loc.T("选择 ", "Select ") + label(source)); items.Children.Add(item);
        }
        return (items, options);
    }

}
