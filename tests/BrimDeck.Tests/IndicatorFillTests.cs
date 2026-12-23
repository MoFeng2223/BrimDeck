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
        check("Indicator fill: one device's charge is its own (earbuds by their lowest bud) and none without a reading",
            Near(IndicatorFillValues.DeviceCharge(buds), .35)
            && Near(IndicatorFillValues.DeviceCharge(mouse), .82)
            && IndicatorFillValues.DeviceCharge(noReading) is null);
        ServiceChecks(check).GetAwaiter().GetResult();
    }

    private static async Task ServiceChecks(Action<string, bool> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "bd-fill-quota-" + Guid.NewGuid().ToString("N"));
        try
        {
            var handler = new FillWeb();
            var secrets = new FillSecrets();
            var locations = DataLocations.Resolve(Path.Combine(root, "home"), Path.Combine(root, "roam"), Path.Combine(root, "local"), null, "");
            using var http = new HttpClient(handler);
            using var service = new UsageService(new FillDesktop(), locations, http, secrets: secrets);
            var siteA = new AppEntry { QuotaSource = ProviderId.Custom, Script = """async function fetchUsage(ctx) { await ctx.http.get("https://a.test/usage"); return [{ title: "配额", percent: 25 }]; }""" };
            var siteB = new AppEntry { QuotaSource = ProviderId.Custom, Script = """async function fetchUsage(ctx) { await ctx.http.get("https://b.test/usage"); return [{ title: "配额", percent: 60 }]; }""" };
            var readA = await service.RefreshFillQuotasAsync([siteA]);
            handler.Uris.Clear();
            var readB = await service.RefreshFillQuotasAsync([siteB]);
            bool onlyB = handler.Uris.Contains("https://b.test/usage") && !handler.Uris.Contains("https://a.test/usage");
            static bool Near(double? value, double expected) => value is { } got && Math.Abs(got - expected) < 1e-9;
            handler.Uris.Clear();
            var offlineGrok = new AppEntry { QuotaSource = ProviderId.GrokBot, QuotaOnline = false };
            var grok = await service.RefreshFillQuotasAsync([offlineGrok]);
            bool grokLocalOnly = handler.Uris.Count == 0 && grok.Any(snapshot => snapshot.Configurations.Contains(ProviderCatalog.LocalQuota));
            check("Indicator fill: the sidecar reads only the chosen custom application, and offline Grok Bot makes no online request",
                Near(IndicatorFillValues.Quota(siteA, readA), .25) && Near(IndicatorFillValues.Quota(siteB, readB), .6)
                && onlyB && grokLocalOnly);
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            bool cancelledBeforeRead = false; int callsBefore = handler.Uris.Count;
            try { await service.RefreshFillQuotasAsync([siteB], cancelled.Token); }
            catch (OperationCanceledException) { cancelledBeforeRead = true; }
            check("Indicator fill: a revoked sidecar read waiting for the usage lock sends no requests after revocation",
                cancelledBeforeRead && handler.Uris.Count == callsBefore);
        }
        finally { try { Directory.Delete(root, recursive: true); } catch (IOException) { } }
    }

    private sealed class FillDesktop : IDesktopSources
    {
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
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
