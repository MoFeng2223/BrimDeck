using System.Text.Json.Nodes;
using BrimDeck.Core;

// Which devices are not read (DeviceReadSwitches): both switches off, for each device by itself however it comes back; the upgrade from
// the switch that was the hardware's; and the reads the user asks for (DeviceReadRuns).
static class DeviceSwitchTests
{
    public static void Run(Action<string, bool> check)
    {
        try { Switches(check); Lists(check); }
        finally { DeviceReadSwitches.Use([]); DeviceReadSwitches.Bluetooth = DeviceReadSwitches.Receivers = null; }
        Upgrade(check);
        Runs(check).GetAwaiter().GetResult();
    }

    private static DeviceChoice Choice(string key, bool off, string? hardware = null, string name = "", string? place = null)
        => new() { Key = key, Name = name, Hardware = hardware, Place = place, Collapsed = !off, Expanded = false };

    private static void Switches(Action<string, bool> check)
    {
        static bool Off(DeviceLink link, params DeviceChoice[] choices) { DeviceReadSwitches.Use(choices); return DeviceReadSwitches.Off(link) is not null; }
        const string mouse = "3554:F5DF";
        check("Device switches: a device is not read only with both of its switches off, by any of its keys",
            Off(new("hid:" + mouse, mouse), Choice("compx:" + mouse, true, mouse)) && !Off(new("hid:" + mouse, mouse), Choice("compx:" + mouse, false, mouse))
            // A record of it left on, not connected, does not have it read again.
            && Off(new("hid:" + mouse, mouse), Choice("hid:" + mouse, false, mouse), Choice("compx:" + mouse, true, mouse)));
        var two = new[] { Choice("razer:1532:00B7:A", true, "1532:00B7", "Viper"), Choice("razer:1532:00B7:B", false, "1532:00B7", "Viper") };
        check("Device switches: of two of one model only the one turned off is not read, also where the other is new",
            Off(new("hid:1532:00B7:A", "1532:00B7", Names: "Viper"), two) && !Off(new("hid:1532:00B7:B", "1532:00B7", Names: "Viper"), two) && !Off(new("hid:1532:00B7:C", "1532:00B7", Names: "Viper"), two)
            // One without a serial cannot be told from it.
            && Off(new("hid:1532:00B7", "1532:00B7"), two[0]));
        var keyboard = Choice("hid:3837:1015", true, "3837:1015", "MCHOSE G75 Pro");
        check("Device switches: a device turned off stays off on its cable, its receiver and Bluetooth; a name that only says receiver tells nothing",
            Off(new("hid:3837:2015", "3837:2015", Names: "MCHOSE G75 Pro"), keyboard) && Off(new("bt:AABBCCDDEEFF", "05AC:1234", "AABBCCDDEEFF", Names: "MCHOSE G75 Pro"), keyboard)
            && Off(new("hid:3837:1015", "3837:1015", Names: "MCHOSE G75 Pro"), Choice("bt:AABBCCDDEEFF", true, null, "MCHOSE G75 Pro"))
            && !Off(new("hid:3837:2015", "3837:2015", Names: "2.4G Receiver"), Choice("hid:3837:1015", true, "3837:1015", "2.4G Receiver"))
            // Its cable's vendor and product are known for its receiver's, without a name to tell.
            && Off(new("hid:1532:0579", "1532:0579"), Choice("razer:1532:057A", true, "1532:057A", "BlackShark V3")) && Off(new("hid:1B1C:0A3D", "1B1C:0A3D"), Choice("corsair:1B1C:0A3E", true, "1B1C:0A3E", "Virtuoso"))
            && Off(new(null, "046D:C0A9", Place: DeviceLink.PlaceOf("port", 0xFF)), Choice("logitech:AAAA0009", true, "046D:C54F", "PRO X3", DeviceLink.PlaceOf("other", 1))));
        var buds = Choice("bt:AA0000000001", true, "0000:0001", "Buds");
        DeviceReadSwitches.Bluetooth = new HashSet<string> { "AA0000000001", "AA0000000002" };
        bool apart = !Off(new("bt:AA0000000002", "0000:0001", "AA0000000002", Names: "Buds"), buds);
        DeviceReadSwitches.Bluetooth = new HashSet<string> { "AA0000000002", "AA0000000003" };
        check("Device switches: earbuds paired again are the ones turned off, and a pair seen beside them is not, once they left too",
            apart && !Off(new("bt:AA0000000002", "0000:0001", "AA0000000002", Names: "Buds"), buds) && Off(new("bt:AA0000000003", "0000:0001", "AA0000000003", Names: "Buds"), buds));

        // Logitech: the slots of one receiver, told by their places before anything is asked.
        const string receiver = "046D:C52B";
        string one = DeviceLink.PlaceOf("port1", 1), second = DeviceLink.PlaceOf("port1", 2), moved = DeviceLink.PlaceOf("port2", 1);
        var placed = Choice("logitech:AAAA0001", true, receiver, "M720", one); var other = Choice("logitech:AAAA0002", false, receiver, "K780", second);
        DeviceReadSwitches.Receivers = new HashSet<string> { DeviceLink.PlaceIn(one)!.Value.Receiver };
        bool slots = Off(new(null, receiver, Place: one), placed, other) && !Off(new(null, receiver, Place: second), placed, other)
            && !Off(new(null, receiver, Place: DeviceLink.PlaceOf("port1", 3)), placed, other) && !Off(new(null, receiver, Place: moved), placed, other);
        DeviceReadSwitches.Receivers = new HashSet<string> { DeviceLink.PlaceIn(moved)!.Value.Receiver };
        check("Device switches: on a Logitech receiver only the slot turned off is left alone, also in another port",
            slots && Off(new(null, receiver, Place: moved), placed, other) && Off(new("logitech:AAAA0001", receiver, Place: second), placed, other) && !Off(new("logitech:BBBB0001", receiver, Place: moved, Names: "M720"), placed, other));
        check("Device switches: a receiver whose devices were all turned off before their slots were kept is sent nothing",
            Off(new(null, receiver, Place: one), Choice("logitech:AAAA0001", true, receiver), Choice("logitech:AAAA0002", true, receiver)));
        // One of them turned on again: the slots are asked who they are until it is found, and no longer.
        DeviceChoice[] upgraded = [Choice("logitech:AAAA0001", false, receiver), Choice("logitech:AAAA0002", true, receiver)];
        bool looked = !Off(new(null, receiver, Place: second), upgraded);
        DeviceReadSwitches.Placed("logitech:AAAA0001", one);
        check("Device switches: with one of them turned on again only it is looked for",
            looked && DeviceReadSwitches.Off(new(null, receiver, Place: one)) is null && DeviceReadSwitches.Off(new(null, receiver, Place: second)) is not null && Off(new(null, receiver, Place: second), upgraded));
    }

    private static void Lists(Action<string, bool> check)
    {
        // A device turned off is listed under the key the settings know, without the level another source still has of it.
        DeviceReadSwitches.Use([Choice("hid:3837:1015", true, "3837:1015", "G75"), Choice("bt:0000000000AA", false, null, "Phone")]);
        var roster = new DeviceRoster();
        roster.Set(DeviceSource.Hid, [new("hid:3837:1015", "G75", DeviceKind.Keyboard, DeviceSource.Hid, null) { Hardware = "3837:1015", Off = true }]);
        roster.Set(DeviceSource.Bluetooth, [new("bt:0000000000BB", "G75", DeviceKind.Keyboard, DeviceSource.Bluetooth, 80) { Address = "0000000000BB" }, new("bt:0000000000AA", "Phone", DeviceKind.Phone, DeviceSource.Bluetooth, null) { Address = "0000000000AA", Quiet = true }]);
        var off = roster.All.Where(device => device.Off).ToList(); int listed = roster.All.Count;
        DeviceReadSwitches.Use([]);
        check("Device switches: a device turned off is one entry without a level, and shows its level again once turned on",
            off is [{ Key: "hid:3837:1015", Percent: null }] && listed == 2 && roster.Merge() && roster.All.Any(device => device.Key == "bt:0000000000BB" && device.Percent == 80));

        // Connected again under another key it takes its record; one there without a reading is no reason not to; the order stays.
        List<DeviceChoice> saved = [Choice("bt:0000000000CC", false, null, "First"), Choice("razer:1532:00C1", false, "1532:00C1", "Viper"), Choice("bt:0000000000DD", false, null, "Last")];
        IReadOnlyList<DeviceBattery> now = [new("razer:1532:00C1", "Viper", DeviceKind.Mouse, DeviceSource.Hid, null) { Quiet = true }, new("bt:0000000000EE", "Viper", DeviceKind.Mouse, DeviceSource.Bluetooth, 50) { Address = "0000000000EE" },
            new("bt:0000000000DD", "Last", DeviceKind.Mouse, DeviceSource.Bluetooth, 50)];
        check("Device lists: a device keeps its place in the order while it is away and back under another key",
            DeviceLists.Remember(now, saved).Select(choice => choice.Key).Take(3).SequenceEqual(["bt:0000000000CC", "bt:0000000000EE", "bt:0000000000DD"]));
        var place = DeviceLink.PlaceOf("port", 1);
        check("Device lists: a record takes the slot its device is at", DeviceLists.Adopt([new("logitech:AAAA0001", "M720", DeviceKind.Mouse, DeviceSource.Logitech, 50) { Place = place }], [Choice("logitech:AAAA0001", true)]) is [{ Place: { } kept, Off: true }] && kept == place);

        // Another of the model does not take the record of one that is away; they are two in the lists as well.
        saved = [Choice("keychron:3434:D060:A", false, "3434:D060", "Keychron M6")];
        now = [new("keychron:3434:D060:B", "Keychron M6", DeviceKind.Other, DeviceSource.Hid, 50) { Hardware = "3434:D060" }];
        var (here, gone) = DeviceLists.Groups(now, saved, settled: true);
        check("Device lists: connected and not connected, two of one model each with its own record; none is away before the search is over",
            DeviceLists.Adopt(now, saved) is null && here is [{ Key: "keychron:3434:D060:B" }] && gone is [{ Key: "keychron:3434:D060:A" }]
            && DeviceLists.Groups(now, saved, settled: false).Gone.Count == 0 && DeviceLists.Groups([now[0] with { Key = "keychron:3434:D060:A", Percent = null, Quiet = true }], saved, true) is ([_], []));
        DeviceReadSwitches.Bluetooth = new HashSet<string> { "BB0000000001", "BB0000000002" }; DeviceReadSwitches.Bluetooth = new HashSet<string> { "BB0000000002" };
        check("Device lists: earbuds seen beside another pair of the name do not take its record once it leaves",
            DeviceLists.Adopt([new("bt:BB0000000002", "Buds", DeviceKind.Earbuds, DeviceSource.Bluetooth, 50) { Address = "BB0000000002" }], [Choice("bt:BB0000000001", false, null, "Buds")]) is null);
        var named = saved[0].Copy(); named.Label = "Mine"; List<DeviceChoice> anew = [Choice("bt:1", false), new() { Key = named.Key }];
        check("Device lists: undoing a deletion gives back the record also where the device has connected again meanwhile",
            DeviceLists.PutBack(anew, named, 0) is [{ Label: "Mine" }, { Key: "bt:1" }]);
        check("Device lists: a deleted record takes the hardware's read with it only where no other device has it",
            DeviceLists.SharesRead(now, saved, saved[0]) && !DeviceLists.SharesRead([], saved, saved[0]) && DeviceLists.SharesRead([], [.. saved, Choice("hid:3434:D060:C", true, "3434:d060")], saved[0]));
    }

    private static void Upgrade(Action<string, bool> check)
    {
        const string devices = """
            [{"Key":"razer:1532:00B7","Hardware":"1532:00B7","Read":false,"Collapsed":true,"Expanded":true,"Label":"Mine"},
             {"Key":"hid:1532:00B7","Hardware":"1532:00b7","Read":true,"Collapsed":true,"Expanded":true},
             {"Key":"bt:AA","Hardware":"BT:AA","Read":false,"Collapsed":true,"Expanded":false},
             {"Key":"bt:BB","Hardware":"BT:BB","Read":true,"Collapsed":false,"Expanded":true},
             {"Key":"old"}]
            """;
        var root = (JsonObject)JsonNode.Parse($$"""{"AppVersion":"1.4.4","DeviceChoices":{{devices}},"Profiles":[{"Id":"8d0f6a52-0f0b-4f54-9a43-1d5f0f4c0a01","Name":"P","Values":{"DeviceChoices":{{devices}} } }]}""")!;
        var read = SettingsMigrations.Read(root, new Version(1, 4, 4), out _).DeviceChoices;
        var profile = root["Profiles"]![0]!["Values"]!["DeviceChoices"]!.AsArray();
        check("Device switches: a device whose reading was turned off shows nowhere after the upgrade, nor does another of its hardware; the rest stay",
            read.Select(device => (device.Key, device.Collapsed, device.Expanded, device.Hardware)).SequenceEqual([("razer:1532:00B7", false, false, "1532:00B7"), ("hid:1532:00B7", false, false, "1532:00b7"),
                ("bt:AA", false, false, null), ("bt:BB", false, true, null), ("old", true, true, null)]) && read[0].Label == "Mine"
            && profile.All(device => !device!.AsObject().ContainsKey("Read")) && !profile[0]!["Expanded"]!.GetValue<bool>());
        // Turned on again and saved, it is not turned off by the next start.
        DeviceLists.Show(read, read[0], collapsed: false, expanded: true); DeviceReadSwitches.Use(read);
        check("Device switches: turned on again, no other record of the device keeps it off", DeviceReadSwitches.Off(new("hid:1532:00B7", "1532:00B7")) is null && read[2].Off);
        DeviceReadSwitches.Use([]);
        check("Device switches: the upgrade happens once", SettingsMigrations.Read(System.Text.Json.JsonSerializer.Serialize(new DeckSettings { DeviceChoices = read })).DeviceChoices[0] is { Expanded: true, Off: false });
    }

    private static async Task Runs(Action<string, bool> check)
    {
        int changes = 0; var runs = new DeviceReadRuns(() => Interlocked.Increment(ref changes), TimeSpan.FromMilliseconds(80));
        var slow = new TaskCompletionSource(); int reading = 0, most = 0; bool called = false;
        async Task Read(Task until, CancellationToken end) { most = Math.Max(most, Interlocked.Increment(ref reading)); await until; called |= end.IsCancellationRequested; Interlocked.Decrement(ref reading); }
        var first = runs.Run("a", end => Read(slow.Task, end));
        bool busy = runs.Running("a") && !runs.Running("b");
        await runs.Run("a", _ => { most = 9; return Task.CompletedTask; });
        await first;
        bool free = !runs.Running("a");
        bool asked = false; var second = runs.Run("a", end => { asked = true; return Read(Task.CompletedTask, end); });
        await Task.Delay(20); bool waited = !asked && runs.Running("a");
        slow.SetResult(); await second;
        check("Device read now: one read at a time; it ends when its time is up, and the next waits for what is still under way",
            busy && free && called && waited && asked && most == 1 && !runs.Running("a") && changes >= 4);
        var failing = await Task.Run(async () => { try { await runs.Run("b", _ => throw new InvalidOperationException()); return false; } catch (InvalidOperationException) { return true; } });
        var never = new TaskCompletionSource(); var off = runs.Run("c", _ => never.Task); runs.End("c"); await off;
        check("Device read now: a failed read and one called off leave the button usable", failing && !runs.Running("b") && !runs.Running("c"));
    }
}
