using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace BrimDeck.Core;

// The quotas of an account told to use a sign-in of its own (AppEntry.LoginFrom), read apart from what the application itself is signed
// in to and from the local statistics.
// A sign-in made for BrimDeck, or in a folder the user chose, is Claude's, Codex's or Antigravity's own program's to use: it is started in
// the background with that folder and asked for the quota, and BrimDeck never opens what it keeps there. The programs take seconds and are
// started one after the other, so a round waits for them only a moment; what comes later asks for another round (BackgroundReadFinished).
public sealed partial class UsageService
{
    private sealed class ProgramRead
    {
        public Task? Pending;
        public DateTimeOffset Started;
        public bool Unshown;
        // The last sync by hand it answered (_asks), and whether the read under way is for one: its result is shown with the automatic sync off as well.
        public int Asks;
        public bool Asked;
        public ProgramStatus? Failure;
    }
    private readonly ConcurrentDictionary<(ProviderId, Guid), ProgramRead> _programs = new();
    private readonly SemaphoreSlim _programTurn = new(1);
    private readonly ConcurrentDictionary<(ProviderId, Guid), SemaphoreSlim> _sessionTurns = new();
    // Renewed sign-ins that could not be saved: the ones on disk are good no longer, so these stand in for them and are saved at the next read.
    private readonly ConcurrentDictionary<(ProviderId, Guid), AccountSession> _unsavedSessions = new();
    public TimeSpan ProgramWait { get; init; } = TimeSpan.FromSeconds(3);
    // A program is started again for the automatic sync only this long after the last time; a sync by hand starts it at once (ReadAccountsNow).
    public TimeSpan ProgramGap { get; init; } = TimeSpan.FromMinutes(5);
    public void ReadAccountsNow() => Interlocked.Increment(ref _asks);
    private int _asks;

    private async Task FetchAccountAsync(ProviderSnapshot snapshot, AppEntry account, DateTimeOffset now, CancellationToken ct, CancellationToken lifetime)
    {
        if (account.OwnLogin && ProviderCatalog.SignInWay(account.QuotaSource) == SignInWay.Browser) { await ReadSessionAccountAsync(snapshot, now, ct); return; }
        if (account.OwnLogin || account.LoginFrom.StartsWith(LocalLogin.Folder, StringComparison.Ordinal)) { await ReadProgramAccountAsync(snapshot, account, now, ct, lifetime); return; }
        string? home = null;
        if (account.LoginFrom.StartsWith(LocalLogin.Wsl, StringComparison.Ordinal))
        {
            var name = account.LoginFrom[LocalLogin.Wsl.Length..]; bool claude = account.QuotaSource == ProviderId.Claude;
            var homes = await Task.Run(() => WslHomes(now), CancellationToken.None).WaitAsync(wslTimeout ?? TimeSpan.FromSeconds(8), ct);
            home = homes.Where(one => one.Distribution.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(one => claude ? one.Claude : one.Codex)
                .FirstOrDefault(folder => folder.Length > 0 && File.Exists(Path.Combine(folder, claude ? ".credentials.json" : "auth.json")));
            if (home is null)
            {
                snapshot.StatusLabel = Loc.T("未连接", "Not connected");
                snapshot.Status = Loc.T($"WSL 的 {name} 中没有找到登录", $"No sign-in was found in {name} (WSL).");
                return;
            }
        }
        // The place stays the same when the application is signed in to another account, so what was last read of the one before is set aside.
        bool codex = account.QuotaSource == ProviderId.Codex; var state = account.LoginFrom == LocalLogin.App ? ReadClaudeDesktopState() : null;
        home ??= codex ? _locations.CodexHome : _locations.ClaudeHome;
        var who = state is null ? LocalAccounts.Read(account.QuotaSource, home, account.LoginFrom)?.Mark ?? "" : state.Credentials.FirstOrDefault()?.Account ?? "";
        ReadingFor(snapshot.ReadingKey, who, known: true);
        if (codex) await ReadCodexAsync(snapshot, home, now, ct);
        else await ReadClaudeAsync(snapshot, state is null ? ReadClaudeProfile(snapshot, home) : ("", ""), now, ct, account.LoginFrom, home, state);
        if (snapshot.Metrics.Count > 0) KeepReading(snapshot, who.Length > 0 ? who : null, now);
    }

    private async Task ReadProgramAccountAsync(ProviderSnapshot snapshot, AppEntry account, DateTimeOffset now, CancellationToken ct, CancellationToken lifetime)
    {
        var read = _programs.GetOrAdd(snapshot.ReadingKey, _ => new());
        Task pending;
        lock (read)
        {
            if ((!_backgroundCompletion || read.Pending is null) && read.Pending is not { IsCompleted: false } && (read.Asks != _asks || now - read.Started >= ProgramGap || now < read.Started))
            {
                read.Started = now; read.Unshown = false; read.Asked = read.Asks != _asks; read.Asks = _asks;
                read.Pending = Task.Run(() => RunProgramAsync(read, snapshot.ReadingKey, account, lifetime), CancellationToken.None);
            }
            pending = read.Pending ?? Task.CompletedTask;
        }
        if (!pending.IsCompleted)
        {
            try { await pending.WaitAsync(ProgramWait, ct); }
            catch (TimeoutException) { }
            catch (OperationCanceledException) when (!lifetime.IsCancellationRequested) { }
        }
        ProgramStatus? failure; bool reading;
        lock (read) { reading = !pending.IsCompleted; if (reading) read.Unshown = true; failure = read.Failure; }
        // The last reading stands while the next is under way, and on its own once the sign-in ran out.
        if (failure is null && _lastReadings.TryGetValue(snapshot.ReadingKey, out var kept) && !kept.Restored && Recent(kept.Time, now) && kept.Metrics.Where(metric => StillHolds(metric, now)).ToList() is { Count: > 0 } held)
        {
            snapshot.Metrics = held; snapshot.Plan = kept.Plan; snapshot.PlanSource = kept.PlanSource; snapshot.Scope = kept.Scope;
            Connected(snapshot, kept.Source, kept.Time);
            return;
        }
        if (reading && failure is null)
        {
            snapshot.StatusLabel = Loc.T("正在读取额度", "Reading the quota"); snapshot.Status = Loc.T("通常需要几秒", "This usually takes a few seconds");
            ShowLastReading(snapshot, now, retrying: false);
            return;
        }
        (snapshot.StatusLabel, snapshot.Status) = ProgramFailure(account.QuotaSource, failure);
        ShowLastReading(snapshot, now, retrying: failure is not ProgramStatus.SignedOut);
    }

    // Runs apart from any round.
    private async Task RunProgramAsync(ProgramRead read, (ProviderId, Guid) key, AppEntry account, CancellationToken lifetime)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime, _disposed.Token);
        bool first = false; ProgramStatus? failure = null;
        try
        {
            await _programTurn.WaitAsync(stop.Token);
            try
            {
                // Its turn can come long after it was asked for.
                lock (read) read.Started = _clock();
                var report = await desktop.ReadProgramAccountAsync(account, stop.Token);
                failure = report.Status == ProgramStatus.Ok ? null : report.Status;
                ReadingFor(key, report.Mark, known: !account.OwnLogin); first = !_lastReadings.TryGetValue(key, out var kept) || kept.Restored;
                if (failure is null)
                {
                    var now = _clock(); var quotas = ProgramQuotas.Parse(account.QuotaSource, report.Report, now);
                    string source = ProviderCatalog.Name(account.QuotaSource) + Loc.T(" 账户", " account");
                    if (quotas.Count == 0) failure = ProgramStatus.Failed;
                    else _lastReadings[key] = new(now, report.Mark.Length > 0 ? report.Mark : null, [.. quotas.Select(UsageMetric.FromQuota)], report.Plan, report.Plan.Length > 0 ? source : "", source, "account");
                }
            }
            finally { _programTurn.Release(); }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { failure = ProgramStatus.Failed; }
        bool notify, asked;
        lock (read) { read.Failure = failure; notify = read.Unshown; asked = read.Asked || read.Asks != _asks; read.Asks = _asks; read.Unshown = read.Asked = false; }
        if (notify) BackgroundReadFinished?.Invoke(asked || first && failure is null);
    }

    private static (string Label, string Status) ProgramFailure(ProviderId source, ProgramStatus? failure)
    {
        string program = source switch { ProviderId.Claude => "Claude Code", ProviderId.Codex => "Codex CLI", _ => "Antigravity CLI" };
        return failure switch
        {
            ProgramStatus.SignedOut => (ProviderSnapshot.Expired, Loc.T("登录已过期，请在设置中重新登录", "The sign-in has expired. Sign in again in Settings.")),
            ProgramStatus.NotInstalled => (Loc.T("无法读取", "Cannot read"), Loc.T($"读取这个账户需要 {program}，这台电脑上没有找到", $"Reading this account needs {program}, which was not found on this PC.")),
            ProgramStatus.NetworkUnavailable => (Loc.T("暂不可用", "Unavailable"), Loc.T("无法连接网络，稍后自动重试", "The network cannot be reached. Retrying automatically later.")),
            ProgramStatus.TimedOut => (Loc.T("读取超时", "Timed out"), Loc.T("读取超时，稍后自动重试", "Reading timed out. Retrying automatically later.")),
            _ => (Loc.T("读取失败", "Read failed"), Loc.T($"{program} 没有返回额度，稍后自动重试", $"{program} returned no quota. Retrying automatically later."))
        };
    }

    // An account signed in to in the browser, whose sign-in BrimDeck keeps and renews itself.
    private async Task ReadSessionAccountAsync(ProviderSnapshot snapshot, DateTimeOffset now, CancellationToken ct)
    {
        void Expired()
        {
            snapshot.StatusLabel = ProviderSnapshot.Expired; snapshot.Status = Loc.T("登录已过期，请在设置中重新登录", "The sign-in has expired. Sign in again in Settings.");
            ShowLastReading(snapshot, now, retrying: false);
        }
        AccountSession? session;
        try { session = await UsableSessionAsync(snapshot.Id, snapshot.LoginKey, null, now, ct); }
        catch (AccountSignIn.RejectedException) { Expired(); return; }
        if (session is null)
        {
            snapshot.StatusLabel = Loc.T("未登录", "Not signed in"); snapshot.Status = Loc.T("请在设置中登录这个账户", "Sign in to this account in Settings.");
            return;
        }
        try { await ReadSessionQuotaAsync(snapshot, session, now, ct); }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            // Ended before its time: renewed once.
            try { session = await UsableSessionAsync(snapshot.Id, snapshot.LoginKey, session.Token, now, ct); }
            catch (AccountSignIn.RejectedException) { Expired(); return; }
            try { await ReadSessionQuotaAsync(snapshot, session!, now, ct); }
            catch (HttpRequestException again) when (again.StatusCode == HttpStatusCode.Unauthorized) { Expired(); return; }
        }
        if (snapshot.Metrics.Count > 0) KeepReading(snapshot, null, now);
    }

    // The account's sign-in, renewed where it has run out; refused: a token the service no longer takes. One renewal at a time for each
    // sign-in, whose answer is saved at once: the one before it is good no longer. One that cannot be saved is kept for this run (_unsavedSessions).
    private async Task<AccountSession?> UsableSessionAsync(ProviderId source, Guid key, string? refused, DateTimeOffset now, CancellationToken ct)
    {
        var turn = _sessionTurns.GetOrAdd((source, key), _ => new(1));
        await turn.WaitAsync(ct);
        try
        {
            if (_unsavedSessions.TryGetValue((source, key), out var session)) Save(session); else session = AccountSession.Read(desktop.ReadAccountSession(source, key));
            if (session is null || !session.Expired(now) && session.Token != refused) return session;
            // Not called off half way: a renewal the service has granted must be kept.
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            session = await AccountSignIn.RenewAsync(_http, source, session, now, patience.Token);
            Save(session);
            return session;
        }
        finally { turn.Release(); }

        // One deleted meanwhile is not written again (RenewAccountSession).
        void Save(AccountSession renewed)
        {
            try { desktop.RenewAccountSession(source, key, renewed.Write()); _unsavedSessions.TryRemove((source, key), out _); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { _unsavedSessions[(source, key)] = renewed; }
        }
    }

    private async Task ReadSessionQuotaAsync(ProviderSnapshot snapshot, AccountSession session, DateTimeOffset now, CancellationToken ct)
    {
        switch (snapshot.Id)
        {
            case ProviderId.GrokBuild: await ReadGrokBuildAsync(snapshot, session.Token, null, now, ct); break;
            case ProviderId.QwenWork or ProviderId.QwenWorkCn:
                var edition = QwenWorkUsage.For(snapshot.Id);
                await ReadQwenWorkAsync(snapshot, edition, new QwenWorkUsage.SignIn(session.Token, session.ExpiresAt, edition.DefaultApi, false), now, ct); break;
            default:
                var qoder = QoderUsage.For(snapshot.Id);
                QoderUsage.Reading reading;
                try { reading = await ReadQoderApiAsync(new(session.Token, session.ExpiresAt, qoder.DefaultApi), ct); }
                catch (NotSupportedException)
                {
                    snapshot.StatusLabel = Loc.T("暂不支持", "Not supported");
                    snapshot.Status = Loc.T($"暂不支持读取 {qoder.Name} 企业版账户的积分", $"The credits of a {qoder.Name} enterprise account cannot be read yet");
                    return;
                }
                snapshot.Metrics = reading.Metrics; snapshot.Plan = reading.Plan; snapshot.Scope = "account"; snapshot.PlanSource = qoder.Name + Loc.T(" 账户", " account");
                Connected(snapshot, snapshot.PlanSource, now); break;
        }
    }

    // Who a sign-in made in the browser and kept by BrimDeck is for (as AccountSignIn.MarkOf tells accounts apart); empty where the service
    // does not say. Reads an encrypted file, so away from the UI thread.
    public (string User, string Mark) SignedInAs(ProviderId source, Guid login)
    {
        (string User, string Id) who = source switch
        {
            ProviderId.WorkBuddy or ProviderId.WorkBuddyAi or ProviderId.CodeBuddy or ProviderId.CodeBuddyCn when WorkBuddySessions(WorkBuddyEdition(source, login)).FirstOrDefault() is { } session
                => (session.Identities().FirstOrDefault(one => !one.Enterprise)?.Name ?? "", session.Uid),
            ProviderId.Qianwen or ProviderId.QwenCloud => ("", ReadQianwenSession(QianwenEdition(source, login))?.Account ?? ""),
            ProviderId.MiMo when MiMoUsage.MiMoSession.Parse(desktop.ReadMiMoSession(login)) is { } session => ("", MiMoUsage.CookieValue(session.Account, "userId")),
            _ => ("", "")
        };
        return (who.User, AccountSignIn.MarkOf(source, who.Id));
    }

    // Signs in to another account in the browser and keeps the sign-in under key. Null: not finished in time.
    public async Task<AccountSession?> SignInAccountAsync(ProviderId source, Guid key, Func<string, bool> open, CancellationToken ct)
    {
        var started = AccountSignIn.Start(source);
        if (!open(started.Page)) throw new InvalidOperationException();
        var ends = _clock() + AccountSignIn.Patience;
        while (_clock() < ends)
        {
            await SignInPause(AccountSignIn.Pace, ct);
            try
            {
                using var request = started.Ask(); request.Headers.Accept.Add(new("application/json"));
                using var response = await _http.SendAsync(request, ct);
                // Not finished yet; a service that is briefly away is asked again as well.
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500) continue;
                response.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                if (AccountSignIn.Finished(source, doc.RootElement, _clock()) is not { } session) continue;
                if (source == ProviderId.GrokBuild && session.User.Length == 0) session = session with { User = await GrokBuildEmailAsync(session.Token, ct) };
                ct.ThrowIfCancellationRequested();
                desktop.SaveAccountSession(source, key, session.Write());
                return session;
            }
            catch (HttpRequestException ex) when (ex.StatusCode is null) { }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        }
        return null;
    }

    // Grok Build's sign-in names the account by an id; empty when the address cannot be read, which only leaves the account without it.
    private async Task<string> GrokBuildEmailAsync(string token, CancellationToken ct)
    {
        try
        {
            using var request = Bearer(HttpMethod.Post, "https://api2.cursor.sh/aiserver.v1.AuthService/GetEmail", token); request.Content = JsonBody(new { });
            using var doc = await SendAsync(_http, request, ct); return doc.RootElement.Get("email").Text();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidDataException or OperationCanceledException && !ct.IsCancellationRequested) { return ""; }
    }
}
