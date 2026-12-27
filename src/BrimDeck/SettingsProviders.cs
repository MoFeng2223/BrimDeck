using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// How an application's quota is reached: reading online or by a command line, a sign-in (SettingsBrowserSignIn.cs), a site, a key, a
// script, and the test of what was entered.
public sealed partial class SettingsWindow
{
    private CancellationTokenSource? _sourceTestCancellation;
    // What to say of a key that the open page could not save, null once it was saved or typed again.
    private Func<string?>? _unsavedKey;
    // The page is being left: said once the next one is shown, which clears the window's line.
    private void TellUnsavedKey()
    {
        if (_unsavedKey?.Invoke() is { } problem) Dispatcher.BeginInvoke(() => WhenShown(() => SaveStatus(problem, true)));
        _unsavedKey = null;
    }

    private (List<RowSpec> Rows, Action SourceChanged, Func<Task> Commit) ConnectionRows(AppEntry app)
    {
        var id = app.InstanceId;
        // What was typed counts as saved before a test; a change of it takes the result of the test before away.
        Func<bool> saveSite = () => true; Func<Task<bool>> saveKey = () => Task.FromResult(true), savePair = () => Task.FromResult(true); Action saveScript = () => { }, forget = () => { };
        void Edited() => forget();
        // What was entered belongs to the source, as the sign-in does, so a restore of the page leaves it.
        string keeps = Loc.T("站点地址和额度脚本不会改变，需要时可以单独恢复。", "The site address and the quota script stay. They can be restored one by one.");
        static bool Site(AppEntry a) => ProviderCatalog.NeedsSite(a.QuotaSource);
        static bool Pair(AppEntry a) => ProviderCatalog.NeedsAkSk(a.QuotaSource);
        static bool Key(AppEntry a) => !ProviderCatalog.IsBuiltIn(a.QuotaSource) && !Pair(a);
        bool Custom() => S.Entry(id)?.QuotaSource == ProviderId.Custom;

        var online = SwitchRow(AppRowId(id, "net"), Loc.T("联网获取额度", "Fetch the quota online"), OfApp(id, a => a.QuotaOnline, (a, on) => a.QuotaOnline = on, a => ProviderCatalog.HasOnlineSwitch(a.QuotaSource)))
            .ShowIf(WithApp(id, a => ProviderCatalog.HasOnlineSwitch(a.QuotaSource))).NotSearched()
            .Help(() => S.Entry(id)?.QuotaSource == ProviderId.GrokBot
                ? Loc.T("开启：使用 Grok Bot 桌面版的登录，联网获取每周额度。\n关闭：不联网，只显示 Grok Bot 桌面版在本机缓存的最新每周额度。",
                    "On: fetches the weekly allowance online with the Grok Bot desktop app sign-in.\nOff: no network access; shows the latest weekly allowance the Grok Bot desktop app cached on this PC.")
                : Loc.T("开启：使用 Claude Code 或桌面版的登录，联网获取额度。\n关闭：不联网，只显示 Claude 桌面版在本机记录的最新额度。",
                    "On: fetches the quota online with the Claude Code or desktop app sign-in.\nOff: no network access; shows the latest quota the Claude desktop app recorded on this PC."));
        var cli = SwitchRow(AppRowId(id, "cli"), Loc.T("应用未打开时，通过命令行读取", "Read by command line while the app is closed"), OfApp(id, a => a.AntigravityCli, (a, on) => a.AntigravityCli = on, a => a.QuotaSource == ProviderId.Antigravity))
            .ShowIf(WithApp(id, a => a.QuotaSource == ProviderId.Antigravity)).NotSearched()
            .Help(Loc.T("开启：Antigravity 应用和 IDE 都未运行时，每次同步运行 agy -p /usage 读取额度。\n关闭：只从应用或 IDE 读取。",
                "On: while neither the Antigravity app nor the IDE runs, runs agy -p /usage on each sync to read the quota.\nOff: reads only from the app or IDE."));

        string siteFault = ""; string typedSite = ""; Action dropSite = () => { };
        bool Insecure(string site) => Uri.TryCreate(site.Trim(), UriKind.Absolute, out var typed) && ProviderCatalog.NeedsHttps(typed, S.Entry(id)?.AllowHttp == true);
        var site = new RowSpec(AppRowId(id, "site"), Loc.T("站点地址", "Site address"))
        {
            Value = OfApp(id, a => a.Site, (a, address) => a.Site = address, Site),
            Control = row =>
            {
                var (field, box, show, drop) = TextField(row.Title, () => Custom() ? Loc.T("可选", "Optional") : "https://", () => ValueOf(row) as string ?? "", Save, 2000);
                AutomationProperties.SetAutomationId(box, "site-" + id.ToString("N")); dropSite = drop;
                bool Save(string text)
                {
                    if (S.Entry(id) is not { } now) return false;
                    var address = ProviderCatalog.NormalizeSite(text, now.QuotaSource != ProviderId.Custom); siteFault = "";
                    if (address.Length > 0)
                    {
                        try { if (ProviderCatalog.ValidateUrl(address, now.AllowHttp).Query.Length > 0) throw new InvalidDataException(Loc.T("站点地址不应包含查询参数。", "The site address must not contain query parameters.")); }
                        // An HTTP address has its own words under the field and waits there for HTTP to be allowed.
                        catch (InvalidDataException ex) { if (!Insecure(text)) siteFault = ex.Message; RefreshRows(); return false; }
                    }
                    SetRow(row, address); return true;
                }
                box.TextChanged += (_, _) => { bool before = Insecure(typedSite), fault = siteFault.Length > 0 && box.IsKeyboardFocused; typedSite = box.Text; if (box.IsKeyboardFocused) { siteFault = ""; Edited(); } if (fault || before != Insecure(typedSite)) RefreshRows(); };
                saveSite = () => S.Entry(id) is { } now && (!Site(now) || !box.IsModified() && !Insecure(box.Text) || Save(box.Text));
                return new(field, show);
            }
        }.Keeps(keeps).ShowIf(WithApp(id, Site)).NotSearched()
            .Help(() => Custom() ? Loc.T("可以不填。填写后作为 ctx.site 传给脚本。", "Optional. Passed to the script as ctx.site.") : Loc.T("末尾的 /、/v1 和控制台路径会自动去掉。", "A trailing /, /v1 or console path is removed automatically."))
            .Message(() => siteFault.Length > 0 ? new(siteFault, MessageKind.Bad) : Insecure(typedSite) ? new(Loc.T("这是 HTTP 地址，需要开启“允许 HTTP”才能连接。", "This is an HTTP address. Turn on Allow HTTP to connect to it."), MessageKind.Caution) : null);
        var http = SwitchRow(AppRowId(id, "http"), Loc.T("允许 HTTP", "Allow HTTP"), OfApp(id, a => a.AllowHttp, (a, on) => a.AllowHttp = on, Site)).Under().Keeps(keeps).ShowIf(WithApp(id, Site)).NotSearched()
            // An HTTP address typed while it was refused is saved now that it is allowed.
            .After(() => { Edited(); if (S.Entry(id)?.AllowHttp == true) saveSite(); })
            .Note(Loc.T("API 密钥会以明文发送，只建议在局域网中开启。", "The API key is sent in plain text, so turn this on only on a local network."));

        // ---- Keys ----
        string stored = Loc.T("加密保存在本机。", "Stored encrypted on this PC."), replace = Loc.T("已保存，输入新值以更换", "Saved. Enter a new one to replace it");
        string keyFault = "", pairFault = ""; RowSpec? key = null;
        string cannotSave = Loc.T("密钥保存失败，请检查本机设置目录。", "The key could not be saved. Check the local settings folder.");
        bool HasKey() => S.Entry(id) is { } now && now.SecretRevision != Guid.Empty;
        // Both take their turn among all that is saved (App.Saves): a key read is the one saved before, if any.
        async Task<string> Read() { try { return await _app.Saves.Turn(() => HasKey() ? Task.Run(() => _app.Secrets.Read(id)) : Task.FromResult("")); } catch (Exception ex) when (SaveQueue.IsFault(ex)) { return ""; } }
        // source: the one the key was entered for. Once the application has another, or is gone, there is nothing left to say of it.
        async Task<bool> Write(string secret, ProviderId source)
        {
            try { await _app.Saves.KeepKey(id, source, secret); return true; }
            catch (Exception ex) when (SaveQueue.IsFault(ex)) { if (S.Entry(id)?.QuotaSource != source) return true; NotSaved(); return false; }
        }
        // The row says that its key was not saved, for as long as its page is open; from then on the window does, naming the application. The
        // click that leaves the page is also what saves the key, so the page may be left before the failure or right after it.
        void NotSaved()
        {
            string? Unsaved() => S.Entry(id) is { } now ? Loc.T($"“{now.Name}”的密钥保存失败，请检查本机设置目录。", $"The key for {now.Name} could not be saved. Check the local settings folder.") : null;
            if (_sub?.Sections.Any(section => section.Rows.Contains(key!)) == true) _unsavedKey = () => keyFault == cannotSave || pairFault == cannotSave ? Unsaved() : null;
            else if (Unsaved() is { } problem) WhenShown(() => SaveStatus(problem, true));
        }
        // The last save, which a test waits for.
        Task<bool> saving = Task.FromResult(true);
        SecretField? only = null, secretPart = null; TextBox? idPart = null; Action showId = () => { }; bool idTyped = false, filling = false;
        // The source a key being typed is for, from its first character until it is saved: an import can give the application another
        // while the page is open, and the key goes to none but its own.
        ProviderId? typedFor = null;
        // With another source, the fields hold nothing of the one before: no key, shown or typed, no address refused, no fault and no test.
        void SourceChanged() { saving = Task.FromResult(true); keyFault = pairFault = siteFault = ""; typedFor = null; only?.Reset(); ClearPair(); dropSite(); forget(); }
        void Typed() { typedFor ??= S.Entry(id)?.QuotaSource; Edited(); }
        key = new RowSpec(AppRowId(id, "key"), Loc.T("API 密钥", "API key"))
        {
            Control = row =>
            {
                only = MakeSecret(row.Title, "secret-" + id.ToString("N"), () => HasKey() ? replace : Custom() ? Loc.T("可选", "Optional") : Loc.T("粘贴密钥", "Paste the key"), Read, null);
                only.Edited += () => { if (keyFault.Length > 0) { keyFault = ""; RefreshRows(); } Typed(); };
                only.Left += () => Save();
                saveKey = () => S.Entry(id) is { } now && Key(now) ? Save() : Task.FromResult(true);
                Task<bool> Save() => only.Typed && typedFor is { } source ? saving = SaveTyped(source) : saving;
                async Task<bool> SaveTyped(ProviderId source)
                {
                    // Typed again while it is written, the key is saved again as that field is left.
                    string typed = only.Text; only.Typed = false; typedFor = null;
                    bool saved = await Write(typed, source); if (S.Entry(id)?.QuotaSource != source) return saved;
                    keyFault = saved ? "" : cannotSave;
                    if (!saved) { only.Typed = true; typedFor ??= source; } else if (!only.Typed) only.Clear();
                    RefreshRows(); return saved;
                }
                return new(only.Frame, only.Show);
            }
        }.ShowIf(WithApp(id, Key)).NotSearched()
            .Message(() => keyFault.Length > 0 ? new(keyFault, MessageKind.Bad) : HasKey() ? new(stored, MessageKind.Plain, (Loc.T("清除密钥", "Clear the key"), async () => { Edited(); only?.Reset(); keyFault = await Wipe() ? "" : cannotSave; RefreshRows(); }))
                : new(S.Entry(id) is { } now ? KeyKind(now.QuotaSource) + stored : stored));
        Task<bool> Wipe() => S.Entry(id) is { } now ? Write("", now.QuotaSource) : Task.FromResult(true);

        async Task<VolcengineArkUsage.Credentials?> ReadPair() { try { return await Read() is { Length: > 0 } saved ? VolcengineArkUsage.ParseStaticSecret(saved) : null; } catch (Exception ex) when (SaveQueue.IsFault(ex)) { return null; } }
        void ClearPair() { idTyped = false; secretPart?.Reset(); filling = true; idPart?.Clear(); filling = false; showId(); }
        Task<bool> SavePair(bool complete) => idPart is null || secretPart is null || typedFor is not { } source || !idTyped && !secretPart.Typed ? saving : saving = SaveTypedPair(saving, complete, source);
        async Task<bool> SaveTypedPair(Task<bool> before, bool complete, ProviderId source)
        {
            await before; var saved = await ReadPair();
            if (S.Entry(id)?.QuotaSource != source) return true;
            if (idPart is null || secretPart is null || !idTyped && !secretPart.Typed) return pairFault.Length == 0;
            string first = idTyped ? idPart.Text.Trim() : saved?.AccessKeyId ?? "", second = secretPart.Typed ? secretPart.Text : saved?.SecretAccessKey ?? "";
            pairFault = "";
            if (first.Length == 0 != (second.Length == 0))
            {
                // One of the two alone waits for the other; leaving both, or a test, says what is missing.
                if (complete || !idPart.IsKeyboardFocused && !secretPart.HasFocus) pairFault = Loc.T("请完整填写 AccessKey ID 和 Secret Access Key。", "Enter both AccessKey ID and Secret Access Key.");
                RefreshRows(); return false;
            }
            bool idBefore = idTyped, secretBefore = secretPart.Typed; idTyped = secretPart.Typed = false; typedFor = null;
            if (!await Write(first.Length == 0 ? "" : VolcengineArkUsage.PackStaticSecret(first, second), source)) { idTyped |= idBefore; secretPart.Typed |= secretBefore; typedFor ??= source; pairFault = cannotSave; RefreshRows(); return false; }
            if (S.Entry(id)?.QuotaSource == source && !idTyped && !secretPart.Typed) ClearPair();
            RefreshRows(); return true;
        }
        // The other field may be taking the focus this one just gave up.
        void LeftPair() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => SavePair(false));
        var accessId = new RowSpec(AppRowId(id, "ak"), "AccessKey ID")
        {
            Control = row =>
            {
                idPart = PlainBox(row.Title, "ak-" + id.ToString("N"), 1024); var (frame, show) = FramedField(idPart, () => HasKey() ? replace : Loc.T("填写 AccessKey ID", "Enter the AccessKey ID"));
                showId = show; idPart.TextChanged += (_, _) => { if (filling) return; idTyped = true; Typed(); }; idPart.LostKeyboardFocus += (_, _) => LeftPair();
                savePair = () => S.Entry(id) is { } now && Pair(now) ? SavePair(true) : Task.FromResult(true);
                return new(frame, show);
            }
        }.ShowIf(WithApp(id, Pair)).NotSearched()
            .Message(() => new(Loc.T("在控制台的“API 访问密钥”页面创建，不是调用模型的 API Key。", "Create one on the console's API access key page. It is not the API Key that calls models."), MessageKind.Plain, (Loc.T("打开密钥页面", "Open the key page"),
                () => UI.OpenUrl(S.Entry(id) is { } now && VolcengineArkUsage.For(now.QuotaSource).China ? "https://console.volcengine.com/iam/keymanage" : "https://console.byteplus.com/iam/keymanage"))));
        var accessKey = new RowSpec(AppRowId(id, "sk"), "Secret Access Key")
        {
            Control = row =>
            {
                // Showing the saved key shows both of its parts.
                secretPart = MakeSecret(row.Title, "secret-" + id.ToString("N"), () => HasKey() ? replace : Loc.T("填写 Secret Access Key", "Enter the Secret Access Key"), async () => idTyped ? "" : (await ReadPair())?.SecretAccessKey ?? "", async shown =>
                {
                    if (idTyped || secretPart!.Typed || idPart is null) return;
                    string text = shown ? (await ReadPair())?.AccessKeyId ?? "" : ""; if (idTyped || shown != secretPart.Open || !HasKey()) return;
                    filling = true; idPart.Text = text; filling = false; showId();
                });
                secretPart.Edited += Typed; secretPart.Left += LeftPair;
                return new(secretPart.Frame, secretPart.Show);
            }
        }.ShowIf(WithApp(id, Pair)).NotSearched()
            .Message(() => pairFault.Length > 0 ? new(pairFault, MessageKind.Bad) : HasKey() ? new(stored, MessageKind.Plain, (Loc.T("清除密钥", "Clear the key"), async () => { Edited(); ClearPair(); pairFault = await Wipe() ? "" : cannotSave; RefreshRows(); })) : new(stored));

        // ---- The script of a custom source ----
        Border? place = null; ICSharpCode.AvalonEdit.TextEditor? code = null; string written = "";
        var script = new RowSpec(AppRowId(id, "script"), Loc.T("额度脚本", "Quota script"))
        {
            Value = OfApp(id, a => a.Script, (a, text) => a.Script = text, a => a.QuotaSource == ProviderId.Custom)
        }.Default(s => s.Entry(id)?.QuotaSource == ProviderId.Custom ? ProviderScripts.Example : "").Now(() => Loc.T("已修改", "Changed")).DefaultText(Loc.T("初始脚本", "Initial script"))
            .Keeps(keeps).ShowIf(WithApp(id, a => a.QuotaSource == ProviderId.Custom)).NotSearched();
        script.Body(() =>
        {
            // The editor is slow to make, so its place is kept and it comes once the rest of the page stands.
            if (place is null) { place = new Border { Height = ScriptEditor.Height, Margin = new Thickness(0, 4, 0, 4), CornerRadius = new CornerRadius(6), Background = UI.Brush(_palette.Input) }; Make(place); }
            // Only a script changed elsewhere (restored, taken back) replaces the text; what is being typed stays.
            _live.Add(() => { if (code is not null && S.Entry(id) is { } now && now.Script != written) { written = now.Script; if (code.Text != written) code.Text = written; } });
            return place;
            async void Make(Border host)
            {
                await ScriptEditor.Prepare(_palette.Dark); await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                using var fonts = OwnFonts();
                (var editor, code) = ScriptEditor.Create(written = S.Entry(id)?.Script ?? "", _palette); host.Child = editor; PageHandover.Brighten(editor);
                AutomationProperties.SetAutomationId(code, "script-" + id.ToString("N")); AutomationProperties.SetName(code, script.Title);
                var text = code;
                saveScript = () => { if (S.Entry(id) is { QuotaSource: ProviderId.Custom } now && now.Script != text.Text) { written = text.Text; SetRow(script, text.Text); } };
                text.IsKeyboardFocusWithinChanged += (_, _) => { if (!text.IsKeyboardFocusWithin) saveScript(); };
                text.TextChanged += (_, _) => { if (text.IsKeyboardFocusWithin) Edited(); };
            }
        });

        // ---- The test ----
        bool testing = false; var result = new StackPanel();
        forget = () => { if (result.Children.Count > 0) result.Children.Clear(); _sourceTestCancellation?.Cancel(); };
        async void Test()
        {
            saveScript();
            if (testing || !saveSite() || !await saveKey() || !await savePair() || testing || S.Entry(id) is not { } now) return;
            _sourceTestCancellation?.Cancel();
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token); _sourceTestCancellation = cancellation;
            var configuration = now.ConfigurationKey; testing = true; result.Children.Clear(); RefreshRows();
            try
            {
                var asked = now.Copy(); var response = await Task.Run(() => _app.Usage.TestProviderAsync(asked, cancellation.Token));
                if (cancellation.IsCancellationRequested || S.Entry(id)?.ConfigurationKey != configuration) return;
                using (OwnFonts()) ShowTest(result, response);
            }
            catch (OperationCanceledException) { }
            finally { testing = false; if (_sourceTestCancellation == cancellation) _sourceTestCancellation = null; cancellation.Dispose(); RefreshRows(); }
        }
        var test = ButtonRow(AppRowId(id, "test"), Loc.T("连接", "Connection"), new RowButton(Loc.T("测试连接", "Test connection"), Test, Enabled: () => !testing, NameNow: () => testing ? Loc.T("正在测试…", "Testing…") : Loc.T("测试连接", "Test connection")))
            .Body(() => result).ShowIf(WithApp(id, a => !ProviderCatalog.IsBuiltIn(a.QuotaSource))).NotSearched();

        async Task Commit() { saveScript(); saveSite(); await saveKey(); await savePair(); }
        return ([online, cli, SignInRow(app), site, http, accessId, accessKey, key, script, test, .. TargetRows(id), QoderRow(id)], SourceChanged, Commit);
    }

    // Which key a source takes, where its name alone does not say.
    private static string KeyKind(ProviderId source) => source switch
    {
        ProviderId.GlmChina or ProviderId.GlmGlobal => Loc.T("GLM 套餐密钥，", "GLM plan key. "),
        ProviderId.DeepSeek => Loc.T("DeepSeek API 密钥，", "DeepSeek API key. "),
        ProviderId.KimiApi => Loc.T("Kimi Code API 密钥（sk-kimi-…），", "Kimi Code API key (sk-kimi-…). "),
        ProviderId.KimiPlatform => Loc.T("Kimi 开放平台 API 密钥，", "Kimi Open Platform API key. "),
        ProviderId.OpenCodeGo => Loc.T("OpenCode Console API 密钥（oc_sk_…），", "OpenCode Console API key (oc_sk_…). "),
        ProviderId.CommandCodeApi => Loc.T("Command Code API 密钥，", "Command Code API key. "),
        ProviderId.MiMoApi => Loc.T("小米 MiMo 开放平台按量计费 API 密钥（sk-…），", "Xiaomi MiMo Open Platform pay-as-you-go API key (sk-…). "),
        ProviderId.MiMoTokenPlan => Loc.T("小米 MiMo Token Plan 密钥（tp-…），", "Xiaomi MiMo Token Plan key (tp-…). "),
        ProviderId.OpenRouter => Loc.T("OpenRouter API 密钥（sk-or-v1-…），", "OpenRouter API key (sk-or-v1-…). "),
        _ => ""
    };

    private void ShowTest(Panel host, ProviderTestResult response)
    {
        host.Children.Clear(); var snapshot = response.Snapshot;
        TextBlock Line(string text, string color) { var line = TextLine(text, 12, color); line.TextWrapping = TextWrapping.Wrap; line.LineHeight = 18; line.Margin = new Thickness(0, 0, 0, 3); host.Children.Add(line); return line; }
        AutomationProperties.SetLiveSetting(Line(snapshot.StatusLabel + Loc.T($" · {response.Seconds:0.0} 秒", $" · {response.Seconds:0.0} s"), snapshot.LiveQuota ? _palette.Positive : _palette.Negative), AutomationLiveSetting.Polite);
        // The first line already names the state, so only the extra explanation is shown below it.
        string separator = Loc.T("；", "; ");
        var explanation = snapshot.Status.StartsWith(snapshot.StatusLabel + separator, StringComparison.Ordinal) ? snapshot.Status[(snapshot.StatusLabel.Length + separator.Length)..] : snapshot.Status;
        if (explanation.Length > 0 && explanation != snapshot.StatusLabel) Line(explanation, TextSecondary);
        if (snapshot.LiveQuota && snapshot.Details.Count > 0) Line(string.Join("\n", snapshot.Details.Select(part => part.Key + Loc.T("：", ": ") + part.Value)), TextSecondary);
        if (response.Logs.Count == 0) return;
        var logs = Line(string.Join("\n", response.Logs), TextSecondary); logs.FontFamily = Fonts.Code; logs.Margin = new Thickness(0);
        host.Children.Remove(logs); host.Children.Add(new Border { Child = logs, Background = UI.Brush(Inset), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 3, 0, 5) });
    }

    // ---- Fields ----
    private const double FieldWidth = 280;
    private TextBox PlainBox(string name, string automation, int length)
    {
        var box = new TextBox { Style = (Style)FindResource("SettingsNumber"), TextAlignment = TextAlignment.Left, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, MaxLength = length };
        AutomationProperties.SetName(box, name); if (automation.Length > 0) AutomationProperties.SetAutomationId(box, automation);
        return box;
    }
    // A field's frame, with a hint in it while it is empty and what stands at its right end.
    private (Border Frame, Action Show) FramedField(TextBox box, Func<string> hint, UIElement? input = null, UIElement? trailing = null, Func<bool>? empty = null)
    {
        var words = TextLine("", 12.5, TextTertiary); words.IsHitTestVisible = false; words.TextTrimming = TextTrimming.CharacterEllipsis; words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(3, 0, 0, 0);
        var content = new Grid(); content.ColumnDefinitions.Add(new ColumnDefinition()); content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(words); content.Children.Add(input ?? box); if (trailing is not null) { Grid.SetColumn(trailing, 1); content.Children.Add(trailing); }
        var frame = new Border { Child = content, Width = FieldWidth, Height = 30, CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 0, trailing is null ? 9 : 3, 0), Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder), BorderThickness = new Thickness(1) };
        FieldFocus(frame, content, () => UI.Brush(_palette.InputBorder));
        void Show() { words.Text = hint(); words.Visibility = empty?.Invoke() ?? box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; }
        box.TextChanged += (_, _) => Show(); if (input is null) FieldBox.Attach(frame, box);
        return (frame, Show);
    }
    // save: false where the words were not taken, which then stay in the field to be put right.
    // Drop: gives up what is typed and not taken.
    private (Border Frame, TextBox Box, Action Show, Action Drop) TextField(string title, Func<string> hint, Func<string> get, Func<string, bool> save, int length)
    {
        var box = PlainBox(title, "", length); var (frame, show) = FramedField(box, hint); bool refused = false; string shown = "";
        void Show() { string now = get(); if (now != shown) refused = false; if (!refused && !(box.IsKeyboardFocusWithin && box.IsModified())) { shown = now; if (box.Text != now) box.Text = now; box.MarkClean(); } show(); }
        void Commit()
        {
            if (!box.IsModified()) return;
            // Refused until it is taken: saving refreshes the rows, which would put the saved words back.
            refused = true; refused = !save(box.Text);
            if (!refused) box.MarkClean();
            Show();
        }
        void Drop() { refused = false; box.Text = get(); box.MarkClean(); }
        box.LostKeyboardFocus += (_, _) => Commit();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape && box.IsModified()) { Drop(); e.Handled = true; }
        };
        return (frame, box, Show, Drop);
    }
    private RowSpec TextRow(string id, string title, RowValue value, string hint, int length) => new(id, title)
    {
        Value = value, Control = row => { var (frame, box, show, _) = TextField(title, () => hint, () => ValueOf(row) as string ?? "", text => { SetRow(row, text.Trim()); return true; }, length); AutomationProperties.SetAutomationId(box, id); return new(frame, show); }
    };

    // A key: dots until its eye is pressed. With nothing typed, the eye shows the saved key and puts the hint back.
    private sealed class SecretField
    {
        public required Border Frame { get; init; }
        public required Action Show { get; init; }
        // Clear: nothing typed any more, the saved key again while the key is shown. Reset: nothing of any key, and dots again.
        public required Action Clear { get; init; }
        public required Action Reset { get; init; }
        public required Func<string> Now { get; init; }
        public required Func<bool> Focused { get; init; }
        // Whether the key is shown as plain text.
        public bool Open { get; set; }
        public bool Typed { get; set; }
        public string Text => Now().Trim();
        public bool HasFocus => Focused();
        public event Action? Edited, Left;
        public void Changed() { Typed = true; Edited?.Invoke(); }
        public void LeftIt() => Left?.Invoke();
    }
    private SecretField MakeSecret(string title, string automation, Func<string> hint, Func<Task<string>> saved, Action<bool>? revealed)
    {
        // The icon shows the current state: struck through while the key is dots, open while it is plain text.
        const string eye = "M 1,6 C 3.5,0.5 12.5,0.5 15,6 C 12.5,11.5 3.5,11.5 1,6 Z M 8,4 A 2,2 0 1 1 8,8 A 2,2 0 1 1 8,4 Z", closed = eye + " M 2.5,0.5 L 13.5,11.5";
        var hidden = new PasswordBox { FontSize = 12.5, MaxLength = 4096, Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = UI.Brush(TextPrimary), CaretBrush = UI.Brush(_palette.Accent),
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(hidden, automation); AutomationProperties.SetName(hidden, title);
        var plain = PlainBox(title, automation + "-text", 4096); plain.Visibility = Visibility.Collapsed;
        bool syncing = false, swapping = false; int fills = 0; SecretField field = null!; Button reveal = null!; Action show = null!;
        reveal = GlyphButton(closed, 16, 12, Loc.T("显示密钥", "Show key"), Swap); reveal.Width = 28; reveal.Height = 26; reveal.Focusable = false; reveal.ToolTip = null; ((Shape)reveal.Content).StrokeThickness = 1.2;
        var both = new Grid(); both.Children.Add(hidden); both.Children.Add(plain);
        (var frame, show) = FramedField(plain, hint, both, reveal, () => hidden.Password.Length == 0);
        frame.MouseLeftButtonDown += (_, e) => { if (e.Handled) return; (plain.Visibility == Visibility.Visible ? (UIElement)plain : hidden).Focus(); e.Handled = true; };
        void Fill(string text) { syncing = true; hidden.Password = text; plain.Text = text; syncing = false; show(); }
        // With nothing typed, the field holds the saved key while it is shown, and nothing otherwise.
        async void FillSaved()
        {
            if (field.Typed) return;
            int turn = ++fills;
            if (!field.Open) { Fill(""); return; }
            string text = await saved(); if (turn == fills && field.Open && !field.Typed) { Fill(text); if (plain.IsKeyboardFocused) plain.CaretIndex = text.Length; }
        }
        // Only the other box is updated: writing back into the box being typed in would move its caret to the start.
        void Edit(string text, bool fromHidden) { if (syncing) return; syncing = true; if (fromHidden) plain.Text = text; else hidden.Password = text; syncing = false; show(); field.Changed(); }
        void Swap()
        {
            bool open = field.Open = !field.Open, editing = hidden.IsKeyboardFocused || plain.IsKeyboardFocused;
            // Swapping the dots for plain text hides the box being typed in; that is not leaving the field.
            swapping = true;
            FillSaved();
            plain.Visibility = open ? Visibility.Visible : Visibility.Collapsed; hidden.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            if (editing && open) { plain.Focus(); plain.CaretIndex = plain.Text.Length; }
            else if (editing)
            {
                // PasswordBox puts the caret at the start when focused and exposes no caret property; its internal Select(start, length)
                // keeps the caret where it was in the plain-text box.
                int caret = plain.CaretIndex; hidden.Focus();
                typeof(PasswordBox).GetMethod("Select", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(int), typeof(int)])?.Invoke(hidden, [caret, 0]);
            }
            swapping = false; revealed?.Invoke(open);
            ((Shape)reveal.Content).SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse(open ? eye : closed));
            AutomationProperties.SetName(reveal, open ? Loc.T("隐藏密钥", "Hide key") : Loc.T("显示密钥", "Show key"));
        }
        field = new() { Frame = frame, Show = show, Now = () => hidden.Password, Focused = () => hidden.IsKeyboardFocused || plain.IsKeyboardFocused, Clear = () => { field.Typed = false; FillSaved(); },
            Reset = () => { field.Typed = false; if (field.Open) Swap(); else FillSaved(); } };
        hidden.PasswordChanged += (_, _) => Edit(hidden.Password, true); plain.TextChanged += (_, _) => Edit(plain.Text, false);
        hidden.LostKeyboardFocus += (_, _) => { if (!swapping) field.LeftIt(); }; plain.LostKeyboardFocus += (_, _) => { if (!swapping) field.LeftIt(); };
        return field;
    }

    // ---- Small controls ----
    private Button OutlineButton(string text, Action act)
    {
        var button = ActionButton(text, act); button.Style = (Style)FindResource("SettingsOutlineButton"); button.FontSize = 12.5; button.Height = 30; button.Padding = new Thickness(13, 0, 13, 0); AutomationProperties.SetName(button, text); return button;
    }
    // What adds one to a list, at the right of the list's title.
    private Button PlusButton(string text, Action act)
    {
        var button = OutlineButton("", act); button.Content = PlusMark(text); AutomationProperties.SetName(button, text); return button;
    }
    private MarkedLine PlusMark(string text) => new(Stroke("M 5,0 L 5,10 M 0,5 L 10,5", 10, 10, TextPrimary), TextLine(text, 12.5), 8);
    // Several things that may each be on, as boxes to tick. options is asked again on each refresh; widest: where they go on below.
    private RowControl Ticks(string title, Func<IReadOnlyList<(string Value, string Name)>> options, Func<string, bool> isOn, Action<string, bool> put, double widest = double.PositiveInfinity)
    {
        var panel = new WrapPanel { MaxWidth = widest }; var boxes = new List<(string Value, CheckBox Box)>(); IReadOnlyList<(string, string)> drawn = []; bool filling = false;
        return new(panel, () =>
        {
            var now = options();
            if (!drawn.SequenceEqual(now))
            {
                drawn = now; boxes.Clear(); panel.Children.Clear();
                foreach (var (value, name) in now)
                {
                    var box = new CheckBox { Style = (Style)FindResource("SettingsCheck"), Content = name, Margin = new Thickness(boxes.Count == 0 || widest < 9999 ? 0 : 16, 0, widest < 9999 ? 16 : 0, 0) };
                    AutomationProperties.SetName(box, title + Loc.T("：", ": ") + name);
                    void Set(object sender, RoutedEventArgs e) { if (!filling) put(value, box.IsChecked == true); }
                    box.Checked += Set; box.Unchecked += Set; boxes.Add((value, box)); panel.Children.Add(box);
                }
                if (widest < 9999) panel.Margin = new Thickness(0, 0, -16, 0);
            }
            filling = true; foreach (var (value, box) in boxes) box.IsChecked = isOn(value); filling = false;
        });
    }

    // ---- Expandable rows and icon buttons, of every page ----
    // The same chevron as the selectors, turned to point right while the row is closed.
    private static void PointArrow(Button arrow, bool open)
    {
        if (arrow.Content is UIElement chevron) chevron.RenderTransform = new RotateTransform(open ? 0 : -90);
        AutomationProperties.SetItemStatus(arrow, open ? Loc.T("已展开", "Expanded") : Loc.T("已收起", "Collapsed"));
    }
    // The Windows 11 icon font's small chevron (ChevronDownSmall) is hinted like text and heavy enough beside a bold label.
    // Expandable rows, selectors, combo boxes and the panel's source button all use it.
    // Measured ink: the glyph's center sits at 0.4688 of its box, so it turns about that point, and the labels' glyphs sit
    // lower than their boxes, so it drops 1 DIP to meet them.
    internal static readonly Thickness ChevronDrop = new(0, 1, 0, -1);
    internal static TextBlock Chevron() => new BrowserLabel()
    {
        Text = "", FontFamily = Fonts.Icon, FontSize = 12, Margin = ChevronDrop,
        RenderTransformOrigin = new Point(.5, .4688), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };
    // The chevron follows the button's foreground, so hover brightens it.
    private Button ChevronButton(string label, Action action)
    {
        var button = new Button { Content = Chevron(), Style = (Style)FindResource("SettingsGlyphButton"), Width = 18, Height = 28 };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }
    // A bare icon whose stroke follows the button, so hover brightens the icon instead of filling a box.
    private Button GlyphButton(string data, double width, double height, string label, Action action)
    {
        var icon = Stroke(data, width, height, TextSecondary); icon.StrokeThickness = 1.3; icon.RenderTransformOrigin = new Point(0.5, 0.5);
        icon.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var button = new Button { Content = icon, Style = (Style)FindResource("SettingsGlyphButton"), ToolTip = label };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }
}
