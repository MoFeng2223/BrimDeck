using BrimDeck.Core;

internal static class DisplayLayoutTests
{
    internal static void Run(Action<string, bool> check)
    {
        HardwareMatching(check);
        (string, bool)[] three = [("left", false), ("main", true), ("below", false)];
        var primary = DisplayLayout.Arrange(DisplayPlacement.Primary, ["left", "below"], three);
        var one = DisplayLayout.Arrange(DisplayPlacement.Chosen, ["below"], three);
        var two = DisplayLayout.Arrange(DisplayPlacement.Chosen, ["below", "left"], three);
        var withPrimary = DisplayLayout.Arrange(DisplayPlacement.Chosen, ["below", "main"], three);
        var all = DisplayLayout.Arrange(DisplayPlacement.Chosen, ["left", "main", "below"], three);
        check("Primary placement uses the primary monitor; chosen placement selects primary if included or first in display order",
            primary.Main == "main" && primary.Others.Count == 0
            && one.Main == "below" && one.Others.Count == 0
            && two.Main == "left" && two.Others.SequenceEqual(["below"])
            && withPrimary.Main == "main" && withPrimary.Others.SequenceEqual(["below"])
            && all.Main == "main" && all.Others.SequenceEqual(["left", "below"]));

        var partly = DisplayLayout.Arrange(DisplayPlacement.Chosen, ["gone", "below"], three);
        var missing = DisplayLayout.Arrange(DisplayPlacement.Chosen, ["gone"], three);
        check("Disconnected monitors are skipped, falling back to primary or first monitor, and empty monitors yield empty main",
            partly.Main == "below" && partly.Others.Count == 0
            && missing.Main == "main" && missing.Others.Count == 0
            && DisplayLayout.Arrange(DisplayPlacement.Primary, [], [("a", false), ("b", false)]).Main == "a"
            && DisplayLayout.Arrange(DisplayPlacement.Chosen, ["a"], []).Main == "");

        var blank = new DeckSettings { Display = DisplayPlacement.Chosen, DisplayMonitors = [new("  ", "x")] }; blank.Normalize();
        var unknown = new DeckSettings { Display = (DisplayPlacement)9 }; unknown.Normalize();
        var settings = new DeckSettings { Display = DisplayPlacement.Chosen, DisplayMonitors = [new(@"\\?\DISPLAY#DEL1", "DELL G2724D"), new(@"\\?\DISPLAY#DEL1", "again"), new(@"\\?\DISPLAY#HKC2", "G27M2")] };
        settings.Normalize();
        var copy = settings.Copy(); copy.DisplayMonitors.Clear();
        check("Display settings normalize empty/unknown placement, deduplicate chosen monitors and isolate copies",
            blank.Display == DisplayPlacement.Primary && blank.DisplayMonitors.Count == 0
            && unknown.Display == DisplayPlacement.Primary
            && settings.Display == DisplayPlacement.Chosen && settings.DisplayMonitors.Count == 2 && settings.DisplayMonitors[0].Name == "DELL G2724D");

        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "BrimDeck-Display-" + Guid.NewGuid().ToString("N")), "1.0.4");
        try
        {
            store.Save(settings);
            var loaded = store.Load();
            check("Chosen monitors survive saving and loading", loaded.Display == DisplayPlacement.Chosen && loaded.DisplayMonitors.SequenceEqual(settings.DisplayMonitors));
        }
        finally { Directory.Delete(store.DirectoryPath, true); }

        // Display power state watcher (merged from DisplayWatchTests, regression 7b5b0b2f).
        var watch = new DisplayWatch();
        check("DisplayWatch tracks off, unchanged and dimmed power reports",
            watch.Report(4, 0) && watch.Off && !watch.Report(4, 0) && watch.Off && watch.Report(4, 2) && !watch.Off);
        watch.Report(4, 0);
        check("DisplayWatch ignores short reports and turns back on when user activity is seen",
            !watch.Report(2, 1) && watch.Off && watch.Seen() && !watch.Off && !watch.Seen());
        var locked = new DisplayWatch();
        check("DisplayWatch counts a locked session as unseen with the display on, and an unlock ends it",
            !locked.Unseen && locked.Lock(true) && locked.Unseen && !locked.Off && !locked.Lock(true)
            && locked.Lock(false) && !locked.Unseen);
        locked.Lock(true); locked.Report(4, 0);
        check("DisplayWatch stays unseen until both the display is on and the session unlocked",
            locked.Unseen && locked.Seen() && locked.Unseen && locked.Lock(false) && !locked.Unseen
            && locked.Report(4, 0) && locked.Unseen && locked.Report(4, 1) && !locked.Unseen);
    }

    private static void HardwareMatching(Action<string, bool> check)
    {
        static byte[] Edid(byte number, string serial = "", byte product = 1)
        {
            var data = new byte[128];
            Array.Fill(data, (byte)255, 1, 6);
            data[8] = 0x1e; data[9] = 0x6d; data[10] = product; data[12] = number;
            data[57] = 255;
            System.Text.Encoding.ASCII.GetBytes(serial).CopyTo(data, 59);
            data[127] = unchecked((byte)-data.Sum(b => b));
            return data;
        }
        var numeric = DisplayIdentity.FromEdid(Edid(42));
        var text = DisplayIdentity.FromEdid(Edid(0, "TEST-55\n"));
        var bad = Edid(42); bad[9]++;
        check("EDID identifies both serial formats, distinguishes products and rejects missing, placeholder or damaged identities",
            numeric != null && text != null && numeric != text && numeric != DisplayIdentity.FromEdid(Edid(43))
            && numeric != DisplayIdentity.FromEdid(Edid(42, product: 2)) && text == DisplayIdentity.FromEdid(Edid(0, "TEST-55  "))
            && DisplayIdentity.FromEdid(Edid(0)) == null && DisplayIdentity.FromEdid(Edid(0, "00000000")) == null
            && DisplayIdentity.FromEdid(bad) == null && DisplayIdentity.FromEdid(bad[..127]) == null);

        var profile = Guid.NewGuid();
        var s = new DeckSettings
        {
            Display = DisplayPlacement.Chosen,
            DisplayMonitors = [new("a", "old"), new("b", "old") { Profile = profile }],
            ProfileRules = [new() { Name = "app", Displays = [new() { Id = "b", Hidden = true }] }]
        };
        string? Read(string id) => id switch { "a" or "a2" => numeric, "b" or "b2" => text, _ => null };
        (string, string)[] here = [("a2", "same"), ("b2", "same")];
        (string, bool)[] screens = [("a2", true), ("b2", false)];
        bool restored = DisplayIdentity.Restore(s, here, Read);
        var plan = DisplayLayout.Arrange(s.Display, s.DisplayMonitors, null, screens);
        var hidden = DisplayLayout.Arrange(s.Display, s.DisplayMonitors, s.ProfileRules.Single(), screens);
        check("Old paths follow both monitors by hardware, retaining profiles and rules, and a repeat needs no save",
            restored && plan.Main == "a2" && plan.Others.SequenceEqual(["b2"]) && plan.ProfileOf("b2") == profile
            && hidden.Others.Count == 0 && s.DisplayMonitors[1].Name == "same" && !DisplayIdentity.Restore(s, here, Read));
        var loaded = SettingsMigrations.Read(System.Text.Json.JsonSerializer.Serialize(s)).Copy();
        check("Saved identities survive normalization and copying when Windows forgets the old paths",
            DisplayIdentity.Restore(loaded, [("third", "new")], id => id == "third" ? text : null)
            && loaded.DisplayMonitors[1].Id == "third" && loaded.ProfileRules.Single().Displays.Single().Id == "third");

        var old = new ChosenDisplay("old", "same") { HardwareKey = numeric };
        var exact = new ChosenDisplay("a2", "same") { HardwareKey = numeric, Profile = profile };
        s.ProfileRules.Clear();
        s.DisplayMonitors = [old, exact];
        check("An exact path wins over a conflicting historical profile and keeps both choices",
            !DisplayIdentity.Restore(s, here, Read) && s.DisplayMonitors.SequenceEqual([old, exact]));
        s.DisplayMonitors = [old, old with { Id = "another" }];
        check("Several unresolved choices for one hardware key are left intact",
            !DisplayIdentity.Restore(s, here, Read) && s.DisplayMonitors.Count == 2);
        s.DisplayMonitors = [old, new("unknown", "same")];
        check("Duplicate connected serials and matching names alone never select a new display",
            !DisplayIdentity.Restore(s, [("a", "same"), ("a2", "same"), ("b2", "same")], Read)
            && !DisplayIdentity.Restore(s, here, _ => null) && s.DisplayMonitors[0] == old);
        s.DisplayMonitors = [old, new("a2", "same"), new("b2", "same")];
        check("A manually restored monitor keeps just its exact entry and learns the key",
            DisplayIdentity.Restore(s, here, Read) && s.DisplayMonitors.Count == 2 && s.DisplayMonitors[0].Id == "a2"
            && s.DisplayMonitors[0].HardwareKey == numeric);
        s.DisplayMonitors.RemoveAt(0);
        check("Turning that monitor off survives reconnection", !DisplayIdentity.Restore(s, here, Read) && s.DisplayMonitors.Single().Id == "b2");
    }
}
