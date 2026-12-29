using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.Core;

// The applications of the AI usage: which ones a profile shows and in what order is its own (UsageColumn), their accounts are shared.
internal static class UsageColumnTests
{
    private static AppEntry App(ProviderId source, string name = "") => new() { QuotaSource = source, UsageSource = ProviderId.Claude, DisplayName = name };
    private static string Shown(DeckSettings settings) => string.Join(",", settings.ConfiguredApps.Select(app => app.Name));
    private static string Listed(DeckSettings settings) => string.Join(",", settings.ListedApps.Select(app => app.Name));
    private static DeckSettings Edit(DeckSettings from, Action<DeckSettings> edit) { var next = from.Copy(); edit(next); next.Normalize(); Profiles.Keep(next); return next; }
    private static void Order(DeckSettings settings, params string[] names)
        => settings.UsageColumns = [.. names.Select(name => settings.UsageColumns.Single(column => settings.Entry(column.Accounts[0])!.Name == name))];
    private static Guid Id(DeckSettings settings, string name) => settings.Apps.Single(app => app.Name == name).InstanceId;

    // Applications A, B and C, all shown, in the profile in use and in a copy of it.
    private static DeckSettings Two(out Guid first, out Guid second)
    {
        var settings = new DeckSettings { Apps = [App(ProviderId.Claude, "A"), App(ProviderId.Codex, "B"), App(ProviderId.DeepSeek, "C")] };
        settings.Normalize(); Profiles.Keep(settings);
        var copy = Profiles.Duplicate(settings, settings.CurrentProfile, "second"); settings.Profiles.Add(copy); settings.Normalize();
        first = settings.CurrentProfile; second = copy.Id;
        return settings;
    }

    internal static void Run(string root, Action<string, bool> check)
    {
        Apart(check); Lists(root, check); Upgrade(root, check); Backup(check); Reading(check); Reminders(check);
    }

    private static void Apart(Action<string, bool> check)
    {
        var settings = Two(out var first, out var second);
        // The user's example: A, B and C in one profile, A and B in the other; and another order.
        var edited = Edit(settings, s => { s.Show(Id(s, "C"), false); Order(s, "B", "A", "C"); });
        var other = Profiles.Switch(edited, second); var back = Profiles.Switch(other, first);
        check("Showing, hiding and moving an application changes the profile in use only, also after switching there and back",
            Shown(edited) == "B,A" && Shown(Profiles.For(edited, second)) == "A,B,C" && Shown(other) == "A,B,C" && Shown(Profiles.For(other, first)) == "B,A" && Shown(back) == "B,A" && Listed(back) == "B,A,C");

        var fromPanel = Profiles.For(edited, second); fromPanel.Show(Id(fromPanel, "A"), false); fromPanel.Entry(Id(fromPanel, "B"))!.DisplayName = "B2";
        var stored = Profiles.Store(edited, second, fromPanel);
        check("An edit of a profile that is not in use stays with it, and what belongs to the account reaches the one in use",
            Shown(stored) == "B2,A" && Shown(Profiles.For(stored, second)) == "B2,C");

        var signedIn = Edit(edited, s => { var app = s.Entry(Id(s, "C"))!; app.SecretRevision = app.LoginRevision = first; app.Site = "https://example.com"; app.DisplayName = "C2"; app.QuotaSource = ProviderId.NewApi; });
        check("The account, the key, the source and the name of an application, a hidden one too, are the same in every profile",
            Profiles.For(signedIn, second).ConfiguredApps[2] is { Name: "C2", QuotaSource: ProviderId.NewApi, Site: "https://example.com" } same && same.SecretRevision == first && same.LoginRevision == first);

        var added = Edit(edited, s => s.AddColumn(App(ProviderId.Kimi, "D")));
        var chosen = Profiles.For(added, second); chosen.Show(Id(chosen, "D"), true);
        check("A new application shows in the profile it was added in; the others list it hidden, and can show it",
            Shown(added) == "B,A,D" && Shown(Profiles.For(added, second)) == "A,B,C" && Listed(Profiles.For(added, second)) == "A,B,C,D" && Shown(Profiles.For(Profiles.Store(added, second, chosen), second)) == "A,B,C,D");

        var id = Id(edited, "B"); var removed = Edit(edited, s => s.RemoveAccount(id));
        bool Saved(DeckSettings s) => s.Profiles.All(profile => profile.Values!.ToJsonString().Contains(id.ToString()));
        check("A removed application is gone from every profile's saved columns",
            Shown(removed) == "A" && Shown(Profiles.For(removed, second)) == "A,C" && Saved(edited) && !removed.Profiles.Any(profile => profile.Values!.ToJsonString().Contains(id.ToString())));
        var returned = SettingsUndo.TakeBack(removed, edited, removed, false);
        var elsewhere = SettingsUndo.TakeBack(Profiles.Switch(removed, second), edited, removed, false);
        check("Taken back, it shows again in every profile where it did, another profile in use by then or not",
            Shown(returned) == "B,A" && Shown(Profiles.For(returned, second)) == "A,B,C" && elsewhere.CurrentProfile == second && Shown(elsewhere) == "A,B,C" && Shown(Profiles.For(elsewhere, first)) == "B,A");

        // Another application hidden, or moved, since: it stands where it stood among the others.
        var plain = Edit(settings, _ => { }); id = Id(plain, "B"); removed = Edit(plain, s => s.RemoveAccount(id));
        DeckSettings Back(Action<DeckSettings> since) => SettingsUndo.BringBack(Edit(removed, since), plain, removed, id, false);
        DeckSettings hiddenSince = Back(s => s.Show(Id(s, "A"), false)), movedSince = Back(s => Order(s, "C", "A")), addedSince = Back(s => { s.AddColumn(App(ProviderId.Kimi, "D")); Order(s, "D", "A", "C"); });
        var firstOne = Id(plain, "A"); var withoutFirst = Edit(plain, s => s.RemoveAccount(firstOne));
        check("Taken back after other changes, an application returns to its place and those changes stay",
            Listed(hiddenSince) == "A,B,C" && Shown(hiddenSince) == "B,C" && Listed(movedSince) == "C,A,B" && Listed(addedSince) == "D,A,B,C"
            && Listed(Profiles.For(hiddenSince, second)) == "A,B,C" && Shown(Profiles.For(hiddenSince, second)) == "A,B,C"
            && Listed(SettingsUndo.BringBack(Edit(withoutFirst, s => s.Show(Id(s, "C"), false)), plain, withoutFirst, firstOne, false)) == "A,B,C");

        // The new profiles: a copy shows what its template does, a blank one what a new user sees.
        var many = Edit(edited, s => { s.Apps.Insert(0, App(ProviderId.Codex, "B0")); s.AddColumn(App(ProviderId.Claude, "A2")); });
        var blank = Profiles.Blank(many, "blank"); var none = Profiles.Blank(new DeckSettings { Apps = [App(ProviderId.Kimi)] }, "none");
        many.Profiles.Add(blank); many.Profiles.Add(Profiles.Duplicate(many, first, "copy")); many.Normalize();
        var fresh = new DeckSettings();
        check("A copied profile shows its template's applications, a blank one the first Claude and the first Codex, as a new user's",
            Shown(Profiles.For(many, many.Profiles[^1].Id)) == Shown(many) && Shown(Profiles.For(many, blank.Id)) == "A,B" && fresh.ConfiguredApps.Select(app => app.QuotaSource).SequenceEqual([ProviderId.Claude, ProviderId.Codex])
            && fresh.ListedApps.Count == 4 && none.Values![nameof(DeckSettings.UsageColumns)]!.AsArray().Select(column => (bool)column!["Enabled"]!).SequenceEqual([false]));
    }

    private static void Lists(string root, Action<string, bool> check)
    {
        // Columns of no application, twice the same, empty ones, and an application without a column.
        AppEntry a = App(ProviderId.Claude, "A"), b = App(ProviderId.Codex, "B"), c = App(ProviderId.DeepSeek, "C");
        var twice = Guid.NewGuid(); var messy = new DeckSettings { Apps = [a, b, c], UsageColumns = [new() { Accounts = [Guid.NewGuid()] }, new() { Id = twice, Accounts = [b.InstanceId] }, null!, new() { Accounts = [b.InstanceId], Enabled = false }, new() { Id = twice, Accounts = [a.InstanceId], Enabled = false }, new() { Accounts = null! }, new()] };
        messy.Normalize();
        check("Columns of missing applications and second ones are left out, and an application without one is listed last, hidden", Shown(messy) == "B" && Listed(messy) == "B,A,C" && messy.UsageColumns.Count == 3 && messy.UsageColumns.Select(column => column.Id).Distinct().Count() == 3 && messy.UsageColumns[0].Id == twice);
        var bare = new DeckSettings { Apps = [a, b] }; var empty = new DeckSettings { Apps = [] }; empty.Normalize();
        var hidden = new DeckSettings { Apps = [a, b], UsageColumns = [] }; hidden.Normalize();
        check("Applications without any columns all show, an empty list of columns shows none, and there may be no application at all", Shown(bare) == "A,B" && hidden.ConfiguredApps.Count == 0 && hidden.ListedApps.Count == 2 && empty.UsageColumns.Count == 0 && empty.EnabledApps.Count == 0);

        // Each profile has the limit for itself: 7 shown stay, of 8 the last one is hidden.
        const int most = AppPresets.MaximumShownApps;
        var full = new DeckSettings { Apps = [.. Enumerable.Range(1, most + 1).Select(i => App(ProviderId.Claude, "a" + i))] }; full.Normalize(); Profiles.Keep(full);
        bool capped = full.ConfiguredApps.Count == most && full.ColumnsFull && !full.Shows(full.Apps[^1].InstanceId);
        var copy = Profiles.Duplicate(full, full.CurrentProfile, "copy"); copy.Values![nameof(DeckSettings.UsageColumns)] = JsonSerializer.SerializeToNode(UsageColumn.Each(Enumerable.Reverse(full.Apps))); full.Profiles.Add(copy); full.Normalize();
        var room = Edit(full, s => s.Show(s.Apps[0].InstanceId, false)); room = Edit(room, s => s.Show(s.Apps[^1].InstanceId, true));
        check("At most seven applications show in each profile, counted for itself", capped && !room.Shows(room.Apps[0].InstanceId) && room.ConfiguredApps.Count == most
            && Profiles.For(room, copy.Id) is var reversed && reversed.ConfiguredApps.Count == most && !reversed.Shows(reversed.Apps[0].InstanceId) && reversed.ConfiguredApps[0].Name == "a8");

        bool Eight(DeckSettings s) => Profiles.Find(s, copy.Id)!.Values![nameof(DeckSettings.UsageColumns)]!.AsArray().Count(column => (bool)column!["Enabled"]!) > most;
        check("What a profile not in use has saved keeps the limit too", !Eight(full));

        // The second of seven removed, the eighth shown instead, and the removal taken back: the eighth stays, the second is back, hidden.
        var second2 = full.Apps[1].InstanceId; var without = Edit(full, s => s.RemoveAccount(second2)); var instead = Edit(without, s => s.Show(s.Apps[^1].InstanceId, true));
        var again = SettingsUndo.BringBack(instead, full, without, second2, false); var direct = SettingsUndo.BringBack(without, full, without, second2, false);
        check("With seven shown by then, an application taken back is hidden in its place", again.ConfiguredApps.Count == most && again.Shows(again.Apps[^1].InstanceId) && !again.Shows(second2) && again.ListedApps[1].InstanceId == second2
            && direct.Shows(second2) && direct.ConfiguredApps.Count == most && direct.ConfiguredApps[1].InstanceId == second2);

        // The first Claude is the list's, before the settings are saved and read again as after.
        var sorted = Edit(new DeckSettings { Apps = [App(ProviderId.Claude, "A1"), App(ProviderId.Claude, "A2")] }, s => { }); sorted = Edit(sorted, s => Order(s, "A2", "A1"));
        var reread = SettingsMigrations.Read(new SettingsStore(root).Serialize(sorted));
        string FirstOf(DeckSettings s) { var made = Profiles.Blank(s, "blank"); s.Profiles.Add(made); s.Normalize(); return Shown(Profiles.For(s, made.Id)); }
        check("A blank profile shows the same applications after a restart", FirstOf(sorted) == "A2" && FirstOf(reread) == "A2");

        // Unusable columns in a profile are replaced, not the whole file.
        var damaged = Two(out _, out var second); Profiles.Find(damaged, second)!.Values![nameof(DeckSettings.UsageColumns)] = JsonNode.Parse("""[{"Accounts":"x"}]""");
        damaged.Show(Id(damaged, "A"), false); damaged.Normalize();
        check("A profile whose columns cannot be read takes those in use", Shown(Profiles.For(damaged, second)) == "B,C");
        // Those saved with the profile in use repeat the ones in use.
        Profiles.Current(damaged).Values![nameof(DeckSettings.UsageColumns)] = JsonNode.Parse("""[{"Accounts":"x"}]"""); damaged.Normalize();
        check("Unreadable columns saved with the profile in use are replaced as well", Shown(damaged) == "B,C" && Shown(Profiles.With(damaged, Profiles.Current(damaged).Values)) == "B,C");
    }

    // A file of a version before the columns: one list with a switch each, shared by every profile.
    private const string Before = """
        {"AppVersion":"1.4.4","Language":"en-US","CurrentProfile":"11111111-1111-1111-1111-111111111111",
         "Apps":[{"InstanceId":"aaaaaaaa-0000-0000-0000-000000000003","QuotaSource":"deepseek","DisplayName":"C","SecretRevision":"cccccccc-0000-0000-0000-000000000000"},
                 {"InstanceId":"aaaaaaaa-0000-0000-0000-000000000001","QuotaSource":"claude","DisplayName":"A","Enabled":false},
                 {"QuotaSource":"codex","DisplayName":"B","Enabled":true},
                 {"InstanceId":"aaaaaaaa-0000-0000-0000-000000000003","QuotaSource":"kimi","DisplayName":"D","Enabled":true}],
         "Profiles":[{"Id":"11111111-1111-1111-1111-111111111111","Name":"one","Values":{"Style":0}},{"Id":"22222222-2222-2222-2222-222222222222","Name":"two","Values":{"Style":1}},
                     {"Id":"33333333-3333-3333-3333-333333333333","Name":"three"}]}
        """;
    private static readonly Guid s_second = Guid.Parse("22222222-2222-2222-2222-222222222222"), s_third = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static void Upgrade(string root, Action<string, bool> check)
    {
        var store = new SettingsStore(Path.Combine(root, "app-columns"), "1.4.4"); Directory.CreateDirectory(store.DirectoryPath);
        File.WriteAllText(store.FilePath, Before);
        var settings = store.Load();
        var hidden = Edit(settings, s => s.Show(Id(s, "C"), false));
        check("After an upgrade every profile shows what the shared list showed, in its order, and from then on its own",
            Shown(settings) == "C,B,D" && Listed(settings) == "C,A,B,D" && new[] { s_second, s_third }.All(id => Listed(Profiles.For(settings, id)) == "C,A,B,D" && Shown(Profiles.For(settings, id)) == "C,B,D" && Shown(Profiles.For(hidden, id)) == "C,B,D")
            && Shown(hidden) == "B,D" && settings.Apps.Select(app => app.InstanceId).Distinct().Count() == 4);

        var own = Edit(settings, s => { s.Show(Id(s, "C"), false); Order(s, "D", "C", "B", "A"); });
        store.Save(own); var file = JsonNode.Parse(File.ReadAllText(store.FilePath))!.AsObject(); var read = store.Load();
        check("Saved and read again, each profile keeps its own", Listed(read) == "D,C,B,A" && Shown(read) == "D,B" && Shown(Profiles.For(read, s_second)) == "C,B,D" && read.Entry(Id(read, "C"))!.SecretRevision != Guid.Empty);

        // The version before reads the profile in use from the list itself: its order, and Enabled of each application.
        var list = file["Apps"]!.AsArray();
        check("The file holds the profile in use as the versions before wrote it, with every account",
            list.Select(app => (string)app!["DisplayName"]!).SequenceEqual(["D", "C", "B", "A"]) && list.Select(app => (bool)app!["Enabled"]!).SequenceEqual([true, false, true, false])
            && (string)list[1]!["SecretRevision"]! == "cccccccc-0000-0000-0000-000000000000");
        // It then moves and shows applications there, and saves the profile in use without columns; the others keep theirs.
        var c = list[1]!; list.RemoveAt(1); c["Enabled"] = true; list.Insert(0, c);
        file["Profiles"]![0]!["Values"]!.AsObject().Remove(nameof(DeckSettings.UsageColumns));
        File.WriteAllText(store.FilePath, file.ToJsonString());
        var later = store.Load();
        check("What a version before changes in the list is taken over for the profile in use alone", Shown(later) == "C,D,B" && Listed(later) == "C,D,B,A" && Listed(Profiles.For(later, s_second)) == "C,A,B,D" && Shown(Profiles.For(later, s_second)) == "C,B,D");

        // The columns are the file's own as long as the list says the same, whatever else they hold: here one of two accounts, which the
        // list tells of the first. Hidden and moved there, the column keeps its accounts; an application added there gets a column.
        static JsonObject Columns(string apps) => JsonNode.Parse("""
            {"UsageColumns":[{"Id":"00000000-0000-0000-0000-0000000000f1","Accounts":["00000000-0000-0000-0000-00000000000a","00000000-0000-0000-0000-00000000000b"]},
                             {"Id":"00000000-0000-0000-0000-0000000000f2","Accounts":["00000000-0000-0000-0000-00000000000c"],"Enabled":false}],"Apps":[
            """ + string.Join(",", apps.Split(' ').Select(app => $$"""{"InstanceId":"00000000-0000-0000-0000-00000000000{{app[0]}}","Enabled":{{(app[1] == '+' ? "true" : "false")}}}""")) + "]}")!.AsObject();
        static string Taken(string apps)
        {
            var root = Columns(apps); UsageColumn.FromFile(root);
            return string.Join(" ", root["UsageColumns"].Deserialize<List<UsageColumn>>()!.Select(column => string.Concat(column.Accounts.Select(id => id.ToString()[^1])) + (column.Enabled ? "+" : "-")));
        }
        check("The file's columns are kept while its list agrees, and take over what a version before moved, hid, showed, added or removed",
            Taken("a+ c- b-") == "ab+ c-" && Taken("c- a+ b-") == "c- ab+" && Taken("a- c+ b-") == "ab- c+" && Taken("a+ c- b- d+") == "ab+ c- d+" && Taken("b- c-") == "b- c-" && Taken("a- c- b+") == "ab+ c-");
        // An account in two columns, hidden in the first: the list says that it showed.
        var doubled = JsonNode.Parse("""
            {"Apps":[{"InstanceId":"00000000-0000-0000-0000-00000000000a","Enabled":true}],"UsageColumns":[{"Accounts":["00000000-0000-0000-0000-00000000000a"],"Enabled":false},{"Accounts":["00000000-0000-0000-0000-00000000000a"],"Enabled":true}]}
            """)!.AsObject();
        UsageColumn.FromFile(doubled);
        check("Of an account's two columns the first stays, shown as the list says", doubled["UsageColumns"].Deserialize<List<UsageColumn>>() is [{ Enabled: true }]);
    }

    private static void Backup(Action<string, bool> check)
    {
        DeckSettings Import(string text)
        {
            using var file = new MemoryStream();
            ConfigBackup.Write(file, new(new BackupManifest { Version = "1.4.4", Exported = DateTimeOffset.Now }, text, new Dictionary<string, byte[]>(), null, null));
            file.Position = 0;
            var here = new DeckSettings(); here.Normalize();
            return ConfigBackup.Prepare(ConfigBackup.Read(file, new Version(1, 4, 4)), here, new Dictionary<string, BackupDisplay?>(), _ => false);
        }
        var old = Import(Before);
        check("A backup of a version before the columns imports as an upgrade does", Shown(old) == "C,B,D" && Listed(Profiles.For(old, s_second)) == "C,A,B,D" && Shown(Profiles.For(old, s_second)) == "C,B,D" && Shown(Profiles.For(old, s_third)) == "C,B,D");
        var apart = Edit(old, s => { s.Show(Id(s, "D"), false); Order(s, "B", "A", "C", "D"); });
        var again = Import(ConfigBackup.SettingsText(apart, "1.4.4"));
        check("A backup keeps each profile's own applications and order", Listed(again) == "B,A,C,D" && Shown(again) == "B,C" && Shown(Profiles.For(again, s_second)) == "C,B,D"
            && Profiles.AppsShown(again).Select(app => app.Name).Order().SequenceEqual(["B", "C", "D"]));
    }

    private static void Reading(Action<string, bool> check)
    {
        var settings = Two(out _, out var second); settings.AddColumn(App(ProviderId.Kimi, "D")).Enabled = false;
        settings = Edit(settings, s => { s.Show(Id(s, "B"), false); s.Show(Id(s, "C"), false); });
        var other = Profiles.For(settings, second); other.Show(Id(other, "A"), false); settings = Profiles.Store(settings, second, other); other = Profiles.For(settings, second);
        var both = UsageScope.Of(settings, [settings, other]); var alone = UsageScope.Of(settings, [settings]);
        check("What any profile in use shows is read, each application once, and nothing no such profile shows",
            Shown(settings) == "A" && Shown(other) == "B,C" && both.EnabledApps.Select(app => app.Name).Order().SequenceEqual(["A", "B", "C"]) && alone.EnabledApps.Select(app => app.Name).SequenceEqual(["A"])
            && UsageScope.Of(settings, [other]).EnabledApps.Count == 3 && Shown(settings) == "A");

        static void Off(DeckSettings s) => s.UsagePage = s.NotchSummary = s.CapsuleSummary = false;
        var quiet = settings.Copy(); Off(quiet); var quietOther = other.Copy(); Off(quietOther);
        check("A profile whose quotas show nowhere asks for none, and with no quota wanted nothing is read",
            UsageScope.Of(quiet, [quiet, other]) is { QuotaWanted: true } one && one.EnabledApps.Count == 2 && UsageScope.Of(quiet, [quietOther]) is { QuotaWanted: false } no && no.EnabledApps.Count == 0 && UsageScope.Reads(no).Count == 0);

        // Two full profiles with no application in common: all fourteen are read.
        const int most = AppPresets.MaximumShownApps;
        var wide = new DeckSettings { Apps = [.. Enumerable.Range(0, 2 * most).Select(i => App(ProviderId.Claude, "a" + i))] }; wide.Normalize(); var rest = wide.Copy();
        for (int i = 0; i < rest.UsageColumns.Count; i++) rest.UsageColumns[i].Enabled = i >= most;
        check("More applications are read than one profile can show", UsageScope.Of(wide, [wide, rest]).EnabledApps.Count == 2 * most);

        // When a round is due: something new is wanted, not when something no longer is.
        IReadOnlySet<string> Reads(DeckSettings s) => UsageScope.Reads(UsageScope.Of(s, [s]));
        bool Due(DeckSettings s, DeckSettings last) => !Reads(s).IsSubsetOf(Reads(last));
        var wsl = Edit(settings, s => s.IncludeWsl = !s.IncludeWsl); var key = Edit(settings, s => s.Entry(Id(s, "A"))!.SecretRevision = Guid.NewGuid()); var source = Edit(settings, s => s.Entry(Id(s, "A"))!.UsageSource = ProviderId.Pi);
        var agy = Edit(settings, s => s.AddColumn(App(ProviderId.Antigravity, "E"))); var cli = Edit(agy, s => s.Entry(Id(s, "E"))!.AntigravityCli = true);
        check("A round is due for an application, a key, a source or a switch that the last one did not read, and not for one no longer shown or one renamed",
            Due(both, settings) && !Due(settings, both) && !Due(settings, settings) && Due(wsl, settings) && Due(settings, wsl) && Due(key, settings) && Due(source, settings) && Due(cli, agy) && Due(agy, cli) && !Due(settings, cli)
            && !Due(Edit(settings, s => s.Entry(Id(s, "A"))!.DisplayName = "other"), settings));
        // One of two reads through the CLI, and so both do.
        var pair = Edit(cli, s => s.AddColumn(App(ProviderId.Antigravity, "F"))); var pairOff = Edit(pair, s => s.Entry(Id(s, "E"))!.AntigravityCli = false); var pairBoth = Edit(pair, s => s.Entry(Id(s, "F"))!.AntigravityCli = true);
        check("A round is due once Antigravity's CLI is wanted or wanted no longer, and not for a second application that wants it", Due(pairOff, pair) && Due(pair, pairOff) && !Due(pairBoth, pair) && Due(Edit(pair, s => s.Show(Id(s, "E"), false)), pair));
    }

    private static void Reminders(Action<string, bool> check)
    {
        var settings = Two(out _, out var second);
        settings = Edit(settings, s => { s.QuotaAlerts = false; s.Show(Id(s, "C"), false); });
        var other = Profiles.For(settings, second); other.QuotaAlerts = true; other.Show(Id(other, "A"), false); settings = Profiles.Store(settings, second, other); other = Profiles.For(settings, second);
        ProviderSnapshot At(ProviderId id, double used) => new(id) { LiveQuota = true, Quotas = [new("每周", used, null)] };
        QuotaLevels.Rise? Rises(params DeckSettings[] used)
        {
            var levels = new QuotaLevels(); var scope = UsageScope.Of(used[0], used); bool Told(Guid app) => UsageScope.Reminding(used, app) is not null;
            levels.Update(scope, [At(ProviderId.Claude, 10), At(ProviderId.Codex, 10)], Told);
            return levels.Update(scope, [At(ProviderId.Claude, 95), At(ProviderId.Codex, 75)], Told);
        }
        // A rose higher, but only the profile without reminders shows it.
        check("A quota is reminded of while a profile in use shows it and reminds, whatever the others do",
            Rises(settings, other)?.Entry.Name == "B" && Rises(settings) is null && Rises(other)?.Entry.Name == "B" && ReferenceEquals(UsageScope.Reminding([settings, other], Id(settings, "B")), other)
            && UsageScope.Reminding([settings, other], Id(settings, "A")) is null);
    }
}
