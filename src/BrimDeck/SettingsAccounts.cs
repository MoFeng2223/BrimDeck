using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// What the pages of the AI usage's columns and accounts have in common: who an account is and how it stands, where it shows, and the
// changes to both lists, each of which can be taken back.
public sealed partial class SettingsWindow
{
    // The account whose settings a column's page shows, where the column has several.
    private static readonly Dictionary<Guid, Guid> _pickedAccounts = [];
    private static Guid PickedIn(UsageColumn column) => _pickedAccounts.TryGetValue(column.Id, out var picked) && column.Accounts.Contains(picked) ? picked : column.Accounts.FirstOrDefault();

    // ---- The sign-ins found on this PC ----
    // As last read; they are in the applications' own files, so they are read off the UI thread and the last ones stand meanwhile.
    private static readonly Dictionary<ProviderId, IReadOnlyList<LocalLogin>> _localLogins = [];
    private readonly HashSet<ProviderId> _readingLocal = [];
    private static bool HasLocalLogins(ProviderId source) => source is ProviderId.Claude or ProviderId.Codex;
    private IReadOnlyList<LocalLogin> LocalLogins(ProviderId source) => _localLogins.GetValueOrDefault(source) ?? [];
    // Those inside WSL start it, so they are looked for only where BrimDeck reads WSL anyway.
    private async void ReadLocalLogins(ProviderId source, Action? read = null)
    {
        if (!HasLocalLogins(source) || _app.AccountLogins is not { } logins || !_readingLocal.Add(source)) return;
        bool wsl = S.IncludeWsl || S.Apps.Any(app => app.QuotaSource == source && app.LoginFrom.StartsWith(LocalLogin.Wsl, StringComparison.Ordinal));
        try
        {
            var found = await Task.Run(() => logins.Local(source, wsl));
            if (_localLogins.TryGetValue(source, out var before) && before.SequenceEqual(found)) return;
            _localLogins[source] = found; if (_at.Page == SettingsPage.Usage && _shownPopups.Count == 0) RefreshRows(); read?.Invoke();
        }
        finally { _readingLocal.Remove(source); }
    }
    // The sign-ins an account that follows this PC reads: the one it was told to, else each account the clients are signed in to.
    private IReadOnlyList<LocalLogin> ReadBy(AppEntry app)
    {
        if (!HasLocalLogins(app.QuotaSource) || app.OwnLogin) return [];
        var all = LocalLogins(app.QuotaSource);
        if (app.LoginFrom.Length > 0) return [.. all.Where(login => string.Equals(login.From, app.LoginFrom, StringComparison.OrdinalIgnoreCase))];
        return [.. all.Where(login => login.From is LocalLogin.Cli or LocalLogin.App).DistinctBy(MarkOf)];
    }
    private static string MarkOf(LocalLogin login) => login.Mark.Length > 0 ? login.Mark : login.User.Length > 0 ? login.User : login.From;
    private static string LoginName(ProviderId source, LocalLogin login) => LocalLogin.Client(source, login.From) ?? AppPresets.Name(source);
    private static string AboutLogin(LocalLogin login) => string.Join(" · ", new[] { login.User, login.Plan }.Where(part => part.Length > 0));

    // ---- Who an account is, and how it stands ----
    // The small words under an account's name: the e-mail address or the user name it is signed in with, or the end of its key.
    private string WhoIs(AppEntry app)
    {
        if (app.AccountUser.Length > 0) return ProviderCatalog.Access(app.QuotaSource) == QuotaAccess.Details && app.SecretRevision != Guid.Empty ? Loc.T($"密钥结尾 {app.AccountUser}", $"Key ending in {app.AccountUser}") : app.AccountUser;
        var read = ReadBy(app);
        return read.Count > 1 ? Loc.T($"{read.Count} 个账户", $"{read.Count} accounts") : read.Count == 1 ? read[0].User : "";
    }
    private string WhoAndState(AppEntry app, params string[] more) => string.Join(" · ", new[] { WhoIs(app), Lacking(app) }.Concat(more).Where(part => part.Length > 0));
    // Whether an account was signed in to or filled in. One that never was is not kept once no column shows it.
    private bool Filled(AppEntry app) => app.QuotaSource == ProviderId.Custom ? app.Site.Length > 0 || app.SecretRevision != Guid.Empty || app.Script.Trim().Length > 0 && app.Script != ProviderScripts.Example
        : app.SecretRevision != Guid.Empty || app.LoginFrom.StartsWith(LocalLogin.Folder, StringComparison.Ordinal) || app.CopilotAccountId.Length > 0 || app.HasLogin && app.QuotaSource != ProviderId.Copilot && SignedIn(app) != false;
    // Of the accounts that just left a column; one added on its own stays until it is deleted.
    private void DropEmpty(DeckSettings settings, params IEnumerable<Guid> left) => settings.Apps.RemoveAll(app => left.Contains(app.InstanceId) && app.Kept && !Filled(app) && settings.ColumnsOf(app.InstanceId).Count == 0 && !Profiles.UsedElsewhere(settings, app));
    private IEnumerable<AppEntry> KeptAccounts => S.Apps.Where(app => app.Kept);

    // An account's quotas in the pages of a column that holds up to size of them.
    private int MostOnAPage(AppEntry app, int size)
    {
        var metrics = QuotasOf(app).Metrics;
        var groups = app.QuotaSource is ProviderId.Claude or ProviderId.Antigravity ? QuotaRing.OrderGroups(metrics, metric => metric.Label, app.QuotaGroupOrder, app.QuotaSource, metric => metric.Window) : [[.. metrics]];
        return DashboardUsage.Pages(groups, size).Max(page => page.Count);
    }

    // ---- What a column is called, and where an account shows ----
    private string ColumnName(UsageColumn column)
    {
        var accounts = S.AccountsOf(column);
        return accounts.Count switch { 0 => "", 1 => accounts[0].Name, _ => Loc.T($"{accounts[0].Name} 等 {accounts.Count} 个账户", $"{accounts[0].Name} and {accounts.Count - 1} more") };
    }
    private static string Listed(IEnumerable<string> names) => string.Join(Loc.T("、", ", "), names);
    private static string Quoted(IEnumerable<string> names) => string.Concat(names.Select(name => $"“{name}”"));
    // Where an account shows, besides one column; empty where it shows nowhere else.
    private string Elsewhere(Guid account, Guid? column)
    {
        int others = S.ColumnsOf(account).Count(one => one.Id != column);
        return others == 0 ? "" : others == 1 ? Loc.T("也显示在另一列中", "Also in another column") : Loc.T($"也显示在另外 {others} 列中", $"Also in {others} other columns");
    }
    private string WhereWords(Guid account)
    {
        var columns = S.ColumnsOf(account);
        if (columns.Count != 1) return columns.Count == 0 ? Loc.T("不显示", "Not shown") : Loc.T($"{columns.Count} 列", $"{columns.Count} columns");
        return columns[0].Accounts.Count == 1 ? Loc.T("单独一列", "A column of its own") : Loc.T("与其他账户共用一列", "Shares a column");
    }

    // ---- Changes to the two lists ----
    // Takes back a change just made, given the settings before it, in every profile it reached (SettingsUndo). A key already deleted is gone.
    private Action TakeBack(DeckSettings was)
    {
        var after = S.Copy();
        return () =>
        {
            foreach (var added in S.Apps.Where(app => after.Entry(app.InstanceId) is not null && was.Entry(app.InstanceId) is null)) CancelSignIn(added.InstanceId);
            var back = SettingsUndo.BringBack(S, was, after, _app.HoldingRule?.ClickThrough == true);
            foreach (var app in back.Apps.Where(app => S.Entry(app.InstanceId) is null && !S.DroppedKeys.Contains(app.InstanceId))) app.SecretRevision = Guid.Empty;
            Write(back, DeckRefresh.All); StayOnPage();
        };
    }
    // The page of a column or an account that is gone gives way to the list it was opened from; one that shows another account now is
    // made again (ColumnPage).
    private void StayOnPage()
    {
        if (_at.Page == SettingsPage.Usage && _at.Sub is { } sub && !HasSub(_pages[SettingsPage.Usage], sub)) Go(new(SettingsPage.Usage, "apps", _sub?.Parent));
    }
    private void OpenColumn(Guid column) { string sub = column.ToString("N"); if (_at.Page == SettingsPage.Usage && _at.Sub == sub) Rebuild(); else Go(new(SettingsPage.Usage, "apps", sub)); }

    // Leads to a row of an account: on the page of the column that shows it, else on its own.
    private void ShowAccountRow(Guid account, string row)
    {
        var column = S.ColumnsOf(account).FirstOrDefault(); if (column is not null) _pickedAccounts[column.Id] = account;
        Go(new(SettingsPage.Usage, "apps", column?.Id.ToString("N") ?? AccountSub(account), Row: row));
    }

    // Puts an account, new or known, into a column, or into a new one at the end, and opens that column's page.
    private void PlaceAccount(Guid? into, AppEntry app, bool open = true)
    {
        bool off = !Features.IsOn(S, SettingsPage.Usage); var was = S; Guid shown = default; bool hidden = false;
        Change(s =>
        {
            if (off) s.UsagePage = true;
            if (into is { } id && s.Column(id) is { } column)
            {
                if (s.Entry(app.InstanceId) is null) s.Apps.Add(app);
                if (!column.Accounts.Contains(app.InstanceId)) column.Accounts.Add(app.InstanceId);
                shown = id;
            }
            else { var made = s.AddColumn(app); shown = made.Id; hidden = !made.Enabled; }
        });
        _pickedAccounts[shown] = app.InstanceId; string name = S.Entry(app.InstanceId)?.Name ?? app.Name;
        if (open) OpenColumn(shown);
        Toast((off ? Loc.T($"已开启 AI 用量，并添加“{name}”", $"AI usage turned on and {name} added") : into is null ? Loc.T($"已添加“{name}”", $"{name} added") : Loc.T($"已将“{name}”添加到这一列", $"{name} added to this column"))
            + (hidden ? Loc.T($"。已显示 {AppPresets.MaximumColumns} 列，它暂不显示", $". {AppPresets.MaximumColumns} columns are shown already, so it is not shown for now") : ""), TakeBack(was));
    }
    // Shows another account in the place of one in a column.
    private void SwapAccount(Guid column, Guid from, AppEntry to)
    {
        if (from == to.InstanceId) return;
        CancelSignIn(from); _loginNotes.Remove(from); _pickedAccounts[column] = to.InstanceId;
        Change(s =>
        {
            if (s.Column(column) is not { } at) return;
            // A new account is drawn as the one before.
            if (s.Entry(to.InstanceId) is null) foreach (var theme in s.ThemeChoices.Values)
                if (theme.Apps.TryGetValue(from.ToString("N"), out var colors)) theme.Apps[to.InstanceId.ToString("N")] = new() { Theme = colors.Theme, Warning = colors.Warning, Critical = colors.Critical };
            s.UseAccount(at, from, to); DropEmpty(s, from);
        });
        OpenColumn(column);
    }
    // A new account of a source, with the choices of another one of the same source; of an account of another source (instead), those that
    // do not depend on the source.
    private static AppEntry NewAccount(ProviderId source, AppEntry? like = null, string from = "", AppEntry? instead = null)
    {
        var app = like?.QuotaSource == source ? like.Copy() : new AppEntry { QuotaSource = source, UsageSource = ProviderCatalog.UsageBeside(source), Script = source == ProviderId.Custom ? ProviderScripts.Example : "" };
        app.InstanceId = Guid.NewGuid(); app.LoginFrom = from; app.LoginRevision = ProviderCatalog.HasLogin(source) || from == LocalLogin.Own ? Guid.NewGuid() : Guid.Empty;
        app.SecretRevision = Guid.Empty; app.CopilotAccountId = app.AccountUser = app.AccountMark = app.DisplayName = ""; app.AccountNumber = 0; app.ShowRing = true;
        if (instead is null) return app;
        app.UsageSource = instead.UsageSource; app.OffPeak = instead.Copy().OffPeak;
        (app.ThemeColor, app.WarningColor, app.CriticalColor) = (instead.ThemeColor, instead.WarningColor, instead.CriticalColor);
        (app.OffPeakColor, app.OffPeakWarningColor, app.OffPeakCriticalColor) = (instead.OffPeakColor, instead.OffPeakWarningColor, instead.OffPeakCriticalColor);
        return app;
    }

    private void SplitColumn(Guid id)
    {
        if (S.Column(id) is not { Accounts.Count: > 1 }) return;
        var was = S;
        Go(new(SettingsPage.Usage, "apps"));
        Change(s =>
        {
            var column = s.Column(id)!; int at = s.UsageColumns.IndexOf(column); int shown = s.ShownColumns.Count;
            var made = column.Accounts.Skip(1).Select(account => new UsageColumn { Accounts = [account], PageSize = column.PageSize, Enabled = column.Enabled && shown++ < AppPresets.MaximumColumns }).ToList();
            column.Accounts = [column.Accounts[0]]; s.UsageColumns.InsertRange(at + 1, made);
        });
        Toast(Loc.T("已拆分为单独的列", "Split into columns of their own"), TakeBack(was));
    }
    private void LeaveColumn(Guid id, Guid account)
    {
        if (S.Column(id) is not { } column || S.Entry(account) is not { } app) return;
        var was = S; string name = app.Name; bool stays = app.Kept && Filled(app) && S.ColumnsOf(account).Count == 1;
        CancelSignIn(account); Change(s => { if (s.Column(id) is { } at) s.LeaveColumn(at, account); DropEmpty(s, account); });
        if (S.Column(id) is null) StayOnPage(); else if (_at.Sub == id.ToString("N")) Rebuild();
        Toast(StillListed([app]) is { } listed ? listed : stays ? Loc.T($"已从这一列移除“{name}”，账户仍保留在“账户”中", $"{name} left this column; it stays under Accounts") : Loc.T($"已从这一列移除“{name}”", $"{name} left this column"), TakeBack(was));
    }
    private void RemoveColumn(Guid id)
    {
        if (S.Column(id) is not { } column) return;
        // The accounts nothing else shows go with it unless they are to be kept.
        var only = S.AccountsOf(column).Where(app => app.Kept && Filled(app) && S.ColumnsOf(app.InstanceId).Count == 1 && !Profiles.UsedElsewhere(S, app)).ToList(); var had = S.AccountsOf(column);
        CheckBox? drop = null;
        if (only.Count > 0)
        {
            var words = TextLine(Loc.T($"同时删除账户{Quoted(only.Select(app => app.Name))}", $"Also delete {(only.Count == 1 ? "the account" : "the accounts")} {Listed(only.Select(app => app.Name))}"), 12.5); words.TextWrapping = TextWrapping.Wrap;
            drop = new CheckBox { Style = (Style)FindResource("SettingsCheck"), IsChecked = true, Content = words }; AutomationProperties.SetName(drop, words.Text);
        }
        if (!Confirm(Loc.T("移除这一列", "Remove this column"), Loc.T("面板将不再显示这一列。", "The panel no longer shows this column.")
            + (drop is null ? "" : "\n" + Loc.T("删除账户时，连同它的登录、密钥和设置一起删除。保留的账户以后可以直接添加到任意一列。", "Deleting an account deletes its sign-in, key and settings too. An account that is kept can be added to any column later.")),
            Loc.T("移除", "Remove"), subject: drop)) return;
        if (S.Column(id) is null) return;
        var gone = drop?.IsChecked == true ? only.Select(app => app.InstanceId).ToHashSet() : [];
        foreach (var account in column.Accounts.Where(account => gone.Contains(account) || S.Entry(account) is { Kept: false })) CancelSignIn(account);
        var was = S;
        Go(new(SettingsPage.Usage, "apps"));
        Change(s =>
        {
            if (s.Column(id) is not { } at) return;
            var left = at.Accounts.ToList();
            foreach (var account in left) if (gone.Contains(account)) s.RemoveAccount(account); else s.LeaveColumn(at, account);
            DropEmpty(s, left);
        });
        Toast(StillListed(had) ?? Loc.T("已移除", "Removed"), TakeBack(was));
    }
    // An account read automatically that another profile uses stays, hidden here; what says so after its column was removed.
    private string? StillListed(IEnumerable<AppEntry> had)
        => had.Where(app => !app.Kept && S.ColumnsOf(app.InstanceId) is { Count: > 0 } columns && columns.All(column => !column.Enabled)).Select(app => app.Name).ToList() is { Count: > 0 } names
            ? Loc.T($"其他配置仍在使用{Quoted(names)}，已在当前配置中隐藏", $"{Listed(names)} is still used in another profile and is hidden in this one") : null;
    private void DeleteAccount(Guid id)
    {
        if (S.Entry(id) is not { } app) return;
        bool elsewhere = Profiles.UsedElsewhere(S, app), shown = elsewhere || S.ColumnsOf(id).Count > 0;
        if (!Confirm(Loc.T("删除账户", "Delete account"), Loc.T($"将删除“{app.Name}”，连同它的登录、密钥和设置。", $"This deletes {app.Name} with its sign-in, key and settings.") + (elsewhere ? Loc.T("所有配置都不再显示这个账户。", " No profile shows it any more.") : shown ? Loc.T("面板中也不再显示这个账户。", " The panel no longer shows it either.") : ""), Loc.T("删除", "Delete"))) return;
        CancelSignIn(id); if (S.Entry(id) is null) return;
        var was = S; string name = app.Name;
        if (_at.Sub == AccountSub(id)) Go(new(SettingsPage.Usage, "apps", AccountsSub));
        Change(s => s.RemoveAccount(id));
        Toast(Loc.T($"已删除“{name}”", $"{name} deleted"), TakeBack(was));
    }

    // The ends of the keys saved before BrimDeck noted them, read once.
    private bool _keyEndsRead;
    private async void ReadKeyEnds()
    {
        if (_keyEndsRead || _app.Secrets is null) return;
        _keyEndsRead = true;
        var asked = S.Apps.Where(app => app.SecretRevision != Guid.Empty && app.AccountUser.Length == 0).Select(app => (app.InstanceId, app.QuotaSource, app.SecretRevision)).ToList();
        if (asked.Count == 0) return;
        try
        {
            var ends = await _app.Saves.Turn(() => Task.Run(() => asked.Select(one => (one.InstanceId, one.SecretRevision, End: AppEntry.KeyEnd(one.QuotaSource, _app.Secrets.Read(one.InstanceId)))).Where(one => one.End.Length > 0).ToList()));
            if (ends.Count > 0) Change(s => { foreach (var (id, revision, end) in ends) if (s.Entry(id) is { } app && app.SecretRevision == revision) app.AccountUser = end; }, DeckRefresh.None);
        }
        // Without it the account is told apart by its number.
        catch (Exception ex) when (SaveQueue.IsFault(ex)) { }
    }

    // ---- A menu under a button ----
    // One entry of such a menu: a heading, or a choice with what it does. Blocked: why it cannot be chosen.
    private sealed record MenuChoice(string Name, string About = "", bool Current = false, string? Blocked = null, Action? Do = null, ProviderId? Icon = null);
    // The list is asked for each time the menu opens.
    private void AttachMenu(DropDownButton button, Func<IEnumerable<MenuChoice>> choices, double width = 300)
    {
        var popup = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        TogglePopup(button, popup, () => MenuSurface(choices(), width, act => { popup.IsOpen = false; PopupMotion.AfterClose(act); }));
        popup.Opened += (_, _) => { button.CloseMenu = () => popup.IsOpen = false; FitMenuToScreen(button, popup, (FrameworkElement)popup.Child); };
        popup.Closed += (_, _) => { button.CloseMenu = null; Dispatcher.BeginInvoke(() => { if (!popup.IsOpen) popup.Child = null; }); };
    }
    private Border MenuSurface(IEnumerable<MenuChoice> choices, double width, Action<Action> choose)
    {
        var items = new StackPanel();
        foreach (var choice in choices)
        {
            if (choice.Do is not { } act) { AddMenuHeading(items, choice.Name); continue; }
            var item = MenuEntry(choice.Name, "", choice.Blocked is null, choice.Current); Annotate(item, choice.Blocked ?? choice.About, choice.Icon);
            item.Click += (_, _) => choose(act); AutomationProperties.SetName(item, choice.Name); items.Children.Add(item);
        }
        return new()
        {
            Child = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = items, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            Width = width, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(4)
        };
    }
    private void AddMenuHeading(StackPanel items, string words)
    {
        if (items.Children.Count > 0) items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(4, 5, 4, 3) });
        var header = TextLine(words, 11, TextTertiary); header.Margin = new Thickness(10, 4, 10, 3); items.Children.Add(header);
    }
    // A line of small words under an entry's name, and an icon before both.
    private void Annotate(Button item, string about, ProviderId? source)
    {
        if (about.Length > 0)
        {
            var name = (FrameworkElement)item.Content; item.Content = null;
            var note = TextLine(about, 11, TextTertiary); note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 2, 0, 0);
            var lines = new StackPanel(); lines.Children.Add(name); lines.Children.Add(note); item.Content = lines; item.Padding = new Thickness(9, 4, 9, 4);
        }
        if (source is not { } drawn) return;
        var text = (FrameworkElement)item.Content; item.Content = null; text.VerticalAlignment = VerticalAlignment.Center;
        var icon = SourceIcon(drawn, 20); icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(0, 0, 10, 0);
        var line = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); line.Children.Add(icon); line.Children.Add(text); item.Content = line;
    }
}
