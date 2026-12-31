using System.Text.Json;
using BrimDeck.Core;

// The collapsed panel that has not been used for a while (DeckSettings.Idle, IdleRest, IdleTimes).
internal static class IdleRestTests
{
    internal static void Run(Action<string, bool> check)
    {
        var old = JsonSerializer.Deserialize<DeckSettings>("{}")!; old.Normalize();
        var saved = JsonSerializer.Deserialize<DeckSettings>(JsonSerializer.Serialize(new DeckSettings { Idle = IdleBehavior.Fade, IdleAfter = 90, IdleTransparency = 45 }))!; saved.Normalize();
        var odd = new DeckSettings { Idle = (IdleBehavior)9, IdleAfter = 100_000, IdleTransparency = 100 }; odd.Normalize();
        var low = new DeckSettings { IdleAfter = -1, IdleTransparency = 0 }; low.Normalize();
        check("Idle is off unless chosen (older files too), survives a save, and what is out of range is brought back into it",
            old is { Idle: IdleBehavior.Normal, IdleAfter: 30, IdleTransparency: 60 } && saved is { Idle: IdleBehavior.Fade, IdleAfter: 90, IdleTransparency: 45 }
            && odd is { Idle: IdleBehavior.Normal, IdleAfter: 3600, IdleTransparency: 80 } && low is { IdleAfter: 3, IdleTransparency: 10 });

        var plain = new DeckSettings { Style = CompactStyle.Notch, Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Occupied = WindowBehavior.Normal };
        var line = plain.Copy(); line.Idle = IdleBehavior.Line; var fade = plain.Copy(); fade.Idle = IdleBehavior.Fade;
        check("Only the indicator chosen for it lets the indicator show, and only fading makes the panel see-through",
            !plain.IndicatorMayShow && line.IndicatorMayShow && !fade.IndicatorMayShow && !plain.SeeThrough && !line.SeeThrough && fade.SeeThrough);

        var steps = IdleTimes.Steps; var gaps = steps.Zip(steps.Skip(1), (a, b) => b - a).ToList();
        check("The times run from 3 seconds to an hour, ever further apart, through seconds, tens, half minutes and minutes",
            steps[0] == 3 && steps[^1] == 3600 && gaps.All(gap => gap > 0) && gaps.Zip(gaps.Skip(1), (a, b) => a <= b).All(holds => holds)
            && new[] { 1, 10, 30, 60, 300 }.All(gaps.Contains) && steps.Contains(IdleTimes.Default));
        check("A time between two of them takes the nearest, and one beyond them the last",
            IdleTimes.Nearest(24) == 20 && IdleTimes.Nearest(26) == 30 && IdleTimes.Nearest(100) == 90 && IdleTimes.Nearest(0) == 3 && IdleTimes.Nearest(1e9) == 3600
            && steps.Select((step, i) => IdleTimes.IndexOf(step) == i).All(holds => holds));
        check("A minute and more is written in minutes, an hour too",
            !IdleTimes.InMinutes(50) && IdleTimes.InMinutes(60) && IdleTimes.Amount(50) == "50" && IdleTimes.Amount(60) == "1" && IdleTimes.Amount(90) == "1.5" && IdleTimes.Amount(3600) == "60");
        check("A typed time is read with its unit, and without one in the unit shown",
            IdleTimes.Parse("45", false) == 45 && IdleTimes.Parse("2", true) == 120 && IdleTimes.Parse("1.5 分钟", false) == 90 && IdleTimes.Parse("20秒", true) == 20
            && IdleTimes.Parse("３ min", false) == 180 && IdleTimes.Parse("10 s", true) == 10 && IdleTimes.Parse("很久", false) is null && IdleTimes.Parse("分钟", false) is null);

        var rest = new IdleRest(); rest.Follow("notch", 1000);
        bool early = !rest.Rest(false, 5, 5999) && rest.Left(5, 5999) == 1, due = rest.Rest(false, 5, 6000) && rest.Active, once = !rest.Rest(false, 5, 20_000);
        check("It begins once the time is up, and once", early && due && once);
        check("The same answer of the rules ends nothing; another one ends it and counts anew",
            !rest.Follow("notch", 21_000) && rest.Active && rest.Follow("line", 22_000) && !rest.Active && rest.Left(5, 22_000) == 5000 && !rest.Follow("notch", 23_000) && rest.Left(5, 23_000) == 5000);
        check("The same answer while it counts does not count anew", !rest.Follow("notch", 25_000) && rest.Left(5, 25_000) == 3000);
        bool held = !rest.Rest(true, 5, 40_000) && !rest.Rest(false, 5, 44_999), after = rest.Rest(false, 5, 45_000);
        check("In use, it does not begin, and the counting starts from the end of that", held && after);
        check("A use ends it, says so once, and counts anew", rest.Use(50_000) && !rest.Active && !rest.Use(51_000) && !rest.Rest(false, 5, 55_999) && rest.Rest(false, 5, 56_000));

        // The panel hidden for it alone, and opened over it or over the user's hiding.
        var hidden = new HiddenPanel();
        check("Hidden for going unused as well as by the user, it stays hidden without the first", hidden.Hides(PanelHiding.Idle) && hidden.Hides(PanelHiding.Idle | PanelHiding.User) && hidden.Hides(PanelHiding.User) && !hidden.Hides(PanelHiding.None));
        var dodge = new PointerDodge(); var own = new DipRect(1000, 0, 300, 48); dodge.Take(own);
        check("The pointer that brings an unused panel back can take it straight to the indicator", dodge.Active && dodge.Own == own && !dodge.Check(1010, 40, new DipRect(1060, 0, 180, 9), false, true, 1, 0) && dodge.Active);
    }
}
