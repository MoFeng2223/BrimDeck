using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The pages of the AI usage's columns and accounts. A column's page holds what is the column's own, and under it the settings of the
// account it shows; with several accounts, those of the one chosen in its list. An account signed in to or filled in has a page of its
// own below the accounts' page.
public sealed partial class SettingsWindow
{
    private const string AccountsSub = "accounts";
    private static string ColumnRowId(Guid column, string name) => $"column.{column:N}.{name}";
    private static readonly UsageColumn s_newColumn = new();
    private static RowValue OfColumn<T>(Guid id, Func<UsageColumn, T> get, Action<UsageColumn, T> set) => new()
    { Get = s => get(s.Column(id) ?? s_newColumn), Set = (s, value) => { if (s.Column(id) is { } column) set(column, (T)value!); }, Default = _ => get(s_newColumn) };

    // A column and the account it was made for have the same id, so an account's page is named apart.
    private const string AccountPrefix = "account-";
    private static string AccountSub(Guid account) => AccountPrefix + account.ToString("N");
    private SubSpec? UsageSub(string name) => name.StartsWith(AccountPrefix, StringComparison.Ordinal) ? Guid.TryParseExact(name[AccountPrefix.Length..], "N", out var account) && S.Entry(account) is { } app ? AccountPage(app) : null
        : Guid.TryParseExact(name, "N", out var id) && S.Column(id) is { } column ? ColumnPage(column) : null;
    // The columns first: a row of an account that stands on two pages is found on its column's.
    private IEnumerable<(string, string)> UsageSubs() => S.UsageColumns.Select(column => (column.Id.ToString("N"), ColumnName(column))).Concat(KeptAccounts.Select(app => (AccountSub(app.InstanceId), app.Name)));
    private static string AccountsTitle => Loc.T("账户", "Accounts");

    // ---- A column ----
    private SubSpec ColumnPage(UsageColumn column)
    {
        var id = column.Id; bool several = column.Accounts.Count > 1; var app = S.Entry(PickedIn(column)) ?? new AppEntry(); var account = app.InstanceId;
        var (rest, commit) = AccountSections(app); string shared = Elsewhere(account, id);
        // The page is made for one account and says of it what holds then; it is made again once that is another one.
        object Made() => S.Column(id) is { } now ? (PickedIn(now), now.Accounts.Count > 1, Elsewhere(PickedIn(now), id), now.Accounts.Count > 1 ? S.Entry(PickedIn(now))?.Name : "") : "";
        object made = Made(); bool asked = false;
        void Watch()
        {
            if (asked || made.Equals(Made())) return;
            asked = true; var page = _live;
            Dispatcher.BeginInvoke(() => { if (_live != page) return; if (S.Column(id) is null) StayOnPage(); else Rebuild(); });
        }
        return new()
        {
            Id = id.ToString("N"), Title = ColumnName(column), TitleNow = () => S.Column(id) is { } now ? ColumnName(now) : ColumnName(column), Section = "apps", Commit = commit,
            Sections =
            [
                new() { Id = "column", Rows = [ColumnShownRow(id), PageSizeRow(id)] },
                new()
                {
                    Id = "members", Title = AccountsTitle, Shown = _ => several,
                    Help = () => Loc.T("这一列显示的账户。单击面板中的这一列，依次切换。\n同一个账户可以显示在多列中，不需要重复登录。", "The accounts this column shows. Click the column in the panel to go through them.\nAn account can be shown in several columns without signing in again."),
                    Action = () => AddToColumnButton(id, plain: false), Rows = several ? [MembersRow(id)] : []
                },
                new()
                {
                    Id = "source", Title = several ? Loc.T($"“{app.Name}”的设置", $"Settings of {app.Name}") : "",
                    Top = () =>
                    {
                        _live.Add(Watch);
                        var words = TextLine(shared.Length == 0 ? "" : shared == Elsewhere(account, id) ? Loc.T($"这个账户{shared}，修改后同时生效。", $"{shared}; changes apply there too.") : "", 12.5, TextSecondary); words.TextWrapping = TextWrapping.Wrap; words.Margin = new Thickness(0, 0, 0, 10);
                        words.Visibility = shared.Length > 0 ? Visibility.Visible : Visibility.Collapsed; return words;
                    },
                    Rows = [SourceRow(id, app), AccountRow(id, app), .. UseRows(app)]
                },
                .. rest,
                new() { Id = "remove", Top = () => ColumnButtons(id, several) }
            ]
        };
    }
    private static LinkedText TooManyColumns => Loc.T($"最多同时显示 {AppPresets.MaximumColumns} 列，请先在[应用|usageApps]中关闭一列", $"Up to {AppPresets.MaximumColumns} columns can be shown. Switch one off under [Apps|usageApps] first.");
    // Which columns there are and what they show is the user's own list: it has no default to go back to.
    private RowSpec ColumnShownRow(Guid id) => SwitchRow(ColumnRowId(id, "on"), Loc.T("在面板中显示", "Show in the panel"), OfColumn(id, column => column.Enabled, (column, on) => column.Enabled = on))
        .Default(s => s.Column(id)?.Enabled ?? true).Need(s => s.Column(id)?.Enabled == true || !s.ColumnsFull, null, TooManyColumns);

    private RowSpec PageSizeRow(Guid id) => ChoiceRow(ColumnRowId(id, "page"), Loc.T("每页最多显示的额度", "Quotas on a page at most"),
        [.. Enumerable.Range(UsageColumn.LeastPageSize, UsageColumn.MostPageSize - UsageColumn.LeastPageSize + 1).Select(count => ((object?)count, Loc.T($"{count} 项", count.ToString())))],
        OfColumn(id, column => column.PageSize, (column, count) => column.PageSize = count), null)
        .Words("项数", "分页", "一页", "page", "how many")
        .Help(Loc.T("额度较少时，有几项显示几项；较多时，单击面板中的这一列切换到下一页。", "With fewer quotas, only those are shown. With more, click the column in the panel for the next page."))
        .Message(() =>
        {
            if (S.Column(id) is not { Enabled: true, PageSize: > UsageColumn.LeastPageSize } column) return null;
            int have = S.AccountsOf(column).Select(app => MostOnAPage(app, UsageColumn.MostPageSize)).DefaultIfEmpty().Max(), want = Math.Min(column.PageSize, have), room = _app.Deck.PageRoom(S, S.Height);
            if (have == 0) return null;
            if (want > room)
            {
                double fits = Enumerable.Range(0, 100).Select(step => Math.Ceiling(S.Height / 10) * 10 + step * 10).TakeWhile(height => height <= DeckPages.MaxHeight).FirstOrDefault(height => _app.Deck.PageRoom(S, height) >= want);
                string words = Loc.T($"面板高度为 {S.Height:0}，目前每页显示 {room} 项。", $"The panel is {S.Height:0} high and shows {room} on a page for now.");
                return fits > 0 ? new(words, MessageKind.Plain, (Loc.T($"将高度调整为 {fits:0}", $"Make it {fits:0} high"), () => Change(s => s.Height = fits))) : new(words);
            }
            return have < column.PageSize ? new(Loc.T($"目前最多有 {have} 项额度，因此显示 {have} 项。", have == 1 ? "There is 1 quota for now, so 1 is shown." : $"There are {have} quotas at most for now, so {have} are shown.")) : null;
        });

    private FrameworkElement ColumnButtons(Guid id, bool several)
    {
        var line = new DockPanel { LastChildFill = false };
        var remove = OutlineButton(Loc.T("移除这一列", "Remove this column"), () => RemoveColumn(id)); AutomationProperties.SetAutomationId(remove, "remove-" + id.ToString("N"));
        if (several) { var split = OutlineButton(Loc.T("拆分为单独的列", "Split into separate columns"), () => SplitColumn(id)); split.Margin = new Thickness(0, 0, 8, 0); line.Children.Add(split); }
        line.Children.Add(remove);
        // Several accounts in one column are for the few who want them, so with one the way to it is a line of small words.
        if (!several) { var add = AddToColumnButton(id, plain: true); DockPanel.SetDock(add, Dock.Right); line.Children.Add(add); }
        return line;
    }
    private DropDownButton AddToColumnButton(Guid id, bool plain)
    {
        string text = plain ? Loc.T("在这一列中轮流显示多个账户…", "Show several accounts in this column…") : Loc.T("添加账户", "Add account");
        var button = new DropDownButton { VerticalAlignment = VerticalAlignment.Center, FontSize = plain ? 12 : 12.5 };
        if (plain) { button.Style = (Style)FindResource("SettingsInlineLink"); button.Foreground = UI.Brush(TextSecondary); button.Content = text; }
        else { button.Style = (Style)FindResource("SettingsOutlineButton"); button.Height = 30; button.Padding = new Thickness(13, 0, 13, 0); Lined(button, PlusMark(text)); }
        AutomationProperties.SetName(button, text); AutomationProperties.SetAutomationId(button, "add-to-" + id.ToString("N")); ToolTipService.SetShowOnDisabled(button, true);
        button.Click += (_, _) => { if (button.CloseMenu is { } close) close(); else OpenAddMenu(button, null, id); };
        _live.Add(() => { bool full = S.Column(id)?.Accounts.Count >= UsageColumn.MaximumAccounts; button.IsEnabled = !full; button.ToolTip = full ? Loc.T($"一列最多 {UsageColumn.MaximumAccounts} 个账户", $"A column holds up to {UsageColumn.MaximumAccounts} accounts") : null; });
        return button;
    }

    // ---- The accounts of a column with several ----
    private const double MemberHeight = 51;
    private RowSpec MembersRow(Guid id) => new RowSpec(ColumnRowId(id, "accounts"), "").Body(() =>
    {
        var list = new StackPanel(); if (S.Column(id) is not { } column) return list;
        foreach (var app in S.AccountsOf(column)) list.Children.Add(MemberRow(id, app, () => list));
        UpdateDividers(list); return list;
    }, () => S.Column(id) is { } column ? string.Join('\n', S.AccountsOf(column).Select(app => string.Join('|', app.InstanceId, app.Name, app.QuotaSource, WhoAndState(app, Elsewhere(app.InstanceId, id))))) : "");
    private Border MemberRow(Guid id, AppEntry app, Func<Panel> list)
    {
        var account = app.InstanceId; bool picked = S.Column(id) is { } now && PickedIn(now) == account; string about = WhoAndState(app, Elsewhere(account, id));
        var line = new Grid { Background = Brushes.Transparent };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var handle = new GripHandle { Width = 20, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, Child = Grip(TextTertiary), Margin = new Thickness(-6, 0, 2, 0) }; line.Children.Add(handle);
        var open = NamedButton(app, about, () => { _pickedAccounts[id] = account; Rebuild(); }); if (picked) open.Background = UI.Brush(Inset);
        AutomationProperties.SetName(open, Loc.T($"设置{app.Name}", $"Set up {app.Name}")); AutomationProperties.SetItemStatus(open, picked ? Loc.T("已选中", "Selected") : ""); AutomationProperties.SetAutomationId(open, "member-" + account.ToString("N")); Grid.SetColumn(open, 1); line.Children.Add(open);
        var leave = IconAction(CrossIcon, Loc.T($"从这一列移除{app.Name}", $"Take {app.Name} out of this column"), () => LeaveColumn(id, account)); Grid.SetColumn(leave, 2); line.Children.Add(leave);
        AttachDrag(handle, app.Name, list, MemberHeight, rows => Change(s => { if (s.Column(id) is { } column) column.Accounts = SettingsSorting.Reorder(column.Accounts, one => one, rows); }));
        return new Border { Child = line, Height = MemberHeight, BorderBrush = UI.Brush(_palette.RowDivider), Tag = account, RenderTransform = new TranslateTransform() };
    }
    // An account's icon, name and the small words about it, which open it.
    private Button NamedButton(AppEntry app, string about, Action act)
    {
        var icon = new Border { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false, Child = SourceIcon(app.QuotaSource, 22) };
        var name = TextLine(app.Name, 13.5); name.TextTrimming = TextTrimming.CharacterEllipsis;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 0, 0) }; words.Children.Add(name);
        if (about.Length > 0) { var small = TextLine(about, 11.5, TextSecondary); small.TextTrimming = TextTrimming.CharacterEllipsis; small.Margin = new Thickness(0, 1, 0, 0); words.Children.Add(small); }
        var content = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); content.Children.Add(icon); content.Children.Add(words);
        var open = ActionButton("", act); Lined(open, content); open.HorizontalContentAlignment = HorizontalAlignment.Stretch; open.Height = 43; open.Padding = new Thickness(8, 0, 8, 0); open.Margin = new Thickness(0, 0, 6, 0);
        return open;
    }

    // ---- Where a column's account comes from ----
    private RowSpec SourceRow(Guid column, AppEntry app) => new RowSpec(AppRowId(app.InstanceId, "src"), Loc.T("额度来源", "Quota source"))
    { Control = _ => { var (button, update) = SourceSelector(app, true, source => ChooseSource(column, app.InstanceId, source)); return new(button, update); } }
        // The selector keeps the choice, so the row says for the search what is chosen, as the selector words it.
        .FoundBy(() => S.Entry(app.InstanceId) is { } now ? [AppPresets.Name(now.QuotaSource)] : []).Words("配额来源")
        .Help(Loc.T("额度、余额和重置时间从哪里读取。\n自动读取：使用本机当前登录的账户。\n需要登录：在浏览器中登录后读取。\n需要填写信息：填写密钥等信息后读取。",
            "Where the quota, the balance and the reset time come from.\nRead automatically: the account this PC is signed in to.\nSign-in needed: read after you sign in in the browser.\nDetails needed: read with what you enter, such as a key."));
    // Another source takes an account of it that is there already, else a new one.
    private void ChooseSource(Guid column, Guid from, ProviderId source)
    {
        if (S.Column(column) is not { } at || S.Entry(from) is not { } app || app.QuotaSource == source) return;
        var known = S.Apps.FirstOrDefault(one => one.QuotaSource == source && !at.Accounts.Contains(one.InstanceId) && (one.Kept || one.LoginFrom.Length == 0) && (ProviderCatalog.Access(source) != QuotaAccess.Automatic || !one.Kept));
        SwapAccount(column, from, known ?? NewAccount(source, instead: app));
    }

    private RowSpec AccountRow(Guid column, AppEntry app)
    {
        var id = app.InstanceId; var source = app.QuotaSource; bool automatic = ProviderCatalog.Access(source) == QuotaAccess.Automatic; string title = Loc.T("账户", "Account");
        List<AppEntry> Same() => [.. KeptAccounts.Where(one => one.QuotaSource == source)];
        string Chosen()
        {
            if (S.Entry(id) is not { } now) return "";
            return now.Kept ? now.Name : now.LoginFrom.Length > 0 ? LocalLogin.Client(source, now.LoginFrom)! : Loc.T("自动选择", "Automatic");
        }
        var row = new RowSpec(AppRowId(id, "account"), title)
        {
            Control = _ =>
            {
                if (automatic) ReadLocalLogins(source);
                var label = TextLine("", 12.5); label.TextTrimming = TextTrimming.CharacterEllipsis; label.VerticalAlignment = VerticalAlignment.Center;
                var select = PickButton(title, label); AutomationProperties.SetAutomationId(select, "account-" + id.ToString("N"));
                AttachMenu(select, () => AccountChoices(column, id)); return new(select, () => label.Text = Chosen());
            }
        };
        return row.ShowIf(s => automatic ? ProviderCatalog.TakesMore(source) || Same().Count > 0 : Same().Count > 1).Words("登录另一个账户", "多个账户", "切换账户", "account", "another account")
            .FoundBy(() => [Chosen()])
            .Help(automatic ? Loc.T("自动选择：读取本机当前登录的账户，不需要设置。\n也可以选择“账户”页中的账户。", "Automatic: reads the account this PC is signed in to; nothing to set up.\nAn account of the Accounts page can be chosen too.") : Loc.T("可以选择“账户”页中的账户。", "Any account of the Accounts page can be chosen."))
            .Message(() => S.Entry(id) is { } now ? AccountMessage(column, now) : null);
    }
    private IEnumerable<MenuChoice> AccountChoices(Guid column, Guid id)
    {
        if (S.Entry(id) is not { } app || S.Column(column) is not { } at) yield break;
        var source = app.QuotaSource; string here = Loc.T("已在这一列", "Already in this column");
        AppEntry? Known(string from) => S.Apps.FirstOrDefault(one => one.QuotaSource == source && !one.Kept && one.LoginFrom == from);
        void Use(string from) { if (S.Entry(id) is { } now && (now.Kept || now.LoginFrom != from)) SwapAccount(column, id, Known(from) ?? NewAccount(source, now, from)); }
        string? InColumn(AppEntry? other) => other is not null && other.InstanceId != id && at.Accounts.Contains(other.InstanceId) ? here : null;
        if (ProviderCatalog.Access(source) == QuotaAccess.Automatic)
        {
            yield return new(Loc.T("自动选择", "Automatic"), source switch
            {
                ProviderId.Claude => Loc.T("依次读取 Claude Code 和桌面版", "Claude Code, then the desktop app"),
                ProviderId.Antigravity => Loc.T("依次读取桌面版、IDE 和 CLI", "The desktop app, the IDE, then the CLI"),
                _ => Loc.T("读取本机当前登录的账户", "The account this PC is signed in to")
            }, !app.Kept && app.LoginFrom.Length == 0, InColumn(Known("")), () => Use(""));
            var logins = LocalLogins(source).Where(login => !login.From.StartsWith(LocalLogin.Folder, StringComparison.Ordinal)).ToList();
            // One told to use a sign-in that is not there now still says so.
            if (!app.Kept && app.LoginFrom.Length > 0 && logins.All(login => login.From != app.LoginFrom)) logins.Add(new(app.LoginFrom, "", Loc.T("没有找到登录", "No sign-in found")));
            if (logins.Count > 1 || logins.Count == 1 && !app.Kept && app.LoginFrom.Length > 0)
            {
                yield return new(Loc.T("本机的登录", "Signed in on this PC"));
                foreach (var login in logins) yield return new(LoginName(source, login), AboutLogin(login), !app.Kept && app.LoginFrom == login.From, InColumn(Known(login.From)), () => Use(login.From));
            }
        }
        var kept = KeptAccounts.Where(one => one.QuotaSource == source).ToList();
        if (kept.Count > 0)
        {
            yield return new(AccountsTitle);
            foreach (var one in kept) yield return new(one.Name, WhoAndState(one), one.InstanceId == id, InColumn(one), () => { if (S.Entry(one.InstanceId) is { } now) SwapAccount(column, id, now); });
        }
        void Added(AppEntry added)
        {
            var was = S; SwapAccount(column, id, added);
            Toast(Loc.T($"已添加账户“{S.Entry(added.InstanceId)?.Name}”，并在这一列中使用", $"{S.Entry(added.InstanceId)?.Name} added and used in this column"), TakeBack(was));
        }
        var more = new List<MenuChoice>();
        if (ProviderCatalog.Access(source) == QuotaAccess.Details) more.Add(new(Loc.T("填写另一个账户…", "Enter another account…"), Do: () => AddAccount(source, Added, like: S.Entry(id))));
        else if (ProviderCatalog.HasLogin(source) || ProviderCatalog.SignInWay(source) != SignInWay.None) more.Add(new(Loc.T("登录另一个账户…", "Sign in to another account…"), Do: () => AddAccount(source, Added, like: S.Entry(id), onlySignIn: true)));
        if (ProviderCatalog.ByKey(source) is { } by) more.Add(new(Loc.T("用 API 密钥添加另一个账户…", "Add another account with an API key…"), Loc.T($"额度来源改为“{AppPresets.Name(by)}”", $"The quota source becomes {AppPresets.Name(by)}"), Do: () => AddAccount(source, Added)));
        if (HasLocalLogins(source)) more.Add(new(Loc.T("选择配置文件夹…", "Choose a configuration folder…"), source == ProviderId.Claude ? Loc.T("已用 CLAUDE_CONFIG_DIR 区分账户时使用", "For accounts kept apart with CLAUDE_CONFIG_DIR") : Loc.T("已用 CODEX_HOME 区分账户时使用", "For accounts kept apart with CODEX_HOME"), Do: () => ChooseFolder(source, S.Entry(id), Added)));
        if (more.Count == 0) yield break;
        yield return new(Loc.T("添加", "Add"));
        foreach (var one in more) yield return one;
    }
    // Which account is being read now, and what stands in the way of it.
    private RowMessage? AccountMessage(Guid column, AppEntry app)
    {
        var source = app.QuotaSource;
        if (ProviderCatalog.Access(source) != QuotaAccess.Automatic || app.OwnLogin || source == ProviderId.Copilot) return null;
        if (QuotasOf(app).SignInExpired) return new(Loc.T($"登录已过期，请在“{(app.LoginFrom.Length > 0 ? LocalLogin.Client(source, app.LoginFrom) : AppPresets.Name(source))}”中重新登录。", $"The sign-in has expired. Sign in again in {(app.LoginFrom.Length > 0 ? LocalLogin.Client(source, app.LoginFrom) : AppPresets.Name(source))}."), MessageKind.Caution);
        if (!HasLocalLogins(source) || !_localLogins.ContainsKey(source)) return null;
        var read = ReadBy(app);
        if (read.Count == 0) return new(Loc.T("没有找到登录，请先在应用中登录。", "No sign-in was found. Sign in in the app first."), MessageKind.Caution);
        if (read.Count == 1) return AboutLogin(read[0]) is { Length: > 0 } who ? new(Loc.T($"正在读取 {who}", $"Reading {who}")) : null;
        var found = new RowMessage(Loc.T($"找到 {read.Count} 个账户：{Listed(read.Select(login => $"{LoginName(source, login)}{(login.User.Length > 0 ? $"（{login.User}）" : "")}"))}。单击面板中的这一列可以切换。",
            $"{read.Count} accounts found: {Listed(read.Select(login => LoginName(source, login) + (login.User.Length > 0 ? $" ({login.User})" : "")))}. Click the column in the panel to switch between them."));
        return S.ColumnsFull ? found : found with { Actions = [(Loc.T("分成两列", "Split into columns"), () => SplitLogins(column, app.InstanceId, [.. read.Select(login => login.From)]))] };
    }
    private void SplitLogins(Guid column, Guid account, IReadOnlyList<string> logins)
    {
        if (S.Entry(account) is not { } app || S.Column(column) is null) return;
        var was = S; var made = logins.Select(from => NewAccount(app.QuotaSource, app, from)).ToList(); _pickedAccounts[column] = made[0].InstanceId;
        Change(s =>
        {
            if (s.Column(column) is not { } at) return;
            s.UseAccount(at, account, made[0]); int next = s.UsageColumns.IndexOf(at) + 1;
            foreach (var one in made.Skip(1)) { bool room = !s.ColumnsFull; s.Apps.Add(one); s.UsageColumns.Insert(next++, new() { Accounts = [one.InstanceId], PageSize = at.PageSize, Enabled = room }); }
        });
        Toast(Loc.T("已分成单独的列", "Split into columns of their own"), TakeBack(was));
    }

    // ---- All accounts ----
    private Guid? _renaming;
    private SubSpec AccountsPage() => new()
    {
        Id = AccountsSub, Title = AccountsTitle, Section = "apps",
        Sections =
        [
            new()
            {
                Id = "accounts", Title = Loc.T("全部账户", "All accounts"), Rows = [AccountListRow()],
                Help = () => Loc.T("通过登录或填写信息添加的账户。添加一次后，可以在任意一列中选择。\n自动读取的应用使用本机当前登录的账户，不列在这里。", "The accounts added by signing in or entering details. Added once, each can be chosen in any column.\nApps read automatically use the account this PC is signed in to and are not listed here."),
                Action = () =>
                {
                    string text = Loc.T("添加账户", "Add account");
                    var button = new DropDownButton { Style = (Style)FindResource("SettingsOutlineButton"), FontSize = 12.5, Height = 30, Padding = new Thickness(13, 0, 13, 0) }; Lined(button, PlusMark(text));
                    AutomationProperties.SetName(button, text); AutomationProperties.SetAutomationId(button, "add-account"); button.Click += (_, _) => { if (button.CloseMenu is { } close) close(); else OpenAccountMenu(button); };
                    return WhileOn(SettingsPage.Usage, button);
                }
            }
        ]
    };
    private RowSpec AccountListRow() => new RowSpec("usageAccounts", "").Body(() =>
    {
        var list = new StackPanel();
        foreach (var app in KeptAccounts) list.Children.Add(AccountLine(app));
        if (list.Children.Count == 0)
        {
            var none = TextLine(Loc.T("还没有账户。自动读取的应用使用本机当前登录的账户，不需要在这里添加。", "No accounts yet. Apps read automatically use the account this PC is signed in to and need none here."), 13, TextSecondary);
            none.TextWrapping = TextWrapping.Wrap; none.TextAlignment = TextAlignment.Center; none.Margin = new Thickness(0, 18, 0, 18); list.Children.Add(none);
        }
        UpdateDividers(list); return list;
    }, () => _renaming is { } renaming ? renaming.ToString() : string.Join('\n', KeptAccounts.Select(app => string.Join('|', app.InstanceId, app.Name, WhoAndState(app), S.ColumnsOf(app.InstanceId).Count, S.ColumnsFull))));
    private Border AccountLine(AppEntry app)
    {
        var id = app.InstanceId; string key = id.ToString("N"); FrameworkElement content;
        if (_renaming == id)
        {
            var icon = SourceIcon(app.QuotaSource, 22); icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(0, 0, 11, 0);
            var box = PlainBox(Loc.T("账户名称", "Account name"), "rename-" + key, 64); var (frame, show) = FramedField(box, () => app.DefaultName); frame.HorizontalAlignment = HorizontalAlignment.Left; box.Text = app.DisplayName.Length > 0 ? app.DisplayName : app.Name; show();
            bool done = false;
            void End(bool keep)
            {
                if (done) return; done = true; _renaming = null; string name = box.Text.Trim();
                if (keep && name != app.Name) Change(s => { if (s.Entry(id) is { } now) now.DisplayName = name; }); else RefreshRows();
            }
            box.LostKeyboardFocus += (_, _) => End(true);
            box.PreviewKeyDown += (_, e) => { if (e.Key is not (Key.Enter or Key.Escape)) return; e.Handled = true; End(e.Key == Key.Enter); };
            box.Loaded += (_, _) => Dispatcher.BeginInvoke(() => { box.Focus(); box.SelectAll(); });
            var line = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); line.Children.Add(icon); line.Children.Add(frame); content = line;
        }
        else
        {
            var line = new DockPanel(); void OpenIt() => Go(new(SettingsPage.Usage, "apps", AccountSub(id)));
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (S.ColumnsOf(id).Count == 0)
            {
                bool full = S.ColumnsFull; var show = OutlineButton(Loc.T("显示在面板中", "Show in the panel"), () => ShowAccount(id)); show.IsEnabled = !full; ToolTipService.SetShowOnDisabled(show, true); show.Margin = new Thickness(0, 0, 6, 0);
                show.ToolTip = full ? Loc.T($"最多同时显示 {AppPresets.MaximumColumns} 列，请先关闭一列", $"Up to {AppPresets.MaximumColumns} columns can be shown. Switch one off first.") : null; AutomationProperties.SetName(show, Loc.T("显示在面板中", "Show in the panel") + " · " + app.Name); actions.Children.Add(show);
            }
            var rename = IconAction(PencilIcon, Loc.T($"重命名{app.Name}", $"Rename {app.Name}"), () => { _renaming = id; RefreshRows(); }, last: false); rename.ToolTip = Loc.T("重命名", "Rename"); actions.Children.Add(rename);
            var open = IconAction("M 6.5,4 L 10.5,8 L 6.5,12", Loc.T($"打开{app.Name}的设置", $"Open the settings of {app.Name}"), OpenIt); actions.Children.Add(open);
            var named = NamedButton(app, string.Join(" · ", new[] { app.DisplayName.Length > 0 ? AppPresets.Name(app.QuotaSource) : "", WhoAndState(app) }.Where(part => part.Length > 0)), OpenIt); named.Margin = new Thickness(-8, 0, 8, 0); AutomationProperties.SetName(named, app.Name); AutomationProperties.SetAutomationId(named, "account-" + key);
            DockPanel.SetDock(actions, Dock.Right); line.Children.Add(actions); line.Children.Add(named); content = line;
        }
        return new Border { Child = content, Height = MemberHeight, BorderBrush = UI.Brush(_palette.RowDivider) };
    }
    private void ShowAccount(Guid id)
    {
        if (S.Entry(id) is not { } app || S.ColumnsFull) return;
        var was = S; Change(s => { if (s.Entry(id) is { } now) s.AddColumn(now); });
        Toast(Loc.T($"已在面板中显示“{app.Name}”", $"{app.Name} is shown in the panel"), TakeBack(was));
    }

    // ---- One account ----
    private SubSpec AccountPage(AppEntry app)
    {
        var id = app.InstanceId; var (rest, commit) = AccountSections(app);
        return new()
        {
            Id = AccountSub(id), Title = app.Name, TitleNow = () => S.Entry(id)?.Name ?? app.Name, Section = "apps", Parent = AccountsSub, Commit = commit,
            Sections =
            [
                new() { Id = "source", Rows = [StatusRow(AppRowId(id, "from"), Loc.T("额度来源", "Quota source"), () => AppPresets.Name(app.QuotaSource)).NotSearched(), WhereRow(id), .. UseRows(app)] },
                .. rest,
                new()
                {
                    Id = "remove", Top = () =>
                    {
                        var remove = OutlineButton(Loc.T("删除这个账户", "Delete this account"), () => DeleteAccount(id)); remove.HorizontalAlignment = HorizontalAlignment.Left;
                        AutomationProperties.SetAutomationId(remove, "remove-" + id.ToString("N")); return remove;
                    }
                }
            ]
        };
    }
    // The columns an account shows in, any number of them.
    private RowSpec WhereRow(Guid id)
    {
        string title = Loc.T("显示位置", "Shown in");
        return new RowSpec(AppRowId(id, "where"), title)
        {
            Control = _ =>
            {
                var label = TextLine("", 12.5); label.TextTrimming = TextTrimming.CharacterEllipsis; label.VerticalAlignment = VerticalAlignment.Center;
                var select = PickButton(title, label); AttachMenu(select, () => Places(id)); return new(select, () => label.Text = WhereWords(id));
            }
        }.Help(Loc.T("可以同时选择多列。各列共用这个账户的登录和设置，额度只读取一次。", "Several columns can be chosen. They share the account's sign-in and settings, and its quota is read once."));
    }
    private IEnumerable<MenuChoice> Places(Guid id)
    {
        foreach (var column in S.UsageColumns)
        {
            var place = column.Id; bool on = column.Accounts.Contains(id); var others = S.AccountsOf(column).Where(app => app.InstanceId != id).Select(app => app.Name).ToList();
            yield return new(others.Count == 0 ? Loc.T("单独一列", "A column of its own") : on ? Loc.T($"与{Quoted(others)}共用一列", $"With {Listed(others)}") : Loc.T($"加入{Quoted(others)}所在的列", $"The column of {Listed(others)}"),
                column.Enabled ? "" : Loc.T("这一列目前不显示", "This column is hidden for now"), on, !on && column.Accounts.Count >= UsageColumn.MaximumAccounts ? Loc.T($"一列最多 {UsageColumn.MaximumAccounts} 个账户", $"A column holds up to {UsageColumn.MaximumAccounts} accounts") : null,
                () => Change(s => { if (s.Column(place) is not { } at) return; if (at.Accounts.Contains(id)) s.LeaveColumn(at, id); else at.Accounts.Add(id); }));
        }
        yield return new(Loc.T("新的一列", "A new column"), Blocked: S.ColumnsFull ? Loc.T($"最多同时显示 {AppPresets.MaximumColumns} 列", $"Up to {AppPresets.MaximumColumns} columns can be shown") : null, Do: () => Change(s => { if (s.Entry(id) is { } app) s.AddColumn(app); }));
    }

    // ---- What both kinds of pages have of an account ----
    private List<RowSpec> UseRows(AppEntry app)
    {
        var id = app.InstanceId;
        return
        [
            new RowSpec(AppRowId(id, "use"), Loc.T("用量来源", "Usage source")) { Control = _ => { var (button, update) = SourceSelector(app, false, source => Change(s => { if (s.Entry(id) is { } now) now.UsageSource = source; })); return new(button, update); } }
                .FoundBy(() => S.Entry(id) is { } now ? [ProviderCatalog.UsageName(now.UsageSource)] : []).Words("统计应用", "usage app")
                .Help(Loc.T("Token 用量、费用和模型明细统计哪个应用。更换额度来源时，新账户沿用这一项，已添加的账户使用它自己的设置。", "The app whose token usage, cost and model details are shown. With another quota source, a new account keeps this choice and one added before uses its own.")),
            ButtonRow(AppRowId(id, "mismatch"), Loc.T("两个来源不同", "The two sources differ"), new RowButton(Loc.T("改为相同", "Make them the same"), () => Change(s => { if (s.Entry(id) is { } now) now.UsageSource = now.QuotaSource; })))
                .ShowIf(WithApp(id, a => ProviderCatalog.IsUsageSource(a.QuotaSource) && a.QuotaSource != a.UsageSource))
                .Note(Loc.T("额度和用量来自两个应用，请确认这是你想要的。", "The quota and the usage come from two apps. Check that this is what you want.")),
            TextRow(AppRowId(id, "name"), Loc.T("显示名称", "Display name"), OfApp(id, a => a.DisplayName, (a, v) => a.DisplayName = v), app.DefaultName, 64).DefaultText(app.DefaultName).Words("重命名", "账户名称", "rename"),
            SwitchRow(AppRowId(id, "ring"), Loc.T("收起时显示配额环", "Ring while collapsed"), OfApp(id, a => a.ShowRing, (a, on) => a.ShowRing = on))
                .ShowIf(s => s.CanHideRing(id))
                .Help(Loc.T("每个账户默认有一个配额环，显示在多列时也只有一个。关闭后，只在展开时显示这个账户。", "Each account has one quota ring, however many columns show it. Off, the account shows only in the expanded panel."))
        ];
    }
    private (List<SectionSpec> Sections, Func<Task> Commit) AccountSections(AppEntry app)
    {
        var id = app.InstanceId; var (connection, commit) = ConnectionRows(app);
        return ([
            new() { Id = "connect", Title = Loc.T("连接", "Connection"), Rows = connection, Shown = s => connection.Any(row => row.Shown?.Invoke(s) != false) },
            new() { Id = "display", Title = Loc.T("显示方式", "Display"), Rows = DisplayRows(id) },
            new() { Id = "offpeak", Title = Loc.T("低峰时间", "Off-peak time"), Rows = OffPeakRows(id) }
        ], commit);
    }
}
