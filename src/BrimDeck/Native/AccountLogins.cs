using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using BrimDeck.Core;

namespace BrimDeck.Native;

// Further accounts of the applications whose quota is read automatically (ProviderCatalog.SignInWay), signed in to from BrimDeck and kept
// by it, apart from the sign-in the application itself uses. Each has a file or a folder of its own under "accounts", named by its key
// (AppEntry.LoginKey). What a maker's program keeps in its folder is that program's: BrimDeck asks the program for the account and the quota.
public sealed partial class AccountLogins
{
    // What a sign-in is at: the maker's program is being installed, the browser is waited for, or the account is being read.
    public enum Stage { Installing, Waiting, Reading }
    // Who signed in. User is an e-mail address or a user name; Mark tells the account and its organization apart; either is empty when the
    // service does not say.
    public sealed record Found(string User, string Plan, string Mark);
    // How a sign-in reports itself, from any thread. Code is called when the program takes an authorization code typed in by hand, with
    // the action that hands it over.
    public sealed record Talk(Action<Stage> Stage, Action<Func<string, Task>> Code);
    public sealed class SignInException(string message) : Exception(message);

    private const string Unfinished = ".new";
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(10), ReadPatience = TimeSpan.FromSeconds(45);
    private readonly string _folder;
    // A folder is read and deleted by one at a time.
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _turns = new();
    // Set once Claude Code took "/usage" for a question to the model, which costs quota; it is not asked again until BrimDeck restarts.
    private volatile bool _usageUnknown;

    // Signs in in the browser and keeps the session (UsageService.SignInAccountAsync), for the sources BrimDeck signs in to itself.
    internal Func<ProviderId, Guid, Func<string, bool>, CancellationToken, Task<AccountSession?>>? Browser { private get; set; }

    public AccountLogins(string folder)
    {
        _folder = Path.Combine(folder, "accounts");
        // What a sign-in that BrimDeck's end cut short left behind.
        if (Directory.Exists(_folder)) _ = Task.Run(() =>
        {
            foreach (var left in Directory.EnumerateDirectories(_folder).Where(path => UnfinishedFolder().IsMatch(Path.GetFileName(path))).ToList()) TryDelete(left);
        });
    }

    // Only a folder named as FolderOf names them.
    [GeneratedRegex(@"^[a-z]+-[0-9a-f]{32}\.new$")]
    private static partial Regex UnfinishedFolder();

    // The maker's program that signs in and reads the quota (SignInWay.Program).
    public static string ProgramName(ProviderId source) => source switch { ProviderId.Claude => "Claude Code", ProviderId.Codex => "Codex CLI", _ => "Antigravity CLI" };

    internal string FolderOf(ProviderId source, Guid key) => Path.Combine(_folder, ProviderCatalog.Key(source) + "-" + key.ToString("N"));
    private string SessionOf(ProviderId source, Guid key) => FolderOf(source, key) + ".dat";
    public bool SignedIn(ProviderId source, Guid key) => ProviderCatalog.SignInWay(source) == SignInWay.Program ? Directory.Exists(FolderOf(source, key)) : File.Exists(SessionOf(source, key));
    public string? ReadSession(ProviderId source, Guid key) => ProtectedFile.ReadText(SessionOf(source, key));
    public void SaveSession(ProviderId source, Guid key, string session) => ProtectedFile.WriteText(SessionOf(source, key), session);

    // Replaces it with a renewed one. A renewal that ends after the account was deleted must not bring its sign-in back.
    public void RenewSession(ProviderId source, Guid key, string session)
    {
        var turn = Turn(key); turn.Wait();
        try { if (File.Exists(SessionOf(source, key))) SaveSession(source, key, session); }
        finally { turn.Release(); }
    }

    public bool ProgramFound(ProviderId source) => AccountPrograms.Find(source) is not null;

    // Installs the program with the maker's own command; a failure says why (SignInException).
    public async Task InstallProgramAsync(ProviderId source, CancellationToken ct)
    {
        string script = source switch { ProviderId.Claude => "https://claude.ai/install.ps1", ProviderId.Codex => "https://chatgpt.com/codex/install.ps1", _ => "https://antigravity.google/cli/install.ps1" };
        var start = AccountPrograms.Hidden(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));
        foreach (var word in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", $"[Net.ServicePointManager]::SecurityProtocol = 'Tls12'; $ErrorActionPreference = 'Stop'; irm '{script}' | iex" }) start.ArgumentList.Add(word);
        start.Environment["CODEX_NON_INTERACTIVE"] = "1";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(Patience);
        try { await AccountPrograms.RunAsync(start, limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        if (!ProgramFound(source)) throw new SignInException(Loc.T($"{ProgramName(source)} 安装失败。请检查网络后重试，或者自行安装后再登录。", $"{ProgramName(source)} could not be installed. Check the network and try again, or install it yourself and then sign in."));
    }

    // Signs in in the default browser and keeps the sign-in under the key, a new one each time: signing in to an account again leaves what it
    // had until this is done. One called off or failed leaves nothing behind.
    public async Task<Found> SignInAsync(ProviderId source, Guid key, Talk talk, CancellationToken ct)
    {
        SignInException Late() => new(Loc.T("登录超时，请重试。", "The sign-in took too long. Try again."));
        if (ProviderCatalog.SignInWay(source) == SignInWay.Browser)
        {
            talk.Stage(Stage.Waiting);
            try { return await (Browser ?? throw new InvalidOperationException())(source, key, Open, ct).ConfigureAwait(false) is { } session ? new(session.User, "", session.Mark) : throw Late(); }
            catch (Exception ex) when (ex is HttpRequestException or JsonException) { throw new SignInException(Loc.T("登录没有完成：服务没有返回登录信息，请稍后重试。", "The sign-in was not finished: the service returned none. Try again later.")); }
        }
        var program = AccountPrograms.Find(source) ?? throw new SignInException(Loc.T($"没有找到 {ProgramName(source)}，请安装后重试。", $"{ProgramName(source)} was not found. Install it and try again."));
        string home = FolderOf(source, key), fresh = home + Unfinished;
        Delete(fresh); Directory.CreateDirectory(fresh);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(Patience);
        try
        {
            talk.Stage(Stage.Waiting);
            var found = await (source == ProviderId.Codex ? SignInCodexAsync(program, fresh, talk, limit.Token) : SignInProgramAsync(source, program, fresh, talk, limit.Token)).ConfigureAwait(false);
            await MoveAsync(fresh, home, ct).ConfigureAwait(false);
            return found;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Late(); }
        finally { TryDelete(fresh); }
    }

    private static bool Open(string url) { UI.OpenUrl(url); return true; }

    private static async Task<Found> SignInProgramAsync(ProviderId source, string program, string home, Talk talk, CancellationToken ct)
    {
        bool offered = false;
        string[] words = source == ProviderId.Claude ? ["auth", "login", "--claudeai"] : ["login"];
        var ended = await AccountPrograms.RunAsync(AccountPrograms.Start(source, program, home, words), ct, (said, write) =>
        {
            if (offered || !AsksCode().IsMatch(said)) return;
            offered = true; talk.Code(write);
        }).ConfigureAwait(false);
        talk.Stage(Stage.Reading);
        if (await AskAccountAsync(source, program, home, ct).ConfigureAwait(false) is { } found) return found;
        if (ProgramQuotas.Failure(ended.All) == ProgramStatus.NetworkUnavailable) throw new SignInException(Loc.T("登录没有完成：无法连接网络，请检查后重试。", "The sign-in was not finished: the network cannot be reached. Check it and try again."));
        throw new SignInException(Loc.T("登录没有完成，请重试。", "The sign-in was not finished. Try again."));
    }
    [GeneratedRegex(@"\b(?:paste|enter)\b[^\r\n]*\bcode\b", RegexOptions.IgnoreCase)]
    private static partial Regex AsksCode();

    private static async Task<Found> SignInCodexAsync(string program, string home, Talk talk, CancellationToken ct)
    {
        try
        {
            await using var server = await CodexServer.OpenAsync(CodexStart(program, home, own: true), ct).ConfigureAwait(false);
            var started = await server.AskAsync("account/login/start", new { type = "chatgpt" }, ct).ConfigureAwait(false);
            if (!Uri.TryCreate(started.Get("authUrl").Text(), UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps) throw new InvalidOperationException();
            Open(page.AbsoluteUri);
            JsonElement done;
            do done = await server.NoticeAsync("account/login/completed", ct).ConfigureAwait(false); while (done.Get("loginId").Text() is { Length: > 0 } id && id != started.Get("loginId").Text());
            if (done.Get("success").ValueKind != JsonValueKind.True) throw new SignInException(Loc.T("登录没有完成，请重试。", "The sign-in was not finished. Try again."));
            talk.Stage(Stage.Reading);
            return await CodexAccountAsync(server, home, ct).ConfigureAwait(false) ?? throw new SignInException(Loc.T("登录没有完成，请重试。", "The sign-in was not finished. Try again."));
        }
        catch (CodexServer.RefusedException) { throw new SignInException(Loc.T("Codex 没有开始登录。请关闭其他正在进行的 Codex 登录，然后重试。", "Codex did not start the sign-in. Close any other Codex sign-in under way and try again.")); }
    }
    // A sign-in of BrimDeck's own stays in its folder, whatever store Codex would choose.
    private static System.Diagnostics.ProcessStartInfo CodexStart(string program, string home, bool own)
        => AccountPrograms.Start(ProviderId.Codex, program, home, own ? ["-c", "cli_auth_credentials_store=file", "app-server"] : ["app-server"]);

    // The account a program is signed in to in a folder; null when to none.
    private static async Task<Found?> AskAccountAsync(ProviderId source, string program, string home, CancellationToken ct)
    {
        var said = await AccountPrograms.RunAsync(AccountPrograms.Start(source, program, home, source == ProviderId.Claude ? ["auth", "status", "--json"] : ["login", "--status"]), ct).ConfigureAwait(false);
        if (source != ProviderId.Claude)
            return SignedInAs().Match(said.All) is { Success: true } match ? new(match.Groups[1].Value, "", AccountSignIn.MarkOf(source, match.Groups[1].Value)) : null;
        using var status = JsonDocument.Parse(said.Out); var root = status.RootElement;
        if (root.Get("loggedIn").ValueKind != JsonValueKind.True) return null;
        // The record written at the sign-in names the plan more closely ("Team Premium").
        var user = root.Get("email").Text(); var plan = LocalAccounts.Read(source, home, LocalLogin.Own)?.Plan ?? "";
        return new(user, plan.Length > 0 ? plan : root.Get("subscriptionType").Text(), AccountSignIn.MarkOf(source, user, root.Get("orgId").Text()));
    }
    [GeneratedRegex(@"Signed in as (\S+@\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex SignedInAs();

    private static async Task<Found?> CodexAccountAsync(CodexServer server, string home, CancellationToken ct)
    {
        var account = (await server.AskAsync("account/read", new { refreshToken = false }, ct).ConfigureAwait(false)).Get("account");
        if (account.ValueKind != JsonValueKind.Object) return null;
        var user = account.Get("email").Text();
        return new(user, account.Get("planType").Text(), AccountSignIn.MarkOf(ProviderId.Codex, user, LocalAccounts.CodexAccount(home)));
    }

    // Who a program says a folder is signed in to: the user can sign in to another account in a folder of their own. From any thread.
    internal event Action<AppEntry, Found>? Seen;

    // The quota of an account the maker's program is signed in to, in BrimDeck's own folder or one the user chose.
    public async Task<ProgramReport> ReadAsync(AppEntry account, CancellationToken ct)
    {
        var source = account.QuotaSource; bool own = account.OwnLogin;
        string home = own ? FolderOf(source, account.LoginKey) : account.LoginFrom[LocalLogin.Folder.Length..];
        if (AccountPrograms.Find(source) is not { } program) return new(ProgramStatus.NotInstalled);
        var turn = Turn(account.LoginKey); await turn.WaitAsync(ct).ConfigureAwait(false);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(ReadPatience);
        try
        {
            if (!Directory.Exists(home)) return new(ProgramStatus.SignedOut);
            if (source == ProviderId.Codex)
            {
                await using var server = await CodexServer.OpenAsync(CodexStart(program, home, own), limit.Token).ConfigureAwait(false);
                if (await CodexAccountAsync(server, home, limit.Token).ConfigureAwait(false) is not { } codex) return new(ProgramStatus.SignedOut);
                Seen?.Invoke(account, codex);
                try { return new(ProgramStatus.Ok, (await server.AskAsync("account/rateLimits/read", null, limit.Token).ConfigureAwait(false)).GetRawText(), codex.Plan, codex.Mark); }
                catch (CodexServer.RefusedException ex) { return new(ProgramQuotas.Failure(ex.Message), Mark: codex.Mark); }
            }
            if (source == ProviderId.Claude && _usageUnknown) return new(ProgramStatus.Failed);
            if (await AskAccountAsync(source, program, home, limit.Token).ConfigureAwait(false) is not { } found) return new(ProgramStatus.SignedOut);
            Seen?.Invoke(account, found);
            var start = source == ProviderId.Claude
                ? AccountPrograms.Start(source, program, home, "-p", "/usage", "--output-format", "json", "--no-session-persistence", "--strict-mcp-config", "--setting-sources", "")
                : AccountPrograms.Start(source, program, home, "usage", "--json");
            // agy opens a page to sign in on by finding rundll32 on the PATH; reading must never do that.
            if (source == ProviderId.Antigravity) { start.Environment["PATH"] = ""; start.Environment["NoDefaultCurrentDirectoryInExePath"] = "1"; }
            var said = await AccountPrograms.RunAsync(start, limit.Token).ConfigureAwait(false);
            if (source == ProviderId.Antigravity) return said.Code == 0 ? new(ProgramStatus.Ok, said.Out, Mark: found.Mark) : new(ProgramQuotas.Failure(said.All), Mark: found.Mark);
            using var answer = JsonDocument.Parse(said.Out); var root = answer.RootElement; var text = root.Get("result").Text();
            if (root.Get("usage").Get("output_tokens").Number() > 0) { _usageUnknown = true; return new(ProgramStatus.Failed); }
            return root.Get("is_error").ValueKind == JsonValueKind.True ? new(ProgramQuotas.Failure(text), Mark: found.Mark) : new(ProgramStatus.Ok, text, found.Plan, found.Mark);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(ProgramStatus.TimedOut); }
        catch (CodexServer.RefusedException ex) { return new(ProgramQuotas.Failure(ex.Message)); }
        finally { turn.Release(); }
    }

    // Deletes what is kept under the key: BrimDeck's own folder or file, never one the user chose.
    public void SignOut(ProviderId source, Guid key)
    {
        if (key == Guid.Empty) return;
        var turn = Turn(key); if (!turn.Wait(ReadPatience)) throw new IOException();
        try { Delete(FolderOf(source, key)); ProtectedFile.Delete(SessionOf(source, key)); }
        finally { turn.Release(); }
    }

    // The sign-ins of Claude or Codex found on this PC (AppEntry.LoginFrom), the ones read automatically first. wsl: those inside WSL too,
    // which can take seconds. Reads files, so away from the UI thread.
    public IReadOnlyList<LocalLogin> Local(ProviderId source, bool wsl)
    {
        if (source is not (ProviderId.Claude or ProviderId.Codex)) return [];
        var places = DataLocations.Detect(); bool codex = source == ProviderId.Codex; var found = new List<LocalLogin>();
        if (LocalAccounts.Read(source, codex ? places.CodexHome : places.ClaudeHome, LocalLogin.Cli) is { } cli) found.Add(cli);
        if (!codex && ClaudeDesktopReader.SignedIn(places)) found.Add(new(LocalLogin.App, "", ""));
        if (wsl)
            foreach (var homes in WslLocations.Discover().GroupBy(home => home.Distribution))
                if (homes.Select(home => codex ? home.Codex : home.Claude).Where(folder => folder.Length > 0).Select(folder => LocalAccounts.Read(source, folder, LocalLogin.Wsl + homes.Key)).FirstOrDefault(login => login is not null) is { } inside) found.Add(inside);
        return found;
    }
    // The sign-in in a configuration folder the user chose, or in the folder of the program in it; null when there is none.
    public LocalLogin? InFolder(ProviderId source, string path)
    {
        if (!Path.IsPathFullyQualified(path)) return null;
        path = Path.TrimEndingDirectorySeparator(path);
        return new[] { path, Path.Combine(path, source == ProviderId.Codex ? ".codex" : ".claude") }.Select(folder => LocalAccounts.Read(source, folder, LocalLogin.Folder + folder)).FirstOrDefault(login => login is not null);
    }

    private SemaphoreSlim Turn(Guid key) => _turns.GetOrAdd(key, _ => new(1));

    // A program that just ended may hold its files a moment longer.
    private static async Task MoveAsync(string from, string to, CancellationToken ct)
    {
        for (int again = 20; ; again--)
            try { Directory.Move(from, to); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && again > 0) { await Task.Delay(250, ct).ConfigureAwait(false); }
    }
    private static void Delete(string folder)
    {
        if (!Directory.Exists(folder)) return;
        // The programs leave files marked read-only, which Windows does not delete.
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Where(file => file.IsReadOnly)) file.IsReadOnly = false;
        Directory.Delete(folder, true);
    }
    private static void TryDelete(string folder) { try { Delete(folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
}
