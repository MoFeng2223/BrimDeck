namespace BrimDeck.Core;

// The time zone BrimDeck shows times in and tells days apart by (DeckSettings.TimeZone): Windows' own, or one the user chose.
// The clock, the planner and its reminders, the notices, the clipboard and the files, the usage statistics, the applications'
// off-peak hours and a theme's day and night all read the time here, so that they agree. DateTime.Now,
// DateTimeOffset.LocalDateTime and ToLocalTime always mean Windows' zone and are kept for what is tied to this PC or to a real
// moment: logs, the names of backups and of data set aside, and the times other programs write. Weather is shown in its city's
// own time (WeatherClock), and a day a service counts is the service's.
//
// A wall time from here is a DateTime of Kind Unspecified. Turn it back into a moment with Moment, never with new DateTimeOffset
// or an implicit conversion, which would read it in Windows' zone.
public static class DeckTime
{
    private static volatile TimeZoneInfo? _chosen;

    // The chosen zone; Windows' own while none is chosen.
    public static TimeZoneInfo Zone => _chosen ?? TimeZoneInfo.Local;
    public static DateTimeOffset Now => DateTimeOffset.UtcNow.Here();
    // The wall time now and the day it is.
    public static DateTime Clock => Now.DateTime;
    public static DateTime Today => Clock.Date;

    // Takes the zone of the settings: an id from Normalize, "" for Windows' own.
    public static void Use(string? id) => _chosen = Find(id);

    // The id as it is kept: "" to follow Windows, also for a zone this PC does not know.
    public static string Normalize(string? id) => Find(id)?.Id ?? "";

    public static DateTimeOffset Here(this DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, Zone);
    public static DateTime Wall(this DateTimeOffset time) => time.Here().DateTime;

    // The moment a wall time names in the zone. One the clock skips is taken as an hour later, and the first of one that comes twice,
    // so a day whose midnight comes twice starts at the first.
    public static DateTimeOffset Moment(DateTime wall) => Moment(wall, Zone);
    public static DateTimeOffset Moment(DateTime wall, TimeZoneInfo zone)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(wall)) wall = wall.AddHours(1);
        return new DateTimeOffset(wall, zone.IsAmbiguousTime(wall) ? zone.GetAmbiguousTimeOffsets(wall).Max() : zone.GetUtcOffset(wall));
    }

    // The moment after another at which what goes by the clock changes: state is what it is at a wall time, and next the wall time of
    // its next change after one, null when there is none. Where the clocks are set forward or back on the way, the change can come
    // with that, as the clock passes over a time or comes to an earlier one again.
    public static DateTimeOffset? NextChange<T>(DateTimeOffset after, Func<DateTime, T> state, Func<DateTime, DateTime?> next)
    {
        var from = after.Here();
        while (next(from.DateTime) is { } wall)
        {
            var moment = from + (wall - from.DateTime);
            if (Zone.GetUtcOffset(moment) == from.Offset) return moment.Here();
            var set = ClocksSet(from, moment);
            if (!EqualityComparer<T>.Default.Equals(state(set.DateTime), state(from.DateTime))) return set;
            from = set;
        }
        return null;
    }
    // The first moment after one that has another offset than it, up to a later one that has.
    private static DateTimeOffset ClocksSet(DateTimeOffset before, DateTimeOffset after)
    {
        long low = before.UtcTicks, high = after.UtcTicks;
        while (high - low > 1)
        {
            long middle = low + (high - low) / 2;
            if (Zone.GetUtcOffset(new DateTimeOffset(middle, TimeSpan.Zero)) == before.Offset) low = middle; else high = middle;
        }
        return new DateTimeOffset(high, TimeSpan.Zero).Here();
    }

    private static TimeZoneInfo? Find(string? id)
        => !string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out var zone) ? zone : null;
}
