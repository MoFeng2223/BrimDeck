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
        var chosen = new AppEntry { QuotaSource = ProviderId.Codex };
        var other = new AppEntry { QuotaSource = ProviderId.Claude };
        var fillOnly = new DeckSettings { Style = CompactStyle.Line, UsagePage = false, NotchSummary = false, CapsuleSummary = false,
            Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal, Occupied = WindowBehavior.Normal,
            Apps = [chosen, other], IndicatorFill = IndicatorFillSource.Quota };
        fillOnly.Normalize();
        var scoped = fillOnly.Copy();
        scoped.QuotaReadApps = [scoped.ConfiguredApps.Single(app => app.InstanceId == chosen.InstanceId)];
        check("Indicator fill: a fill-only read is limited to the chosen application, not every enabled one",
            !fillOnly.QuotaWanted && fillOnly.EnabledApps.Count == 0 && scoped.QuotaOnly && scoped.EnabledApps.Count == 1
            && scoped.EnabledApps[0].InstanceId == chosen.InstanceId && scoped.RequiredProviders.SetEquals([chosen.QuotaSource]) && scoped.StatisticsProviders.Count == 0);
        var apiQuota = new AppEntry { QuotaSource = ProviderId.DeepSeek }; // UsageSource defaults to Claude when not a statistics source
        var apiSettings = new DeckSettings { Style = CompactStyle.Line, UsagePage = false, NotchSummary = false, CapsuleSummary = false,
            Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal, Occupied = WindowBehavior.Normal,
            Apps = [apiQuota, other], IndicatorFill = IndicatorFillSource.Quota };
        apiSettings.Normalize();
        var apiScope = apiSettings.Copy();
        apiScope.QuotaReadApps = [apiScope.ConfiguredApps.Single(app => app.InstanceId == apiQuota.InstanceId)];
        string savedScope = JsonSerializer.Serialize(apiScope);
        var fullUsage = apiSettings.Copy(); fullUsage.QuotaReadApps = null; fullUsage.UsagePage = true;
        check("Indicator fill: a fill-only quota read asks neither the default statistics source nor StatisticsProviders, and saves none of its scope",
            apiQuota.UsageSource == ProviderId.Claude && apiScope.RequiredProviders.SetEquals([ProviderId.DeepSeek]) && apiScope.StatisticsProviders.Count == 0
            && fullUsage.RequiredProviders.Contains(ProviderId.Claude) && fullUsage.RequiredProviders.Contains(ProviderId.DeepSeek)
            && !savedScope.Contains("QuotaReadApps", StringComparison.Ordinal) && !savedScope.Contains("QuotaOnly", StringComparison.Ordinal));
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
        check("Indicator fill: one device's charge is its own (earbuds by their lowest bud) and none without a reading",
            Near(IndicatorFillValues.DeviceCharge(buds), .35)
            && Near(IndicatorFillValues.DeviceCharge(mouse), .82)
            && IndicatorFillValues.DeviceCharge(noReading) is null);
        var entryToken = new TokenEntry("k", DateTimeOffset.UtcNow, "model", 10, 0, 0, 0, 2, .5m);
        var fullCodex = new ProviderSnapshot(ProviderId.Codex) { Quotas = [new("5 小时额度", 20, null, 300)], Entries = [entryToken], UsageAvailable = true, UsageStart = DateTime.Today.AddDays(-5), Plan = "Plus" };
        fullCodex.Metrics = [UsageMetric.FromQuota(fullCodex.Quotas[0])];
        var fullClaude = new ProviderSnapshot(ProviderId.Claude) { Quotas = [new("5 小时额度", 10, null, 300)] };
        var fillCodex = new ProviderSnapshot(ProviderId.Codex) { Quotas = [new("5 小时额度", 55, null, 300)], Plan = "Pro", StatusLabel = "ok" };
        var extraSnapshot = new ProviderSnapshot(ProviderId.GlmChina) { Quotas = [new("余额", 60, null, 0)] };
        var mergedRounds = ProviderRounds.MergeQuotas([fullCodex, fullClaude], [fillCodex, extraSnapshot]);
        var mergedCodex = mergedRounds.Single(snapshot => snapshot.Id == ProviderId.Codex);
        check("Indicator fill: a fill-only round updates only quotas and keeps token statistics and other sources",
            mergedRounds.Count == 3 && ReferenceEquals(mergedRounds.Single(s => s.Id == ProviderId.Claude), fullClaude)
            && mergedCodex.Entries.Count == 1 && mergedCodex.Entries[0] == entryToken && mergedCodex.UsageAvailable && mergedCodex.UsageStart == fullCodex.UsageStart
            && mergedCodex.Plan == "Pro" && mergedCodex.Quotas[0].UsedPercent == 55
            && Near(IndicatorFillValues.Quota(new AppEntry { QuotaSource = ProviderId.Codex }, mergedRounds), .55));

        var siteA = new AppEntry { QuotaSource = ProviderId.Custom, Site = "https://a.example" };
        var siteB = new AppEntry { QuotaSource = ProviderId.Custom, Site = "https://b.example" };
        var oldA = new ProviderSnapshot(ProviderId.Custom) { Configurations = [siteA.ConfigurationKey], Quotas = [new("配额", 10, null, 0)] };
        var oldB = new ProviderSnapshot(ProviderId.Custom) { Configurations = [siteB.ConfigurationKey], Quotas = [new("配额", 20, null, 0)] };
        var freshB = new ProviderSnapshot(ProviderId.Custom) { Configurations = [siteB.ConfigurationKey], Quotas = [new("配额", 80, null, 0)] };
        var customMerged = ProviderRounds.MergeQuotas([oldA, oldB], [freshB]);
        check("Indicator fill: a fill-only merge never confuses two custom configurations that share a provider and no login key",
            customMerged.Count == 2
            && Near(IndicatorFillValues.Quota(siteA, customMerged), .1)
            && Near(IndicatorFillValues.Quota(siteB, customMerged), .8)
            && customMerged.All(snapshot => snapshot.Configurations.Count == 1));

        var cursorOld = new ProviderSnapshot(ProviderId.Cursor) { Quotas = [new("本月", 30, null, 0)], Entries = [entryToken], UsageAvailable = true };
        var cursorFresh = new ProviderSnapshot(ProviderId.Cursor) { Quotas = [new("本月", 40, null, 0)] };
        var restoredCodex = new ProviderSnapshot(ProviderId.Codex) { Quotas = [new("5 小时额度", 20, null, 300)], Entries = [entryToken], UsageAvailable = true, LastSeenAt = DateTimeOffset.UtcNow.AddHours(-3) };
        var cursorMerged = ProviderRounds.MergeQuotas([cursorOld], [cursorFresh]).Single();
        var restoredMerged = ProviderRounds.MergeQuotas([restoredCodex], [fillCodex]).Single();
        check("Indicator fill: a fill-only merge keeps neither Cursor billing tokens nor restored stale token entries as fresh",
            cursorMerged.Quotas[0].UsedPercent == 40 && cursorMerged.Entries.Count == 0 && !cursorMerged.UsageAvailable
            && restoredMerged.Quotas[0].UsedPercent == 55 && restoredMerged.Entries.Count == 0 && !restoredMerged.UsageAvailable);
    }
}
