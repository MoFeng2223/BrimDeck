namespace BrimDeck.Core;

// The share the indicator's inner fill shows (DeckSettings.IndicatorFill), 0 to 1, or null while its source has no reading.
// Every source reads what the panel already keeps: the player's timeline, one chosen application's quota, the system monitor's
// snapshot and one chosen device's battery. Kept apart from the window so each rule is checked without one.
public static class IndicatorFillValues
{
    // A track's position against its length; no timeline (a live stream, a player that gives none) shows nothing.
    public static double? Music(TimeSpan position, TimeSpan duration)
        => duration > TimeSpan.Zero && double.IsFinite(position.TotalSeconds) ? Math.Clamp(position.TotalSeconds / duration.TotalSeconds, 0, 1) : null;

    // The application whose quota the fill shows among the enabled ones: the chosen application (DeckSettings.IndicatorFillApp)
    // while it is enabled, otherwise the first enabled one (also when nothing is chosen). Chosen by identity, never by which
    // application is used the most.
    public static AppEntry? QuotaApp(IReadOnlyList<AppEntry> apps, Guid? chosen)
        => chosen is { } id ? apps.FirstOrDefault(app => app.InstanceId == id) ?? apps.FirstOrDefault() : apps.FirstOrDefault();

    // One application's used share, 0 to 1: the quota its single ring shows (QuotaRing.PrimaryMetric: the quota chosen for the
    // ring, else the account balance, else its most used quota), always as used whatever the rings show (QuotaRing.Used).
    // Null while the application's source reports no share.
    public static double? Quota(AppEntry app, IReadOnlyList<ProviderSnapshot> snapshots)
    {
        var snapshot = DashboardUsage.Quota(app, snapshots);
        return QuotaRing.PrimaryMetric(snapshot, app) is { } metric && QuotaRing.Used(metric, app) is { } used && double.IsFinite(used)
            ? Math.Clamp(used / 100, 0, 1) : null;
    }

    // The system monitor's share for a source that reads one: the processor, the memory in use, the graphics adapter, the
    // drive that holds Windows, or the machine's own battery. Null until the snapshot has that reading (or without one).
    public static double? Monitor(IndicatorFillSource source, MonitorSnapshot? snapshot)
    {
        if (snapshot is null) return null;
        return source switch
        {
            IndicatorFillSource.Cpu => snapshot.Cpu.TryGet(out var cpu) ? Math.Clamp(cpu.Usage, 0, 1) : null,
            IndicatorFillSource.Memory => snapshot.Memory.TryGet(out var memory) ? Math.Clamp(memory.UsedFraction, 0, 1) : null,
            IndicatorFillSource.Gpu => snapshot.Gpu.TryGet(out var gpu) && !gpu.NoReadings ? Math.Clamp(gpu.Usage, 0, 1) : null,
            IndicatorFillSource.Storage => Storage.System(snapshot.Storage, Storage.WindowsLetter, fallback: false) is { } drive ? Math.Clamp(drive.UsedFraction, 0, 1) : null,
            IndicatorFillSource.Battery => snapshot.Battery.TryGet(out var battery) ? Math.Clamp(battery.Percent / 100, 0, 1) : null,
            _ => null
        };
    }

    // The device whose charge the fill shows among the connected ones: the chosen device (DeckSettings.IndicatorFillDevice, by
    // DeviceBattery.Key) while it is connected, otherwise the first connected device while nothing is chosen. A chosen device
    // that is away gives none, so another device's charge never shows in its place. A reading kept from the last time while the
    // devices are read again (DeviceBattery.Earlier) is not a reading now and gives none either.
    public static DeviceBattery? Device(IReadOnlyList<DeviceBattery> devices, string? chosen)
    {
        bool pick = chosen is { Length: > 0 };
        foreach (var device in devices)
        {
            if (device.Earlier) continue;
            if (!pick || device.Key == chosen) return device;
        }
        return null;
    }

    // One device's charge, 0 to 1 (earbuds count by their lowest bud, not the case: DeviceBattery.Lowest). Null while the
    // device reports none.
    public static double? DeviceCharge(DeviceBattery device)
        => device.Lowest is { } percent ? Math.Clamp(percent / 100d, 0, 1) : null;
}
