namespace BrimDeck.Core;

// The share the indicator's inner fill shows (DeckSettings.IndicatorFill), 0 to 1, or null while its source has no reading.
// Every source reads what the panel already keeps: the player's timeline, the installed applications' quotas, the system
// monitor's snapshot and the devices' batteries. Kept apart from the window so each rule is checked without one.
public static class IndicatorFillValues
{
    // A track's position against its length; no timeline (a live stream, a player that gives none) shows nothing.
    public static double? Music(TimeSpan position, TimeSpan duration)
        => duration > TimeSpan.Zero && double.IsFinite(position.TotalSeconds) ? Math.Clamp(position.TotalSeconds / duration.TotalSeconds, 0, 1) : null;

    // The highest used share among every quota of the enabled applications, 0 to 1. Quotas without a share (a balance with no
    // target) are left out; an application with none gives no figure. The share is always the used one, whatever the rings show.
    public static double? Quota(IReadOnlyList<AppEntry> apps, IReadOnlyList<ProviderSnapshot> snapshots)
    {
        double? highest = null;
        foreach (var app in apps)
        {
            var snapshot = DashboardUsage.Quota(app, snapshots);
            foreach (var metric in snapshot.Metrics)
                if (QuotaRing.Used(metric, app) is { } used && double.IsFinite(used))
                    highest = highest is { } top ? Math.Max(top, used) : used;
        }
        return highest is { } share ? Math.Clamp(share / 100, 0, 1) : null;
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
            IndicatorFillSource.Gpu => snapshot.Gpu.TryGet(out var gpu) ? Math.Clamp(gpu.Usage, 0, 1) : null,
            IndicatorFillSource.Storage => Storage.System(snapshot.Storage, Storage.WindowsLetter) is { } drive ? Math.Clamp(drive.UsedFraction, 0, 1) : null,
            IndicatorFillSource.Battery => snapshot.Battery.TryGet(out var battery) ? Math.Clamp(battery.Percent / 100, 0, 1) : null,
            _ => null
        };
    }

    // The lowest charge of the devices, 0 to 1 (earbuds count by their lowest bud, not the case: DeviceBattery.Lowest). Null
    // while no device reports one.
    public static double? Devices(IEnumerable<DeviceBattery> devices)
    {
        int? lowest = null;
        foreach (var device in devices)
            if (device.Lowest is { } percent) lowest = lowest is { } low ? Math.Min(low, percent) : percent;
        return lowest is { } charge ? Math.Clamp(charge / 100d, 0, 1) : null;
    }
}
