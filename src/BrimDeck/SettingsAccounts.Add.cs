using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// Adding an application or an account: the menus it is chosen from, and the window that signs in to one, takes its key, or picks one this
// PC is signed in to.
public sealed partial class SettingsWindow
{
    // ---- The menus ----
    private DropDownButton? _addApp;
    private FrameworkElement AddAppButton()
    {
        string text = Loc.T("添加应用", "Add app");
        var button = _addApp = new DropDownButton { Style = (Style)FindResource("SettingsOutlineButton"), FontSize = 12.5, Height = 30, Padding = new Thickness(13, 0, 13, 0) }; Lined(button, PlusMark(text));
        AutomationProperties.SetName(button, text); button.Click += (_, _) => { if (button.CloseMenu is { } close) close(); else OpenAddMenu(button, null, null); };
        return button;
    }
    // The sources and the accounts there are, for a new column or for the one given. offered: the source a search led here for, which Enter adds.
    private void OpenAddMenu(DropDownButton? button, ProviderId? offered, Guid? column)
    {
        if (button is not { IsLoaded: true, IsEnabled: true }) return;
        using var fonts = OwnFonts();
        void Choose(Action act) { button.CloseMenu?.Invoke(); PopupMotion.AfterClose(act); }
        var inside = column is { } id && S.Column(id) is { } at ? S.AccountsOf(at) : [];
        var here = inside.Select(app => app.QuotaSource).ToHashSet(); var added = S.Apps.Select(app => app.QuotaSource).ToHashSet();
        var sources = ProviderCatalog.Sources.Where(source => !here.Contains(source)).ToList(); var search = new SourceSearch(ProviderCatalog.Sources, AppPresets.Name);
        var (list, options) = SourceOptions(sources, AppPresets.Name, quota: true, null, source => Choose(() => AddUsageApp(source, column)), source =>
        {
            string note = !added.Contains(source) ? "" : ProviderCatalog.TakesMore(source) ? Loc.T("已添加，可以再添加一个账户", "Added; another account can be added") : column is null ? FollowsThisPC(source) : "";
            return string.Join(Loc.T("。", ". "), new[] { AboutSource(source), note }.Where(part => !string.IsNullOrEmpty(part))) is { Length: > 0 } about ? about : null;
        }, icons: true);
        // One that only follows this PC's sign-in has nothing to show a second time.
        if (column is null) foreach (var (source, option) in options) if (added.Contains(source) && !ProviderCatalog.TakesMore(source)) { option.IsEnabled = false; option.Opacity = .5; }
        var accounts = new List<(Button Item, ProviderId Source, string Words)>();
        Button Account(AppEntry app)
        {
            bool shown = S.ColumnsOf(app.InstanceId).Any(one => one.Enabled); var item = MenuEntry(app.Name, "", true, false); var account = app.InstanceId;
            Annotate(item, WhoAndState(app, shown ? Loc.T("已显示在面板中", "Shown in the panel") : Loc.T("没有显示在面板中", "Not shown in the panel")), app.QuotaSource);
            AutomationProperties.SetName(item, app.Name); item.Click += (_, _) => Choose(() => { if (S.Entry(account) is { } now) PlaceAccount(column, now); });
            accounts.Add((item, app.QuotaSource, app.Name + " " + WhoIs(app))); return item;
        }
        var known = KeptAccounts.Where(app => inside.All(one => one.InstanceId != app.InstanceId)).ToList(); var items = new StackPanel();
        void AddAll(StackPanel from) { var moved = from.Children.Cast<UIElement>().ToList(); from.Children.Clear(); if (items.Children.Count > 0 && moved.Count > 0) items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(4, 5, 4, 3) }); foreach (var one in moved) items.Children.Add(one); }
        void AddKnown() { if (known.Count == 0) return; AddMenuHeading(items, column is null ? Loc.T("已有的账户，再显示一列", "Accounts to show in another column") : Loc.T("已有的账户", "Accounts")); foreach (var app in known) items.Children.Add(Account(app)); }
        if (column is null) { AddAll(list); AddKnown(); }
        else
        {
            foreach (var source in here.Where(ProviderCatalog.TakesMore))
            {
                string name = Loc.T($"另一个“{AppPresets.Name(source)}”账户…", $"Another {AppPresets.Name(source)} account…"); var item = MenuEntry(name, "", true, false); Annotate(item, "", source);
                AutomationProperties.SetName(item, name); item.Click += (_, _) => Choose(() => AddUsageApp(source, column)); accounts.Add((item, source, name)); items.Children.Add(item);
            }
            AddKnown(); AddAll(list);
        }
        var first = offered is { } asked ? options.GetValueOrDefault(asked) : null; if (first is not null) first.Background = UI.Brush(Inset);
        SearchMenu(button, Loc.T("搜索应用或账户", "Search apps or accounts"), 300, items, first, text =>
        {
            var found = search.Find(text).ToList(); string typed = text.Trim();
            return found.SelectMany(source => (options.TryGetValue(source, out var option) ? [option] : Array.Empty<Button>()).Concat(accounts.Where(one => one.Source == source).Select(one => one.Item)))
                .Concat(accounts.Where(one => !found.Contains(one.Source) && one.Words.Contains(typed, StringComparison.CurrentCultureIgnoreCase)).Select(one => one.Item));
        }, offered: first)();
    }
    private static string FollowsThisPC(ProviderId source) => Loc.T($"只读取本机当前登录的账户，在 {AppPresets.Name(source)} 中切换账户后随之改变", $"Follows the account {AppPresets.Name(source)} is signed in to on this PC");
    // Leads to the list the application is added from, with it in view.
    private void OfferApp(ProviderId source)
    {
        Go(new(SettingsPage.Usage, "apps"));
        // A menu closes as the page under it scrolls, so the page stands at its top first.
        WhenShown(() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (_at.Page != SettingsPage.Usage || _at.Sub is not null) return; StopScroll(); _scroll.ScrollToTop(); _scroll.UpdateLayout(); OpenAddMenu(_addApp, source, null); }));
    }
    // Adds an application, to a column or as a new one, and opens that column's page, where it is signed in to. Of one there is an account
    // of already, another is chosen or signed in to first. With the AI usage off, its page in the panel is switched on.
    private void AddUsageApp(ProviderId source, Guid? column = null)
    {
        var there = S.Apps.Where(app => app.QuotaSource == source).ToList();
        if (column is { } id && S.Column(id) is { } at && there.FirstOrDefault(app => !app.Kept && app.LoginFrom.Length == 0 && !at.Accounts.Contains(app.InstanceId)) is { } known) PlaceAccount(column, known);
        else if (there.Count == 0 || source == ProviderId.Custom) PlaceAccount(column, NewAccount(source));
        else if (ProviderCatalog.TakesMore(source)) AddAccount(source, added => PlaceAccount(column, added));
    }
    // The accounts page's own menu keeps an account without changing the panel. An application read automatically needs none, so it stands
    // last, for a further account of it.
    private void OpenAccountMenu(DropDownButton button)
    {
        using var fonts = OwnFonts();
        List<ProviderId> sources = [.. ProviderCatalog.Sources.Where(source => ProviderCatalog.Access(source) != QuotaAccess.Automatic)], more = [.. ProviderCatalog.Sources.Where(source => ProviderCatalog.SignInWay(source) != SignInWay.None)];
        void Choose(ProviderId source) { button.CloseMenu?.Invoke(); PopupMotion.AfterClose(() => KeepAccount(source)); }
        var (items, options) = SourceOptions(sources, AppPresets.Name, quota: true, null, Choose, AboutSource, icons: true);
        AddMenuHeading(items, Loc.T("自动读取的应用：另外登录一个账户", "Apps read automatically: a further account"));
        foreach (var source in more) { var item = MenuEntry(AppPresets.Name(source), "", true, false); Annotate(item, "", source); AutomationProperties.SetName(item, AppPresets.Name(source)); item.Click += (_, _) => Choose(source); items.Children.Add(item); options.Add(source, item); }
        var search = new SourceSearch([.. sources, .. more], AppPresets.Name);
        SearchMenu(button, Loc.T("搜索应用", "Search apps"), 300, items, null, text => search.Find(text).Select(source => options[source]))();
    }
    private void KeepAccount(ProviderId source)
    {
        // A script is written on the account's own page.
        if (source == ProviderId.Custom) { var made = NewAccount(source); Keep(made); Go(new(SettingsPage.Usage, "apps", AccountSub(made.InstanceId))); }
        else AddAccount(source, Keep, onlySignIn: true);
        void Keep(AppEntry added)
        {
            var was = S; Change(s => s.Apps.Add(added));
            Toast(Loc.T($"已添加账户“{S.Entry(added.InstanceId)?.Name ?? added.Name}”", $"{S.Entry(added.InstanceId)?.Name ?? added.Name} added"), TakeBack(was));
        }
    }

    // ---- The window that adds an account ----
    // like: the account whose colors and other choices a new one of the same source takes. onlySignIn: the accounts this PC is signed in to
    // are not offered. An application whose sign-in cannot be kept twice takes another account through the source that reads the same quota
    // with a key (ProviderCatalog.ByKey); beside: that application, which the window then says.
    private void AddAccount(ProviderId source, Action<AppEntry> done, AppEntry? like = null, bool onlySignIn = false, ProviderId? beside = null)
    {
        if (ProviderCatalog.ByKey(source) is { } by) { AddAccount(by, done, beside: source); return; }
        string name = AppPresets.Name(source);
        var shell = SyncDialog(onlySignIn && ProviderCatalog.Access(source) == QuotaAccess.Automatic ? Loc.T($"登录另一个“{name}”账户", $"Sign in to another {name} account") : Loc.T($"添加“{name}”账户", $"Add a {name} account"), 460);
        using var open = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token); Action? after = null;
        if (beside is { } first)
        {
            var why = TextLine(Loc.T($"“{AppPresets.Name(first)}”只能读取本机当前登录的账户。其他账户通过“{name}”添加，额度相同。", $"{AppPresets.Name(first)} can only read the account this PC is signed in to. Other accounts are added as {name}, with the same quota."), 12.5, TextSecondary);
            why.TextWrapping = TextWrapping.Wrap; why.LineHeight = 19; why.Margin = new Thickness(0, 0, 0, 14); shell.Body.Children.Add(why);
        }
        FillAddAccount(shell.Body, source, like, onlySignIn, act => { after = act; shell.Window.Close(); }, done, open.Token);
        shell.Window.Closed += (_, _) => open.Cancel();
        shell.Window.ShowModal();
        // What is added opens its page, so the window is gone by then.
        after?.Invoke();
    }
    // The window's content. close: ends the window and then does what it is given, if anything.
    private void FillAddAccount(StackPanel body, ProviderId source, AppEntry? like, bool onlySignIn, Action<Action?> close, Action<AppEntry> done, CancellationToken ct)
    {
        string name = AppPresets.Name(source); var access = ProviderCatalog.Access(source); var way = access == QuotaAccess.Automatic ? ProviderCatalog.SignInWay(source) : SignInWay.None;
        bool pair = ProviderCatalog.NeedsAkSk(source), signsIn = way != SignInWay.None || ProviderCatalog.HasLogin(source), picks = access == QuotaAccess.Automatic && !onlySignIn && HasLocalLogins(source), typed = access == QuotaAccess.Details;
        // The account being signed in to, and the sign-in itself; what is not added in the end is deleted again.
        AppEntry? signed = null; AccountLogins.Found? found = null; CancellationTokenSource? running = null; AccountLogins.Stage stage = default; Func<string, Task>? takesCode = null; string? device = null, problem = null; bool codeOpen = false, lacks = false, added = false;
        LocalLogin? picked = null; bool other = !picks; var host = new StackPanel(); body.Children.Add(host);

        // The fields stand through every drawing of the window.
        TextBox? site = null, keyId = null; SecretField? key = null; Border? siteFrame = null, idFrame = null; CheckBox? http = null; TextBlock? siteNote = null;
        TextBox Box(string title, Func<string> hint, int length, out Border frame) { var box = PlainBox(title, "", length); (frame, var show) = FramedField(box, hint); frame.Width = double.NaN; show(); box.TextChanged += (_, _) => Ready(); return box; }
        Button add = null!; var label = Box(Loc.T("账户名称", "Account name"), () => NextName(source), 64, out var labelFrame);
        var code = Box(Loc.T("授权码", "Authorization code"), () => Loc.T("粘贴网页中显示的授权码", "Paste the code the page shows"), 4096, out var codeFrame);
        if (typed)
        {
            if (ProviderCatalog.NeedsSite(source))
            {
                site = Box(Loc.T("站点地址", "Site address"), () => "https://", 2000, out siteFrame);
                http = new CheckBox { Style = (Style)FindResource("SettingsCheck"), Content = Loc.T("允许 HTTP，密钥会以明文发送", "Allow HTTP; the key is sent in plain text") }; http.Checked += (_, _) => Ready(); http.Unchecked += (_, _) => Ready();
                siteNote = TextLine("", 12, _palette.Negative); siteNote.TextWrapping = TextWrapping.Wrap;
            }
            if (pair) keyId = Box("AccessKey ID", () => Loc.T("填写 AccessKey ID", "Enter the AccessKey ID"), 1024, out idFrame);
            key = MakeSecret(pair ? "Secret Access Key" : Loc.T("API 密钥", "API key"), "new-account-key", () => pair ? Loc.T("填写 Secret Access Key", "Enter the Secret Access Key") : Loc.T("粘贴密钥", "Paste the key"), () => Task.FromResult(""), null);
            key.Frame.Width = double.NaN; key.Show(); key.Edited += Ready;
        }
        add = ActionButton(Loc.T("添加", "Add"), Add, primary: true); var cancel = ActionButton(Loc.T("取消", "Cancel"), () => close(null)); cancel.Style = (Style)FindResource("SettingsOutlineButton");
        foreach (var button in new[] { cancel, add }) { button.MinWidth = 84; button.Padding = new Thickness(14, 6, 14, 6); }
        add.Margin = new Thickness(8, 0, 0, 0); body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0), Children = { cancel, add } });
        ct.Register(() => Dispatcher.BeginInvoke(() => { running?.Cancel(); Discard(); }));
        if (picks) ReadLocalLogins(source, Draw);
        if (way == SignInWay.Program) Look();
        Draw();

        async void Look() { bool there = await Task.Run(() => _app.AccountLogins.ProgramFound(source)); if (lacks == there) { lacks = !there; Draw(); } }
        void Discard() { if (added || signed is not { } unused) return; signed = null; _ = Task.Run(() => { try { _app.RemoveQuotaLogin(unused.QuotaSource, unused.LoginKey); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }); }
        bool Entered() => key is not null && key.Text.Length > 0 && (keyId is null || keyId.Text.Trim().Length > 0) && (site is null || SiteFault() is null);
        string? SiteFault()
        {
            var address = ProviderCatalog.NormalizeSite(site!.Text);
            if (address.Length == 0) return "";
            try { return ProviderCatalog.ValidateUrl(address, http!.IsChecked == true).Query.Length > 0 ? Loc.T("站点地址不应包含查询参数。", "The site address must not contain query parameters.") : null; }
            catch (InvalidDataException ex) { return ex.Message; }
        }
        void Ready()
        {
            add.IsEnabled = running is null && (picked is not null || signed is not null || typed && Entered());
            if (site is null) return;
            bool plain = Uri.TryCreate(site.Text.Trim(), UriKind.Absolute, out var uri) && ProviderCatalog.NeedsHttps(uri); http!.Visibility = plain ? Visibility.Visible : Visibility.Collapsed;
            string fault = plain || !site.Text.Contains('.') ? "" : SiteFault() ?? ""; siteNote!.Text = fault; siteNote.Visibility = fault.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        void Field(string title, FrameworkElement field)
        {
            var words = TextLine(title, 12.5, TextSecondary); words.VerticalAlignment = VerticalAlignment.Center; words.TextWrapping = TextWrapping.Wrap;
            var line = new Grid { Margin = new Thickness(0, host.Children.Count == 0 ? 0 : 10, 0, 0) }; line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Loc.IsEnglish ? 126 : 118) }); line.ColumnDefinitions.Add(new ColumnDefinition());
            (field.Parent as Panel)?.Children.Remove(field); Grid.SetColumn(field, 1); line.Children.Add(Inked(words)); line.Children.Add(field); host.Children.Add(line);
        }

        void Draw()
        {
            using var fonts = OwnFonts();
            host.Children.Clear();
            if (picks) foreach (var login in LocalLogins(source).Where(login => !login.From.StartsWith(LocalLogin.Folder, StringComparison.Ordinal))) host.Children.Add(LoginChoice(login));
            if (picks) host.Children.Add(Choice(Loc.T("登录另一个账户…", "Sign in to another account…"), Loc.T("在浏览器中登录，不影响应用当前的登录", "In the browser; the app's own sign-in stays as it is"), false, other, () => { if (other) return; other = true; picked = null; Draw(); }));
            if (signsIn && other) host.Children.Add(SignInBox());
            if (signed is not null && found is not { User.Length: > 0 }) Field(Loc.T("账户名称", "Account name"), labelFrame);
            if (typed)
            {
                if (pair) { var or = TextLine(Loc.T("也可以填写 AccessKey：", "Or enter an AccessKey:"), 12.5, TextSecondary); or.Margin = new Thickness(0, 14, 0, 0); host.Children.Add(or); }
                if (siteFrame is not null) { Field(Loc.T("站点地址", "Site address"), siteFrame); foreach (var under in new FrameworkElement[] { http!, siteNote! }) { (under.Parent as Panel)?.Children.Remove(under); under.Margin = new Thickness(Loc.IsEnglish ? 126 : 118, 4, 0, 0); host.Children.Add(under); } }
                if (idFrame is not null) Field("AccessKey ID", idFrame);
                Field(pair ? "Secret Access Key" : Loc.T("API 密钥", "API key"), key!.Frame);
                if (signed is null) Field(Loc.T("显示名称", "Display name"), labelFrame);
                var note = TextLine(Loc.T("密钥加密保存在本机。", "The key is stored encrypted on this PC."), 12, TextTertiary); note.Margin = new Thickness(Loc.IsEnglish ? 126 : 118, 6, 0, 0); host.Children.Add(note);
            }
            Ready();
        }
        FrameworkElement LoginChoice(LocalLogin login) => Choice(LoginName(source, login), AboutLogin(login), S.Apps.Any(app => app.QuotaSource == source && app.LoginFrom == login.From), picked == login,
            () => { picked = login; if (other) { other = false; running?.Cancel(); Draw(); } else Ready(); });
        FrameworkElement Choice(string title, string about, bool there, bool on, Action act)
        {
            var lines = new StackPanel(); lines.Children.Add(TextLine(title, 13)); if (about.Length > 0) { var small = TextLine(about, 11.5, TextSecondary); small.TextTrimming = TextTrimming.CharacterEllipsis; lines.Children.Add(small); }
            var content = new DockPanel(); if (there) { var state = TextLine(Loc.T("已添加", "Added"), 12, TextTertiary); state.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(state, Dock.Right); content.Children.Add(state); } content.Children.Add(lines);
            var choice = new RadioButton { Style = (Style)FindResource("SettingsRadio"), GroupName = "account-login", IsChecked = on, Content = content, Margin = new Thickness(0, 5, 0, 5), VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0) };
            AutomationProperties.SetName(choice, title); choice.Checked += (_, _) => act(); return choice;
        }
        FrameworkElement SignInBox()
        {
            bool installs = lacks && way == SignInWay.Program, waiting = running is not null; var box = new StackPanel();
            var words = TextLine(installs ? Loc.T($"登录另一个账户需要 {AccountLogins.ProgramName(source)}，这台电脑上没有安装。当前账户的读取不受影响。", $"Signing in to another account needs {AccountLogins.ProgramName(source)}, which is not installed on this PC. Reading the current account goes on as before.")
                : access == QuotaAccess.Automatic ? Loc.T("单击后会打开浏览器，请登录要添加的账户。如果浏览器已经登录了其他账户，请先切换。", "This opens the browser. Sign in to the account to add; if the browser is signed in to another one, switch first.")
                : Loc.T($"在浏览器中登录“{name}”。浏览器已经登录了其他账户时，请先在网站上退出或切换账户，否则会再次添加同一个账户。", $"Sign in to {name} in the browser. If the browser is signed in to another account, sign out or switch on the website first, or the same account is added again."), 12.5);
            words.TextWrapping = TextWrapping.Wrap; words.LineHeight = 19; words.Margin = new Thickness(0, 0, 0, 12); box.Children.Add(words);
            var dot = new Ellipse { Width = 7, Height = 7, StrokeThickness = 1.4 }; string color = waiting ? _palette.Caution : signed is not null ? _palette.Positive : TextTertiary; dot.Stroke = UI.Brush(color); dot.Fill = waiting || signed is not null ? UI.Brush(color) : null;
            var state = TextLine(waiting ? stage switch
                {
                    AccountLogins.Stage.Installing => Loc.T($"正在安装 {AccountLogins.ProgramName(source)}…", $"Installing {AccountLogins.ProgramName(source)}…"),
                    AccountLogins.Stage.Reading => Loc.T("正在读取账户…", "Reading the account…"),
                    _ => source == ProviderId.Dola ? Loc.T("登录后关闭浏览器窗口", "Sign in, then close the browser window") : Loc.T("等待在浏览器中登录…", "Waiting for the sign-in in the browser…")
                } : signed is null ? Loc.T("未登录", "Not signed in") : found is { User.Length: > 0 } ? Loc.T($"已登录 {found.User}", $"Signed in as {found.User}") : Loc.T("已登录", "Signed in"), 12.5, TextSecondary);
            AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
            string act = waiting ? Loc.T("取消", "Cancel") : installs ? Loc.T("安装并登录", "Install and sign in") : signed is not null ? Loc.T("重新登录", "Sign in again") : Loc.T("在浏览器中登录", "Sign in in the browser");
            var button = OutlineButton(act, () => { if (running is { } now) now.Cancel(); else SignInNow(installs); }); AutomationProperties.SetAutomationId(button, "new-account-sign-in");
            var line = new DockPanel { LastChildFill = false }; line.Children.Add(button); line.Children.Add(new MarkedLine(dot, state, 6) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }); box.Children.Add(line);
            if (waiting && device is { } shown) { var typing = TextLine(Loc.T($"在打开的页面输入设备码 {shown}，再确认授权。", $"Enter the device code {shown} on the page that opened, then authorize."), 12.5); typing.TextWrapping = TextWrapping.Wrap; typing.Margin = new Thickness(0, 10, 0, 0); box.Children.Add(typing); }
            if (waiting && takesCode is { } take)
            {
                if (!codeOpen) { var ask = TextLink(Loc.T("网页显示了授权码？", "Does the page show a code?"), () => { codeOpen = true; Draw(); code.Focus(); }, 12.5); ask.HorizontalAlignment = HorizontalAlignment.Left; ask.Margin = new Thickness(0, 10, 0, 0); box.Children.Add(ask); }
                else
                {
                    void Send() { if (code.Text.Trim() is { Length: > 0 } text) Hand(take, text); }
                    var send = OutlineButton(Loc.T("提交", "Submit"), Send); send.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(send, Dock.Right);
                    (codeFrame.Parent as Panel)?.Children.Remove(codeFrame); box.Children.Add(new DockPanel { Margin = new Thickness(0, 10, 0, 0), Children = { send, codeFrame } });
                }
            }
            if (!waiting && problem is not null) { var why = TextLine(problem, 12.5, _palette.CautionText); why.TextWrapping = TextWrapping.Wrap; why.LineHeight = 18; why.Margin = new Thickness(0, 10, 0, 0); AutomationProperties.SetLiveSetting(why, AutomationLiveSetting.Polite); box.Children.Add(why); }
            return new Border { Child = box, Background = UI.Brush(Inset), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 13), Margin = new Thickness(0, picks ? 6 : 0, 0, 0) };
        }

        async void SignInNow(bool installs)
        {
            Discard(); found = null; problem = null; takesCode = null; device = null; codeOpen = false; code.Clear(); stage = installs ? AccountLogins.Stage.Installing : AccountLogins.Stage.Waiting;
            var draft = NewAccount(source, like, access == QuotaAccess.Automatic && source != ProviderId.Copilot ? LocalLogin.Own : ""); var login = running = CancellationTokenSource.CreateLinkedTokenSource(ct); Draw();
            void Say(Action write) => Dispatcher.BeginInvoke(() => { if (running != login) return; write(); Draw(); });
            bool kept = false;
            try
            {
                if (installs) { await Task.Run(() => _app.AccountLogins.InstallProgramAsync(source, login.Token)); lacks = false; stage = AccountLogins.Stage.Waiting; Draw(); }
                if (draft.OwnLogin)
                {
                    found = await Task.Run(() => _app.AccountLogins.SignInAsync(source, draft.LoginKey, new(now => Say(() => stage = now), take => Say(() => takesCode = take)), login.Token)); kept = true;
                }
                else if (source == ProviderId.Copilot)
                {
                    draft.CopilotAccountId = await Task.Run(() => CopilotRuntime.SignInAsync(url => { UI.OpenUrl(url); }, login.Token)) ?? ""; kept = draft.CopilotAccountId.Length > 0;
                }
                else
                {
                    var id = draft.InstanceId; kept = await Connect(source, draft.LoginKey, write => Say(() => { write(); device = _loginCodes.GetValueOrDefault(id); if (_readingLogins.Contains(id)) stage = AccountLogins.Stage.Reading; }), id, login.Token);
                    _loginCodes.Remove(id); _readingLogins.Remove(id);
                    if (kept) { var (user, mark) = await Task.Run(() => _app.Usage.SignedInAs(source, draft.LoginKey)); found = new(user, "", mark); }
                }
                if (!kept) problem = Loc.T("没有完成登录，请重试。", "The sign-in was not finished. Try again.");
                else if (await Twice(draft, found, draft.CopilotAccountId) is { } twice) { problem = twice; signed = draft; Discard(); }
                else { draft.AccountUser = found?.User ?? ""; draft.AccountMark = found?.Mark ?? ""; signed = draft; }
            }
            catch (OperationCanceledException) { if (kept) { signed = draft; Discard(); } }
            catch (Exception ex) when (SignInFault(source, ex) is not null) { problem = SignInFault(source, ex); }
            finally { if (running == login) running = null; login.Dispose(); }
            if (ct.IsCancellationRequested) { Discard(); return; }
            Draw();
            // Nothing is left to say of an account that names itself.
            if (onlySignIn && signed is not null && found is { User.Length: > 0 }) Add();
        }
        void Add()
        {
            if (added || running is not null) return;
            if (picked is { } login)
            {
                Discard(); added = true; var known = S.Apps.FirstOrDefault(app => app.QuotaSource == source && app.LoginFrom == login.From);
                close(() => done(known ?? NewAccount(source, like, login.From))); return;
            }
            if (signed is { } account) { added = true; if (found is not { User.Length: > 0 }) account.DisplayName = label.Text.Trim(); close(() => done(account)); return; }
            if (!typed || !Entered()) return;
            added = true; var made = NewAccount(source, like); made.DisplayName = label.Text.Trim(); if (site is not null) { made.Site = ProviderCatalog.NormalizeSite(site.Text); made.AllowHttp = http!.IsChecked == true; }
            string secret = keyId is null ? key!.Text : VolcengineArkUsage.PackStaticSecret(keyId.Text.Trim(), key!.Text); made.AccountUser = AppEntry.KeyEnd(source, secret);
            close(async () =>
            {
                done(made);
                try { await _app.Saves.KeepKey(made.InstanceId, source, secret); }
                catch (Exception ex) when (SaveQueue.IsFault(ex)) { SaveStatus(Loc.T($"“{made.Name}”的密钥保存失败，请检查本机设置目录。", $"The key for {made.Name} could not be saved. Check the local settings folder."), true); }
            });
        }
    }
    // What a new account of a source is called while nothing better is known.
    private string NextName(ProviderId source)
    {
        var taken = S.Apps.Where(app => app.QuotaSource == source).Select(app => app.AccountNumber).ToHashSet(); if (taken.Count == 0) return AppPresets.Name(source);
        int next = 2; while (taken.Contains(next)) next++; return AppPresets.Name(source) + " " + next;
    }

    // ---- A configuration folder of Claude Code or Codex ----
    private void ChooseFolder(ProviderId source, AppEntry? like, Action<AppEntry> done)
    {
        var shell = SyncDialog(Loc.T("选择配置文件夹", "Choose a configuration folder"), 500); Action? after = null;
        FillChooseFolder(shell.Body, source, like, act => { after = act; shell.Window.Close(); }, done); shell.Window.ShowModal(); after?.Invoke();
    }
    private void FillChooseFolder(StackPanel body, ProviderId source, AppEntry? like, Action<Action?> close, Action<AppEntry> done, string typed = "")
    {
        string variable = source == ProviderId.Claude ? "CLAUDE_CONFIG_DIR" : "CODEX_HOME", client = source == ProviderId.Claude ? "Claude Code" : "Codex CLI", usual = source == ProviderId.Claude ? ".claude" : ".codex";
        var words = TextLine(Loc.T($"用于通过 {variable} 指定了其他配置文件夹的 {client}。每个文件夹各自保存一个登录。", $"For {client} set up with another configuration folder through {variable}. Each folder holds a sign-in of its own."), 12.5, TextSecondary); words.TextWrapping = TextWrapping.Wrap; words.LineHeight = 19; words.Margin = new Thickness(0, 0, 0, 12); body.Children.Add(words);
        var box = PlainBox(Loc.T("配置文件夹", "Configuration folder"), "account-folder", 1000); var (frame, show) = FramedField(box, () => Loc.T("例如 ", "Such as ") + System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), usual + "-work")); frame.Width = double.NaN; show();
        var browse = OutlineButton(Loc.T("浏览…", "Browse…"), () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("选择配置文件夹", "Choose a configuration folder"), ShowHiddenItems = true };
            if (dialog.ShowDialog(Window.GetWindow(body)) == true) box.Text = dialog.FolderName;
        }); browse.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(browse, Dock.Right); body.Children.Add(new DockPanel { Children = { browse, frame } });
        // One line is kept whether or not there is anything to say, so the window keeps its height.
        var said = TextLine("", 12.5, TextSecondary); said.TextWrapping = TextWrapping.Wrap; said.MinHeight = 18; said.Margin = new Thickness(0, 10, 0, 0); AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite); body.Children.Add(said);
        LocalLogin? found = null; int looked = 0;
        var use = ActionButton(Loc.T("使用这个文件夹", "Use this folder"), () => { if (found is not { } chosen) return; var account = NewAccount(source, like, chosen.From); account.AccountUser = chosen.User; account.AccountMark = chosen.Mark; close(() => done(account)); }, primary: true); use.IsEnabled = false;
        var cancel = ActionButton(Loc.T("取消", "Cancel"), () => close(null)); cancel.Style = (Style)FindResource("SettingsOutlineButton");
        foreach (var button in new[] { cancel, use }) { button.MinWidth = 84; button.Padding = new Thickness(14, 6, 14, 6); }
        use.Margin = new Thickness(8, 0, 0, 0); body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { cancel, use } });
        box.TextChanged += (_, _) => LookThere(); if (typed.Length > 0) box.Text = typed;
        async void LookThere()
        {
            int mine = ++looked; found = null; use.IsEnabled = false; string path = box.Text.Trim().Trim('"');
            void Say(string text, string color) { said.Text = text; said.Foreground = UI.Brush(color); }
            if (path.Length == 0) { Say("", TextSecondary); return; }
            if (!System.IO.Path.IsPathFullyQualified(path)) { Say(Loc.T("请填写完整的文件夹路径。", "Enter the folder's full path."), _palette.Negative); return; }
            path = System.IO.Path.TrimEndingDirectorySeparator(path);
            // A path being typed names many folders on its way; only one that stands a moment is looked into.
            if (typed.Length == 0) await Task.Delay(250); if (mine != looked) return;
            var login = await Task.Run(() => _app.AccountLogins.InFolder(source, path)); if (mine != looked) return;
            if (login is null) { Say(Loc.T("这个文件夹中没有找到登录。", "No sign-in was found in this folder."), _palette.Negative); return; }
            // The folder it was found in, which can be one inside the folder chosen.
            if (S.Apps.Any(app => app.QuotaSource == source && string.Equals(app.LoginFrom, login.From, StringComparison.OrdinalIgnoreCase))) { Say(Loc.T("这个文件夹已经添加过。", "This folder has been added already."), _palette.CautionText); return; }
            found = login; use.IsEnabled = true; Say(AboutLogin(login) is { Length: > 0 } who ? Loc.T($"找到登录：{who}", $"Sign-in found: {who}") : Loc.T("找到登录", "Sign-in found"), _palette.Positive);
        }
    }
}
