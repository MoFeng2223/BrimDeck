using System.Globalization;
using System.Text.Json.Serialization;

namespace BrimDeck.Core;

// The kinds of reading with a warning and a critical level of their own. A core column goes by Cpu, a graphics engine by Gpu, and a
// drive's space and busy share both by Storage.
public enum MonitorLimit { Cpu, CpuTemperature, Gpu, GpuTemperature, Vram, Memory, Storage, StorageTemperature, Download, Upload }

// What the user chose for one kind: a level's number (percent, °C or MB/s) and color ("#RRGGBB"), each null for the usual one.
public sealed record MonitorLimitChoice(double? Warning = null, double? Critical = null, string? WarningColor = null, string? CriticalColor = null)
{
    [JsonIgnore] public bool HasNumbers => Warning is not null || Critical is not null;
    [JsonIgnore] public bool IsUsual => this == Usual;
    public static readonly MonitorLimitChoice Usual = new();
}

// From which number each kind of reading takes its warning and its critical color, and those colors. Without a choice the usual numbers
// hold (ReadingLevels, Temperatures), and the colors are the ones set for all readings (DeckSettings.CompactWarningColor).
// The critical number is always above the warning one.
public sealed class MonitorLimits
{
    // Shared by everything drawn without settings; never changed.
    public static readonly MonitorLimits Standard = new();
    public static readonly IReadOnlyList<MonitorLimit> Kinds = Enum.GetValues<MonitorLimit>();

    public MonitorLimitChoice? Cpu { get; set; }
    public MonitorLimitChoice? CpuTemperature { get; set; }
    public MonitorLimitChoice? Gpu { get; set; }
    public MonitorLimitChoice? GpuTemperature { get; set; }
    public MonitorLimitChoice? Vram { get; set; }
    public MonitorLimitChoice? Memory { get; set; }
    public MonitorLimitChoice? Storage { get; set; }
    public MonitorLimitChoice? StorageTemperature { get; set; }
    public MonitorLimitChoice? Download { get; set; }
    public MonitorLimitChoice? Upload { get; set; }

    public MonitorLimitChoice Get(MonitorLimit kind) => kind switch
    {
        MonitorLimit.CpuTemperature => CpuTemperature, MonitorLimit.Gpu => Gpu, MonitorLimit.GpuTemperature => GpuTemperature, MonitorLimit.Vram => Vram,
        MonitorLimit.Memory => Memory, MonitorLimit.Storage => Storage, MonitorLimit.StorageTemperature => StorageTemperature,
        MonitorLimit.Download => Download, MonitorLimit.Upload => Upload, _ => Cpu
    } ?? MonitorLimitChoice.Usual;
    public void Set(MonitorLimit kind, MonitorLimitChoice? choice)
    {
        if (choice?.IsUsual == true) choice = null;
        switch (kind)
        {
            case MonitorLimit.CpuTemperature: CpuTemperature = choice; break;
            case MonitorLimit.Gpu: Gpu = choice; break;
            case MonitorLimit.GpuTemperature: GpuTemperature = choice; break;
            case MonitorLimit.Vram: Vram = choice; break;
            case MonitorLimit.Memory: Memory = choice; break;
            case MonitorLimit.Storage: Storage = choice; break;
            case MonitorLimit.StorageTemperature: StorageTemperature = choice; break;
            case MonitorLimit.Download: Download = choice; break;
            case MonitorLimit.Upload: Upload = choice; break;
            default: Cpu = choice; break;
        }
    }

    // The usual numbers, and the greatest the critical one can be set to.
    public static (double Warning, double Critical, double Most) Usual(MonitorLimit kind) => kind switch
    {
        MonitorLimit.CpuTemperature => (Temperatures.CpuWarning, Temperatures.CpuCritical, 115),
        MonitorLimit.GpuTemperature => (Temperatures.GpuWarning, Temperatures.GpuCritical, 115),
        MonitorLimit.StorageTemperature => (Temperatures.DiskWarning, Temperatures.DiskCritical, 100),
        MonitorLimit.Download or MonitorLimit.Upload => (ReadingLevels.ElevatedRate / 1e6, ReadingLevels.CriticalRate / 1e6, 2000),
        _ => (ReadingLevels.ElevatedShare * 100, ReadingLevels.CriticalShare * 100, 100)
    };
    public double Warning(MonitorLimit kind) => Get(kind).Warning ?? Usual(kind).Warning;
    public double Critical(MonitorLimit kind) => Get(kind).Critical ?? Usual(kind).Critical;

    // A choice with one number changed: the other one gives way where they would meet, and a number back at the usual one is no choice.
    public static MonitorLimitChoice With(MonitorLimit kind, MonitorLimitChoice choice, bool critical, double number)
    {
        var (usualWarning, usualCritical, most) = Usual(kind);
        double warning = choice.Warning ?? usualWarning, high = choice.Critical ?? usualCritical;
        if (critical) { high = Math.Clamp(number, 2, most); warning = Math.Min(warning, high - 1); }
        else { warning = Math.Clamp(number, 1, most - 1); high = Math.Max(high, warning + 1); }
        return choice with { Warning = warning == usualWarning ? null : warning, Critical = high == usualCritical ? null : high };
    }

    // The level of a share (0 to 1), of a temperature in °C and of a rate in bytes a second.
    public MemoryLevel OfShare(MonitorLimit kind, double share) => Level(kind, share, .01);
    public MemoryLevel OfTemperature(MonitorLimit kind, double celsius) => Level(kind, celsius, 1);
    public MemoryLevel OfRate(MonitorLimit kind, double bytesPerSecond) => Level(kind, bytesPerSecond, 1e6);
    // The number is taken to the reading's unit, not the other way round, so 29 % is reached at .29.
    private MemoryLevel Level(MonitorLimit kind, double value, double unit)
    {
        var choice = Get(kind); var (warning, critical, _) = Usual(kind);
        warning = choice.Warning ?? warning; critical = choice.Critical ?? critical;
        return value >= (unit == .01 ? critical / 100 : critical * unit) ? MemoryLevel.Critical
            : value >= (unit == .01 ? warning / 100 : warning * unit) ? MemoryLevel.Elevated : MemoryLevel.Normal;
    }
    // Memory goes by what is in use and by the commit charge, which has numbers of its own until the user sets memory's.
    public MemoryLevel OfMemory(MemorySample memory) => !Get(MonitorLimit.Memory).HasNumbers ? memory.Level
        : OfShare(MonitorLimit.Memory, Math.Max(memory.UsedFraction, memory.CommitFraction));
    // A drive goes by the temperatures it gives itself until the user sets some.
    public MemoryLevel OfDisk(DiskTemperature disk) => !Get(MonitorLimit.StorageTemperature).HasNumbers ? Temperatures.OfDisk(disk) : OfTemperature(MonitorLimit.StorageTemperature, disk.Celsius);

    // Every color as drawn (the app moves them to read on the panel theme).
    public MonitorLimits Map(Func<string, string> drawn)
    {
        if (Kinds.All(kind => Get(kind) is { WarningColor: null, CriticalColor: null })) return this;
        var mapped = new MonitorLimits();
        foreach (var kind in Kinds)
        {
            var choice = Get(kind);
            mapped.Set(kind, choice with { WarningColor = choice.WarningColor is { } warning ? drawn(warning) : null, CriticalColor = choice.CriticalColor is { } critical ? drawn(critical) : null });
        }
        return mapped;
    }
    // What the panel is built from (part of its key); empty without a choice.
    [JsonIgnore] public string Key => string.Join(";", Kinds.Where(kind => !Get(kind).IsUsual).Select(kind =>
    { var c = Get(kind); return string.Create(CultureInfo.InvariantCulture, $"{kind},{c.Warning},{c.Critical},{c.WarningColor},{c.CriticalColor}"); }));
    // The choices are records and never change in place.
    public MonitorLimits Copy() => (MonitorLimits)MemberwiseClone();
    // Whole numbers within range and in order, colors "#RRGGBB"; anything else is the usual one.
    public void Normalize()
    {
        foreach (var kind in Kinds)
        {
            var choice = Get(kind);
            if (choice.IsUsual) { Set(kind, null); continue; }
            var next = new MonitorLimitChoice(null, null, Color(choice.WarningColor), Color(choice.CriticalColor));
            if (Number(choice.Warning) is { } warning) next = With(kind, next, false, warning);
            if (Number(choice.Critical) is { } critical) next = With(kind, next, true, critical);
            Set(kind, next);
        }
        static double? Number(double? value) => value is { } number && double.IsFinite(number) ? Math.Round(number) : null;
        static string? Color(string? value) => AppPresets.NormalizeColor(value) is { Length: > 0 } color ? color : null;
    }
}
