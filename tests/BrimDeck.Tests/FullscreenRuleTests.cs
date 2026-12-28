using System.Text.Json;
using BrimDeck.Core;

internal static class FullscreenRuleTests
{
    internal static void Run(Action<string, bool> check)
    {
        var byName = new FullscreenRule("Sahhpire");
        var byPath = new FullscreenRule("Other", @"F:\Apps\Sahhpire\Sahhpire.exe");
        check("Fullscreen rule matches process name (case- and .exe-insensitive) and path (either slash, with name fallback)",
            ScreenPolicy.Matches(byName, "sahhpire", "") && ScreenPolicy.Matches(byName, "Sahhpire.exe", "")
            && ScreenPolicy.Matches(new FullscreenRule("Sahhpire.exe"), "Sahhpire", "") && !ScreenPolicy.Matches(byName, "Sahhpire2", "")
            && ScreenPolicy.Matches(byPath, "unrelated", @"f:\apps\sahhpire\SAHHPIRE.EXE") && ScreenPolicy.Matches(byPath, "unrelated", "F:/Apps/Sahhpire/Sahhpire.exe")
            && ScreenPolicy.Matches(byPath, "Other", null) && !ScreenPolicy.Matches(byPath, "unrelated", @"F:\Other\Sahhpire.exe"));

        var global = new DeckSettings();
        var exempt = new FullscreenRule("Sahhpire") { Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal };
        var blanket = new DeckSettings { FullscreenRules = [exempt] };
        var mixed = new DeckSettings { FullscreenRules = [new FullscreenRule("Sahhpire") { Maximized = WindowBehavior.Hide }] };
        check("App rules override global behaviors per context while leaving Follow and Desktop on global/normal",
            global.Behavior(ScreenContext.Maximized) == WindowBehavior.Line && global.Behavior(ScreenContext.Borderless) == WindowBehavior.Hide && global.Behavior(ScreenContext.Desktop) == WindowBehavior.Normal
            && blanket.Behavior(ScreenContext.Maximized, "sahhpire", "") == WindowBehavior.Normal && blanket.Behavior(ScreenContext.Borderless, "Sahhpire", @"F:\x\Sahhpire.exe") == WindowBehavior.Normal
            && blanket.Behavior(ScreenContext.Borderless, "Other", "") == WindowBehavior.Hide
            && mixed.Behavior(ScreenContext.Maximized, "Sahhpire") == WindowBehavior.Hide && mixed.Behavior(ScreenContext.Borderless, "Sahhpire") == WindowBehavior.Hide
            && mixed.Behavior(ScreenContext.Desktop, "Sahhpire") == WindowBehavior.Normal);

        var ordinary = new DeckSettings
        {
            AlwaysOnTop = false, Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Line,
            FullscreenRules = [new FullscreenRule("Sahhpire") { Maximized = WindowBehavior.Line }]
        };
        check("A non-topmost panel follows global and per-app rules, including background fullscreen",
            ordinary.Behavior(ScreenContext.Maximized) == WindowBehavior.Normal && ordinary.Behavior(ScreenContext.Borderless) == WindowBehavior.Line
            && ordinary.Behavior(ScreenContext.Maximized, "Sahhpire") == WindowBehavior.Line
            && ordinary.Behavior(ScreenContext.BackgroundFullscreen, "Sahhpire", "", ScreenContext.Maximized) == WindowBehavior.Line
            && ordinary.Behavior(ScreenContext.Maximized, "Other") == WindowBehavior.Normal);

        // 1.3.0 migration compatibility: pre-1.3.0 non-topmost settings keep Normal in the global rules.
        var before = SettingsMigrations.Read("""{"AppVersion":"1.2.5","AlwaysOnTop":false,"Maximized":1,"Borderless":2,"Exclusive":2}""", new Version(1, 3, 0), out _);
        var beforeDefaults = SettingsMigrations.Read("""{"AppVersion":"1.2.5","AlwaysOnTop":false}""", new Version(1, 3, 0), out _);
        var above = SettingsMigrations.Read("""{"AppVersion":"1.2.5","Maximized":1,"Borderless":2,"Exclusive":0}""", new Version(1, 3, 0), out _);
        var later = SettingsMigrations.Read("""{"AppVersion":"1.3.0","AlwaysOnTop":false,"Maximized":1}""", new Version(1, 3, 0), out _);
        check("1.3.0 migration keeps pre-1.3.0 ordinary panels Normal while preserving topmost and post-1.3.0 rules",
            !before.AlwaysOnTop && before.Maximized == WindowBehavior.Normal && before.Borderless == WindowBehavior.Normal
            && beforeDefaults.Maximized == WindowBehavior.Normal && beforeDefaults.Borderless == WindowBehavior.Normal
            && above.AlwaysOnTop && above.Maximized == WindowBehavior.Line && above.Borderless == WindowBehavior.Hide
            && later.Maximized == WindowBehavior.Line && JsonSerializer.Deserialize<DeckSettings>("{}")!.AlwaysOnTop);

        // Serialization and legacy FullscreenExceptions migration.
        var saved = JsonSerializer.Deserialize<DeckSettings>("""{"FullscreenRules":[{"Name":"Sahhpire","Path":"","Maximized":2,"Borderless":null}]}""")!;
        saved.Normalize();
        var legacy = JsonSerializer.Deserialize<DeckSettings>("""{"FullscreenExceptions":[{"Name":"Sahhpire","Path":"D:\\Sapphire\\Sapphire.exe"}]}""")!;
        legacy.Normalize();
        check("Fullscreen rules round-trip and legacy FullscreenExceptions migrate to Normal rules",
            saved.FullscreenRules is [var round] && round.Name == "Sahhpire" && round.Maximized == WindowBehavior.Hide && round.Borderless is null
            && legacy.FullscreenRules is [var moved] && moved.Name == "Sahhpire" && moved.Maximized == WindowBehavior.Normal && moved.Borderless == WindowBehavior.Normal && moved.Occupied is null
            && legacy.FullscreenExceptions.Count == 0 && legacy.Behavior(ScreenContext.Borderless, "Sapphire", @"D:\Sapphire\Sapphire.exe") == WindowBehavior.Normal);

        var settings = new DeckSettings
        {
            FullscreenRules = [new(" Sahhpire ", @"F:\Apps\Sahhpire\Sahhpire.EXE"), new("sahhpire", @"f:\apps\sahhpire\sahhpire.exe"), new("", ""), new("", @"F:\Apps\Other\Other.exe")]
        };
        settings.Normalize();
        var copy = settings.Copy(); copy.FullscreenRules.Add(new FullscreenRule("Extra"));
        var many = new DeckSettings { FullscreenRules = Enumerable.Range(0, 40).Select(i => new FullscreenRule("App" + i)).ToList() };
        many.Normalize();
        check("Normalization deduplicates, drops empty rules, derives path-only names, caps count and isolates copies",
            settings.FullscreenRules.Count == 2 && settings.FullscreenRules[0] is { Name: "Sahhpire", Maximized: null } && settings.FullscreenRules[1] is { Name: "Other" }
            && copy.FullscreenRules.Count == 3 && many.FullscreenRules.Count == AppPresets.MaximumFullscreenExceptions);

        ScreenReading desktop = new(ScreenContext.Desktop, "app", "p"), maximized = new(ScreenContext.Maximized, "app", "p");
        check("WhatChanged ranks context above app above none",
            ScreenPolicy.WhatChanged(maximized, desktop with { App = "other", Path = "q" }) == ScreenPolicy.ForegroundChange.Context
            && ScreenPolicy.WhatChanged(maximized, maximized with { App = "other" }) == ScreenPolicy.ForegroundChange.App
            && ScreenPolicy.WhatChanged(maximized, maximized with { Path = "q" }) == ScreenPolicy.ForegroundChange.App
            && ScreenPolicy.WhatChanged(desktop, desktop) == ScreenPolicy.ForegroundChange.None);
        check("WhatChanged compares with what the panel read for itself between two polls as well",
            ScreenPolicy.WhatChanged(desktop, desktop, desktop with { Context = ScreenContext.Borderless }) == ScreenPolicy.ForegroundChange.Context
            && ScreenPolicy.WhatChanged(maximized, maximized, maximized with { App = "other" }) == ScreenPolicy.ForegroundChange.App
            && ScreenPolicy.WhatChanged(maximized, desktop, maximized) == ScreenPolicy.ForegroundChange.Context
            && ScreenPolicy.WhatChanged(desktop, desktop, desktop) == ScreenPolicy.ForegroundChange.None);
        check("A panel giving the keyboard back keeps its context until another window is in front, or the wait ends",
            ScreenPolicy.HandingOver(0, 7, 499, 500) && ScreenPolicy.HandingOver(7, 7, 499, 500)
            && !ScreenPolicy.HandingOver(8, 7, 499, 500) && !ScreenPolicy.HandingOver(0, 7, 500, 500));
        var behind = new ScreenReading(ScreenContext.BackgroundFullscreen, "app", "p", ScreenContext.Maximized);
        check("WhatChanged sees the same app behind go from maximized to full screen, also since the panel read for itself",
            ScreenPolicy.WhatChanged(behind with { Background = ScreenContext.Borderless }, behind) == ScreenPolicy.ForegroundChange.App
            && ScreenPolicy.WhatChanged(behind, behind, behind with { Background = ScreenContext.Borderless }) == ScreenPolicy.ForegroundChange.App);

        // Two apps whose executables share a file name, the second one added after the first.
        var twins = new DeckSettings { Occupied = WindowBehavior.Line, FullscreenRules =
            [new FullscreenRule("Same", @"C:\A\Same.exe") { Occupied = WindowBehavior.Normal, Maximized = WindowBehavior.Hide }, new FullscreenRule("Same", @"C:\B\Same.exe") { Occupied = WindowBehavior.Hide }] };
        twins.Normalize();
        check("App rules: each of two apps with the same file name follows the rule that names its executable, and the name decides where none does",
            twins.Behavior(ScreenContext.Occupied, "Same", @"C:\A\Same.exe") == WindowBehavior.Normal && twins.Behavior(ScreenContext.Occupied, "Same", "c:/b/same.EXE") == WindowBehavior.Hide
            && twins.Behavior(ScreenContext.Maximized, "Same", @"C:\B\Same.exe") == WindowBehavior.Line
            && twins.Behavior(ScreenContext.Occupied, "Same", "") == WindowBehavior.Normal && twins.Behavior(ScreenContext.Occupied, "Same", @"C:\C\Same.exe") == WindowBehavior.Normal);

        var browser = new DeckSettings
        {
            Maximized = WindowBehavior.Line, Borderless = WindowBehavior.Hide,
            FullscreenRules = [new FullscreenRule("chrome") { Maximized = WindowBehavior.Normal }]
        };
        check("Background fullscreen follows app rule first, then global rule, and defaults to Normal without kind",
            browser.Behavior(ScreenContext.BackgroundFullscreen, "chrome", "", ScreenContext.Maximized) == WindowBehavior.Normal
            && browser.Behavior(ScreenContext.BackgroundFullscreen, "firefox", "", ScreenContext.Maximized) == WindowBehavior.Line
            && browser.Behavior(ScreenContext.BackgroundFullscreen, "chrome", "", ScreenContext.Borderless) == WindowBehavior.Hide
            && browser.Behavior(ScreenContext.BackgroundFullscreen) == WindowBehavior.Normal);

        var occupied = new DeckSettings
        {
            Occupied = WindowBehavior.Line, AlwaysOnTop = false,
            FullscreenRules = [new FullscreenRule("chrome") { Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal }]
        };
        var savedChoice = JsonSerializer.Deserialize<DeckSettings>(JsonSerializer.Serialize(new DeckSettings { Occupied = WindowBehavior.Hide }))!;
        var broken = JsonSerializer.Deserialize<DeckSettings>("""{"Occupied":7}""")!; broken.Normalize();
        check("Occupied context defaults to Line, follows the global rule where the app has no choice for it, persists and falls back from unknown values",
            new DeckSettings().Behavior(ScreenContext.Occupied, "Any", "") == WindowBehavior.Line
            && occupied.Behavior(ScreenContext.Occupied, "chrome", "") == WindowBehavior.Line
            && savedChoice.Occupied == WindowBehavior.Hide && broken.Occupied == WindowBehavior.Line
            && JsonSerializer.Deserialize<DeckSettings>("{}")!.Occupied == WindowBehavior.Line);

        // Overlap (Occupied): the global rule and the app's own, each keeping the style or not.
        DeckSettings Overlap(WindowBehavior everyone, WindowBehavior? own) => new() { Occupied = everyone, FullscreenRules = [new FullscreenRule("Game") { Occupied = own }],
            Maximized = WindowBehavior.Hide, Borderless = WindowBehavior.Hide };
        WindowBehavior Answer(DeckSettings s, string app) => s.Behavior(ScreenContext.Occupied, app, "");
        var kept = Overlap(WindowBehavior.Line, WindowBehavior.Normal); var alone = Overlap(WindowBehavior.Normal, WindowBehavior.Line); var follows = Overlap(WindowBehavior.Hide, null);
        var unknownOwn = Overlap(WindowBehavior.Normal, (WindowBehavior)9); unknownOwn.Normalize();
        check("Overlap: the app's own choice comes before the global rule, and an entry without one follows it",
            Answer(kept, "Game") == WindowBehavior.Normal && Answer(kept, "Other") == WindowBehavior.Line && Answer(alone, "Game") == WindowBehavior.Line
            && Answer(alone, "Other") == WindowBehavior.Normal && Answer(follows, "Game") == WindowBehavior.Hide && alone.Behavior(ScreenContext.Maximized, "Game") == WindowBehavior.Hide
            && unknownOwn.FullscreenRules is [{ Occupied: null }]);
        check("Overlap: windows are looked at only while some rule gives way, and an app's own can bring the indicator",
            kept.OverlapMatters && alone.OverlapMatters && alone.IndicatorMayShow && follows.OverlapMatters && !follows.IndicatorMayShow
            && !Overlap(WindowBehavior.Normal, null).OverlapMatters && !Overlap(WindowBehavior.Normal, WindowBehavior.Normal).OverlapMatters);

        var through = JsonSerializer.Deserialize<DeckSettings>(JsonSerializer.Serialize(new DeckSettings { Borderless = WindowBehavior.PassThrough, Occupied = WindowBehavior.PassThrough }))!;
        through.Normalize();
        check("PassThrough preserves earlier enum numbers, persists across contexts and never shows the indicator",
            (int)WindowBehavior.Normal == 0 && (int)WindowBehavior.Line == 1 && (int)WindowBehavior.Hide == 2
            && through.Behavior(ScreenContext.Borderless, "Game", "") == WindowBehavior.PassThrough
            && through.Behavior(ScreenContext.Occupied) == WindowBehavior.PassThrough && through.Behavior(ScreenContext.Desktop) == WindowBehavior.Normal
            && !new DeckSettings { Style = CompactStyle.Notch, Maximized = WindowBehavior.PassThrough, Borderless = WindowBehavior.PassThrough, Occupied = WindowBehavior.PassThrough }.IndicatorMayShow);
    }
}
