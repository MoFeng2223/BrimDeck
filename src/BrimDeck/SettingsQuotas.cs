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
        bool going = false; _live.Add(Fill); return list;
        void Fill()
        {
            if (_appDrag is not null) return;
            var turn = System.Diagnostics.Stopwatch.StartNew(); bool sliced = IsVisible;
            foreach (var gone in rows.Keys.Where(id => S.Entry(id) is null).ToList()) rows.Remove(gone);
            foreach (var app in S.Apps)
            {
                if (rows.TryGetValue(app.InstanceId, out var made)) { made.Update(); continue; }
                if (sliced && turn.Elapsed.TotalMilliseconds > LaterTurn) break;
                rows[app.InstanceId] = made = UsageAppRow(app, () => list); made.Update();
            }
            List<UIElement> wanted = S.Apps.Count == 0 ? [none] : [.. S.Apps.Where(app => rows.ContainsKey(app.InstanceId)).Select(app => rows[app.InstanceId].Row)];
            if (!list.Children.Cast<UIElement>().SequenceEqual(wanted)) { list.Children.Clear(); foreach (var row in wanted) list.Children.Add(row); UpdateDividers(list); }
            list.MinHeight = S.Apps.Count * UsageAppHeight;
            if (going || S.Apps.All(app => rows.ContainsKey(app.InstanceId))) return;
            going = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { going = false; using (OwnFonts()) Fill(); });
        }
    });

    private (Border Row, Action Update) UsageAppRow(AppEntry app, Func<Panel> list)
    {
        var id = app.InstanceId; string key = id.ToString("N");
        var line = new Grid { Background = Brushes.Transparent };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var handle = new GripHandle { Width = 20, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, Child = Grip(TextTertiary), Margin = new Thickness(-6, 0, 2, 0) }; line.Children.Add(handle);

        var icon = new Border { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center };
        var name = TextLine("", 14); name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(12, 0, 9, 0);
        var dot = new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center };
        var state = TextLine("", 12.5, TextSecondary); state.VerticalAlignment = VerticalAlignment.Center; state.Margin = new Thickness(12, 0, 10, 0);
        var arrow = Stroke("M 1,1 L 5,5 L 1,9", 6, 10, TextSecondary); arrow.Margin = new Thickness(0, 1, 0, 0);
        var content = new Grid();
        // The name gives way to what stands beside it.
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) content.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var named = new DockPanel { LastChildFill = true, HorizontalAlignment = HorizontalAlignment.Left }; DockPanel.SetDock(dot, Dock.Right); named.Children.Add(dot); named.Children.Add(name);
        FrameworkElement[] parts = [icon, named, state, arrow]; for (int i = 0; i < parts.Length; i++) { Grid.SetColumn(parts[i], i); content.Children.Add(parts[i]); }
        var open = ActionButton("", () => Go(new(SettingsPage.Usage, "apps", key))); open.Content = content; open.HorizontalContentAlignment = HorizontalAlignment.Stretch; open.Height = 42; open.Padding = new Thickness(8, 0, 10, 0); open.Margin = new Thickness(0, 0, 10, 0);
        AutomationProperties.SetAutomationId(open, "app-" + key); Grid.SetColumn(open, 1); line.Children.Add(open);

        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetAutomationId(toggle, "enabled-" + key);
        ToolTipService.SetShowOnDisabled(toggle, true); Grid.SetColumn(toggle, 2); line.Children.Add(toggle);
        bool filling = false;
        void Switch(object sender, RoutedEventArgs e) { if (!filling) Change(s => { if (s.Entry(id) is { } now) now.Enabled = toggle.IsChecked == true; }); }
        toggle.Checked += Switch; toggle.Unchecked += Switch;

        var row = new Border { Child = line, Height = UsageAppHeight, BorderBrush = UI.Brush(_palette.RowDivider), Tag = app, RenderTransform = new TranslateTransform() };
        AttachDrag(handle, app.Name, list, UsageAppHeight, rows =>
        {
            var order = rows.Children.OfType<Border>().Select(one => ((AppEntry)one.Tag).InstanceId).ToArray();
            Change(s => s.Apps = [.. order.Select(s.Entry).OfType<AppEntry>()]);
        });
        ProviderId? drawn = null;
        return (row, () =>
        {
            if (S.Entry(id) is not { } now) return;
            if (drawn != now.QuotaSource) { drawn = now.QuotaSource; icon.Child = SourceIcon(now.QuotaSource, 22); }
            name.Text = now.Name; name.ToolTip = null; dot.Fill = UI.Brush(PanelTheme.AppTheme(now)); state.Text = Lacking(now);
            AutomationProperties.SetName(open, now.Name + (state.Text.Length > 0 ? Loc.T("，", ", ") + state.Text : "")); AutomationProperties.SetName(toggle, Loc.T("显示 ", "Show ") + now.Name);
            bool blocked = !now.Enabled && S.ShownAppsFull;
            filling = true; toggle.IsChecked = now.Enabled; filling = false; toggle.IsEnabled = !blocked; toggle.ToolTip = blocked ? TooManyApps : null;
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

    private void AddUsageApp()
    {
        // Past the display limit a new app is added switched off.
        var app = new AppEntry { QuotaSource = ProviderId.Codex, UsageSource = ProviderId.Codex, Enabled = !S.ShownAppsFull };
        Change(s => s.Apps.Add(app));
        Go(new(SettingsPage.Usage, "apps", app.InstanceId.ToString("N")));
    }

    private FrameworkElement SourceIcon(ProviderId source, double size)
    {
        string name = ProviderCatalog.Name(source);
        return _app.Notices is { } center ? NoticeAppIcon(name, AgentIcons.For(source), size, center) : NoticeLetter.Plate(name, size, (Color)ColorConverter.ConvertFromString(_palette.Accent));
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
        var items = new StackPanel();
        var options = new Dictionary<ProviderId, Button>();
        Button? current = null;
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
            // Two names say little about what is read, so a line under them does.
            if (quota && source switch { ProviderId.Muse => Loc.T("Meta 个人助手，不包含 Muse Code", "Meta's personal agent, without Muse Code"), ProviderId.Cursor => Loc.T("读取桌面版登录的账户，CLI 使用同一账户时共享额度", "Reads the desktop app's account; the CLI shares its quota"), _ => null } is { } about)
            {
                var name = (FrameworkElement)item.Content; item.Content = null;
                var note = TextLine(about, 11, TextTertiary); note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 2, 0, 0);
                var lines = new StackPanel(); lines.Children.Add(name); lines.Children.Add(note); item.Content = lines;
            }
            options.Add(source, item);
            // Each option carries the same note as the selector shows once it is chosen.
            item.ToolTip = quota ? ProviderCatalog.QuotaTip(source) : ProviderCatalog.UsageTip(source);
            if (source == selected) current = item;
            item.Click += (_, _) => { select.CloseMenu?.Invoke(); PopupMotion.AfterClose(() => ChooseSource(app, quota, source)); };
            AutomationProperties.SetName(item, Loc.T("选择 ", "Select ") + label(source)); items.Children.Add(item);
        }
        // Rank across quota groups while searching.
        return SearchMenu(select, quota ? Loc.T("搜索额度来源", "Search quota sources") : Loc.T("搜索用量来源", "Search usage sources"), 260, items, current,
            text => search.Find(text).Select(source => options[source]));
    }

    private async void ChooseSource(Guid id, bool quota, ProviderId source)
    {
        if (S.Entry(id) is not { } app || (quota ? app.QuotaSource : app.UsageSource) == source) return;
        // A sign-in under way was to the source before, and so was the key.
        if (quota) { CancelSignIn(id); _loginNotes.Remove(id); if (!await DropKey(app)) return; }
        Change(s =>
        {
            if (s.Entry(id) is not { } now) return;
            if (!quota) { now.UsageSource = source; return; }
            now.LoginRevision = ProviderCatalog.HasLogin(source) ? Guid.NewGuid() : Guid.Empty;
            now.CopilotAccountId = "";
            now.QuotaSource = source; now.Site = ""; now.Script = source == ProviderId.Custom ? ProviderScripts.Example : ""; now.SecretRevision = Guid.Empty;
        });
    }

    // An application gives its key up before the change that needs it no longer, so that change waits for no file (App.UpdateSettings).
    private async Task<bool> DropKey(AppEntry app)
    {
        if (app.SecretRevision == Guid.Empty) return true;
        try { await Task.Run(() => _app.Secrets.Delete(app.InstanceId)); return true; }
        catch (Exception ex) when (IsSecretFault(ex)) { SaveStatus(Loc.T("密钥文件无法更新，请检查本机设置目录后重试。", "The key file could not be updated. Check the local settings folder and try again."), true); return false; }
    }

    // Column headings, each with its help mark when it has a note, as the app list has them.
    private void AddHeadings(Grid headings, IEnumerable<(string Title, int Column, string Help)> columns)
    {
        foreach (var (title, column, help) in columns)
        {
            var label = TextLine(title, 11, TextSecondary);
            FrameworkElement heading = label;
            if (help.Length > 0)
            {
                // The mark sits close to its own label so that, in the narrow color columns, each label and mark read as one pair.
                // The 24 DIP pointer box of SmallHelp keeps its negative margin, so the mark sits 2.5 DIP after the label.
                var info = SmallHelp(title, () => help); info.Margin = new Thickness(2.5 - 6, -6, -6, -6);
                heading = new HelpHeading(label, info);
            }
            heading.VerticalAlignment = VerticalAlignment.Center; heading.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(heading, column); headings.Children.Add(heading);
        }
    }
}
