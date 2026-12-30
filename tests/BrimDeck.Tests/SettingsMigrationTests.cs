using BrimDeck.Core;

internal static class SettingsMigrationTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        var v010 = new Version(0, 1, 0);
        check("application versions compare by major, minor and patch", ApplicationVersion.Parse("0.2.0+abc") == new Version(0, 2, 0)
            && ApplicationVersion.Parse("0.2.0-beta") == new Version(0, 2, 0) && ApplicationVersion.Parse("") == new Version(0, 0, 0)
            && ApplicationVersion.Parse("0.10.0") > ApplicationVersion.Parse("0.9.0"));

        var legacyStore = new SettingsStore(Path.Combine(root, "version-legacy"), "0.1.0");
        Directory.CreateDirectory(legacyStore.DirectoryPath);
        File.WriteAllText(legacyStore.FilePath, """{"Width":900,"CompactSummary":false,"Cursor":false,"Apps":null}""");
        var legacy = legacyStore.Load();
        check("a file without a version runs the steps up to the running version", !legacy.NotchSummary && !legacy.CapsuleSummary && legacy.Width == 900
            && legacy.Apps.Count == 4 && !legacy.Shows(legacy.Entry(ProviderId.GrokBuild)!.InstanceId) && legacy.Shows(legacy.Entry(ProviderId.Claude)!.InstanceId));
        legacyStore.Save(legacy);
        var saved = File.ReadAllText(legacyStore.FilePath);
        check("saving records the running application version and no old members",
            saved.Contains("\"AppVersion\": \"0.1.0\"") && !saved.Contains("CompactSummary") && !saved.Contains("\"Cursor\""));

        var current = SettingsMigrations.Read("""{"AppVersion":"0.1.0","CompactSummary":false}""", v010, out var savedBy);
        check("a file from the same version skips its own and earlier steps", savedBy == v010 && current.NotchSummary && current.CapsuleSummary);
        var early = SettingsMigrations.Read("""{"CompactSummary":false}""", new Version(0, 0, 9), out _);
        check("a step does not run before the application reaches its version", early.NotchSummary && early.CapsuleSummary);

        var tolerant = SettingsMigrations.Read("""{"AppVersion":"0.1.0","Height":300,"NotYetKnown":{"a":1}}""", v010, out _);
        check("reading is tolerant of missing and unknown members", tolerant.Height == 300 && tolerant.Width == new DeckSettings().Width && tolerant.MusicPage);
        var moving = SettingsMigrations.Read("""{"AppVersion":"1.3.0","GripDoubleClick":1}""", new Version(1, 4, 0), out _);
        check("a double click on a handle toggles the auto width by default, and a file that saved moving keeps it",
            new DeckSettings().GripDoubleClick == GripDoubleClick.AutoWidth && moving.GripDoubleClick == GripDoubleClick.Move);
        var clock = SettingsMigrations.Read("""{"AppVersion":"0.1.0","NotchClock":true,"CapsuleClock":false,"ClockStyle":42,"ClockColor":-1,"Clock24Hour":false}""", v010, out _);
        bool capsuleOff = clock.ShowsClock(CompactStyle.Capsule); clock.CapsuleClock = false; capsuleOff &= !clock.ShowsClock(CompactStyle.Capsule);
        clock.CapsuleClock = true;
        check("the clock is switched per style and never shown on the indicator", clock.ShowsClock(CompactStyle.Notch) && capsuleOff
            && clock.ShowsClock(CompactStyle.Capsule) && !clock.ShowsClock(CompactStyle.Line) && !clock.Clock24Hour);
        // The notch and the capsule share the switches and the order of their parts: those of the form in use are kept, a member that
        // is missing counts as its default, and each profile is read by its own form.
        var shared = SettingsMigrations.Read("""{"Style":2,"ShapeStyle":1,"NotchMusic":true,"CapsuleMusic":false,"NotchWeather":false,"NotchOrder":[4,0],"CapsuleOrder":[1,0],"Profiles":[{"Values":{"Style":0,"NotchDevices":true,"CapsuleDevices":false}}]}""", v010, out _);
        check("the notch and the capsule take the parts and the order of the form in use", !shared.NotchMusic && !shared.CapsuleMusic && shared.NotchWeather && shared.CapsuleWeather
            && shared.NotchOrder.SequenceEqual(shared.CapsuleOrder) && shared.NotchOrder[0] == CompactPart.Music && (bool)shared.Profiles[0].Values!["CapsuleDevices"]!);
        // The form the indicator opens into comes before the last one used, in a profile as well.
        var opened = SettingsMigrations.Read("""{"Style":2,"ShapeStyle":0,"LineOpens":1,"NotchMusic":false,"CapsuleMusic":true,"Profiles":[{"Values":{"Style":2,"ShapeStyle":1,"LineOpens":2,"NotchDevices":true,"CapsuleDevices":false}}]}""", v010, out _);
        check("for the indicator, the form it opens into counts", opened.NotchMusic && opened.CapsuleMusic && (bool)opened.Profiles[0].Values!["CapsuleDevices"]!);
        check("unknown clock styles and colors fall back to the defaults", clock.ClockStyle == ClockStyle.Minimal && clock.ClockColor == ClockColor.White
            && clock.ClockCustomColor == ClockColors.DefaultCustom && clock.ClockGradient.SequenceEqual(ClockColors.Sunset));
        var colors = SettingsMigrations.Read("""{"AppVersion":"0.1.0","ClockColor":7,"ClockCustomColor":"12ab3c","ClockGradient":["#000000","#ffffff"]}""", v010, out _);
        check("a custom clock color is normalized and a gradient needs three valid colors", colors.ClockColor == ClockColor.Custom
            && colors.ClockCustomColor == "#12AB3C" && colors.ClockGradient.SequenceEqual(ClockColors.Sunset));
        var edited = colors.Copy(); edited.ClockGradient[0] = "#000000";
        check("a settings copy has its own gradient", colors.ClockGradient[0] == ClockColors.Sunset[0]);

        // The two-line clock style (1) became the minimal style with the date below, in the file, its profiles and its theme choices.
        var twoLine = SettingsMigrations.Read("""
            {"AppVersion":"1.3.3","ClockStyle":1,"ThemeChoices":{"dark":{"ClockStyle":1},"light":{"ClockStyle":5}},
             "Profiles":[{"Name":"work","Values":{"ClockStyle":1}},{"Name":"home","Values":{"ClockStyle":3}}]}
            """, new Version(1, 3, 3), out _);
        var workValues = twoLine.Profiles.Single(profile => profile.Name == "work").Values!;
        var homeValues = twoLine.Profiles.Single(profile => profile.Name == "home").Values!;
        check("the two-line clock becomes the minimal clock with the date below it", twoLine.ClockStyle == ClockStyle.Minimal && twoLine.ClockDate
            && twoLine.ClockDatePosition == ClockDatePosition.Below && twoLine.ClockDateFormat == ClockDateFormat.MonthDaySlash && twoLine.ClockWeekday == ClockWeekday.After
            && twoLine.ThemeChoices["dark"].ClockStyle == ClockStyle.Minimal && twoLine.ThemeChoices["light"].ClockStyle == ClockStyle.Neon
            && (int)workValues["ClockStyle"]! == 0 && (bool)workValues["ClockDate"]! && (int)homeValues["ClockStyle"]! == 3 && homeValues["ClockDate"] is null);
        var noDate = SettingsMigrations.Read("""{"AppVersion":"1.3.3","ClockStyle":2}""", new Version(1, 3, 3), out _);
        check("the other clock styles keep their numbers and the date stays off", noDate.ClockStyle == ClockStyle.Digits && !noDate.ClockDate
            && (int)ClockStyle.Digits == 2 && (int)ClockStyle.Rounded == 10);
        var badDate = SettingsMigrations.Read("""{"AppVersion":"1.3.3","ClockDatePosition":9,"ClockDateFormat":-1,"ClockWeekday":7}""", new Version(1, 3, 3), out _);
        check("unknown date places and formats fall back to the defaults", badDate.ClockDatePosition == ClockDatePosition.Right
            && badDate.ClockDateFormat == ClockDateFormat.MonthDaySlash && badDate.ClockWeekday == ClockWeekday.After);

        var sunday = new DateTime(2026, 3, 1);
        check("the date is written in each format, the weekday before, after or not at all",
            ClockDates.Text(sunday, ClockDateFormat.MonthDaySlash, ClockWeekday.After, false) == "3/1 周日"
            && ClockDates.Text(sunday, ClockDateFormat.MonthDayDash, ClockWeekday.Before, false) == "周日 03-01"
            && ClockDates.Text(sunday, ClockDateFormat.MonthDayWords, ClockWeekday.Hidden, false) == "3月1日"
            && ClockDates.Text(sunday, ClockDateFormat.YearSlash, ClockWeekday.Hidden, false) == "2026/3/1"
            && ClockDates.Text(sunday, ClockDateFormat.YearDash, ClockWeekday.Hidden, false) == "2026-03-01"
            && ClockDates.Text(sunday, ClockDateFormat.YearWords, ClockWeekday.After, false) == "2026年3月1日 周日"
            && ClockDates.Text(sunday, ClockDateFormat.MonthDayWords, ClockWeekday.Before, true) == "Sun Mar 1"
            && ClockDates.Text(sunday, ClockDateFormat.YearSlash, ClockWeekday.Hidden, true) == "3/1/2026"
            && ClockDates.Text(sunday, ClockDateFormat.YearWords, ClockWeekday.After, true) == "Mar 1, 2026 Sun");
        check("a theme file's two-line clock reads as the minimal clock, and numbers are not style names",
            ClockStyles.TryParse("stacked", out var stacked) && stacked == ClockStyle.Minimal && ClockStyles.TryParse("Pixel", out var pixel) && pixel == ClockStyle.Pixel
            && !ClockStyles.TryParse("1", out _) && !ClockStyles.TryParse("11", out _) && !ClockStyles.TryParse("", out _) && !ClockStyles.TryParse("sparkle", out _));

        // Upgrade 0.1.0 -> 0.2.0, change a setting, return to 0.1.0, then go back to 0.2.0.
        var path = Path.Combine(root, "version-switch");
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "settings.json"), """{"AppVersion":"0.1.0","Width":900}""");
        var upgraded = new SettingsStore(path, "0.2.0"); var upgradedSettings = upgraded.Load();
        upgradedSettings.Width = 1000; upgraded.Save(upgradedSettings);
        var file = SettingsMigrations.Parse(File.ReadAllText(Path.Combine(path, "settings.json")));
        check("upgrading keeps the older version's settings as its snapshot", (string?)file["AppVersion"] == "0.2.0" && (double?)file["Width"] == 1000
            && (double?)file["Snapshots"]?["0.1.0"]?["Width"] == 900 && upgraded.LoadWarning is null);
        var downgraded = new SettingsStore(path, "0.1.0"); var downgradedSettings = downgraded.Load();
        check("a downgraded version reads its own snapshot", downgradedSettings.Width == 900 && downgraded.LoadWarning!.Contains("0.2.0"));
        downgradedSettings.Width = 700; downgraded.Save(downgradedSettings);
        file = SettingsMigrations.Parse(File.ReadAllText(Path.Combine(path, "settings.json")));
        check("a downgraded version saves only its own snapshot", (string?)file["AppVersion"] == "0.2.0" && (double?)file["Width"] == 1000
            && (double?)file["Snapshots"]?["0.1.0"]?["Width"] == 700);
        check("the newer version finds its own settings again", new SettingsStore(path, "0.2.0").Load().Width == 1000
            && new SettingsStore(path, "0.1.0").Load().Width == 700);

        // A file created by a newer version has no snapshot for this one: read what is understood, keep the rest.
        var newerStore = new SettingsStore(Path.Combine(root, "version-newer"), "0.1.0");
        Directory.CreateDirectory(newerStore.DirectoryPath);
        File.WriteAllText(newerStore.FilePath, """{"AppVersion":"0.3.0","Width":880,"FutureOption":"kept"}""");
        var newer = newerStore.Load();
        check("without its snapshot a downgraded version reads the members it understands", newer.Width == 880 && newerStore.LoadWarning!.Contains("0.3.0"));
        newer.Width = 1000; newerStore.Save(newer);
        file = SettingsMigrations.Parse(File.ReadAllText(newerStore.FilePath));
        check("the newer version's settings stay untouched", (double?)file["Width"] == 880 && (string?)file["FutureOption"] == "kept"
            && (double?)file["Snapshots"]?["0.1.0"]?["Width"] == 1000 && new SettingsStore(newerStore.DirectoryPath, "0.1.0").Load().Width == 1000);

        var many = Path.Combine(root, "version-many");
        foreach (var minor in Enumerable.Range(1, 8))
        {
            var store = new SettingsStore(many, $"0.{minor}.0"); store.Save(store.Load());
        }
        file = SettingsMigrations.Parse(File.ReadAllText(Path.Combine(many, "settings.json")));
        check("at most five earlier versions are kept", file["Snapshots"] is System.Text.Json.Nodes.JsonObject kept && kept.Count == 5
            && kept.ContainsKey("0.7.0") && kept.ContainsKey("0.3.0") && !kept.ContainsKey("0.2.0"));
        ExclusiveRule(root, check);
    }

    // The rule for exclusive full screen, gone after 1.4.4: files of the same version, of an earlier one, and a backup.
    private static void ExclusiveRule(string root, Action<string, bool> check)
    {
        // A: both chosen; B: exclusive full screen only; C: borderless only; D: neither; E: a borderless choice no version knows.
        const string settings = """
            "Borderless":1,"Exclusive":3,
            "FullscreenRules":[{"Name":"A","Path":"C:\\A.exe","Maximized":0,"Borderless":2,"Exclusive":0},{"Name":"B","Maximized":2,"Borderless":null,"Exclusive":0},
              {"Name":"C","Borderless":1,"Exclusive":null,"Occupied":2},{"Name":"D","Maximized":1},{"Name":"E","Borderless":9,"Exclusive":1}],
            "CurrentProfile":"11111111-1111-1111-1111-111111111111","Profiles":[
              {"Id":"11111111-1111-1111-1111-111111111111","Name":"current","Values":{"Borderless":1,"Exclusive":3,"FullscreenRules":[{"Name":"B","Maximized":2,"Exclusive":0}]}},
              {"Id":"22222222-2222-2222-2222-222222222222","Name":"other","Values":{"Borderless":3,"Exclusive":0,"FullscreenRules":[{"Name":"B","Borderless":null,"Exclusive":2,"Occupied":1},{"Name":"F","Exclusive":1}]}},
              {"Id":"33333333-3333-3333-3333-333333333333","Name":"partial","Values":{"Exclusive":0,"FullscreenRules":null}}]
            """;
        static bool Moved(DeckSettings read) => read.Borderless == WindowBehavior.Line && read.FullscreenRules is [var a, var b, var c, var d, var e]
            && a is { Name: "A", Path: "C:\\A.exe", Maximized: WindowBehavior.Normal, Borderless: WindowBehavior.Hide, Occupied: null } && b is { Name: "B", Maximized: WindowBehavior.Hide, Borderless: WindowBehavior.Normal }
            && c is { Name: "C", Maximized: null, Borderless: WindowBehavior.Line, Occupied: WindowBehavior.Hide } && d is { Name: "D", Maximized: WindowBehavior.Line, Borderless: null, Occupied: null } && e is { Name: "E", Borderless: WindowBehavior.Line }
            && Profiles.Switch(read, new("22222222-2222-2222-2222-222222222222")) is { Borderless: WindowBehavior.PassThrough, FullscreenRules: [{ Name: "B", Borderless: WindowBehavior.Hide, Occupied: WindowBehavior.Line }, { Name: "F", Borderless: WindowBehavior.Line, Occupied: null }] }
            && Profiles.Switch(read, new("33333333-3333-3333-3333-333333333333")) is { Borderless: WindowBehavior.Hide, FullscreenRules: [] };
        string File(string name, string text) { var folder = Path.Combine(root, name); Directory.CreateDirectory(folder); System.IO.File.WriteAllText(Path.Combine(folder, "settings.json"), text); return folder; }

        var same = File("exclusive-same", $$"""{"AppVersion":"1.4.4",{{settings}},"Unknown":1}""");
        var store = new SettingsStore(same, "1.4.4"); var read = store.Load(); store.Save(read);
        var once = System.IO.File.ReadAllText(store.FilePath);
        var again = new SettingsStore(same, "1.4.4"); var reread = again.Load(); again.Save(reread);
        check("the exclusive full-screen rule is dropped from a file of the same version, an app's own choice carried over in every profile",
            Moved(read) && !once.Contains("\"Exclusive\"") && once.Contains("\"Unknown\""));
        check("reading the converted file again changes nothing", Moved(reread) && System.IO.File.ReadAllText(store.FilePath) == once);

        // 1.4.5 keeps what 1.4.4 saved as it was, for a 1.4.4 that still has the rule; read from there, it is converted all the same.
        var upgraded = new SettingsStore(File("exclusive-earlier", $$"""{"AppVersion":"1.4.4",{{settings}}}"""), "1.4.5"); var later = upgraded.Load(); upgraded.Save(later);
        var file = SettingsMigrations.Parse(System.IO.File.ReadAllText(upgraded.FilePath)); var snapshot = file["Snapshots"]!["1.4.4"]!;
        file.Remove("Snapshots");
        check("an earlier version's file is converted while its snapshot keeps the rule, and the snapshot converts when it is read",
            Moved(later) && !file.ToJsonString().Contains("\"Exclusive\"") && (int)snapshot["Exclusive"]! == 3 && (int)snapshot["FullscreenRules"]![1]!["Exclusive"]! == 0
            && (int)snapshot["Profiles"]![1]!["Values"]!["Exclusive"]! == 0 && Moved(new SettingsStore(upgraded.DirectoryPath, "1.4.4").Load()));

        using var package = new MemoryStream();
        ConfigBackup.Write(package, new BackupContent(new BackupManifest { Version = "1.4.4" }, $$"""{"AppVersion":"1.4.4",{{settings}}}""", new Dictionary<string, byte[]>(), null, null));
        package.Position = 0;
        check("a backup made with the rule is converted as it is imported", Moved(ConfigBackup.Read(package, new Version(1, 4, 4)).Settings));
    }
}
