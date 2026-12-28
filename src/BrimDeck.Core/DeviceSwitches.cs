namespace BrimDeck.Core;

// What is known of a device before anything is sent to it: its key (null for a Logitech receiver's slot not identified yet), its
// vendor and product, its Bluetooth address, its place on a Logitech receiver (Place) and the names it may go by.
public sealed record DeviceLink(string? Key, string? Hardware = null, string? Address = null, string? Place = null, params string?[] Names)
{
    public static DeviceLink Of(DeviceBattery device) => new(device.Key, device.Hardware, device.Address, device.Place, device.Name);
    // A slot of a Logitech receiver, or a cable's one: its index and a mark of the receiver there (its HidInfo.Group, which names
    // the USB port). A device is told by it without being asked who it is.
    public static string PlaceOf(string group, byte index)
        => index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "@" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(group.ToLowerInvariant())), 0, 6);
    public static (byte Index, string Receiver)? PlaceIn(string? place)
        => place?.Split('@') is [var index, var receiver] && byte.TryParse(index, out var at) ? (at, receiver) : null;
}

// The devices the settings remember, set by the app, asked by the readers on their own threads before a request is sent. A device
// with both of its switches off (DeviceChoice.Off) is not read: nothing is sent to it, and it is listed without a level.
//
// Whether a device is off (Off) is told from what is known of it without asking:
// - A device remembered (Is: its key, whichever reader named it, its address, or its place on a receiver) follows its own switches.
//   Off wins where several of its records match, so a record left on never has it read again.
// - A device not remembered that may be one turned off, come back another way (MayBe: its receiver, its cable, Bluetooth, another
//   address, no serial to tell two of a model apart), is taken for that one: it is not asked in order to find out.
public static class DeviceReadSwitches
{
    public sealed record Known(string Key, string Name, DeviceKind Kind, string? Hardware, string? Place, bool Off);
    // Off: the keys turned off, the same set while none was switched, so a reader can tell a switch by the set alone.
    private sealed record State(IReadOnlyList<Known> Devices, IReadOnlySet<string> Off);
    private static volatile State _state = new([], new HashSet<string>(StringComparer.Ordinal));
    // The places the readers found devices at (Placed), for those whose record has none yet.
    private static readonly Dictionary<string, string> _places = new(StringComparer.Ordinal);
    private static readonly object _gate = new();
    private static volatile IReadOnlySet<string>? _bluetooth, _receivers;
    public static IReadOnlyList<Known> Devices => _state.Devices;
    public static IReadOnlySet<string> OffKeys => _state.Off;
    // The addresses of the Bluetooth devices connected now (BluetoothBatteries), and the marks of the Logitech receivers there
    // (DeviceLink.PlaceOf, HidBatteries); null while they are not listed.
    public static IReadOnlySet<string>? Bluetooth { get => _bluetooth; set { _bluetooth = value; if (value is { Count: > 1 }) foreach (var one in value) foreach (var other in value) if (one != other) Two.TryAdd(("bt:" + one, other), 0); } }
    public static IReadOnlySet<string>? Receivers { get => _receivers; set => _receivers = value; }

    public static void Use(IEnumerable<DeviceChoice> choices)
    {
        lock (_gate)
        {
            List<Known> known = [.. choices.Select(choice => new Known(choice.Key, choice.Name.Length > 0 ? choice.Name : choice.Hardware ?? choice.Key, choice.Kind, choice.Hardware, choice.Place ?? _places.GetValueOrDefault(choice.Key), choice.Off))];
            var off = known.Where(device => device.Off).Select(device => device.Key).ToHashSet(StringComparer.Ordinal);
            var was = _state.Off;
            _state = new(known, was.SetEquals(off) ? was : off);
        }
    }
    // A reader identified the device at a place: known at once, so no other slot is asked to find it (MayBe). The settings keep it later
    // (DeviceLists.Adopt).
    public static void Placed(string key, string place)
    {
        lock (_gate)
        {
            _places[key] = place;
            if (_state.Devices.Any(device => device.Key == key && device.Place != place))
                _state = new([.. _state.Devices.Select(device => device.Key == key ? device with { Place = place } : device)], _state.Off);
        }
    }

    // The device turned off that this one is, or may be; null when it is read.
    public static Known? Off(DeviceLink link)
    {
        var state = _state;
        if (state.Off.Count == 0) return null;
        Known? own = null;
        foreach (var device in state.Devices)
            if (Is(device, link)) { if (device.Off) return device; own = device; }
        return own is not null ? null : state.Devices.FirstOrDefault(device => device.Off && MayBe(device, link));
    }
    // Whether every device remembered on this receiver is off, one at least: the receiver itself is then sent nothing.
    public static bool AllOff(string hardware)
    {
        var there = Devices.Where(device => string.Equals(device.Hardware, hardware, StringComparison.OrdinalIgnoreCase)).ToList();
        return there.Count > 0 && there.All(device => device.Off);
    }
    // The record of a device that gave no reading, for the key, name and kind it stays listed under: one a reader gave before one
    // the unread listing did ("hid:").
    public static Known? Remembered(DeviceLink link) => Devices.Where(device => Fits(device, link))
        .OrderBy(device => device.Key.StartsWith("hid:", StringComparison.Ordinal) ? 1 : 0).ThenBy(device => Is(device, link) ? 0 : 1).FirstOrDefault();
    // Whether a record is of this device as far as can be told: it is it, or has its vendor and product and nothing tells them apart.
    public static bool Fits(Known device, DeviceLink link) => Is(device, link) || Same(device.Hardware, link.Hardware) && !Apart(device.Key, link);

    public static bool Is(Known device, DeviceLink link)
        => link.Key is { } key ? device.Key == key || Core.Devices.SameIdentity(device.Key, key) || link.Address is { } address && device.Key == "bt:" + address
            : link.Place is not null && device.Place == link.Place;

    private static bool MayBe(Known device, DeviceLink link)
    {
        if (device.Key.StartsWith("logitech:", StringComparison.Ordinal))
        {
            // A receiver's slot not identified yet: the same slot of a receiver moved to another port, or a device whose slot was
            // never kept (its reading turned off before that was). Its slot is then only looked for, by asking the slots not identified
            // who they are, while one turned on has yet to be found among them.
            if (link.Key is null && Same(device.Hardware, link.Hardware)
                && (DeviceLink.PlaceIn(device.Place) is { } was ? Receivers?.Contains(was.Receiver) != true && DeviceLink.PlaceIn(link.Place)?.Index == was.Index
                    : !Devices.Any(other => !other.Off && other.Place is null && Same(other.Hardware, link.Hardware)))) return true;
        }
        // One vendor and product, and nothing on both sides to tell two of them apart. A Logitech receiver's are its devices' own.
        else if (link.Key is not null && Same(device.Hardware, link.Hardware) && !Apart(device.Key, link)) return true;
        // The same device under another vendor and product or address: a cable known for its receiver, or the same name.
        if (Apart(device.Key, link)) return false;
        if (device.Hardware is { } a && link.Hardware is { } b && Cables.Any(pair => Same(pair.Receiver, a) && Same(pair.Cable, b) || Same(pair.Receiver, b) && Same(pair.Cable, a))) return true;
        bool air = device.Key.StartsWith("bt:", StringComparison.Ordinal) || link.Address is not null;
        return (air || Vendor(device.Hardware) is { } vendor && vendor == Vendor(link.Hardware))
            && link.Names.Any(name => Telling(name) && (string.Equals(name!.Trim(), device.Name.Trim(), StringComparison.OrdinalIgnoreCase) || device.Kind == DeviceKind.Phone && Core.Devices.SamePhone(name, device.Name)));
    }

    // The receivers and the cables of the same devices; Logitech's is the PRO X3 SUPERSTRIKE's (Hidpp).
    private static readonly (string Receiver, string Cable)[] Cables = [.. Dongles.Twins, .. Dongles.CableWins, (Core.Devices.Hardware(Hidpp.Vendor, 0xC54F), Core.Devices.Hardware(Hidpp.Vendor, 0xC0A9)),
        .. Corsair.Catalog.Where(model => model.Receiver >= 0).Select(model => (Core.Devices.Hardware(Corsair.Vendor, model.Receiver), Core.Devices.Hardware(Corsair.Vendor, model.Product)))];

    // Whether what both sides say of themselves tells them apart: two serials of one vendor and product, two Logitech units, or two
    // Bluetooth addresses while the remembered one is still connected (a device paired again gets a new address).
    public static bool Apart(string key, DeviceLink link)
    {
        if (link.Address is { } address && key.StartsWith("bt:", StringComparison.Ordinal))
        {
            if (key[3..] == address) return false;
            return Bluetooth?.Contains(key[3..]) == true || Two.ContainsKey((key, address));
        }
        if (link.Key is not { } other) return false;
        if (key.StartsWith("logitech:", StringComparison.Ordinal) && other.StartsWith("logitech:", StringComparison.Ordinal)) return key != other && !key.AsSpan(9).Contains(':') && !other.AsSpan(9).Contains(':');
        return Core.Devices.Identity(key) is { } a && Core.Devices.Identity(other) is { } b && Core.Devices.Serial(a) && Core.Devices.Serial(b) && a[..9] == b[..9] && a != b;
    }
    // Bluetooth devices seen connected together, which are therefore two, also once one has gone.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Key, string Address), byte> Two = new();
    // A name that says which device it is, not only that it is a receiver of a brand's.
    private static bool Telling(string? name) => !string.IsNullOrWhiteSpace(name)
        && !new[] { "receiver", "dongle", "2.4g", "wireless device", "usb device", "接收器" }.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
    private static string? Vendor(string? hardware) => hardware is { Length: >= 4 } ? hardware[..4].ToUpperInvariant() : null;
    private static bool Same(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

// The reads the user asks for (one device, or all looked for again), one at a time for each. A read that takes longer than Limit is
// called off: it sends nothing more, and its device can be asked for again at once, though what is still under way ends first.
public sealed class DeviceReadRuns(Action changed, TimeSpan? limit = null)
{
    // Longer than the slowest single read (a Corsair receiver's seven seconds, earbuds' eight to connect).
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);
    private readonly Dictionary<string, CancellationTokenSource> _running = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task> _last = new(StringComparer.Ordinal);

    public bool Running(string key) => _running.ContainsKey(key);
    // Called off: its reading was turned off, or nothing is read any longer.
    public void End(string key) { if (_running.TryGetValue(key, out var run)) run.Cancel(); }
    public void EndAll() { foreach (var run in _running.Values.ToList()) run.Cancel(); }

    // On the UI thread; read is given what calls it off. Nothing while one of the same key runs.
    public async Task Run(string key, Func<CancellationToken, Task> read)
    {
        if (_running.ContainsKey(key)) return;
        var end = _running[key] = new CancellationTokenSource();
        var before = _last.GetValueOrDefault(key);
        changed();
        try
        {
            end.CancelAfter(limit ?? Limit);
            var ended = new TaskCompletionSource();
            using var _ = end.Token.Register(() => ended.TrySetResult());
            var work = _last[key] = After(before, read, end.Token);
            await Task.WhenAny(work, ended.Task);
            // Its own fault, if any, is the caller's to tell.
            if (work.IsCompleted) { _last.Remove(key); await work; }
        }
        finally { end.Cancel(); _running.Remove(key); changed(); }
    }
    private static async Task After(Task? before, Func<CancellationToken, Task> read, CancellationToken end)
    {
        if (before is not null) try { await before; } catch { }
        if (end.IsCancellationRequested) return;
        try { await read(end); }
        catch (OperationCanceledException) when (end.IsCancellationRequested) { }
    }
}
