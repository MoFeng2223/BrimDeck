using System.Reflection;
using System.Text.Json;
using BrimDeck.Core;

// The indicator's inner fill: the chosen source and the share each source gives (IndicatorFillValues), the chosen application
// and device, the readings the monitor and the devices are asked for, and the old MusicIndicatorProgress switch kept for files
// saved before IndicatorFill.
internal static class IndicatorFillTests
{
    internal static void Run(Action<string, bool> check)
    {
        Settings(check);
        Values(check);
    }

    private static void Settings(Action<string, bool> check)
    {
        var defaults = new DeckSettings(); defaults.Normalize();
        var legacyOff = SettingsMigrations.Read("""{"AppVersion":"1.4.3","MusicIndicatorProgress":false}""");
        var explicitCpu = SettingsMigrations.Read("""{"AppVersion":"1.4.3","MusicIndicatorProgress":false,"IndicatorFill":3}""");
        var odd = SettingsMigrations.Read("""{"AppVersion":"1.4.3","IndicatorFill":99}""");
        var off = new DeckSettings { IndicatorFill = IndicatorFillSource.Off, MusicIndicatorProgress = false }; off.Normalize();
        var quota = new DeckSettings { IndicatorFill = IndicatorFillSource.Quota }; quota.Normalize();
        var quotaLine = new DeckSettings { Style = CompactStyle.Line, UsagePage = false, MusicPage = false, NotchMusic = false, CapsuleMusic = false, NotchEqualizer = false, CapsuleEqualizer = false, IndicatorFill = IndicatorFillSource.Quota };
        var quotaNotch = new DeckSettings { Style = CompactStyle.Notch, UsagePage = false, NotchSummary = false, CapsuleSummary = false, Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal, Occupied = WindowBehavior.Normal, IndicatorFill = IndicatorFillSource.Quota };
        var musicLine = new DeckSettings { Style = CompactStyle.Line, MusicPage = false, NotchMusic = false, CapsuleMusic = false, NotchEqualizer = false, CapsuleEqualizer = false, IndicatorFill = IndicatorFillSource.Music };
        var cpuLine = new DeckSettings { Style = CompactStyle.Line, MusicPage = false, NotchMusic = false, CapsuleMusic = false, NotchEqualizer = false, CapsuleEqualizer = false, IndicatorFill = IndicatorFillSource.Cpu };
        check("Indicator fill: defaults to the old playback switch, legacy off stays off, explicit source wins, invalid falls back",
            defaults.ShownIndicatorFill == IndicatorFillSource.Music && legacyOff.ShownIndicatorFill == IndicatorFillSource.Off
            && explicitCpu.ShownIndicatorFill == IndicatorFillSource.Cpu && odd.ShownIndicatorFill == IndicatorFillSource.Music
            && off.ShownIndicatorFill == IndicatorFillSource.Off && !off.MusicIndicatorProgress
            && quota.ShownIndicatorFill == IndicatorFillSource.Quota && !quota.MusicIndicatorProgress);
        check("Indicator fill: line sources want their readings, and only the playback source wants media",
            !quotaLine.QuotaWanted && quotaLine.EnabledApps.Count == 0 && !quotaNotch.QuotaWanted && !quotaLine.MediaWanted && musicLine.MediaWanted && !cpuLine.MediaWanted
            && cpuLine.IndicatorFillMonitorReads == CompactMonitorItems.Cpu
            && new DeckSettings { IndicatorFill = IndicatorFillSource.Memory }.IndicatorFillMonitorReads == CompactMonitorItems.Memory
            && new DeckSettings { IndicatorFill = IndicatorFillSource.Gpu }.IndicatorFillMonitorReads == CompactMonitorItems.Gpu
            && new DeckSettings { IndicatorFill = IndicatorFillSource.Storage }.IndicatorFillMonitorReads == CompactMonitorItems.Storage
            && new DeckSettings { IndicatorFill = IndicatorFillSource.Battery }.IndicatorFillMonitorReads == CompactMonitorItems.Charge
            && new DeckSettings { IndicatorFill = IndicatorFillSource.Devices }.IndicatorFillNeedsDevices
            && !new DeckSettings { IndicatorFill = IndicatorFillSource.Cpu }.IndicatorFillNeedsDevices);
        var saved = new DeckSettings { IndicatorFill = IndicatorFillSource.Gpu }; saved.Normalize();
        var read = SettingsMigrations.Read(JsonSerializer.Serialize(saved));
        check("Indicator fill: chosen source round-trips through settings", read.ShownIndicatorFill == IndicatorFillSource.Gpu && !read.MusicIndicatorProgress);
        var appId = Guid.NewGuid();
        var longKey = "hid:046D:C52B:" + new string('a', 140);
        var savedPick = new DeckSettings { IndicatorFill = IndicatorFillSource.Devices, IndicatorFillApp = appId, IndicatorFillDevice = "  " + longKey + "  " }; savedPick.Normalize();
        var readPick = SettingsMigrations.Read(JsonSerializer.Serialize(savedPick));
        var blank = new DeckSettings { IndicatorFillDevice = "   " }; blank.Normalize();
        check("Indicator fill: the chosen app and device round-trip through settings, and a blank device key is no choice",
            readPick.IndicatorFill == IndicatorFillSource.Devices && readPick.IndicatorFillApp == appId && readPick.IndicatorFillDevice == longKey
            && defaults.IndicatorFillApp is null && defaults.IndicatorFillDevice is null && blank.IndicatorFillDevice is null);
        check("Indicator fill: its source and choices belong to the profile, as the rest of the collapsed style does",
            Profiles.IsProfileKey(nameof(DeckSettings.IndicatorFill)) && Profiles.IsProfileKey(nameof(DeckSettings.IndicatorFillApp))
            && Profiles.IsProfileKey(nameof(DeckSettings.IndicatorFillDevice)) && Profiles.IsProfileKey(nameof(DeckSettings.MusicIndicatorProgress)));
    }

    private static void Values(Action<string, bool> check)
    {
        static bool Near(double? value, double expected) => value is { } got && Math.Abs(got - expected) < 1e-9;

        check("Indicator fill: music position is a share of the timeline, clamped, and no timeline gives none",
            Near(IndicatorFillValues.Music(TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(100)), .25)
            && Near(IndicatorFillValues.Music(TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(100)), 1)
            && IndicatorFillValues.Music(TimeSpan.FromSeconds(10), TimeSpan.Zero) is null);

        var claude = new ProviderSnapshot(ProviderId.Claude) { Quotas = [new("5 小时额度", 35, null, 300), new("每周额度", 88, null, 10080)] };
        var codex = new ProviderSnapshot(ProviderId.Codex) { Quotas = [new("每周额度", 40, null, 10080)] };
        var claudeApp = new AppEntry { QuotaSource = ProviderId.Claude };
        var codexApp = new AppEntry { QuotaSource = ProviderId.Codex };
        var apps = new List<AppEntry> { claudeApp, codexApp };
        check("Indicator fill: AI quota follows the chosen enabled app (else the first), never another app's higher share",
            IndicatorFillValues.QuotaApp(apps, codexApp.InstanceId)?.InstanceId == codexApp.InstanceId
            && IndicatorFillValues.QuotaApp(apps, null)?.InstanceId == claudeApp.InstanceId
            && IndicatorFillValues.QuotaApp(apps, Guid.NewGuid())?.InstanceId == claudeApp.InstanceId
            && IndicatorFillValues.QuotaApp([codexApp], claudeApp.InstanceId)?.InstanceId == codexApp.InstanceId
            && IndicatorFillValues.QuotaApp([], codexApp.InstanceId) is null);
        check("Indicator fill: the quota shown is the chosen app's own ring quota, as used, and none without a share",
            Near(IndicatorFillValues.Quota(codexApp, [claude, codex]), .4)
            && Near(IndicatorFillValues.Quota(claudeApp, [claude, codex]), .88)
            && Near(IndicatorFillValues.Quota(new AppEntry { QuotaSource = ProviderId.Claude, SingleRingQuota = "5 小时额度" }, [claude, codex]), .35)
            && IndicatorFillValues.Quota(claudeApp, [new ProviderSnapshot(ProviderId.Claude), new ProviderSnapshot(ProviderId.Codex)]) is null);
        // Two rows of one provider (two logins): the choice is the row, and its share comes from that login's snapshot only.
        var firstLogin = new AppEntry { QuotaSource = ProviderId.Copilot, LoginRevision = Guid.NewGuid() };
        var secondLogin = new AppEntry { QuotaSource = ProviderId.Copilot, LoginRevision = Guid.NewGuid() };
        var logins = new List<AppEntry> { firstLogin, secondLogin };
        var firstReading = new ProviderSnapshot(ProviderId.Copilot) { LoginKey = firstLogin.LoginKey, Quotas = [new("每周额度", 20, null, 10080)] };
        var secondReading = new ProviderSnapshot(ProviderId.Copilot) { LoginKey = secondLogin.LoginKey, Quotas = [new("每周额度", 70, null, 10080)] };
        check("Indicator fill: two logins of one provider keep their own quotas, chosen and read by row",
            IndicatorFillValues.QuotaApp(logins, secondLogin.InstanceId)?.InstanceId == secondLogin.InstanceId
            && Near(IndicatorFillValues.Quota(IndicatorFillValues.QuotaApp(logins, firstLogin.InstanceId)!, [firstReading, secondReading]), .2)
            && Near(IndicatorFillValues.Quota(IndicatorFillValues.QuotaApp(logins, secondLogin.InstanceId)!, [firstReading, secondReading]), .7));

        var cpu = new CpuSample([new CoreSample(0, 0, CoreTier.Unknown, 1, .25, Reading<double>.Unavailable(""), null)], Reading<double>.Unavailable(""));
        string systemLetter = Storage.WindowsLetter ?? "C:";
        var drive = new StorageDrive(0, "NVMe", [new StorageVolume(systemLetter, "", 1000, 250)]);
        var otherDrive = new StorageDrive(1, "SATA", [new StorageVolume(systemLetter == "D:" ? "E:" : "D:", "", 2000, 1800)]);
        var snapshot = new MonitorSnapshot(DateTimeOffset.UtcNow, 8, cpu, new MemorySample(1000, 400, 0, 0), Reading<NetworkSample>.Unavailable(""),
            new GpuSample(.6, Reading<ulong>.Unavailable("")), Reading<ProcessList>.Unavailable(""))
        { Storage = [drive], Battery = new BatterySample(73, BatteryState.Discharging, 1) };
        var empty = new MonitorSnapshot(DateTimeOffset.UtcNow, 8, Reading<CpuSample>.Unavailable(""), Reading<MemorySample>.Unavailable(""),
            Reading<NetworkSample>.Unavailable(""), Reading<GpuSample>.Unavailable(""), Reading<ProcessList>.Unavailable(""));
        var sleepingGpu = snapshot with { Gpu = new GpuSample(0, Reading<ulong>.Unavailable("")) { NoReadings = true } };
        check("Indicator fill: monitor sources give CPU, memory, GPU, system drive and battery shares, and none without a reading",
            Near(IndicatorFillValues.Monitor(IndicatorFillSource.Cpu, snapshot), .25)
            && Near(IndicatorFillValues.Monitor(IndicatorFillSource.Memory, snapshot), .4)
            && Near(IndicatorFillValues.Monitor(IndicatorFillSource.Gpu, snapshot), .6)
            && Near(IndicatorFillValues.Monitor(IndicatorFillSource.Storage, snapshot), .75)
            && Near(IndicatorFillValues.Monitor(IndicatorFillSource.Storage, snapshot with { Storage = [otherDrive, drive] }), .75)
            && IndicatorFillValues.Monitor(IndicatorFillSource.Battery, snapshot) is { } battery && Near(battery, .73)
            && IndicatorFillValues.Monitor(IndicatorFillSource.Cpu, null) is null
            && IndicatorFillValues.Monitor(IndicatorFillSource.Storage, empty) is null
            && IndicatorFillValues.Monitor(IndicatorFillSource.Storage, snapshot with { Storage = [otherDrive] }) is null
            && IndicatorFillValues.Monitor(IndicatorFillSource.Gpu, sleepingGpu) is null
            && IndicatorFillValues.Monitor(IndicatorFillSource.Music, snapshot) is null);

        var mouse = new DeviceBattery("a", "Mouse", DeviceKind.Mouse, DeviceSource.Logitech, 82);
        var buds = new DeviceBattery("b", "Buds", DeviceKind.Earbuds, DeviceSource.Gatt, 60)
        {
            Parts = [new PartBattery(BatteryPart.Left, 35, false), new PartBattery(BatteryPart.Right, 50, false), new PartBattery(BatteryPart.Case, 100, false)]
        };
        var noReading = new DeviceBattery("c", "Keyboard", DeviceKind.Keyboard, DeviceSource.Gatt, null);
        var stale = mouse with { Earlier = true };
        check("Indicator fill: devices follow the chosen connected device (else the first), and a chosen device that is away gives none",
            IndicatorFillValues.Device([mouse, buds], buds.Key)?.Key == buds.Key
            && IndicatorFillValues.Device([mouse, buds], null)?.Key == mouse.Key
            && IndicatorFillValues.Device([mouse, buds], "gone") is null
            && IndicatorFillValues.Device([], mouse.Key) is null && IndicatorFillValues.Device([], null) is null);
        check("Indicator fill: a reading kept from the last time while the devices are read again is not shown",
            IndicatorFillValues.Device([stale], stale.Key) is null
            && IndicatorFillValues.Device([stale], null) is null
            && IndicatorFillValues.Device([stale, buds], buds.Key)?.Key == buds.Key
            && IndicatorFillValues.Device([stale, buds], null)?.Key == buds.Key);
        // Eased followSmall: tiny playback ticks every 250 ms only shift the target of an ongoing move and never restart its clock.
        var paced = new Eased(0.3);
        paced.Set(0.7, true, 100);
        bool movingInsideWindow = false, movingAfterDeadline = true;
        double lastShare = 0.7;
        for (int i = 1; i <= 8; i++)
        {
            double t = 100 + 0.25 * i;
            lastShare += 0.0012;
            bool returned = paced.Set(lastShare, true, t, Eased.Seconds, followSmall: true);
            if (i == 1) movingInsideWindow = returned && paced.Moving(100.4);
            if (i == 2) movingAfterDeadline = returned || paced.Moving(t);
        }
        check("Indicator fill: tiny playback ticks do not extend an ongoing fill easing past its 0.42 s deadline",
            movingInsideWindow && !movingAfterDeadline && !paced.Moving(101) && Math.Abs(paced.At(102) - lastShare) < 1e-9);
        var unPaced = new Eased(0.3);
        unPaced.Set(0.7, true, 100);
        double unPacedShare = 0.7;
        for (int i = 1; i <= 4; i++) { unPacedShare += 0.0012; unPaced.Set(unPacedShare, true, 100 + 0.25 * i); }
        check("Indicator fill: default Eased.Set still re-anchors mid-move targets for other controls",
            unPaced.Moving(101.2) && !unPaced.Moving(101.43));

        check("Indicator fill: one device's charge is its own (earbuds by their lowest bud) and none without a reading",
            Near(IndicatorFillValues.DeviceCharge(buds), .35)
            && Near(IndicatorFillValues.DeviceCharge(mouse), .82)
            && IndicatorFillValues.DeviceCharge(noReading) is null);
        ServiceChecks(check).GetAwaiter().GetResult();
    }

    private static async Task ServiceChecks(Action<string, bool> check)
    {
        static bool Near(double? value, double target) => value is { } v && Math.Abs(v - target) < 1e-6;
        string root = Path.Combine(Path.GetTempPath(), "bd-fill-quota-" + Guid.NewGuid().ToString("N"));
        try
        {
            var handler = new FillWeb();
            var secrets = new FillSecrets();
            var locations = DataLocations.Resolve(Path.Combine(root, "home"), Path.Combine(root, "roam"), Path.Combine(root, "local"), null, "");
            using var http = new HttpClient(handler);
            var desktop = new FillDesktop();
            int qoderDaemonCalls = 0, qoderIdeCalls = 0;
            using var service = new UsageService(desktop, locations, http, secrets: secrets)
            {
                QoderDaemon = (_, _, _) => { qoderDaemonCalls++; throw new InvalidOperationException("sidecar must not start the Qoder daemon"); },
                QoderIde = (_, _) => { qoderIdeCalls++; throw new InvalidOperationException("sidecar must not read the Qoder IDE"); }
            };
            var siteA = new AppEntry { QuotaSource = ProviderId.Custom, Script = """async function fetchUsage(ctx) { await ctx.http.get("https://a.test/usage"); return [{ title: "配额", percent: 25 }]; }""" };
            var siteB = new AppEntry { QuotaSource = ProviderId.Custom, Script = """async function fetchUsage(ctx) { await ctx.http.get("https://b.test/usage"); return [{ title: "配额", percent: 60 }]; }""" };
            var zcode = new AppEntry { QuotaSource = ProviderId.ZCode };
            var whitelisted = new[] { ProviderId.Codex, ProviderId.Cursor, ProviderId.Dsh, ProviderId.OpenCode, ProviderId.Antigravity, ProviderId.Qoder, ProviderId.QoderCn };
            var nonWhitelisted = new[] { ProviderId.Claude, ProviderId.GrokBot, ProviderId.Kimi, ProviderId.ZCode, ProviderId.Copilot, ProviderId.CodeAgent,
                ProviderId.MiMo, ProviderId.MiMoLinked, ProviderId.Qianwen, ProviderId.QwenCloud, ProviderId.CommandCode,
                ProviderId.WorkBuddy, ProviderId.WorkBuddyAi, ProviderId.CodeBuddy, ProviderId.CodeBuddyCn, ProviderId.Trae, ProviderId.QwenWork };
            var blockedApps = nonWhitelisted.Select(id => new AppEntry { QuotaSource = id, QuotaOnline = false }).Concat(new[] { siteA, siteB }).ToArray();
            var customAndZcode = await service.RefreshFillQuotasAsync(blockedApps);
            check("Indicator fill: the sidecar reads only the whitelisted side-effect-free sources and never others",
                whitelisted.All(UsageService.SidecarFillSource) && nonWhitelisted.All(id => !UsageService.SidecarFillSource(id))
                && !UsageService.SidecarFillSource(ProviderId.Custom) && customAndZcode.Count == 0 && handler.Uris.Count == 0);

            // Revocation while genuinely waiting on the usage lock (held here by the test) must abort before any request.
            var gate = (SemaphoreSlim)typeof(UsageService).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(service)!;
            using var revoked = new CancellationTokenSource();
            int callsBefore = handler.Uris.Count;
            bool cancelledWhileWaiting = false;
            gate.Wait();
            try
            {
                var waitingRead = service.RefreshFillQuotasAsync([new AppEntry { QuotaSource = ProviderId.Codex, QuotaOnline = true }], revoked.Token);
                await Task.Delay(200);
                bool stillBlocked = !waitingRead.IsCompleted && handler.Uris.Count == callsBefore;
                revoked.Cancel();
                try { await waitingRead.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (OperationCanceledException) { cancelledWhileWaiting = true; }
                check("Indicator fill: a sidecar read revoked while waiting for the usage lock sends no requests after revocation",
                    stillBlocked && cancelledWhileWaiting && handler.Uris.Count == callsBefore);
            }
            finally { gate.Release(); }

            // Antigravity: never runs the CLI, never shows a CLI-only kept reading, never changes the shared CLI mode flag.
            var agFlag = typeof(UsageService).GetField("_antigravityCli", BindingFlags.NonPublic | BindingFlags.Instance)!;
            agFlag.SetValue(service, true);
            var agApp = new AppEntry { QuotaSource = ProviderId.Antigravity, AntigravityCli = true };
            var agStateField = typeof(UsageService).GetField("_antigravityState", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var agReadingField = agStateField.GetValue(service)!.GetType().GetField("Reading")!;
            var nowTime = DateTimeOffset.UtcNow;
            service.RestoreLastReadings([new ProviderSnapshot(ProviderId.Antigravity) { Source = "Antigravity CLI", QuotaTime = nowTime,
                Metrics = [new UsageMetric(MetricKind.Percent, "每周") { Id = "w", Percent = 66 }] }]);
            var agCliResult = await service.RefreshFillQuotasAsync([agApp]);
            bool cliCacheHidden = IndicatorFillValues.Quota(agApp, agCliResult) is null && desktop.AntigravityCliCalls == 0 && Equals(agFlag.GetValue(service), true);
            agReadingField.SetValue(agStateField.GetValue(service), null);
            service.RestoreLastReadings([new ProviderSnapshot(ProviderId.Antigravity) { Source = "Antigravity", QuotaTime = nowTime,
                Metrics = [new UsageMetric(MetricKind.Percent, "每周") { Id = "w", Percent = 45 }] }]);
            var agLocalResult = await service.RefreshFillQuotasAsync([agApp]);
            bool localCacheShown = Near(IndicatorFillValues.Quota(agApp, agLocalResult), .45) && desktop.AntigravityCliCalls == 0 && Equals(agFlag.GetValue(service), true);
            // A newer fill-local reading wins over the shared non-CLI cache; an older one yields to the newer shared reading.
            var ownCacheField = typeof(UsageService).GetField("_fillLocalAntigravity", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var agReadingType = agReadingField.FieldType;
            object MakeLocal(double percent, DateTimeOffset time) => Activator.CreateInstance(agReadingType,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                [time, new List<UsageMetric> { new(MetricKind.Percent, "每周") { Id = "w", Percent = percent } }, "", "", "Antigravity", false, false], null)!;
            ownCacheField.SetValue(service, MakeLocal(30, nowTime.AddMinutes(1)));
            var agOwnNewer = await service.RefreshFillQuotasAsync([agApp]);
            ownCacheField.SetValue(service, MakeLocal(60, nowTime.AddMinutes(-10)));
            var agSharedNewer = await service.RefreshFillQuotasAsync([agApp]);
            localCacheShown &= Near(IndicatorFillValues.Quota(agApp, agOwnNewer), .3) && Near(IndicatorFillValues.Quota(agApp, agSharedNewer), .45);
            ownCacheField.SetValue(service, null);
            check("Indicator fill: Antigravity fill never starts the CLI, never shows CLI-only cache, never changes the shared CLI flag, and uses non-CLI cache",
                cliCacheHidden && localCacheShown);
            check("Indicator fill: Antigravity sidecar uses only restricted cached discovery, never the full background-scan discovery",
                desktop.AntigravityDiscoveryCalls == 0 && desktop.AntigravityCachedCalls >= 4);

            // Qoder: no daemon, desktop sign-in or IDE read and no background task is created; only unexpired metrics show,
            // and the shared kept cache is left unfiltered.
            var qoderDesktopBefore = desktop.QoderDesktopSignInCalls;
            var qoderApp = new AppEntry { QuotaSource = ProviderId.Qoder };
            var qoderCnApp = new AppEntry { QuotaSource = ProviderId.QoderCn };
            var qoderDictField = typeof(UsageService).GetField("_qoder", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Func<ProviderId, (object Kept, object? Pending)> qoderState = id =>
            {
                var dict = qoderDictField.GetValue(service)!;
                var item = dict.GetType().GetMethod("get_Item")!.Invoke(dict, [id]);
                var pending = item!.GetType().GetField("Pending")!.GetValue(item);
                return (item, pending);
            };
            service.RestoreLastReadings([new ProviderSnapshot(ProviderId.Qoder) { Source = "Qoder", QuotaTime = nowTime,
                Metrics = [new UsageMetric(MetricKind.Percent, "套餐") { Id = "p", Percent = 90, ExpiresAt = nowTime.AddHours(-1) }] },
                new ProviderSnapshot(ProviderId.QoderCn) { Source = "Qoder CN", QuotaTime = nowTime,
                Metrics = [new UsageMetric(MetricKind.Percent, "套餐") { Id = "p", Percent = 90, ExpiresAt = nowTime.AddHours(-1) },
                    new UsageMetric(MetricKind.Percent, "加购") { Id = "a", Percent = 30 }] }]);
            int urisBeforeQoder = handler.Uris.Count;
            var qoderEmpty = await service.RefreshFillQuotasAsync([qoderApp]);
            var qoderMixed = await service.RefreshFillQuotasAsync([qoderCnApp]);
            var (keptCn, pendingCn) = qoderState(ProviderId.QoderCn);
            var (_, pendingQ) = qoderState(ProviderId.Qoder);
            var keptReading = keptCn.GetType().GetField("Reading")!.GetValue(keptCn)!;
            int keptCnCount = ((System.Collections.ICollection)keptReading.GetType().GetProperty("Metrics")!.GetValue(keptReading)!).Count;
            check("Indicator fill: Qoder fill starts no daemon, desktop sign-in, IDE call or background task, shows only unexpired metrics and never edits the cache",
                IndicatorFillValues.Quota(qoderApp, qoderEmpty) is null
                && Near(IndicatorFillValues.Quota(qoderCnApp, qoderMixed), .3)
                && qoderDaemonCalls == 0 && qoderIdeCalls == 0 && desktop.QoderDesktopSignInCalls == qoderDesktopBefore
                && handler.Uris.Count == urisBeforeQoder && pendingQ is null && pendingCn is null && keptCnCount == 2);

            // Disk quota caches are never written or deleted by a fill-only read (Kimi is excluded outright; this file stays untouched).
            Directory.CreateDirectory(root);
            string kimiCacheFile = Path.Combine(root, "kimi-quota.json");
            File.WriteAllText(kimiCacheFile, "sentinel-cache-content");
            using var cacheService = new UsageService(new FillDesktop(), locations, new HttpClient(new FillWeb()), kimiQuotaCache: kimiCacheFile);
            await cacheService.RefreshFillQuotasAsync([new AppEntry { QuotaSource = ProviderId.Kimi }]);
            check("Indicator fill: the sidecar never deletes or overwrites on-disk quota cache files",
                File.Exists(kimiCacheFile) && File.ReadAllText(kimiCacheFile) == "sentinel-cache-content");

            // ReleaseAll retries: revoked when quota demand returns (or cancelled), still completed while release demand holds.
            var accountField = typeof(UsageService).GetField("_cursorAccount", BindingFlags.NonPublic | BindingFlags.Instance)!;
            gate.Wait();
            try
            {
                accountField.SetValue(service, "keep-me");
                service.ReleaseAll();
                bool immediateSkippedWhileBusy = Equals(accountField.GetValue(service), "keep-me");
                service.CancelReleaseRetries();
                check("Indicator fill: a busy ReleaseAll leaves the lock-guarded cache for its retry and honours immediate revocation",
                    immediateSkippedWhileBusy);
            }
            finally { gate.Release(); }
            await Task.Delay(TimeSpan.FromSeconds(6.2));
            check("Indicator fill: a revoked ReleaseAll retry never clears caches after its delay", Equals(accountField.GetValue(service), "keep-me"));
            gate.Wait();
            try
            {
                accountField.SetValue(service, "clear-me");
                service.ReleaseAll();
            }
            finally { gate.Release(); }
            await Task.Delay(TimeSpan.FromSeconds(6.2));
            check("Indicator fill: an unrevoked ReleaseAll retry still clears the lock-guarded cache once the gate is free",
                Equals(accountField.GetValue(service), ""));
        }
        finally { try { Directory.Delete(root, recursive: true); } catch (IOException) { } }
    }

    private sealed class FillDesktop : IDesktopSources
    {
        public int AntigravityCliCalls, QoderDesktopSignInCalls, AntigravityDiscoveryCalls, AntigravityCachedCalls;
        public string? ReadCursorToken(string database) => null;
        public string? ReadQoderDesktopSignIn(string folder) { QoderDesktopSignInCalls++; return null; }
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) { AntigravityDiscoveryCalls++; return Task.FromResult<IReadOnlyList<LocalEndpoint>>([]); }
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityCachedAsync(CancellationToken cancellation) { AntigravityCachedCalls++; return Task.FromResult<IReadOnlyList<LocalEndpoint>>([]); }
        public Task<AntigravityCliResult> ReadAntigravityCliResultAsync(CancellationToken cancellation)
        { AntigravityCliCalls++; return Task.FromResult(new AntigravityCliResult(AntigravityCliStatus.Failed)); }
    }
    private sealed class FillSecrets : IProviderSecrets
    {
        private readonly Dictionary<Guid, string> _values = [];
        public string Read(Guid id) => _values.GetValueOrDefault(id, "");
        public void Write(Guid id, string key) => _values[id] = key;
        public void Delete(Guid id) => _values.Remove(id);
    }
    private sealed class FillWeb : HttpMessageHandler
    {
        public List<string> Uris { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uris.Add(request.RequestUri?.AbsoluteUri ?? "");
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }
}
