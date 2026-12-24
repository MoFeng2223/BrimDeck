using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;

internal static class MagpieUsageTests
{
    private const string Hello = """{"name":"magpie","version":"1.8.2"}""";
    private const string SampleQuotas = """
        {"object":"list","data":[
          {"provider":"codex","name":"alice@example.com","kind":"subscription","plan":"Plus","user":"alice","pin":"codex/alice",
           "windows":[{"name":"5 小时","used":25,"remaining":75,"resetsAt":"2026-01-01T05:00:00Z","amount":25,"limit":100,"unit":"requests"},
                      {"name":"每日","used":40,"remaining":60}],
           "until":"2026-02-01T00:00:00Z","renew":"off"},
          {"provider":"claude","name":"work","kind":"plan","plan":"Max","pin":"claude/work",
           "windows":[{"name":"每周","used":10,"remaining":90}]}
        ]}
        """;

    public static async Task Run(Action<string, bool> check)
    {
        var now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

        // The official hello shape, gateway default/edit rules, optional auth and both API paths.
        var apiHandler = new Handler(req =>
            req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello)
            : req.RequestUri.AbsolutePath.EndsWith("/v1/magpie/quotas") ? Reply(SampleQuotas) : Reply("{}", HttpStatusCode.NotFound));
        using var apiHttp = new HttpClient(apiHandler);
        var report = await MagpieUsage.ReadAsync(apiHttp, "", "  s3cr3t  ", now, default);
        var firstCalls = apiHandler.Calls.ToList();
        check("Magpie 默认网关先验证 hello，再读取 quotas，并发送两种可选认证头",
            report.Version == "1.8.2" && report.Accounts.Count == 2 && report.Accounts[0].Provider == "codex"
            && report.Accounts[0].Metrics.Count == 2 && report.Accounts[0].Metrics[0].Percent == 25
            && report.Accounts[0].Metrics[0].ResetAt == DateTimeOffset.Parse("2026-01-01T05:00:00Z")
            && report.Accounts[1].Title == "claude · work" && report.Accounts[1].Metrics.Single().Percent == 10
            && MagpieUsage.Gateway("") == "http://127.0.0.1:3425" && MagpieUsage.Gateway("http://localhost:5555/v1/") == "http://localhost:5555"
            && firstCalls.Select(c => c.Uri.PathAndQuery).SequenceEqual(["/api/hello", "/v1/magpie/quotas"])
            && firstCalls.All(c => c.Uri.Host == "127.0.0.1" && c.Uri.Port == 3425 && c.Method == "GET" && c.Accept.Contains("application/json"))
            && firstCalls.All(c => c.Authorization == "Bearer s3cr3t" && c.XApiKey == "s3cr3t"));

        apiHandler.Calls.Clear();
        var unauth = await MagpieUsage.ReadAsync(apiHttp, "http://127.0.0.1:5555/base/v1/", "", now, default);
        check("Magpie 支持无密钥的本地实例与自定义主机端口，且不会自动发送认证头",
            unauth.Accounts.Count == 2 && apiHandler.Calls.Count == 2
            && apiHandler.Calls.All(c => c.Uri.Host == "127.0.0.1" && c.Uri.Port == 5555 && c.Uri.AbsolutePath.StartsWith("/base/"))
            && apiHandler.Calls.All(c => c.Authorization is null && c.XApiKey is null));

        string? helloError = null;
        using (var wrong = new HttpClient(new Handler(_ => Reply("""{"name":"nginx","version":"1"}"""))))
        {
            try { await MagpieUsage.HelloAsync(wrong, "", "", default); }
            catch (MagpieException ex) { helloError = ex.Label; }
        }
        string? noVersion = null;
        using (var missing = new HttpClient(new Handler(_ => Reply("""{"name":"magpie"}"""))))
        {
            try { await MagpieUsage.HelloAsync(missing, "", "", default); }
            catch (MagpieException ex) { noVersion = ex.Label; }
        }
        check("hello 只接受 name=magpie 且带版本号的应答，普通 HTTP 服务不会被误判为 Magpie",
            helloError == "不是 Magpie" && noVersion == "版本未知");

        // The running gateway wraps its account array in an object list; unlimited windows carry used 0/remaining 100 placeholders.
        var official = MagpieUsage.Parse(Json("""
            {"object":"list","data":[
              {"provider":"copilot","name":"Copilot","kind":"subscription","plan":"Pro","user":"Work","pin":"copilot",
               "windows":[{"name":"Premium requests","used":0.4666666666666667,"remaining":99.53333333333333,"resetsAt":"2027-01-01T00:00:00Z","display":"7 / 1500"},
                          {"name":"Chat requests","unlimited":true,"used":0,"remaining":100,"display":"Unlimited","aside":true},
                          {"name":"Completions","unlimited":true,"used":0,"remaining":100,"display":"Unlimited","aside":true}]},
              {"provider":"workbuddy","name":"WorkBuddy","pin":"workbuddy","windows":[{"name":"daily","used":25,"remaining":75}]}
            ]}
            """), now);
        var unlimited = official.Accounts[0].Metrics;
        check("Magpie 官方 object:list 的 data 数组解析成功；unlimited:true 窗口不产生 0% 假进度并显示无上限",
            official.Accounts.Count == 2 && unlimited.Count == 3
            && unlimited[0] is { Kind: MetricKind.Percent, Label: "Premium requests", Note: "7 / 1500" } && Math.Abs(unlimited[0].Percent!.Value - 0.4666666666666667) < 1e-9
            && unlimited[1] is { Kind: MetricKind.Text, Unlimited: true, UsedPercent: null } && unlimited[1].Value is "无上限" or "No limit"
            && unlimited[2] is { Kind: MetricKind.Text, Unlimited: true, UsedPercent: null } && unlimited[2].Value is "无上限" or "No limit"
            && official.Accounts[1].Metrics.Single().Percent == 25);

        string? missingData = null, badData = null;
        try { MagpieUsage.Parse(Json("""{"object":"list"}"""), now); }
        catch (MagpieException ex) { missingData = ex.Label; }
        try { MagpieUsage.Parse(Json("""{"object":"list","data":{}}"""), now); }
        catch (MagpieException ex) { badData = ex.Label; }
        var emptyList = MagpieUsage.Parse(Json("""{"object":"list","data":[]}"""), now);
        var bareArray = MagpieUsage.Parse(Json("""[{"provider":"p","name":"bare","pin":"p/bare","windows":[]}]"""), now);
        check("Magpie 区分官方列表包层和无效响应，空 data 是空结果，裸数组仍兼容",
            missingData == "数据不可用" && badData == "数据不可用" && emptyList.Accounts.Count == 0
            && bareArray.Accounts.Single().Provider == "p" && bareArray.Warnings.Count == 0);
        check("Magpie 的读取预算覆盖网关约 12 秒的供应商查询窗口", MagpieUsage.RequestTimeout == TimeSpan.FromSeconds(20));

        // Percentage semantics: used is authoritative (not added to remaining), remaining is only a fallback when used is absent.
        var parsed = MagpieUsage.Parse(Quotas("""
            [{"provider":"p","name":"agent","pin":"p/a","windows":[
              {"name":"5h","used":25,"remaining":75,"resetsAt":"2026-01-01T05:00:00Z","amount":25,"limit":100,"unit":"requests"},
              {"name":"weekly","used":30,"remaining":10},
              {"name":"remaining only","remaining":35},
              {"name":"low","used":-8},
              {"name":"high","used":140},
              {"name":"novelty-window","used":0,"someFutureField":{"x":1}},
              {"name":"unlimited","unlimited":true},
              {"name":"text quota","text":true,"display":"1.2k / 3k"},
              {"name":"wallet","balance":3.5,"unit":"USD","resetsAt":"2026-01-02T03:00:00Z"},
              {"name":"junk"}
            ]}]
            """), now);
        var metrics = parsed.Accounts.Single().Metrics;
        check("Magpie 动态解析未知窗口名，used 为权威并按剩余百分比补足，异常百分比被限制在 0–100",
            metrics.Count == 9 && metrics[0] is { Kind: MetricKind.Count, Label: "5h", Percent: 25, UsedPercent: 25, Used: 25m, Total: 100m, Unit: "requests" }
            && metrics[0].CountText == "25 / 100"
            && metrics[1].Percent == 30 && metrics[2].Percent == 65 && metrics[3].Percent == 0 && metrics[4].Percent == 100
            && metrics[5].Label == "novelty-window" && metrics[5].Percent == 0
            && metrics[6] is { Kind: MetricKind.Text, Unlimited: true, Value: "无上限", UsedPercent: null }
            && metrics[7] is { Kind: MetricKind.Text, Value: "1.2k / 3k", UsedPercent: null }
            && metrics[8] is { Kind: MetricKind.Balance, Amount: 3.5m, Unit: "USD" } && metrics[8].ResetAt == DateTimeOffset.Parse("2026-01-02T03:00:00Z")
            && parsed.Accounts.Single().Warnings.Count >= 1);

        // Credits are a counted grant: amount/limit give the exact figures (units included), not only a percentage.
        var countedReport = MagpieUsage.Parse(Quotas("""
            [{"provider":"workbuddy","name":"WorkBuddy","pin":"workbuddy/c",
              "windows":[{"name":"Credits","used":100,"remaining":0,"resetsAt":"2026-12-31T15:59:59Z","display":"500 / 500","amount":500,"limit":500,"unit":"credits","aside":true},
                         {"name":"Extra credits","used":88.99639703322659,"remaining":11.003602966773414,"display":"2223.13 / 2498","amount":2223.12999789,"limit":2498,"unit":"credits","aside":true},
                         {"name":"Total credits","used":90.83155429919947,"remaining":9.168445700800532,"display":"2723.13 / 2998","amount":2723.12999789,"limit":2998,"unit":"credits","aside":true}]},
             {"provider":"trae-cn","name":"Trae CN","pin":"trae-cn/c",
              "windows":[{"name":"Credits","used":0,"remaining":100,"limit":1600,"unit":"credits","free":true}]}]
            """), now);
        var counted = countedReport.Accounts[0].Metrics;
        var countedZero = countedReport.Accounts[1].Metrics.Single();
        check("Magpie 的 credits 数量窗口使用已有 Count 额度显示实际已用/总量，省略的 amount 等于 0，小数保留两位",
            countedReport.Warnings.Count == 0 && counted.Count == 3
            && counted[0] is { Kind: MetricKind.Count, Label: "Credits", Used: 500m, Total: 500m, Unit: "credits", UsedPercent: 100 } && counted[0].CountText == "500 / 500"
            && counted[1] is { Kind: MetricKind.Count, Label: "Extra credits", Used: 2223.12999789m, Total: 2498m, Unit: "credits" }
            && Math.Abs(counted[1].UsedPercent!.Value - 88.99639703322659) < 1e-9 && counted[1].CountText == "2,223.13 / 2,498"
            && counted[2] is { Kind: MetricKind.Count, Label: "Total credits", Used: 2723.12999789m, Total: 2998m, Unit: "credits" }
            && Math.Abs(counted[2].UsedPercent!.Value - 90.83155429919947) < 1e-9 && counted[2].CountText == "2,723.13 / 2,998"
            && countedZero is { Kind: MetricKind.Count, Label: "Credits", Used: 0m, Total: 1600m, Unit: "credits", UsedPercent: 0 }
            && countedZero.CountText == "0 / 1,600");
        var savedCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            check("Magpie 的 Count 文本在 de-DE 下使用一致的不变区域格式",
                counted[1].CountText == "2,223.13 / 2,498" && counted[2].CountText == "2,723.13 / 2,998"
                && countedZero.CountText == "0 / 1,600");
        }
        finally { CultureInfo.CurrentCulture = savedCulture; }

        var countedBoundary = MagpieUsage.Parse(Quotas("""
            [{"provider":"p","name":"count boundary","pin":"p/cb","windows":[
              {"name":"zero limit","used":25,"remaining":75,"amount":0,"limit":0,"unit":"credits"},
              {"name":"bad limit","used":25,"remaining":75,"amount":25,"limit":"many","unit":"credits"},
              {"name":"missing amount","used":25,"remaining":75,"limit":80,"unit":"credits"},
              {"name":"below zero limit","used":25,"remaining":75,"limit":-1,"unit":"credits"},
              {"name":"capped credits","unlimited":true,"used":0,"remaining":100,"amount":10,"limit":20,"unit":"credits"}]}]
            """), now).Accounts.Single().Metrics;
        check("Magpie 的 Count 只用于有限的正 limit：无效 limit 回退 Percent，缺 amount 按 0，unlimited 优先",
            countedBoundary.Count == 5 && countedBoundary[0] is { Kind: MetricKind.Percent, Used: 0m, Total: 0m }
            && countedBoundary[1] is { Kind: MetricKind.Percent, Used: 25m } && countedBoundary[2] is { Kind: MetricKind.Count, Used: 0m, Total: 80m }
            && countedBoundary[3] is { Kind: MetricKind.Percent, Total: -1m }
            && countedBoundary[2].Total == 80m && countedBoundary[3].Total == -1m
            && countedBoundary[4] is { Kind: MetricKind.Text, Unlimited: true, Value: "无上限", UsedPercent: null });
        var missingAmount = MagpieUsage.Parse(Quotas("""[{"provider":"p","name":"no amount","pin":"p/na","windows":[{"name":"count zero","used":25,"remaining":75,"limit":80,"unit":"credits"}]}]"""), now);
        check("Magpie 的 limit 有值时 amount 缺省等于 0 并正常成为 Count，不报告缺失百分比",
            missingAmount.Accounts.Single().Metrics.Single() is { Kind: MetricKind.Count, Used: 0m, Total: 80m, Unit: "credits", UsedPercent: 0 }
            && missingAmount.Warnings.Count == 0);

        var generous = MagpieUsage.Parse(Quotas("""[{"provider":"p","name":"single","pin":"p/a","windows":[{"name":"","used":"many","remaining":80},{"name":"bad remaining","remaining":"nope","used":"also"},{"name":"bad date","used":20,"resetsAt":"tomorrow"},{"name":"nil","used":null,"remaining":null},{"name":"empty"}]}]"""), now);
        var partialWindows = generous.Accounts.Single().Metrics;
        check("Magpie 缺少或类型错误的字段不会抛异常：可用 remaining 仍可解析，坏时间戳为 null，缺失值只记录警告",
            partialWindows.Count == 2 && partialWindows[0] is { Percent: 20 } && partialWindows[0].Label == "额度 1"
            && partialWindows[1].Percent == 20 && partialWindows[1].ResetAt is null && generous.Accounts.Single().Warnings.Count >= 3);

        // Wallet style: the top-level balance is a display string and must not be guessed into a percentage.
        var wallets = MagpieUsage.Parse(Quotas("""
            [{"provider":"openrouter","name":"key one","kind":"balance","balance":"$12.34 left","pin":"or/1"},
             {"provider":"google","name":"credits","kind":"balance","balance":"6,291 points left","pin":"g/1"},
             {"provider":"x","name":"text only","kind":"balance","balance":"check provider","pin":"x/1"},
             {"provider":"both","name":"both","pin":"b/1","balance":"$9.99 left","windows":[{"name":"daily","used":1},{"name":"promo","balance":2.5,"unit":"USD"}]}]
            """), now).Accounts;
        check("Magpie 余额型额度保留金额、币种和积分单位，不把余额误作百分比，也不由目标外推算使用比例",
            wallets[0].Metrics.Single() is { Kind: MetricKind.Balance, Amount: 12.34m, Currency: "USD", UsedPercent: null } a0 && a0.ValueText.Contains("12.34")
            && wallets[1].Metrics.Single() is { Kind: MetricKind.Balance, Amount: 6291m, Currency: "", Unit: "points", UsedPercent: null }
            && wallets[1].Metrics.Single().Label.Contains("points")
            && wallets[2].Metrics.Single() is { Kind: MetricKind.Text, Value: "check provider", UsedPercent: null }
            && wallets[3].Metrics.Count == 3 && wallets[3].Metrics[1] is { Kind: MetricKind.Balance, Amount: 2.5m, Currency: "USD", Unit: "USD" }
            && wallets[3].Metrics[2] is { Kind: MetricKind.Balance, Amount: 9.99m, Currency: "USD", UsedPercent: null });

        // Reset, expiry and renewal are separate: auto-renew is not shown as an expiry, bad dates are ignored.
        var timing = MagpieUsage.Parse(Quotas("""
            [{"provider":"p","name":"time","pin":"p/t","until":"2026-02-01T08:00:00+08:00","renew":"off",
              "lastServedAt":"2026-01-01T01:02:03Z","readAt":"2026-01-01T01:03:00Z","windows":[
                {"name":"fixed","used":1,"resetsAt":"2026-01-01T12:00:00Z"},{"name":"expired","used":5,"resetsAt":"2020-01-01T00:00:00Z"}]},
             {"provider":"p","name":"auto","pin":"p/a","until":"2026-02-01T00:00:00Z","renew":"auto","windows":[{"name":"w","used":1}]}]
            """), now).Accounts;
        var epoch = MagpieUsage.Parse(Quotas("""[{"provider":"p","name":"epoch","pin":"p/e","windows":[{"name":"w","used":1,"resetsAt":1735689600}]}]"""), now).Accounts.Single().Metrics.Single();
        check("Magpie 的 resetsAt、until、renew、lastServedAt 和时间戳正确分隔，过期窗口仍原样保留，自动续费不冒充到期",
            timing[0].Metrics.Count == 2 && timing[0].Metrics[0].ResetAt == DateTimeOffset.Parse("2026-01-01T12:00:00Z")
            && timing[0].Metrics[1].ResetAt == DateTimeOffset.Parse("2020-01-01T00:00:00Z")
            && timing[0].Metrics.All(m => m.ExpiresAt == DateTimeOffset.Parse("2026-02-01T00:00:00Z"))
            && timing[0].ReadAt == DateTimeOffset.Parse("2026-01-01T01:03:00Z") && timing[0].Details["lastServedAt"]!.StartsWith("2026")
            && timing[1].Metrics.Single().ExpiresAt is null && timing[1].Metrics.Single().Note.Contains("2026")
            && timing[1].Details["renew"] == "auto" && epoch.ResetAt == DateTimeOffset.Parse("2025-01-01T00:00:00Z"));

        // Account identity does not depend on array position or on plan: unique pins and the stable fallback fields map the
        // same account to the same key after a reorder; duplicate pins are told apart by stable secondary fields.
        var pinned = MagpieUsage.Parse(Quotas("""
            [{"provider":"p","kind":"subscription","name":"dup","plan":"Plus","user":"u1","pin":"p/same","windows":[{"name":"w","used":11}]},
             {"provider":"p","kind":"subscription","name":"dup","plan":"Plus","user":"u2","pin":"p/same","windows":[{"name":"w","used":22}]}]
            """), now).Accounts;
        var pinnedAgain = MagpieUsage.Parse(Quotas("""
            [{"provider":"p","kind":"subscription","name":"dup","plan":"Plus","user":"u2","pin":"p/same","windows":[{"name":"w","used":33}]},
             {"provider":"p","kind":"subscription","name":"dup","plan":"Plus","user":"u1","pin":"p/same","windows":[{"name":"w","used":44}]}]
            """), now).Accounts;
        check("Magpie 重复 pin 的账户按稳定的次要字段区分，重排后各自仍对应原来的键并可继承旧读数",
            pinned[0].Key != pinned[1].Key && pinned.All(a => a.Inheritable)
            && pinned[0].Key == pinnedAgain[1].Key && pinned[1].Key == pinnedAgain[0].Key
            && pinned.All(a => a.Title.StartsWith("p · dup")) && pinned[0].Title != pinned[1].Title);

        // Without a pin, changing plan or position must not move an account to a new identity.
        var unpinned = MagpieUsage.Parse(Quotas("""
            [{"provider":"p","kind":"subscription","name":"agent","plan":"Plus","user":"u","windows":[{"name":"w","used":5}]},
             {"provider":"p","kind":"subscription","name":"other","plan":"Plus","user":"u","windows":[{"name":"w","used":6}]}]
            """), now).Accounts;
        var unpinnedReordered = MagpieUsage.Parse(Quotas("""
            [{"provider":"p","kind":"subscription","name":"other","plan":"Pro","user":"u","windows":[{"name":"w","used":7}]},
             {"provider":"p","kind":"subscription","name":"agent","plan":"Pro","user":"u","windows":[{"name":"w","used":8}]}]
            """), now).Accounts;
        check("Magpie 无 pin 的账户按稳定字段识别，套餐变化与数组重排不改变账户键且仍可继承旧读数",
            unpinned.All(a => a.Inheritable) && unpinned[0].Key == unpinnedReordered[1].Key
            && unpinned[1].Key == unpinnedReordered[0].Key && unpinned[0].Key != unpinned[1].Key);

        // Accounts that cannot be told apart never share keys or inherit another account's reading.
        var twins = MagpieUsage.Parse(Quotas("""
            [{"provider":"p","kind":"subscription","name":"dup","plan":"Plus","user":"u","pin":"p/same","windows":[]},
             {"provider":"p","kind":"subscription","name":"dup","plan":"Plus","user":"u","pin":"p/same","windows":[]}]
            """), now).Accounts;
        var twin = MagpieUsage.Parse(Quotas("""[{"provider":"p","kind":"subscription","name":"dup","plan":"Plus","user":"u","pin":"p/same","windows":[]}]"""), now).Accounts.Single();
        var unpinnedTwins = MagpieUsage.Parse(Quotas("""
            [{"provider":"p","kind":"subscription","name":"same","user":"u","windows":[]},
             {"provider":"p","kind":"subscription","name":"same","user":"u","windows":[]}]
            """), now).Accounts;
        var unpinnedOne = MagpieUsage.Parse(Quotas("""[{"provider":"p","kind":"subscription","name":"same","user":"u","plan":"Plus","windows":[]}]"""), now).Accounts.Single();
        check("Magpie 完全无法区分的重复账户使用不同键并禁止继承，单条同 pin 账户的稳定键不受重复项影响",
            twins.Select(a => a.Key).Distinct().Count() == 2 && twins.All(a => !a.Inheritable) && twin.Inheritable
            && twins.All(a => a.Key != twin.Key) && twins[0].Title != twins[1].Title
            && unpinnedTwins.Select(a => a.Key).Distinct().Count() == 2 && unpinnedTwins.All(a => !a.Inheritable)
            && unpinnedOne.Inheritable && unpinnedTwins.All(a => a.Key != unpinnedOne.Key));

        // Provider ids that repeat the product name collapse to one title segment; different names keep both segments.
        var titlesReport = MagpieUsage.Parse(Quotas("""
            [{"provider":"workbuddy","name":"WorkBuddy","pin":"w/1","windows":[]},
             {"provider":"trae-cn","name":"Trae CN","pin":"t/1","windows":[]},
             {"provider":"opencode-zen-free","name":"OpenCode Zen Free","pin":"o/1","windows":[]},
             {"provider":"westlake","name":"Westlake","kind":"balance","pin":"wl/1"},
             {"provider":"codex","name":"alice@example.com","pin":"c/1","windows":[]},
             {"provider":"workbuddy","name":"","user":"someone","pin":"w/2","windows":[]},
             {"provider":"---","name":"···","pin":"x/1","windows":[]},
             {"provider":"p","name":"same","pin":"p/1","windows":[]},
             {"provider":"p","name":"same","pin":"p/2","windows":[]}]
            """), now).Accounts;
        check("Magpie 的账户标题在 Provider 与账户名规范等价时只显示一段，不同名时保留两段，同名仍追加序号",
            titlesReport.Count == 9
            && titlesReport[0].Title == "WorkBuddy" && titlesReport[1].Title == "Trae CN"
            && titlesReport[2].Title == "OpenCode Zen Free" && titlesReport[3].Title == "Westlake"
            && titlesReport[4].Title == "codex · alice@example.com" && titlesReport[5].Title == "workbuddy · someone"
            && titlesReport[6].Title == "--- · ···"
            && titlesReport[7].Title == "p · same" && titlesReport[8].Title == "p · same 2"
            && titlesReport[0].Details["provider"] == "workbuddy");

        // The root is one ProviderSnapshot with one existing dashboard column per account.
        var snapshot = MagpieUsage.ToSnapshot(new AppEntry { QuotaSource = ProviderId.Magpie }, report, null, now);
        var settings = new DeckSettings { Apps = [new AppEntry { QuotaSource = ProviderId.Magpie, Site = ProviderCatalog.MagpieDefaultGateway }] };
        settings.Normalize();
        settings.Apps[0].Site = ProviderCatalog.MagpieDefaultGateway;
        settings.Apps[0].QuotaSource = ProviderId.Magpie;
        var rootForColumns = MagpieUsage.ToSnapshot(settings.Apps[0], report, null, now);
        var columns = DashboardUsage.Columns(settings, [rootForColumns]);
        check("Magpie 根快照聚合指标，同时为每个账户提供现有 DashboardUsage 可直接使用的独立列",
            snapshot.AccountQuotas.Count == 2 && snapshot.Metrics.Count == 3 && snapshot.LiveQuota && !snapshot.IsStale
            && snapshot.Metrics.All(m => m.Label.Contains(" · ")) && snapshot.Metrics.Select(m => m.Id).Distinct().Count() == 3
            && snapshot.AccountQuotas[0].AccountTitle == "codex · alice@example.com" && snapshot.AccountQuotas[0].Metrics[0].Label == "5 小时"
            && snapshot.AccountQuotas[0].Plan == "Plus" && snapshot.AccountQuotas[1].Plan == "Max"
            && columns.Count == 2 && columns[0].Quota.AccountTitle == "codex · alice@example.com" && columns[0].Entry.DisplayName.Contains("alice@example.com")
            && columns[1].Entry.DisplayName.Contains("claude · work") && columns[0].Quota.LiveQuota && columns[1].Quota.LiveQuota);

        // Magpie account columns drop the redundant "Magpie" suffix, while a custom row name still identifies its gateway.
        var shortReport = MagpieUsage.Parse(Quotas("""
            [{"provider":"workbuddy","name":"WorkBuddy","pin":"workbuddy/s","windows":[{"name":"Credits","used":100,"remaining":0,"amount":500,"limit":500,"unit":"credits"}]},
             {"provider":"codex","name":"alice@example.com","pin":"codex/s","windows":[{"name":"weekly","used":10,"remaining":90}]}]
            """), now);
        var plainSettings = new DeckSettings { Apps = [new AppEntry { QuotaSource = ProviderId.Magpie, Site = ProviderCatalog.MagpieDefaultGateway }] };
        plainSettings.Normalize();
        plainSettings.Apps[0].QuotaSource = ProviderId.Magpie; plainSettings.Apps[0].Site = ProviderCatalog.MagpieDefaultGateway;
        var plainRoot = MagpieUsage.ToSnapshot(plainSettings.Apps[0], shortReport, null, now);
        var plainColumns = DashboardUsage.Columns(plainSettings, [plainRoot]);
        var namedEntry = plainSettings.Apps[0].Copy(); namedEntry.InstanceId = Guid.NewGuid(); namedEntry.DisplayName = "家里网关";
        var namedSettings = new DeckSettings { Apps = [namedEntry] }; namedSettings.Normalize();
        namedSettings.Apps[0].QuotaSource = ProviderId.Magpie; namedSettings.Apps[0].Site = ProviderCatalog.MagpieDefaultGateway;
        var namedColumns = DashboardUsage.Columns(namedSettings, [MagpieUsage.ToSnapshot(namedSettings.Apps[0], shortReport, null, now)]);
        var workBuddySettings = new DeckSettings { Apps = [new AppEntry { QuotaSource = ProviderId.WorkBuddy }] }; workBuddySettings.Normalize();
        var workBuddyRoot = new ProviderSnapshot(ProviderId.WorkBuddy) { Configurations = [workBuddySettings.Apps[0].ConfigurationKey], LiveQuota = true };
        workBuddyRoot.AccountQuotas.Add(new ProviderSnapshot(ProviderId.WorkBuddy) { AccountKey = "a", AccountTitle = "个人版", LiveQuota = true, Metrics = [new(MetricKind.Percent, "Credits") { Percent = 5 }] });
        var workBuddyColumns = DashboardUsage.Columns(workBuddySettings, [workBuddyRoot]);
        check("Magpie 多账户列默认不再追加 Magpie，自定义行名仍追加，根指标同步缩短；其他来源仍保留账户与来源两段",
            plainColumns.Count == 2
            && plainColumns[0].Entry.DisplayName == "WorkBuddy" && plainColumns[1].Entry.DisplayName == "codex · alice@example.com"
            && plainRoot.Metrics.Select(m => m.Label).SequenceEqual(["WorkBuddy · Credits", "codex · alice@example.com · weekly"])
            && namedColumns.Count == 2 && namedColumns[0].Entry.DisplayName == "WorkBuddy · 家里网关" && namedColumns[1].Entry.DisplayName == "codex · alice@example.com · 家里网关"
            && workBuddyColumns.Count == 1 && workBuddyColumns[0].Entry.DisplayName == "个人版 · WorkBuddy");

        // Account-error isolation and fallback values through the real ConfiguredProviders path.
        var state = 0;
        var phaseHandler = new Handler(req => req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello)
            : state switch
            {
                0 => Reply("""[{"provider":"codex","name":"alice","pin":"codex/a","windows":[{"name":"5h","used":20,"remaining":80}]},{"provider":"claude","name":"bob","pin":"claude/b","windows":[{"name":"weekly","used":40,"remaining":60}]}]"""),
                1 => Reply("""[{"provider":"codex","name":"alice","pin":"codex/a","windows":[{"name":"5h","used":30,"remaining":70}]},{"provider":"claude","name":"bob","pin":"claude/b","windows":[],"error":"token expired"}]"""),
                2 => Reply("""{"error":"boom"}""", HttpStatusCode.InternalServerError),
                _ => Reply("[]")
            });
        using var phaseHttp = new HttpClient(phaseHandler);
        using var phaseProviders = new ConfiguredProviders(null, phaseHttp, () => now);
        var phaseEntry = new AppEntry { QuotaSource = ProviderId.Magpie };
        var first = (await phaseProviders.TestAsync(phaseEntry)).Snapshot;
        state = 1; var partialAccount = (await phaseProviders.TestAsync(phaseEntry)).Snapshot;
        state = 2; var allFailed = (await phaseProviders.TestAsync(phaseEntry)).Snapshot;
        state = 3; var emptyAgain = (await phaseProviders.TestAsync(phaseEntry)).Snapshot;
        check("单个账户失败只回退该账户的旧值，整体失败沿用上次快照并标记过期，成功返回空数组不会保留旧数据",
            first.LiveQuota && first.AccountQuotas.Count == 2
            && partialAccount.LiveQuota && partialAccount.IsStale && partialAccount.AccountQuotas[0].Metrics[0].Percent == 30
            && partialAccount.AccountQuotas[1] is { LiveQuota: false, IsStale: true } && partialAccount.AccountQuotas[1].Metrics[0].Percent == 40
            && partialAccount.Status.Contains("读取失败") && partialAccount.AccountQuotas[1].Status.Contains("token expired")
            && !allFailed.LiveQuota && allFailed.IsStale && allFailed.AccountQuotas.Count == 2 && allFailed.Metrics.Count == 2
            && allFailed.AccountQuotas[0].Metrics[0].Percent == 30 && allFailed.AccountQuotas[1].Metrics[0].Percent == 40
            && allFailed.AccountQuotas.All(c => !c.LiveQuota && c.IsStale && c.StatusLabel == "读取失败" && c.Status.Contains("显示"))
            && emptyAgain.AccountQuotas.Count == 0 && emptyAgain.Metrics.Count == 0 && !emptyAgain.IsStale && !emptyAgain.LiveQuota);

        var errorWithData = MagpieUsage.Parse(Quotas("""[{"provider":"p","name":"stale","pin":"p/stale","error":"upstream timeout","windows":[{"name":"w","used":10}]}]"""), now);
        var errorWithDataSnapshot = MagpieUsage.ToSnapshot(new AppEntry { QuotaSource = ProviderId.Magpie }, errorWithData, null, now);
        var errorColumn = errorWithDataSnapshot.AccountQuotas.Single();
        check("账户返回 error 但同时带有旧指标时标记为过期失败，不把状态标签误报为已连接",
            errorColumn is { LiveQuota: false, IsStale: true, StatusLabel: "读取失败" }
            && errorColumn.Status.Contains("upstream timeout") && errorColumn.Status.Contains("读取失败")
            && !errorWithDataSnapshot.LiveQuota && errorWithDataSnapshot.StatusLabel == "读取失败");

        // An error that still carries values falls back to a trusted older reading; otherwise it is shown once as stale and
        // never becomes the last good snapshot.
        var fallbackState = 0;
        var fallbackHandler = new Handler(req => req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello) : fallbackState switch
        {
            0 => Reply("""[{"provider":"p","name":"agent","pin":"p/f","windows":[{"name":"w","used":20,"remaining":80}]}]"""),
            _ => Reply("""[{"provider":"p","name":"agent","pin":"p/f","error":"upstream timeout","windows":[{"name":"w","used":70,"remaining":30}]}]""")
        });
        using var fallbackHttp = new HttpClient(fallbackHandler);
        using var fallbackProviders = new ConfiguredProviders(null, fallbackHttp, () => now);
        var fallbackEntry = new AppEntry { QuotaSource = ProviderId.Magpie };
        var fallbackFirst = (await fallbackProviders.TestAsync(fallbackEntry)).Snapshot;
        fallbackState = 1; var fallbackSecond = (await fallbackProviders.TestAsync(fallbackEntry)).Snapshot;
        check("Magpie 账户带 error 返回指标时优先保留上次可信读数，不把失败响应里的新数值覆盖旧数据",
            fallbackFirst.LiveQuota && fallbackFirst.AccountQuotas.Single().Metrics.Single().Percent == 20
            && fallbackSecond.AccountQuotas.Single() is { LiveQuota: false, IsStale: true, Unverified: false } fallbackColumn
            && fallbackColumn.Metrics.Single().Percent == 20 && fallbackColumn.Status.Contains("upstream timeout")
            && fallbackColumn.Status.Contains("显示") && fallbackSecond.StatusLabel == "读取失败");

        var unverifiedState = 0;
        var unverifiedHandler = new Handler(req => req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello) : unverifiedState switch
        {
            0 => Reply("""[{"provider":"p","name":"agent","pin":"p/u","error":"upstream timeout","windows":[{"name":"w","used":70,"remaining":30}]}]"""),
            _ => Reply("""{"error":"boom"}""", HttpStatusCode.InternalServerError)
        });
        using var unverifiedHttp = new HttpClient(unverifiedHandler);
        using var unverifiedProviders = new ConfiguredProviders(null, unverifiedHttp, () => now);
        var unverifiedEntry = new AppEntry { QuotaSource = ProviderId.Magpie };
        var unverifiedShown = (await unverifiedProviders.TestAsync(unverifiedEntry)).Snapshot;
        unverifiedState = 1; var unverifiedNext = (await unverifiedProviders.TestAsync(unverifiedEntry)).Snapshot;
        check("Magpie 没有旧读数时带 error 的指标只显示一次且不可信，后续整体失败不会回退到这份未验证数据",
            unverifiedShown.AccountQuotas.Single() is { LiveQuota: false, IsStale: true, Unverified: true, StatusLabel: "读取失败" } unverifiedColumn
            && unverifiedColumn.Metrics.Single().Percent == 70 && !unverifiedShown.LiveQuota
            && unverifiedNext.AccountQuotas.Count == 0 && unverifiedNext.Metrics.Count == 0 && unverifiedNext.StatusLabel == "读取失败");

        // Accounts that cannot be told apart never inherit old readings from each other.
        var ambiguousState = 0;
        var ambiguousHandler = new Handler(req => req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello) : ambiguousState == 0
            ? Reply("""[{"provider":"p","name":"dup","pin":"p/same","windows":[{"name":"w","used":11}]},{"provider":"p","name":"dup","pin":"p/same","windows":[{"name":"w","used":22}]}]""")
            : Reply("""[{"provider":"p","name":"dup","pin":"p/same","error":"upstream timeout","windows":[]},{"provider":"p","name":"dup","pin":"p/same","error":"upstream timeout","windows":[]}]"""));
        using var ambiguousHttp = new HttpClient(ambiguousHandler);
        using var ambiguousProviders = new ConfiguredProviders(null, ambiguousHttp, () => now);
        var ambiguousEntry = new AppEntry { QuotaSource = ProviderId.Magpie };
        var ambiguousFirst = (await ambiguousProviders.TestAsync(ambiguousEntry)).Snapshot;
        ambiguousState = 1; var ambiguousSecond = (await ambiguousProviders.TestAsync(ambiguousEntry)).Snapshot;
        check("Magpie 无法区分的重复账户即使旧读数存在，失败时也不会互相继承或串用旧值",
            ambiguousFirst.LiveQuota && ambiguousFirst.AccountQuotas.Count == 2 && ambiguousFirst.AccountQuotas.All(c => c.Metrics.Single().Percent is 11 or 22)
            && ambiguousSecond.AccountQuotas.Count == 2 && ambiguousSecond.AccountQuotas.All(c => c.Metrics.Count == 0 && c.StatusLabel == "读取失败" && !c.LiveQuota && !c.IsStale)
            && !ambiguousSecond.LiveQuota);

        // A non-empty list with no recognizable object is a malformed answer, not an empty gateway; cancellation and many
        // duplicate entries are handled inside Parse.
        string? malformedLabel = null;
        try { MagpieUsage.Parse(Json("""{"object":"list","data":[1,2]}"""), now); }
        catch (MagpieException ex) { malformedLabel = ex.Label; }
        var mixed = MagpieUsage.Parse(Quotas("""[1,"x",{"provider":"p","name":"ok","pin":"p/ok","windows":[{"name":"w","used":5}]},null]"""), now);
        using var cancelSource = new CancellationTokenSource(); cancelSource.Cancel();
        bool canceled = false;
        try { MagpieUsage.Parse(Quotas("""[{"provider":"p","name":"c","pin":"p/c","windows":[{"name":"w","used":1}]}]"""), now, null, cancelSource.Token); }
        catch (OperationCanceledException) { canceled = true; }
        var many = string.Join(",", Enumerable.Range(0, 300).Select(_ => """{"provider":"p","name":"dup","pin":"p/same","windows":[]}"""));
        var manyAccounts = MagpieUsage.Parse(Quotas("[" + many + "]"), now).Accounts;
        check("Magpie 把无法识别的非空列表当作数据不可用，混合列表保留有效账户并记录警告，Parse 响应取消且大量重复账户生成唯一键",
            malformedLabel == "数据不可用" && mixed.Accounts.Count == 1 && mixed.Warnings.Count == 3 && mixed.Accounts[0].Metrics.Single().Percent == 5
            && canceled && manyAccounts.Count == 300 && manyAccounts.Select(a => a.Key).Distinct().Count() == 300 && manyAccounts.All(a => !a.Inheritable));

        var malformedState = 0;
        var malformedHandler = new Handler(req => req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello) : malformedState == 0
            ? Reply("""[{"provider":"p","name":"keep","pin":"p/k","windows":[{"name":"w","used":15,"remaining":85}]}]""")
            : Reply("""{"object":"list","data":[1,2]}"""));
        using var malformedHttp = new HttpClient(malformedHandler);
        using var malformedProviders = new ConfiguredProviders(null, malformedHttp, () => now);
        var malformedEntry = new AppEntry { QuotaSource = ProviderId.Magpie };
        var keptFirst = (await malformedProviders.TestAsync(malformedEntry)).Snapshot;
        malformedState = 1; var keptAfterMalformed = (await malformedProviders.TestAsync(malformedEntry)).Snapshot;
        check("Magpie 返回全是非对象的畸形账户列表时按读取失败处理并保留上次有效快照，不显示成没有额度",
            keptFirst.LiveQuota && keptAfterMalformed.StatusLabel == "数据不可用" && keptAfterMalformed.IsStale && !keptAfterMalformed.LiveQuota
            && keptAfterMalformed.AccountQuotas.Single().Metrics.Single().Percent == 15
            && keptAfterMalformed.AccountQuotas.Single() is { LiveQuota: false, IsStale: true } && keptAfterMalformed.Status.Contains("显示"));

        // Grouping and the default/custom gateway through refresh: one hello+quotas pair for identical rows, no secret required.
        var refreshHandler = new Handler(req => req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello) : Reply(SampleQuotas));
        using var refreshHttp = new HttpClient(refreshHandler);
        using var refreshProviders = new ConfiguredProviders(null, refreshHttp, () => now);
        var row = new AppEntry { QuotaSource = ProviderId.Magpie }; var same = row.Copy(); same.InstanceId = Guid.NewGuid();
        var refreshed = await refreshProviders.RefreshAsync([row, same], default);
        check("Magpie 走现有 ConfiguredProviders 分组与共享 HTTP 客户端：相同配置两行只请求一次 hello+quotas",
            refreshed.Count == 1 && refreshed[0].Configurations.Contains(row.ConfigurationKey) && refreshHandler.Calls.Count == 2
            && refreshHandler.Calls.Select(c => c.Uri.AbsolutePath).SequenceEqual(["/api/hello", "/v1/magpie/quotas"])
            && refreshed[0].AccountQuotas.Count == 2);

        // Credentials and gateway validation: the key goes only in headers, never in the result; remote HTTP needs opt-in.
        var secret = "test-magpie-key";
        var sec = new MemorySecrets(); var keyed = new AppEntry { QuotaSource = ProviderId.Magpie, Site = "http://example.test:3425", SecretRevision = Guid.NewGuid(), SecretSite = "http://example.test:3425/v1/" }; sec.Write(keyed.InstanceId, secret);
        var seen = new List<Seen>();
        var authHandler = new Handler(req => { seen.Add(new Seen(req.Method.Method, req.RequestUri!, req.Headers.Authorization?.ToString(),
            req.Headers.TryGetValues("x-api-key", out var x) ? x.Single() : null, req.Headers.Accept.ToString())); return req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello) : Reply(SampleQuotas); });
        using var authHttp = new HttpClient(authHandler);
        using var authProviders = new ConfiguredProviders(sec, authHttp, () => now);
        var blocked = (await authProviders.TestAsync(keyed)).Snapshot;
        bool blockedWithoutRequest = authHandler.Calls.Count == 0 && blocked.StatusLabel == "需要 HTTPS";
        keyed.AllowHttp = true;
        var allowed = (await authProviders.TestAsync(keyed)).Snapshot;
        check("远程 Magpie HTTP 默认被拒绝，显式 Allow HTTP 后才请求；密钥只进请求头且不进入快照状态",
            blockedWithoutRequest && allowed.LiveQuota && authHandler.Calls.Count == 2
            && authHandler.Calls.All(c => c.Authorization == "Bearer " + secret && c.XApiKey == secret)
            && !allowed.Status.Contains(secret) && !allowed.StatusLabel.Contains(secret) && allowed.Details.Values.All(v => !v.Contains(secret)));

        // A saved key belongs to the gateway address it was entered for; a key of a moved row is not read and no request is sent.
        var movedSecrets = new MemorySecrets();
        var moved = new AppEntry { QuotaSource = ProviderId.Magpie, Site = "http://127.0.0.1:4000", SecretRevision = Guid.NewGuid(), SecretSite = "http://127.0.0.1:3425" };
        movedSecrets.Write(moved.InstanceId, "old-gateway-key");
        int movedCalls = 0;
        var movedHandler = new Handler(_ => { movedCalls++; return Reply(Hello); });
        using var movedHttp = new HttpClient(movedHandler);
        using var movedProviders = new ConfiguredProviders(movedSecrets, movedHttp, () => now);
        var movedSnapshot = (await movedProviders.TestAsync(moved)).Snapshot;
        check("Magpie 网关地址变更后旧密钥不会发往新地址，也不读取旧密钥，并提示重新填写",
            movedCalls == 0 && movedSnapshot.StatusLabel == "网关密钥需重新填写" && !movedSnapshot.LiveQuota
            && !movedSnapshot.Status.Contains("old-gateway-key") && movedSnapshot.Details.Values.All(v => !v.Contains("old-gateway-key")));

        // Gateway text is redacted before it reaches any snapshot field, in raw and URL-escaped forms.
        var echoKey = "echo key/ABC+123";
        var echoHandler = new Handler(req => req.RequestUri!.AbsolutePath.EndsWith("/api/hello")
            ? Reply("{\"name\":\"magpie\",\"version\":\"1.8.2-" + Uri.EscapeDataString(echoKey) + "\"}")
            : Reply("{\"object\":\"list\",\"data\":[{\"provider\":\"p\",\"name\":\"acct\",\"pin\":\"p/1\",\"error\":\"upstream failed for " + echoKey + "\",\"balance\":\"$12.34 " + echoKey + " left\",\"windows\":[{\"name\":\"w " + echoKey + "\",\"used\":10,\"remaining\":90,\"display\":\"" + echoKey + "\",\"unit\":\"" + echoKey + "\"}]}]}"));
        using var echoHttp = new HttpClient(echoHandler);
        var echoReport = await MagpieUsage.ReadAsync(echoHttp, "http://127.0.0.1:3425", echoKey, now, default);
        var echoSnapshot = MagpieUsage.ToSnapshot(new AppEntry { QuotaSource = ProviderId.Magpie }, echoReport, null, now);
        IEnumerable<string> SnapshotText(ProviderSnapshot s) => new[] { s.Status, s.StatusLabel, s.Plan, s.PlanSource, s.Source, s.AccountTitle, s.UsageNote, s.Scope, s.AccountKey }
            .Concat(s.Details.Keys).Concat(s.Details.Values)
            .Concat(s.Metrics.SelectMany(m => new[] { m.Label, m.Value, m.Suffix, m.Note, m.Unit, m.Currency, m.ResetText, m.Id }))
            .Concat(s.AccountQuotas.SelectMany(q => SnapshotText(q)));
        var echoTexts = SnapshotText(echoSnapshot).ToList();
        check("Magpie 网关回显的密钥（原样或 URL 编码）在进入快照前隐藏，版本、错误、窗口与余额都不泄露密钥",
            echoReport.Version.Contains("[密钥已隐藏]") && echoSnapshot.Details["version"].Contains("[密钥已隐藏]")
            && echoSnapshot.AccountQuotas.Count == 1 && echoSnapshot.AccountQuotas[0].Metrics.Count == 2
            && echoSnapshot.Status.Contains("[密钥已隐藏]")
            && echoTexts.All(v => !v.Contains(echoKey) && !v.Contains(Uri.EscapeDataString(echoKey)) && !v.Contains("ABC"))
            && echoTexts.Any(v => v.Contains("[密钥已隐藏]")));

        // Error mapping: statuses, invalid JSON, wrong service, connection failure, timeout and oversize.
        async Task<ProviderSnapshot> With(Func<HttpRequestMessage, HttpResponseMessage> reply, TimeSpan? timeout = null)
        {
            var handler = new Handler(reply); var client = new HttpClient(handler);
            if (timeout is { } limit) client.Timeout = limit;
            using var providers = new ConfiguredProviders(null, client, () => now);
            try { return (await providers.TestAsync(new AppEntry { QuotaSource = ProviderId.Magpie })).Snapshot; }
            finally { client.Dispose(); }
        }
        var s401 = await With(_ => Reply("{}", HttpStatusCode.Unauthorized));
        var s403 = await With(_ => Reply("{}", HttpStatusCode.Forbidden));
        var s404 = await With(_ => Reply("missing", HttpStatusCode.NotFound));
        var s500 = await With(_ => Reply("oops", HttpStatusCode.InternalServerError));
        var s302 = await With(_ => Reply("", HttpStatusCode.Found));
        var badJson = await With(req => req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello) : Reply("<html>not json</html>"));
        var notArray = await With(req => req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello) : Reply("{}"));
        var wrongHello = await With(_ => Reply("""{"name":"nginx","version":"1"}"""));
        var gone = await With(_ => throw new HttpRequestException("connection refused"));
        using var slowHttp = new HttpClient(new SlowHandler()) { Timeout = TimeSpan.FromMilliseconds(40) };
        using var slowProviders = new ConfiguredProviders(null, slowHttp, () => now);
        var timeout = (await slowProviders.TestAsync(new AppEntry { QuotaSource = ProviderId.Magpie })).Snapshot;
        var oversize = await With(_ => { var r = Reply("{}"); r.Content.Headers.ContentLength = 5 * 1024 * 1024; return r; });
        check("Magpie 的 HTTP 401/403/404/500、重定向、无效 JSON、非数组、非 Magpie、连接失败、超时和过大响应都成为可读的失败状态",
            s401.StatusLabel == "网关密钥无效" && s403.StatusLabel == "访问被拒绝" && s404.StatusLabel == "地址不正确"
            && s500.StatusLabel == "读取失败" && s500.Status.Contains("500") && s302.StatusLabel == "地址不正确"
            && badJson.StatusLabel == "数据不可用" && notArray.StatusLabel == "数据不可用" && wrongHello.StatusLabel == "不是 Magpie"
            && gone.StatusLabel == "无法连接" && timeout.StatusLabel == "读取超时" && oversize.StatusLabel == "数据不可用"
            && !s401.LiveQuota && !gone.LiveQuota && !timeout.LiveQuota && !oversize.LiveQuota);
        var badSiteHandler = new Handler(_ => Reply(Hello)); using var badSiteHttp = new HttpClient(badSiteHandler); using var badSite = new ConfiguredProviders(null, badSiteHttp, () => now);
        var invalidSite = (await badSite.TestAsync(new AppEntry { QuotaSource = ProviderId.Magpie, Site = "ftp://example.test" })).Snapshot;
        var querySite = (await badSite.TestAsync(new AppEntry { QuotaSource = ProviderId.Magpie, Site = "https://example.test/?x=1" })).Snapshot;
        check("Magpie 网关地址在发请求前经过现有 URL 校验，非法协议或查询参数给出地址错误",
            invalidSite.StatusLabel == "地址无效" && querySite.StatusLabel == "地址无效" && badSiteHandler.Calls.Count == 0);

        var retryNow = now;
        var retryHandler = new Handler(req => req.RequestUri!.AbsolutePath.EndsWith("/api/hello") ? Reply(Hello)
            : new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}"), Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(180)) } });
        using var retryHttp = new HttpClient(retryHandler);
        using var retryProviders = new ConfiguredProviders(null, retryHttp, () => retryNow);
        var limited = (await retryProviders.TestAsync(new AppEntry { QuotaSource = ProviderId.Magpie })).Snapshot;
        int limitedCalls = retryHandler.Calls.Count;
        retryNow = retryNow.AddSeconds(60); var held = (await retryProviders.TestAsync(new AppEntry { QuotaSource = ProviderId.Magpie })).Snapshot;
        bool heldBeforeRetry = retryHandler.Calls.Count == limitedCalls;
        retryNow = retryNow.AddSeconds(121); var triedAgain = (await retryProviders.TestAsync(new AppEntry { QuotaSource = ProviderId.Magpie })).Snapshot;
        check("Magpie 的 429 遵循 Retry-After 退避，在等待期内不再反复请求网关",
            limited.StatusLabel == "请求频繁" && held.StatusLabel == "请求频繁" && heldBeforeRetry
            && retryHandler.Calls.Count > limitedCalls && triedAgain.StatusLabel == "请求频繁");

        // Retry-After counts from the clock when the response arrived, not from when the request started.
        var slowRetryNow = now;
        var slowRetryHandler = new Handler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/api/hello")) return Reply(Hello);
            slowRetryNow = slowRetryNow.AddSeconds(300);
            return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("{}"),
                Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(180)) }
            };
        });
        using var slowRetryHttp = new HttpClient(slowRetryHandler);
        using var slowRetryProviders = new ConfiguredProviders(null, slowRetryHttp, () => slowRetryNow);
        var slowLimited = (await slowRetryProviders.TestAsync(new AppEntry { QuotaSource = ProviderId.Magpie })).Snapshot;
        int slowCalls = slowRetryHandler.Calls.Count;
        slowRetryNow = now.AddSeconds(470); var slowHeld = (await slowRetryProviders.TestAsync(new AppEntry { QuotaSource = ProviderId.Magpie })).Snapshot;
        bool slowHeldBeforeRetry = slowRetryHandler.Calls.Count == slowCalls;
        slowRetryNow = now.AddSeconds(481); var slowTriedAgain = (await slowRetryProviders.TestAsync(new AppEntry { QuotaSource = ProviderId.Magpie })).Snapshot;
        check("Magpie 慢响应的 429 从响应到达时计时 Retry-After，等待期覆盖响应时刻之后的 180 秒",
            slowLimited.StatusLabel == "请求频繁" && slowHeld.StatusLabel == "请求频繁" && slowHeldBeforeRetry
            && slowRetryHandler.Calls.Count > slowCalls && slowTriedAgain.StatusLabel == "请求频繁");

        // Magpie gateway addresses keep a deployment path prefix; only the endpoints the reader appends are stripped.
        // The saved key's target is normalized the same way so harmless suffix differences do not drop the key.
        var magpieEntry = new AppEntry
        {
            QuotaSource = ProviderId.Magpie, Site = " https://gw.example.test/deploy/v1/magpie/quotas/ ",
            SecretRevision = Guid.NewGuid(), SecretSite = "https://gw.example.test/deploy/api/hello"
        };
        magpieEntry.Normalize();
        var legacyKey = new AppEntry { QuotaSource = ProviderId.Magpie, Site = "http://127.0.0.1:3425/v1/", SecretRevision = Guid.NewGuid() };
        legacyKey.Normalize();
        var magpiePath = new AppEntry { QuotaSource = ProviderId.Magpie, Site = "https://gw.example.test/deploy/dashboard" };
        magpiePath.Normalize();
        check("Magpie 网关地址保留部署路径前缀，只移除读取端追加的接口后缀；旧设置中缺少目标地址的密钥归到当前地址",
            magpieEntry.Site == "https://gw.example.test/deploy" && magpieEntry.SecretSite == "https://gw.example.test/deploy"
            && ProviderCatalog.MagpieKeyApplies(magpieEntry)
            && legacyKey.Site == "http://127.0.0.1:3425" && legacyKey.SecretSite == "http://127.0.0.1:3425"
            && magpiePath.Site == "https://gw.example.test/deploy/dashboard"
            && ProviderCatalog.MagpieGatewayTarget("http://localhost:5555/v1/") == "http://localhost:5555"
            && ProviderCatalog.MagpieGatewayTarget("https://gw.example.test/deploy/api/hello/") == "https://gw.example.test/deploy");

        // Enum/catalog/serialization round-trip protects saved settings and makes Magpie a native source option.
        var defaultEntry = new AppEntry { QuotaSource = ProviderId.Magpie, Site = " http://127.0.0.1:3425/v1/ " };
        defaultEntry.Normalize();
        var saved = JsonSerializer.Serialize(new AppEntry { QuotaSource = ProviderId.Magpie });
        var readBack = JsonSerializer.Deserialize<AppEntry>(saved)!;
        check("Magpie 是新增的原生配额来源：可被来源列表选择，设置读写稳定，默认网关常量正确，兼容旧数字枚举",
            ProviderCatalog.Sources.Contains(ProviderId.Magpie) && !ProviderCatalog.IsBuiltIn(ProviderId.Magpie)
            && ProviderCatalog.NeedsSite(ProviderId.Magpie) && ProviderCatalog.HasOptionalSecret(ProviderId.Magpie) && !ProviderCatalog.HasAccountBalance(ProviderId.Magpie)
            && ProviderCatalog.Name(ProviderId.Magpie) == "Magpie" && ProviderCatalog.Key(ProviderId.Magpie) == "magpie" && !string.IsNullOrEmpty(ProviderCatalog.QuotaDescription(ProviderId.Magpie))
            && saved.Contains("\"magpie\"") && readBack.QuotaSource == ProviderId.Magpie && defaultEntry.Site == ProviderCatalog.MagpieDefaultGateway
            && (int)ProviderId.Magpie == 47);
    }

    private static JsonElement Json(string json) { using var doc = JsonDocument.Parse(json); return doc.RootElement.Clone(); }
    private static JsonElement Quotas(string dataArray)
    {
        using var doc = JsonDocument.Parse("{\"object\":\"list\",\"data\":" + dataArray + "}");
        return doc.RootElement.Clone();
    }
    private static HttpResponseMessage Reply(string json, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private sealed record Seen(string Method, Uri Uri, string? Authorization, string? XApiKey, string Accept);

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Seen> Calls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Calls)
                Calls.Add(new Seen(request.Method.Method, request.RequestUri!, request.Headers.Authorization?.ToString(),
                    request.Headers.TryGetValues("x-api-key", out var values) ? values.Single() : null, request.Headers.Accept.ToString()));
            return Task.FromResult(respond(request));
        }
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Reply("{}");
        }
    }

    private sealed class MemorySecrets : IProviderSecrets
    {
        private readonly Dictionary<Guid, string> _keys = [];
        public string Read(Guid id) => _keys.GetValueOrDefault(id, "");
        public void Write(Guid id, string key) => _keys[id] = key;
        public void Delete(Guid id) => _keys.Remove(id);
    }
}
