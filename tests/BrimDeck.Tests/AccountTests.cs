using System.Net;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;

// Accounts and columns of the AI usage page, and the accounts signed in to apart from the applications.
internal static class AccountTests
{
    public static async Task Run(string root, Action<string, bool> check)
    {
        Columns(check);
        Identities(check);
        Quotas(check);
        Local(root, check);
        await Services(root, check);
    }

    private static void Columns(Action<string, bool> check)
    {
        Guid first = Guid.NewGuid();
        var old = SettingsMigrations.Read($$"""{"AppVersion":"1.4.0","Apps":[{"InstanceId":"{{first}}","QuotaSource":0,"UsageSource":0,"Enabled":false},{"InstanceId":"{{first}}","QuotaSource":1,"UsageSource":1},{"QuotaSource":1,"UsageSource":1,"Enabled":true}]}""", new Version(1, 5, 0), out _);
        var again = SettingsMigrations.Read(ConfigBackup.SettingsText(old, "1.5.0"));
        check("Rows of earlier versions become an account with a column of its own, which keeps the row's id and switch",
            old.Apps.Count == 3 && old.UsageColumns.Count == 3 && old.UsageColumns[0] is { Enabled: false, PageSize: 2 } && old.UsageColumns[0].Id == first && old.Apps[0].InstanceId == first
            && old.UsageColumns[1].Enabled && old.UsageColumns[2].Enabled && old.UsageColumns.Select((column, at) => column.Accounts.Single() == old.Apps[at].InstanceId).All(same => same)
            && again.UsageColumns.Select(column => (column.Id, column.Enabled)).SequenceEqual(old.UsageColumns.Select(column => (column.Id, column.Enabled))));

        var settings = new DeckSettings { Apps = [] };
        AppEntry Account(ProviderId source, string from = "", string user = "") => new() { QuotaSource = source, UsageSource = ProviderId.Claude, LoginFrom = from, LoginRevision = from == LocalLogin.Own ? Guid.NewGuid() : default, AccountUser = user };
        var mine = Account(ProviderId.Claude); var work = Account(ProviderId.Claude, LocalLogin.Own, "me@work.example"); var home = Account(ProviderId.Codex, LocalLogin.Own, "me@home.example");
        var lead = settings.AddColumn(mine); lead.Accounts.Add(work.InstanceId); settings.Apps.Add(work); settings.AddColumn(work); settings.AddColumn(home).PageSize = 9;
        settings.UsageColumns.Add(new() { Accounts = [Guid.NewGuid()] }); lead.Accounts.Add(work.InstanceId); lead.PageSize = 0; settings.Normalize(); lead = settings.UsageColumns[0];
        check("An account stands in several columns and is read and ringed once; columns drop what is unknown or doubled and keep their page size within limits",
            settings.UsageColumns.Count == 3 && lead.Accounts.Count == 2 && settings.UsageColumns.Select(column => column.PageSize).SequenceEqual([2, 2, 6])
            && settings.EnabledApps.SequenceEqual([mine, work, home]) && settings.RingApps.Count == 3);
        mine.ShowRing = work.ShowRing = false;
        bool ringed = settings.RingApps.SequenceEqual([work, home]) && !settings.CanHideRing(work.InstanceId); settings.UsageColumns[1].Enabled = false;
        check("Only an account that shares every column shown can go without its ring, whatever hidden ones hold", ringed && settings.RingApps.SequenceEqual([home]) && settings.CanHideRing(work.InstanceId) && !settings.CanHideRing(home.InstanceId));
        settings.UsageColumns[1].Enabled = true;
        check("Accounts signed in to are told apart by who they are, and the one read automatically keeps the application's name",
            mine.Name == "Claude" && work.Name == "Claude · me" && home.Name == "Codex" && Account(ProviderId.Codex, "wsl:Ubuntu").Name.Contains("Ubuntu", StringComparison.Ordinal));

        var before = settings.Copy();
        settings.LeaveColumn(lead, mine.InstanceId); settings.LeaveColumn(settings.UsageColumns[2], home.InstanceId);
        bool kept = settings.Entry(mine.InstanceId) is null && settings.Entry(home.InstanceId) is not null && settings.UsageColumns.Count == 2 && !before.UnusedLogins(settings).Any();
        settings.RemoveAccount(work.InstanceId); settings.Normalize();
        check("An account read automatically goes with its last column; one signed in to stays until it is removed itself, which ends its sign-in",
            kept && settings.UsageColumns.Count == 0 && settings.Apps.Single() == home && before.UnusedLogins(settings).Single() == new EndedLogin(ProviderId.Claude, work.LoginKey));

        // Two profiles, both showing the same three accounts to begin with.
        AppEntry auto = Account(ProviderId.Claude), key = Account(ProviderId.DeepSeek), own = Account(ProviderId.Codex, LocalLogin.Own, "me@home.example");
        var one = new DeckSettings { Apps = [auto, key, own] }; one.Normalize(); Profiles.Keep(one); var copy = Profiles.Duplicate(one, one.CurrentProfile, "second"); one.Profiles.Add(copy); one.Normalize();
        var next = one.Copy(); foreach (var id in new[] { auto.InstanceId, key.InstanceId }) next.LeaveColumn(next.ColumnsOf(id)[0], id);
        next.AddColumn(Account(ProviderId.KimiApi)); next.UsageColumns[0].PageSize = 4; next.UsageColumns[0].Accounts.Add(key.InstanceId); next.Normalize(); Profiles.Keep(next);
        var other = Profiles.For(next, copy.Id); var undone = SettingsUndo.TakeBack(next, one, next, false); var alone = Profiles.For(next, copy.Id); alone.Show(auto.InstanceId, false); alone = Profiles.Store(next, copy.Id, alone); alone.LeaveColumn(alone.ColumnsOf(auto.InstanceId)[0], auto.InstanceId);
        check("Each profile has its own columns, page sizes and shared columns; an account that leaves one stays while another shows it, and taking it back restores both",
            next.UsageColumns.Select(column => (column.Enabled, column.Accounts.Count, column.PageSize)).SequenceEqual([(true, 2, 4), (true, 1, 2), (false, 1, 2)]) && next.UsageColumns[2].Accounts[0] == auto.InstanceId
            && other.UsageColumns.Select(column => column.Accounts.Single()).SequenceEqual([auto.InstanceId, key.InstanceId, own.InstanceId]) && other.ShownColumns.Count == 3 && Profiles.UsedElsewhere(next, key) && alone.Entry(auto.InstanceId) is null
            && undone.UsageColumns.Select(column => column.Accounts.Single()).SequenceEqual([auto.InstanceId, key.InstanceId, own.InstanceId]) && undone.Apps.Count == 3);

        // Taken back once the key was saved, which came after the account was added.
        var none = new DeckSettings { Apps = [], UsageColumns = [] }; none.Normalize(); Profiles.Keep(none); var typed = Account(ProviderId.DeepSeek); var added = none.Copy(); added.AddColumn(typed); added.Normalize(); Profiles.Keep(added);
        var saved = added.Copy(); (saved.Apps[0].SecretRevision, saved.Apps[0].AccountUser) = (Guid.NewGuid(), "1234"); saved.Normalize(); Profiles.Keep(saved); var renamed = saved.Copy(); renamed.Apps[0].DisplayName = "mine"; renamed.Normalize(); Profiles.Keep(renamed);
        var gone = SettingsUndo.BringBack(saved, none, added, false); var stays = SettingsUndo.BringBack(renamed, none, added, false);
        // Another profile keeps the account in a column with others, hidden for now.
        var shared = new DeckSettings { Apps = [auto.Copy(), key.Copy()] }; shared.Normalize(); Profiles.Keep(shared); var second = Profiles.Duplicate(shared, shared.CurrentProfile, "second"); shared.Profiles.Add(second); shared.Normalize();
        var there = Profiles.For(shared, second.Id); there.LeaveColumn(there.ColumnsOf(auto.InstanceId)[0], auto.InstanceId); there.UsageColumns[0].Accounts = [key.InstanceId, auto.InstanceId]; there.UsageColumns.RemoveRange(1, there.UsageColumns.Count - 1); there.UsageColumns[0].Enabled = false;
        if (there.Entry(auto.InstanceId) is null) there.Apps.Add(auto.Copy()); shared = Profiles.Store(shared, second.Id, there); shared.LeaveColumn(shared.ColumnsOf(auto.InstanceId)[0], auto.InstanceId); shared.Normalize(); Profiles.Keep(shared);
        check("Adding an account is taken back with the key saved since, and an account that another profile keeps in a shared column stays while that column is hidden",
            gone.Apps.Count == 0 && gone.UsageColumns.Count == 0 && stays.Apps.Count == 1 && Profiles.For(shared, second.Id).UsageColumns.Single(column => column.Accounts.Count > 1).Accounts.SequenceEqual([key.InstanceId, auto.InstanceId]));

        UsageMetric[] Group(int count) => [.. Enumerable.Range(0, count).Select(_ => new UsageMetric(MetricKind.Balance, "x"))];
        int[] Pages(int size, params int[] groups) => [.. DashboardUsage.Pages(groups.Select(Group), size).Select(page => page.Count)];
        check("A page holds up to its size, a group is split only where it does not fit a page of its own",
            Pages(2).SequenceEqual([0]) && Pages(6, 1).SequenceEqual([1]) && Pages(2, 2, 2).SequenceEqual([2, 2]) && Pages(4, 2, 2, 1).SequenceEqual([4, 1]) && Pages(3, 2, 2).SequenceEqual([2, 2]) && Pages(3, 5).SequenceEqual([3, 2]));
    }

    // One sign-in that reads several identities: each column of the settings that shows it is one column of the panel, whichever source
    // it reads, and turns its own pages.
    private static void Identities(Action<string, bool> check)
    {
        foreach (var id in new[] { ProviderId.WorkBuddy, ProviderId.WorkBuddyAi, ProviderId.CodeBuddy, ProviderId.CodeBuddyCn })
        {
            var app = new AppEntry { QuotaSource = id, UsageSource = id }; var settings = new DeckSettings { Apps = [app] }; settings.Normalize(); settings.AddColumn(app);
            var read = new ProviderSnapshot(id) { LoginKey = app.LoginKey, AccountQuotas = [new(id) { AccountKey = "a", AccountTitle = "A" }, new(id) { AccountKey = "b", AccountTitle = "B" }] };
            var columns = DashboardUsage.Columns(settings, [read]);
            check($"The identities of one {id} sign-in stay in the one column that shows it", columns.Select(column => column.Id).SequenceEqual(settings.ShownColumns.Select(column => column.Id)) && columns.Count == 2
                && columns.All(column => column.Accounts.Select(account => account.Quota.AccountKey).SequenceEqual(["a", "b"])) && columns[0].Accounts.Select(account => account.Entry.InstanceId).Distinct().Count() == 2);
        }
    }

    private static void Quotas(Action<string, bool> check)
    {
        var now = new DateTimeOffset(2026, 12, 30, 0, 40, 0, TimeSpan.FromHours(8));
        var claude = ProgramQuotas.Claude("""
            You are currently using your subscription to power your Claude Code usage

            Current session: 20% used · resets Dec 30, 3:30am (Asia/Taipei)
            Current week (all models): 11.5% used · resets Jan 4, 2027, 8pm (Asia/Taipei)
            Current week (Fable): 0% used

            Last 24h · 1101 requests · 21 sessions
              88%  Start fresh when you switch tasks
            """, now);
        check("Claude Code's usage answer gives each quota with its reset, and nothing from the notes below them",
            claude.Count == 3 && claude[0] is { Label: "5 小时额度", UsedPercent: 20, Minutes: 300 } && claude[0].ResetAt == new DateTimeOffset(2026, 12, 30, 3, 30, 0, TimeSpan.FromHours(8))
            && claude[1] is { Label: "每周额度", UsedPercent: 11.5, Minutes: 10080 } && claude[1].ResetAt == new DateTimeOffset(2027, 1, 4, 20, 0, 0, TimeSpan.FromHours(8))
            && claude[2] is { Label: "Fable 每周", UsedPercent: 0, ResetAt: null });
        DateTimeOffset? At(string text) => ProgramQuotas.Claude($"Current session: 1% used · resets {text}", now).Single().ResetAt;
        check("A reset without a year or a day is the next one, and one that cannot be read is left out",
            At("Jan 2, 5am (Asia/Taipei)")?.Year == 2027 && At("12:10am (Asia/Taipei)") == new DateTimeOffset(2026, 12, 31, 0, 10, 0, TimeSpan.FromHours(8)) && At("3am (Nowhere/None)") is null && At("soon") is null);

        var codex = ProgramQuotas.Codex("""{"rateLimits":{"primary":{"usedPercent":3,"windowDurationMins":300,"resetsAt":1798562443},"secondary":null,"credits":null}}""");
        var agy = ProgramQuotas.Antigravity("""{"command":{"data":{"groups":[{"name":"Gemini Models","buckets":[{"id":"gemini-weekly","name":"Weekly Limit Remaining","window":"weekly","remaining_fraction":0.75,"reset_time":"2027-01-05T14:03:12Z"}]},{"name":"Claude and GPT models","buckets":[{"id":"3p-5h","name":"Five Hour Limit Remaining","window":"5h","remaining_fraction":1}]}]}}}""");
        check("Codex and Antigravity answers give the windows they name",
            codex.Single() is { UsedPercent: 3, Minutes: 300 } && codex[0].ResetAt == DateTimeOffset.FromUnixTimeSeconds(1798562443)
            && agy.Count == 2 && agy[0] is { UsedPercent: 25, Minutes: 10080, ResetAt: not null } && agy[1] is { UsedPercent: 0, Minutes: 300, ResetAt: null } && agy[0].Label != agy[1].Label);
        check("An answer without a quota tells an ended sign-in from a missing network and from anything else",
            ProgramQuotas.Failure("Not logged in · Please run /login") == ProgramStatus.SignedOut && ProgramQuotas.Failure("codex account authentication required to read rate limits") == ProgramStatus.SignedOut
            && ProgramQuotas.Failure("Error: not signed in") == ProgramStatus.SignedOut && ProgramQuotas.Failure("API Error: getaddrinfo ENOTFOUND api.anthropic.com") == ProgramStatus.NetworkUnavailable
            && ProgramQuotas.Failure("Internal error") == ProgramStatus.Failed && ProgramQuotas.Failure("") == ProgramStatus.Failed);
    }

    private static string Jwt(object claims) => "h." + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(claims)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".s";

    private static void Local(string root, Action<string, bool> check)
    {
        var home = Path.Combine(root, "local-accounts"); string claude = Path.Combine(home, ".claude"), codex = Path.Combine(home, ".codex"); Directory.CreateDirectory(claude); Directory.CreateDirectory(codex);
        File.WriteAllText(Path.Combine(home, ".claude.json"), """{"oauthAccount":{"emailAddress":"me@example.com","organizationUuid":"org"}}"""); File.WriteAllText(Path.Combine(claude, ".claude.json"), "{}");
        bool none = LocalAccounts.Read(ProviderId.Claude, claude, "cli") is null && LocalAccounts.Read(ProviderId.Codex, codex, "cli") is null;
        File.WriteAllText(Path.Combine(claude, ".credentials.json"), "not read");
        var token = Jwt(new Dictionary<string, object> { ["email"] = "me@example.com", ["https://api.openai.com/auth"] = new { chatgpt_plan_type = "plus" } });
        File.WriteAllText(Path.Combine(codex, "auth.json"), JsonSerializer.Serialize(new { tokens = new { access_token = "a", id_token = token, account_id = "team" } }));
        var one = LocalAccounts.Read(ProviderId.Claude, claude, "cli"); var two = LocalAccounts.Read(ProviderId.Codex, codex, "folder:" + codex);
        check("The account a folder is signed in to is named from its own record, and one signed out names none",
            none && one is { From: "cli", User: "me@example.com" } && one.Mark == AccountSignIn.MarkOf(ProviderId.Claude, "ME@example.com", "org") && one.Mark != AccountSignIn.MarkOf(ProviderId.Claude, "me@example.com", "other")
            && two is { User: "me@example.com", Plan: "plus", Mark.Length: 32 } && LocalAccounts.CodexAccount(codex) == "team" && LocalAccounts.CodexAccount(home) == "" && LocalLogin.Normalize(ProviderId.Codex, "app") == "" && LocalLogin.Normalize(ProviderId.Claude, "folder:") == "" && LocalLogin.Normalize(ProviderId.Trae, "own") == "");
    }

    private static async Task Services(string root, Action<string, bool> check)
    {
        var now = DateTimeOffset.Now; var places = Path.Combine(root, "account-service"); Directory.CreateDirectory(places);
        var locations = DataLocations.Resolve(places, places, places, null, null);
        var desktop = new Desktop(); int polls = 0; string refresh = "ok"; var tokens = new List<string>(); int renewals = 0;
        using var client = new HttpClient(new Handler(request =>
        {
            string path = request.RequestUri!.AbsolutePath, token = request.Headers.Authorization?.Parameter ?? "";
            HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            if (path.EndsWith("/deviceToken/poll", StringComparison.Ordinal)) return ++polls < 3 ? new(HttpStatusCode.NotFound) : Json(new { data = new { token = "first", refresh_token = "r1", expires_in = 3600, user_id = "u1", email = "me@example.com" } });
            if (path.EndsWith("/deviceToken/refresh", StringComparison.Ordinal)) { renewals++; return refresh == "ok" ? Json(new { data = new { token = "second", refresh_token = "r2", expires_in = 3600 } }) : new(HttpStatusCode.Unauthorized); }
            if (path.EndsWith("/wham/usage", StringComparison.Ordinal)) return token == "codex" ? Json(new { plan_type = "plus", rate_limit = new { primary_window = new { used_percent = 40, limit_window_seconds = 18000, reset_at = 4102444800 } } }) : new(HttpStatusCode.InternalServerError);
            tokens.Add(token);
            return token is "first" or "ended" ? new(HttpStatusCode.Unauthorized) : new(HttpStatusCode.InternalServerError);
        }));
        using var service = new UsageService(desktop, locations, client, clock: () => now) { SignInPause = (_, _) => Task.CompletedTask, ProgramWait = TimeSpan.FromSeconds(5) };

        // A sign-in in the browser: asked for until it is finished, kept, renewed once when the service refuses it, and kept renewed.
        var browser = new AppEntry { QuotaSource = ProviderId.Qoder, UsageSource = ProviderId.Qoder, LoginFrom = LocalLogin.Own, LoginRevision = Guid.NewGuid() }; string page = "";
        var session = await service.SignInAccountAsync(ProviderId.Qoder, browser.LoginKey, url => { page = url; return true; }, default);
        var kept = AccountSession.Read(desktop.Sessions[(ProviderId.Qoder, browser.LoginKey)]);
        check("A browser sign-in is asked for until finished, then kept under its account with who signed in",
            polls == 3 && session is { User: "me@example.com", Mark.Length: 32 } && kept == session && page.StartsWith("https://qoder.com/device/selectAccounts?", StringComparison.Ordinal) && !session.ToString().Contains("first", StringComparison.Ordinal));
        var settings = new DeckSettings { Apps = [browser] };
        await service.RefreshAsync(settings); kept = AccountSession.Read(desktop.Sessions[(ProviderId.Qoder, browser.LoginKey)]);
        bool renewed = renewals == 1 && kept is { Token: "second", Renew: "r2", User: "me@example.com" } && kept.Mark == session!.Mark && tokens.SequenceEqual(["first", "second"]);
        desktop.Sessions[(ProviderId.Qoder, browser.LoginKey)] = (kept! with { ExpiresAt = now.AddSeconds(30) }).Write(); refresh = "gone"; tokens.Clear();
        var ended = DashboardUsage.Quota(browser, await service.RefreshAsync(settings));
        check("A refused sign-in is renewed once and saved at once; one that can no longer be renewed says it has expired without asking for the quota", renewed && tokens.Count == 0 && ended.SignInExpired);

        // The service takes the old sign-in back as soon as it gives a new one, so a new one that cannot be saved must not be lost.
        string Kept() => AccountSession.Read(desktop.Sessions[(ProviderId.Qoder, browser.LoginKey)])!.Token; void Runs() => desktop.Sessions[(ProviderId.Qoder, browser.LoginKey)] = (kept! with { Token = "old", ExpiresAt = now.AddSeconds(30) }).Write();
        refresh = "ok"; renewals = 0; Runs(); desktop.Full = true; await service.RefreshAsync(settings); bool unsaved = Kept() == "old"; desktop.Full = false; await service.RefreshAsync(settings);
        check("A renewed sign-in that could not be saved is used, and saved at the next read", unsaved && renewals == 1 && Kept() == "second" && tokens.All(token => token == "second"));

        // An account of the maker's program: asked in the background, not again within the gap unless told to, its last reading kept once signed out.
        var own = new AppEntry { QuotaSource = ProviderId.Codex, UsageSource = ProviderId.Codex, LoginFrom = LocalLogin.Own, LoginRevision = Guid.NewGuid() }; settings = new DeckSettings { Apps = [own, new() { QuotaSource = ProviderId.Codex, UsageSource = ProviderId.Codex }] };
        desktop.Report = new(ProgramStatus.Ok, """{"rateLimits":{"primary":{"usedPercent":40,"windowDurationMins":300,"resetsAt":4102444800}}}""", "plus");
        var read = await service.RefreshAsync(settings); var shown = DashboardUsage.Quota(own, read); now = now.AddMinutes(1); await service.RefreshAsync(settings);
        check("A program account is read apart from the application's own, once within the gap",
            desktop.Asked == 1 && shown is { LiveQuota: true, Plan: "plus" } && shown.Metrics.Single().UsedPercent == 40 && DashboardUsage.Quota(settings.Apps[1], read) is { LiveQuota: false, Metrics.Count: 0 });
        desktop.Report = new(ProgramStatus.SignedOut); service.ReadAccountsNow();
        var gone = DashboardUsage.Quota(own, await service.RefreshAsync(settings));
        check("Signed out, a program account keeps its last reading and asks to sign in again", desktop.Asked == 2 && gone.SignInExpired && gone.Metrics.Single().UsedPercent == 40);

        // Asked for by hand, a result that comes after the round is shown whether or not the panel syncs by itself.
        using var slow = new UsageService(desktop, locations, client, clock: () => now) { ProgramWait = TimeSpan.Zero }; var shows = new List<bool>(); var said = new SemaphoreSlim(0);
        slow.BackgroundReadFinished += show => { shows.Add(show); said.Release(); };
        async Task Late(bool byHand)
        {
            var gate = new TaskCompletionSource(); desktop.Gate = gate.Task; now = now.AddMinutes(6); if (byHand) slow.ReadAccountsNow();
            await slow.RefreshAsync(settings); gate.SetResult(); await said.WaitAsync(TimeSpan.FromSeconds(10));
        }
        desktop.Report = new(ProgramStatus.Ok, """{"rateLimits":{"primary":{"usedPercent":40,"windowDurationMins":300,"resetsAt":4102444800}}}""", "plus", "one"); await Late(false); await Late(false); await Late(true);
        desktop.Report = new(ProgramStatus.Failed, Mark: "two"); await Late(false); desktop.Gate = Task.CompletedTask;
        var other = DashboardUsage.Quota(own, await slow.RefreshAsync(settings, backgroundCompletion: true));
        check("A late result asks to be shown when it is the first or was asked for by hand, and a folder signed in to another account loses the reading of the one before",
            shows.SequenceEqual([true, false, true, false]) && other.Metrics.Count == 0 && other.StatusLabel.Length > 0);

        // The next run, whose first sync is by hand, has the last one's reading of a folder that is signed in to another account by now.
        var folder = new AppEntry { QuotaSource = ProviderId.Codex, UsageSource = ProviderId.Claude, LoginFrom = LocalLogin.Folder + places }; var chosen = new DeckSettings { Apps = [folder] };
        async Task<(ProviderSnapshot Meanwhile, bool Shows, ProviderSnapshot Then)> Next(ProgramReport report)
        {
            using var next = new UsageService(desktop, locations, client, clock: () => now) { ProgramWait = TimeSpan.Zero }; var asks = new TaskCompletionSource<bool>(); next.BackgroundReadFinished += show => asks.TrySetResult(show);
            next.RestoreLastReadings([new(ProviderId.Codex) { LoginKey = folder.LoginKey, Metrics = [new(MetricKind.Percent, "week") { Percent = 20 }], QuotaTime = now.AddHours(-1) }]);
            var gate = new TaskCompletionSource(); desktop.Gate = gate.Task; desktop.Report = report; next.ReadAccountsNow(); var meanwhile = DashboardUsage.Quota(folder, await next.RefreshAsync(chosen)); gate.SetResult();
            bool show = await asks.Task.WaitAsync(TimeSpan.FromSeconds(10)); return (meanwhile, show, DashboardUsage.Quota(folder, await next.RefreshAsync(chosen, backgroundCompletion: true)));
        }
        var ended1 = await Next(new(ProgramStatus.SignedOut)); var moved1 = await Next(new(ProgramStatus.Failed, Mark: "two"));
        check("The previous run's reading is marked as old while the first one is under way, a sync by hand shows how that ended, and it does not stand for another account",
            ended1 is { Meanwhile: { IsStale: true, Metrics.Count: 1 }, Shows: true, Then: { SignInExpired: true, Metrics.Count: 1 } } && moved1 is { Meanwhile.Metrics.Count: 1, Shows: true, Then.Metrics.Count: 0 });

        // Two accounts, the second waiting for the first: the gap runs from when it was started itself.
        var queue = new DeckSettings { Apps = [own, folder] }; own.UsageSource = ProviderId.Claude; using var inTurn = new UsageService(desktop, locations, client, clock: () => now) { ProgramWait = TimeSpan.Zero };
        var free = new TaskCompletionSource(); desktop.Gate = free.Task; desktop.Asked = 0; await inTurn.RefreshAsync(queue); await Until(() => desktop.Asked == 1); now = now.AddSeconds(40); free.SetResult(); await Until(() => desktop.Asked == 2);
        async Task Until(Func<bool> met) { for (int i = 0; i < 500 && !met(); i++) await Task.Delay(10); }
        await Task.Delay(50); now = now.AddMinutes(4).AddSeconds(30); await inTurn.RefreshAsync(queue); await Task.Delay(50); int early = desktop.Asked; now = now.AddSeconds(31); await inTurn.RefreshAsync(queue); await Until(() => desktop.Asked == 4);
        check("An account that waited its turn is not asked again within the gap", early == 3 && desktop.Asked == 4);

        // The Codex CLI moves to another account whose quota cannot be read.
        Directory.CreateDirectory(locations.CodexHome); var cli = new AppEntry { QuotaSource = ProviderId.Codex, UsageSource = ProviderId.Codex, LoginFrom = LocalLogin.Cli }; settings = new DeckSettings { Apps = [cli] };
        async Task<ProviderSnapshot> As(string token, string account)
        {
            File.WriteAllText(Path.Combine(locations.CodexHome, "auth.json"), JsonSerializer.Serialize(new { tokens = new { access_token = token, account_id = account, id_token = Jwt(new Dictionary<string, object> { ["email"] = account + "@example.com" }) } }));
            return DashboardUsage.Quota(cli, await service.RefreshAsync(settings));
        }
        var good = await As("codex", "one"); var same = await As("broken", "one"); var moved = await As("broken", "two");
        check("The last reading of a sign-in on this PC stands for its account only", good.Metrics.Count == 1 && same is { IsStale: true, Metrics.Count: 1 } && moved.Metrics.Count == 0);

        // Grok Build's token records come from the account the desktop app is signed in to.
        var grok = new AppEntry { QuotaSource = ProviderId.GrokBuild, UsageSource = ProviderId.GrokBuild, LoginFrom = LocalLogin.Own, LoginRevision = Guid.NewGuid() }; settings = new DeckSettings { Apps = [grok] };
        await service.RefreshAsync(settings); int asked = desktop.GrokBuildAsked; grok.UsageSource = ProviderId.Claude; await service.RefreshAsync(settings);
        check("Grok Build's own sign-in is read for its token records though only another account shows its quota", asked == 1 && desktop.GrokBuildAsked == 1);
    }

    private sealed class Desktop : IDesktopSources
    {
        public readonly Dictionary<(ProviderId, Guid), string> Sessions = []; public ProgramReport Report = new(ProgramStatus.Failed); public int Asked, GrokBuildAsked; public Task Gate = Task.CompletedTask; public bool Full;
        public string? ReadGrokBuildToken(string database) { GrokBuildAsked++; return null; }
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
        public async Task<ProgramReport> ReadProgramAccountAsync(AppEntry account, CancellationToken cancellation) { Asked++; await Gate; return Report; }
        public string? ReadAccountSession(ProviderId source, Guid login) => Sessions.GetValueOrDefault((source, login));
        public void SaveAccountSession(ProviderId source, Guid login, string session) => Sessions[(source, login)] = session;
        public void RenewAccountSession(ProviderId source, Guid login, string session) { if (Full) throw new IOException(); if (Sessions.ContainsKey((source, login))) Sessions[(source, login)] = session; }
    }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) => Task.FromResult(answer(request));
    }
}
