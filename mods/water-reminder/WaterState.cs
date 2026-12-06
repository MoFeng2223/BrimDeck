using System.Globalization;

namespace BrimDeck.WaterReminder;

internal enum WaterUnit { Sip, Cup, Milliliters }
internal enum ReminderMode { Off, Interval, FixedTimes }

internal sealed record WaterOptions(
    WaterUnit Unit = WaterUnit.Cup, int Goal = 1500, int SipAmount = 30, int CupAmount = 250, int CustomAmount = 100,
    ReminderMode Mode = ReminderMode.Interval, int IntervalMinutes = 60, string FixedTimes = "09:00, 13:00, 16:00",
    bool AutoReset = true, string ResetTime = "00:00")
{
    internal int DrinkAmount => Unit switch { WaterUnit.Sip => SipAmount, WaterUnit.Cup => CupAmount, _ => CustomAmount };
    internal string Format(int milliliters, bool chinese)
    {
        if (Unit == WaterUnit.Milliliters) return $"{milliliters} mL";
        double count = (double)milliliters / DrinkAmount;
        string unit = Unit == WaterUnit.Sip ? (chinese ? "口" : count == 1 ? "sip" : "sips")
            : (chinese ? "杯" : count == 1 ? "cup" : "cups");
        return $"{count:0.##} {unit}";
    }

    internal WaterOptions Normalize() => this with
    {
        Unit = Enum.IsDefined(Unit) ? Unit : WaterUnit.Cup,
        Mode = Enum.IsDefined(Mode) ? Mode : ReminderMode.Off,
        Goal = Math.Clamp(Goal, 1, 20_000),
        SipAmount = Math.Clamp(SipAmount, 1, 2_000),
        CupAmount = Math.Clamp(CupAmount, 1, 2_000),
        CustomAmount = Math.Clamp(CustomAmount, 1, 2_000),
        IntervalMinutes = Math.Clamp(IntervalMinutes, 1, 1440),
        FixedTimes = string.Join(", ", WaterSchedule.ParseTimes(FixedTimes)),
        ResetTime = WaterSchedule.TryTime(ResetTime, out var time) ? WaterSchedule.Format(time) : "00:00"
    };
}

internal sealed record Drink(int Amount, DateTimeOffset At, bool Reminded = false);

internal sealed record WaterData
{
    public WaterOptions Options { get; init; } = new();
    public DateOnly Day { get; init; }
    public Drink[] Drinks { get; init; } = [];
    public Drink? CarryoverDrink { get; init; }
    public DateTimeOffset FixedThrough { get; init; }
    public bool IntervalPending { get; init; }
    internal Drink? IntervalDrink => IntervalPending && (Drinks.LastOrDefault() ?? CarryoverDrink) is { Reminded: false } drink
        ? drink : null;
    internal int Total => Drinks.Sum(drink => drink.Amount);
    internal double Progress => Math.Min(100, 100d * Total / Options.Goal);

    internal WaterData Roll(DateTimeOffset now, TimeZoneInfo zone)
    {
        var day = WaterSchedule.DayAt(now, Options.ResetTime, zone);
        if (day <= Day) return this;
        if (!Options.AutoReset) return this with { Day = day };
        // The reset clears the daily tally. A pending interval still measures from the drink that started it.
        var carryover = Options.Mode == ReminderMode.Interval ? IntervalDrink : null;
        return this with { Day = day, Drinks = [], CarryoverDrink = carryover, IntervalPending = carryover is not null };
    }

    internal WaterData FinishInterval()
    {
        if (Drinks.Length == 0) return this with { CarryoverDrink = null, IntervalPending = false };
        var drinks = (Drink[])Drinks.Clone();
        drinks[^1] = drinks[^1] with { Reminded = true };
        return this with { Drinks = drinks, CarryoverDrink = null, IntervalPending = false };
    }

    internal WaterData Reset(DateTimeOffset now, TimeZoneInfo zone) =>
        this with { Day = WaterSchedule.DayAt(now, Options.ResetTime, zone), Drinks = [], CarryoverDrink = null,
            FixedThrough = now, IntervalPending = false };
}

internal static class WaterSchedule
{
    private static readonly char[] Separators = [',', '，', ';', '；', '\n', '\r', '、'];
    internal static bool TryTime(string? text, out TimeOnly time) => TimeOnly.TryParseExact(text?.Trim(), ["H:mm", "HH:mm"],
        CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    internal static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    internal static IReadOnlyList<string> ParseTimes(string? text) =>
        (text ?? "").Split(Separators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(value => TryTime(value, out var time) ? (TimeOnly?)time : null)
            .OfType<TimeOnly>().Distinct().Order().Take(24).Select(Format).ToArray();

    internal static bool ValidTimes(string text)
    {
        var values = text.Split(Separators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return values.Length <= 24 && values.All(value => TryTime(value, out _));
    }

    private static DateTimeOffset LocalInstant(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        DateTime wall = day.ToDateTime(time, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(wall)) wall = wall.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(wall) ? zone.GetAmbiguousTimeOffsets(wall).Max() : zone.GetUtcOffset(wall);
        return new(wall, offset);
    }

    internal static DateOnly DayAt(DateTimeOffset now, string reset, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        TryTime(reset, out var time);
        return now < LocalInstant(today, time, zone) ? today.AddDays(-1) : today;
    }

    internal static DateTimeOffset? LatestFixed(WaterData state, DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var floor = now.AddMinutes(-10);
        var scheduled = ParseTimes(state.Options.FixedTimes).Select(text => TimeOnly.ParseExact(text, "HH:mm", CultureInfo.InvariantCulture))
            .SelectMany(time => new[] { LocalInstant(today, time, zone), LocalInstant(today.AddDays(-1), time, zone) });
        return scheduled.Where(time => time <= now && time >= floor && time > state.FixedThrough).Select(time => (DateTimeOffset?)time).Max();
    }

    internal static DateTimeOffset? AfterDrink(WaterData state) =>
        state.IntervalDrink?.At.AddMinutes(state.Options.IntervalMinutes);
}
