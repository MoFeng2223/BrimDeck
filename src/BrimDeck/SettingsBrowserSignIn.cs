using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The accounts signed in to from the settings: in the default browser on the source's website (WorkBuddy, CodeBuddy, Qianwen, Volcengine
// Ark), through Copilot, in a browser window of its own whose session is kept (MiMo, Doubao, Muse), or as a further account of an
// application that is read automatically (AccountLogins).
public sealed partial class SettingsWindow
{
    // Sign-ins outlive the page and the window they were started from, so what each is at is kept here by application: the ones under
    // way, those whose window is done with and whose quota is being read, the device code to type, what takes a code the website shows, and why the
    // last one failed.
    private static readonly Dictionary<Guid, CancellationTokenSource> _browserLogins = [];
    private static readonly HashSet<Guid> _readingLogins = [];
    private static readonly Dictionary<Guid, string> _loginCodes = [], _loginNotes = [];
    private static readonly Dictionary<Guid, Func<string, Task>> _loginTakes = [];
    private static event Action? LoginChanged;
    // Whether each sign-in stands, as last read. The answer is in an encrypted file, so it is read off the UI thread, and the last one
    // stands meanwhile.
    private static readonly Dictionary<(ProviderId Source, Guid Login), bool> _signedIn = [];
    private bool _readingSignedIn, _signedInAgain;
    private void LoginsMoved() { RefreshRows(); ReadSignedIn(); }
    // A sign-in begun on the usage page goes on after it is left.
    private void LoginReported() { if (_hits is null || _at.Page == SettingsPage.Usage) return; RefreshHits(); ReadSignedIn(); }

    // Null until it is read for the first time.
    private bool? SignedIn(AppEntry app)
    {
        if (app.QuotaSource == ProviderId.Copilot) return app.CopilotAccountId.Length > 0;
        if (_signedIn.TryGetValue((app.QuotaSource, app.LoginKey), out var known)) return known;
        ReadSignedIn(); return null;
    }
    private async void ReadSignedIn()
    {
        if (_readingSignedIn) { _signedInAgain = true; return; }
        _readingSignedIn = true;
        try
        {
            do
            {
                _signedInAgain = false;
                var asked = S.Apps.Where(app => app.HasLogin && app.QuotaSource != ProviderId.Copilot).Select(app => (Source: app.QuotaSource, Login: app.LoginKey)).Distinct().ToList();
                if (asked.Count == 0) return;
                var read = await Task.Run(() => asked.ConvertAll(one => (Key: one, On: KeepsSignIn(one.Source, one.Login))));
                bool changed = false;
                foreach (var (key, on) in read) if (!_signedIn.TryGetValue(key, out var before) || before != on) { _signedIn[key] = on; changed = true; }
                if (changed) { if (_at.Page == SettingsPage.Usage) RefreshRows(); else RefreshHits(); }
            } while (_signedInAgain);
        }
        finally { _readingSignedIn = false; }
    }
    private bool KeepsSignIn(ProviderId source, Guid login) => source switch
    {
        ProviderId.MiMo => _app.MiMo?.SignedIn(login) == true,
        ProviderId.Muse => _app.Muse?.SignedIn(login) == true,
        ProviderId.Doubao or ProviderId.Dola => _app.DoubaoQuota?.SignedIn(source, login) == true,
        ProviderId.WorkBuddy or ProviderId.WorkBuddyAi or ProviderId.CodeBuddy or ProviderId.CodeBuddyCn => _app.Usage.WorkBuddyConnected(source, login),
        ProviderId.Qianwen or ProviderId.QwenCloud => _app.Usage.QianwenConnected(source, login),
        ProviderId.VolcengineArk or ProviderId.BytePlusArk => _app.Usage.VolcengineConnected(source, login),
        _ => _app.AccountLogins?.SignedIn(source, login) == true
    };

    private RowSpec SignInRow(AppEntry app)
    {
        var id = app.InstanceId; AppEntry Now() => S.Entry(id) ?? app;
        return new RowSpec(AppRowId(id, "login"), Loc.T("登录", "Sign-in"))
        {
            Control = _ => { var (element, update) = SignInControl(id, Now); return new(element, update); }
        }.ShowIf(WithApp(id, now => now.HasLogin))
            .Help(() =>
            {
                var source = Now().QuotaSource; string name = ProviderCatalog.Name(source);
                switch (source)
                {
                    case ProviderId.Copilot: return Loc.T("使用已选择的 Copilot 账户。退出后恢复自动读取，不会退出其他客户端的账户。", "Uses the Copilot account you chose. Signing out resumes automatic detection without signing out of other clients.");
                    case ProviderId.MiMo: return Loc.T("在小米账户页面登录，读取桌面版会员的每周额度。", "Signs in on Xiaomi's own page to read the desktop membership's weekly allowance.");
                    case ProviderId.Doubao: return Loc.T("豆包与豆包工作共用这个账户。", "Doubao and DoubaoWork share this account.");
                    case ProviderId.WorkBuddy or ProviderId.WorkBuddyAi or ProviderId.CodeBuddy or ProviderId.CodeBuddyCn:
                        string host = new Uri(WorkBuddyUsage.For(source).Origin).Host;
                        return Loc.T($"在浏览器中登录 {name} 官网后读取积分。凭据加密保存在本机，只发往 {host}。", $"Sign in on the {name} website in the browser to read the credits. The sign-in is stored encrypted on this PC and sent only to {host}.");
                    case ProviderId.Qianwen or ProviderId.QwenCloud:
                        string cli = QianwenUsage.For(source).China ? "QianWen CLI" : "QwenCloud CLI";
                        return Loc.T($"授权页显示的应用为 {cli}。", $"The authorization page names the app {cli}.");
                    case ProviderId.VolcengineArk or ProviderId.BytePlusArk: return Loc.T("登录和下面的 AccessKey 任选其一。填写了 AccessKey 时优先使用 AccessKey。", "Sign in, or enter the AccessKey below; either is enough. An AccessKey, when entered, is used first.");
                    default: return Loc.T($"在浏览器中登录 {name}，登录加密保存在本机。", $"Sign in to {name} in the browser. The sign-in is stored encrypted on this PC.");
                }
            })
            .Message(() =>
            {
                if (_browserLogins.ContainsKey(id))
                {
                    if (_loginTakes.TryGetValue(id, out var take)) return new(Loc.T("网页显示了授权码时，需要在这里填写。", "If the page shows an authorization code, enter it here."), MessageKind.Plain, (Loc.T("填写授权码…", "Enter the code…"), () => EnterCode(take)));
                    // The sign-in page asks for a device code its address does not carry.
                    return _loginCodes.TryGetValue(id, out var code) ? new(Loc.T($"在打开的页面输入设备码 {code}，再确认授权。", $"Enter the device code {code} on the page that opened, then authorize."), MessageKind.Plain,
                        (Loc.T("复制", "Copy"), () => { try { Clipboard.SetText(code); Toast(Loc.T("已复制", "Copied")); } catch (System.Runtime.InteropServices.ExternalException) { } })) : null;
                }
                if (_loginNotes.TryGetValue(id, out var failed)) return new(failed, MessageKind.Bad);
                return Now() is { QuotaSource: ProviderId.Copilot, CopilotAccountId.Length: 0 } ? new(Loc.T("不登录也会自动读取，顺序为桌面版、Copilot CLI、VS Code 快照。", "It is read without signing in too: from the desktop app, Copilot CLI, then the VS Code snapshot.")) : null;
            });
    }

    // Whether the application is signed in, and the buttons that sign in, call it off or sign out.
    private (FrameworkElement Element, Action Update) SignInControl(Guid id, Func<AppEntry> app)
    {
        var dot = new Ellipse { Width = 7, Height = 7, StrokeThickness = 1.4 }; var state = TextLine("", 12.5, TextSecondary); state.TextWrapping = TextWrapping.NoWrap;
        var shown = new MarkedLine(dot, state, 6) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var signIn = OutlineButton("", () => { if (_browserLogins.ContainsKey(id)) CancelSignIn(id); else SignIn(app()); }); AutomationProperties.SetAutomationId(signIn, "sign-in-" + id.ToString("N"));
        var signOut = OutlineButton(Loc.T("退出登录", "Sign out"), () => { _loginNotes.Remove(id); SelectLogin(app()); }); signOut.Margin = new Thickness(8, 0, 0, 0); AutomationProperties.SetAutomationId(signOut, "sign-out-" + id.ToString("N"));
        var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(shown); line.Children.Add(signIn); line.Children.Add(signOut);
        bool drawn = false;
        return (line, () =>
        {
            var now = app(); var source = now.QuotaSource;
            if (!now.HasLogin) return;
            bool waiting = _browserLogins.ContainsKey(id); var known = SignedIn(now);
            if (known is null && !waiting)
            {
                // The first reading takes a moment; a later one leaves what is shown until it is there.
                if (!drawn) { state.Text = Loc.T("正在读取…", "Reading…"); dot.Stroke = UI.Brush(TextTertiary); signIn.Visibility = Visibility.Hidden; signIn.Content = Loc.T("在浏览器中登录", "Sign in in the browser"); signOut.Visibility = Visibility.Collapsed; }
                return;
            }
            if (!drawn) { drawn = true; if (signIn.Visibility == Visibility.Hidden) { signIn.Visibility = Visibility.Visible; PageHandover.Brighten(line); } }
            bool signedIn = known == true, expired = signedIn && !waiting && QuotasOf(now).SignInExpired, automatic = source == ProviderId.Copilot && !signedIn;
            state.Text = waiting ? _readingLogins.Contains(id) ? Loc.T("正在读取额度…", "Reading the quota…") : source switch
                {
                    ProviderId.Muse => Loc.T("请在浏览器中登录，完成后窗口会自动关闭", "Sign in in the browser; the window closes by itself"),
                    ProviderId.Doubao => Loc.T("在浏览器中登录后可关闭窗口", "You can close the window after signing in"),
                    // The Dola session is read once its window is closed (DoubaoQuotaAccount.ReadClosedAsync).
                    ProviderId.Dola => Loc.T("登录后关闭浏览器窗口", "Sign in, then close the browser window"),
                    _ => Loc.T("等待在浏览器中登录…", "Waiting for the sign-in in the browser…")
                }
                : expired ? ProviderSnapshot.Expired : signedIn ? Loc.T("已登录", "Signed in") : automatic ? Loc.T("自动读取", "Read automatically") : Loc.T("未登录", "Not signed in");
            string color = waiting || expired ? _palette.Caution : signedIn || automatic ? _palette.Positive : TextTertiary;
            dot.Stroke = UI.Brush(color); dot.Fill = waiting || signedIn || automatic ? UI.Brush(color) : null;
            signIn.Content = waiting ? Loc.T("取消", "Cancel") : signedIn ? Loc.T("重新登录", "Sign in again") : Loc.T("在浏览器中登录", "Sign in in the browser"); AutomationProperties.SetName(signIn, (string)signIn.Content);
            signOut.Visibility = signedIn && !waiting ? Visibility.Visible : Visibility.Collapsed;
        });
    }

    // The code a website shows where the browser could not hand it back by itself.
    private void EnterCode(Func<string, Task> take)
    {
        var shell = SyncDialog(Loc.T("填写授权码", "Enter the authorization code"), 420); string? typed = null;
        var box = PlainBox(Loc.T("授权码", "Authorization code"), "sign-in-code", 4096); var (frame, show) = FramedField(box, () => Loc.T("粘贴网页中显示的授权码", "Paste the code the page shows")); frame.Width = double.NaN; show(); shell.Body.Children.Add(frame);
        var submit = ActionButton(Loc.T("提交", "Submit"), () => { typed = box.Text.Trim(); shell.Window.Close(); }, primary: true); submit.IsDefault = true; submit.IsEnabled = false; submit.HorizontalAlignment = HorizontalAlignment.Right; submit.MinWidth = 84; submit.Padding = new Thickness(14, 6, 14, 6); submit.Margin = new Thickness(0, 16, 0, 0);
        box.TextChanged += (_, _) => submit.IsEnabled = box.Text.Trim().Length > 0; shell.Body.Children.Add(submit); shell.Window.ShowModal();
        if (typed is not null) Hand(take, typed);
    }
    // A program that has ended meanwhile takes no code, and its sign-in says so itself.
    private static async void Hand(Func<string, Task> take, string code) { try { await take(code); } catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { } }

    private static void CancelSignIn(Guid id) { if (_browserLogins.TryGetValue(id, out var running)) running.Cancel(); }

    private async void SignIn(AppEntry app)
    {
        var id = app.InstanceId; var login = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token);
        _browserLogins[id] = login; _loginNotes.Remove(id); LoginChanged?.Invoke();
        // What the sign-in says of itself while it runs, from any thread; one that ended meanwhile says nothing.
        void Say(Action write) => Dispatcher.BeginInvoke(() => { if (_browserLogins.GetValueOrDefault(id) != login) return; write(); LoginChanged?.Invoke(); });
        string? failed = null;
        try
        {
            if (app.QuotaSource == ProviderId.Copilot)
            {
                var account = await Task.Run(() => CopilotRuntime.SignInAsync(url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }), login.Token));
                if (string.IsNullOrEmpty(account)) failed = Loc.T("未完成登录。也可在 VS Code 中登录并使用 Copilot。", "Sign-in incomplete. You can also sign in and use Copilot in VS Code.");
                else if (await Twice(app, null, account) is { } twice) failed = twice;
                else if (!login.IsCancellationRequested && S.Entry(id)?.LoginRevision == app.LoginRevision) SelectLogin(app, account);
            }
            else
            {
                bool finished = false; AccountLogins.Found? who = null; string? twice = null;
                await SignInRowAsync(app, async (key, ct) =>
                {
                    if (app.OwnLogin) who = await Task.Run(() => _app.AccountLogins.SignInAsync(app.QuotaSource, key, new(stage => Say(() => { if (stage == AccountLogins.Stage.Reading) { _readingLogins.Add(id); _loginTakes.Remove(id); } }), take => Say(() => _loginTakes[id] = take)), ct));
                    else if (!await Connect(app.QuotaSource, key, Say, id, ct)) return false;
                    else { var (user, mark) = await Task.Run(() => _app.Usage.SignedInAs(app.QuotaSource, key)); who = new(user, "", mark); }
                    finished = true; twice = await Twice(app, who); if (twice is null) return true;
                    await Task.Run(() => _app.RemoveQuotaLogin(app.QuotaSource, key), CancellationToken.None); return false;
                }, login.Token, row => { if (app.OwnLogin || who!.Mark.Length > 0) (row.AccountUser, row.AccountMark) = (who!.User, who.Mark); });
                failed = twice;
                if (!finished) failed = app.QuotaSource is ProviderId.WorkBuddy or ProviderId.WorkBuddyAi or ProviderId.CodeBuddy or ProviderId.CodeBuddyCn ? Loc.T("10 分钟内没有完成登录，请重试。", "The sign-in was not finished within 10 minutes. Try again.")
                    : Loc.T("登录请求已过期，请重试。", "The sign-in request expired. Try again.");
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (SignInFault(app.QuotaSource, ex) is not null) { failed = SignInFault(app.QuotaSource, ex); }
        finally
        {
            if (_browserLogins.GetValueOrDefault(id) == login)
            {
                _browserLogins.Remove(id); _readingLogins.Remove(id); _loginCodes.Remove(id); _loginTakes.Remove(id);
                if (failed is not null && !login.IsCancellationRequested) _loginNotes[id] = failed;
            }
            login.Dispose(); LoginChanged?.Invoke();
        }
    }

    // Why the sign-in just made for an account is not kept: another one has that account already, told by the service's own ids, as a name
    // can be shared. Null: none has, or the service does not say who signed in.
    private async Task<string?> Twice(AppEntry app, AccountLogins.Found? found, string copilot = "")
    {
        string mark = found?.Mark ?? "", user = found?.User ?? ""; if (copilot.Length + mark.Length == 0) return null;
        var others = S.Apps.Where(other => other.InstanceId != app.InstanceId && other.QuotaSource == app.QuotaSource).Select(other => (other.CopilotAccountId, other.AccountMark, other.LoginKey)).ToList();
        // An account signed in to with an earlier version has no mark noted.
        bool there = copilot.Length > 0 ? others.Any(other => other.CopilotAccountId == copilot)
            : others.Any(other => other.AccountMark == mark) || await Task.Run(() => others.Any(other => other.AccountMark.Length == 0 && _app.Usage.SignedInAs(app.QuotaSource, other.LoginKey).Mark == mark));
        if (there) return user.Length > 0 ? Loc.T($"刚才登录的是 {user}，这个账户已经添加过。请在浏览器中切换到另一个账户，然后重试。", $"You signed in as {user}, which has been added already. Switch to another account in the browser and try again.")
            : Loc.T("刚才登录的账户已经添加过。请在浏览器中切换到另一个账户，然后重试。", "The account you signed in to has been added already. Switch to another account in the browser and try again.");
        // Signing in again to the same account is right even when this PC has moved to it meanwhile.
        if (mark == app.AccountMark || !HasLocalLogins(app.QuotaSource)) return null;
        // As they are now; those inside WSL, which take longer, as last read.
        var here = await Task.Run(() => _app.AccountLogins.Local(app.QuotaSource, wsl: false));
        return here.Concat(LocalLogins(app.QuotaSource).Where(local => local.From.StartsWith(LocalLogin.Wsl, StringComparison.Ordinal))).Any(local => local.Mark == mark) ? Loc.T($"刚才登录的是 {user}，与本机当前登录的账户相同。请在浏览器中切换到另一个账户，然后重试。", $"You signed in as {user}, the account this PC is signed in to. Switch to another account in the browser and try again.") : null;
    }

    // Signs in to a source and keeps the sign-in under key. False: the user did not finish in time.
    private async Task<bool> Connect(ProviderId source, Guid key, Action<Action> say, Guid app, CancellationToken ct)
    {
        static bool Open(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); return true; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
        }
        switch (source)
        {
            case ProviderId.MiMo: await Task.Run(() => _app.MiMo.SignInAsync(key, ct)); return true;
            case ProviderId.Muse: await Task.Run(() => _app.Muse.SignInAsync(key, () => say(() => _readingLogins.Add(app)), ct)); return true;
            case ProviderId.Doubao or ProviderId.Dola: await Task.Run(() => _app.DoubaoQuota.SignInAsync(source, key, ct)); return true;
            case ProviderId.WorkBuddy or ProviderId.WorkBuddyAi or ProviderId.CodeBuddy or ProviderId.CodeBuddyCn: return await Task.Run(() => _app.Usage.ConnectWorkBuddyAsync(source, Open, ct, key));
            case ProviderId.Qianwen or ProviderId.QwenCloud: return await Task.Run(() => _app.Usage.ConnectQianwenAsync(source, Open, ct, key));
            default: return await Task.Run(() => _app.Usage.ConnectVolcengineAsync(source, Open, code => say(() => _loginCodes[app] = code), ct, key));
        }
    }

    // Why a sign-in failed, in words; null for a fault that is not one of its own.
    private static string? SignInFault(ProviderId source, Exception ex)
    {
        string unsaved = Loc.T("登录凭据保存失败，请检查本机设置目录。", "The sign-in could not be saved. Check the local settings folder.");
        if (ex is CryptographicException) return unsaved;
        if (ex is Native.MiMoAccount.SignInException or Native.DoubaoQuotaAccount.SignInException or Native.MuseAccount.SignInException or AccountLogins.SignInException) return ex.Message;
        if (source == ProviderId.Copilot) return ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException
            ? Loc.T("请更新 Copilot 后重试，或在客户端登录。", "Update Copilot and retry, or sign in in the client.") : null;
        if (source is ProviderId.MiMo or ProviderId.Muse or ProviderId.Doubao or ProviderId.Dola || ProviderCatalog.SignInWay(source) != SignInWay.None)
            return ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Net.WebSockets.WebSocketException or HttpRequestException or System.Text.Json.JsonException ? Loc.T("登录失败，请重试。", "Signing in failed. Try again.") : null;
        string name = ProviderCatalog.Name(source);
        return ex switch
        {
            InvalidDataException => ex.Message,
            HttpRequestException or System.Text.Json.JsonException or WorkBuddyUsage.RejectedException or QianwenUsage.RejectedException or VolcengineArkUsage.RejectedException
                => Loc.T($"暂时无法连接 {name} 官网，请稍后重试。", $"The {name} website cannot be reached right now. Try again later."),
            IOException or UnauthorizedAccessException => unsaved,
            _ => null
        };
    }

    // Write the new grant separately. Until authorization succeeds, the previous login remains usable.
    private async Task<bool> SignInRowAsync(AppEntry entry, Func<Guid, CancellationToken, Task<bool>> connect, CancellationToken ct, Action<AppEntry>? kept = null)
    {
        var previous = (S.Entry(entry.InstanceId) ?? entry);
        var next = previous.Copy();
        next.LoginRevision = Guid.NewGuid();
        if (!await connect(next.LoginKey, ct)) return false;
        if (ct.IsCancellationRequested || S.Entry(entry.InstanceId) is not { } current ||
            current.QuotaSource != entry.QuotaSource || current.LoginRevision != previous.LoginRevision)
        {
            await Task.Run(() => _app.RemoveQuotaLogin(next.QuotaSource, next.LoginKey));
            return false;
        }
        Change(s => { var row = s.Entry(entry.InstanceId)!; row.LoginRevision = next.LoginRevision; kept?.Invoke(row); });
        if (!_app.Deck.AutomaticSyncEnabled) _ = _app.Deck.RefreshAsync();
        return true;
    }

    private void SelectLogin(AppEntry entry, string copilotAccount = "")
    {
        if (S.Entry(entry.InstanceId)?.QuotaSource != entry.QuotaSource) return;
        Change(s =>
        {
            var row = s.Entry(entry.InstanceId)!;
            row.LoginRevision = Guid.NewGuid();
            row.CopilotAccountId = copilotAccount; row.AccountMark = "";
        });
        LoginChanged?.Invoke();
        if (!_app.Deck.AutomaticSyncEnabled) _ = _app.Deck.RefreshAsync();
    }
}
