using System.Globalization;
using System.Text;

namespace BrimDeck.Core;

// What the collapsed panel does once it has not been used for a while (DeckSettings.Idle). Normal leaves it as it is.
public enum IdleBehavior { Normal, Fade, Line, Hide }

// Whether the collapsed panel has gone unused for the time chosen (DeckSettings.IdleAfter), so that what is chosen for it applies.
// The window rules decide the style first and this comes on top of it: a use brings back the style they call for at that moment, and
// so does a new answer of theirs (Follow). It holds no timers: the window asks it when the time is up (MainWindow.Idle.cs).
public sealed class IdleRest
{
    // The panel has gone unused long enough.
    public bool Active { get; private set; }
    private long _since;
    private object? _calledFor;

    // calledFor: everything that decides the style apart from this. The same as before changes nothing, not even the counting; anything
    // else ends it and starts the counting anew. Returns whether Active ended.
    public bool Follow(object calledFor, long now)
    {
        if (Equals(calledFor, _calledFor)) return false;
        _calledFor = calledFor;
        return Use(now);
    }

    // The panel is used: the counting starts anew. Returns whether Active ended.
    public bool Use(long now)
    {
        bool was = Active;
        Active = false; _since = now;
        return was;
    }

    // busy: the panel is in use at this moment, which counts as a use. Returns whether Active began.
    public bool Rest(bool busy, int seconds, long now)
    {
        if (busy) { if (!Active) _since = now; return false; }
        if (Active || Left(seconds, now) > 0) return false;
        Active = true;
        return true;
    }

    // Until the time is up, in milliseconds.
    public long Left(int seconds, long now) => Math.Max(0, _since + seconds * 1000L - now);
}

// The times the panel may go unused before DeckSettings.Idle applies, in seconds: close together where they are short and further apart
// where they are long, up to an hour.
public static class IdleTimes
{
    public const int Default = 30;
    public static readonly IReadOnlyList<int> Steps =
    [
        .. Range(5, 20, 1), .. Range(30, 60, 10), .. Range(90, 300, 30), .. Range(360, 900, 60), .. Range(1200, 3600, 300)
    ];
    private static IEnumerable<int> Range(int from, int to, int step) { for (int at = from; at <= to; at += step) yield return at; }

    // The place of the step nearest to a time.
    public static int IndexOf(double seconds)
    {
        int best = 0;
        for (int i = 1; i < Steps.Count; i++) if (Math.Abs(Steps[i] - seconds) < Math.Abs(Steps[best] - seconds)) best = i;
        return best;
    }
    public static int Nearest(double seconds) => Steps[IndexOf(seconds)];

    // A minute and more is written in minutes, never in hours.
    public static bool InMinutes(int seconds) => seconds >= 60;
    public static string Amount(int seconds) => (InMinutes(seconds) ? seconds / 60d : seconds).ToString("0.#", CultureInfo.InvariantCulture);

    // A typed time in seconds, null when it is none. A number without a unit is in the unit shown (minutes).
    public static double? Parse(string? typed, bool minutes)
    {
        string text = (typed ?? "").Normalize(NormalizationForm.FormKC).Trim();
        foreach (var (unit, isMinutes) in Units)
        {
            if (!text.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) continue;
            text = text[..^unit.Length]; minutes = isMinutes;
            break;
        }
        return TypedNumber.Parse(text) is { } number ? minutes ? number * 60 : number : null;
    }
    // The longer ones first, as one may end with another.
    private static readonly (string Unit, bool Minutes)[] Units =
        [("分钟", true), ("分", true), ("秒钟", false), ("秒", false), ("minutes", true), ("minute", true), ("min", true), ("m", true), ("seconds", false), ("second", false), ("sec", false), ("s", false)];
}
