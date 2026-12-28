using System.Runtime.InteropServices;
using System.Windows.Threading;
using BrimDeck.Core;
using Windows.Gaming.Input;

namespace BrimDeck.Native;

// Game controllers through Windows.Gaming.Input: Xbox controllers on the Xbox Wireless adapter or a cable, and others Windows
// gives a battery report for (RawGameController.TryGetBatteryReport: remaining and full capacity, and whether it charges).
// Only while the page or the collapsed reading shows (DeviceDemand.Watch): the reports carry no event, so they are read when
// a controller arrives and every 15 seconds (DevicePolling.Ask). A controller that is also a connected Bluetooth device merges with that entry by
// its vendor and product (DeviceRoster). What a report's level is worth is GamepadBattery's to say. A Flydigi pad's
// placeholder report gives no level (the pads read over HID are left to that read); the Xbox 360 wireless receiver's controllers, which give no report there, are read through XInput. A controller
// read before is asked on the timer only once it has been played since it was last asked (DeviceUse), when it can be told
// apart: the only controller with its ids that Windows' raw input lists (DeviceUse.PadWith).
internal sealed class GamingBatteries(Dispatcher dispatcher, Action<DeviceSource, IReadOnlyList<DeviceBattery>> report) : IDeviceSource
{
    private DispatcherTimer? _poll;
    private bool _running, _reading, _rerun, _rerunAtOnce;
    // The last readings reported, by key: what a controller left alone shows.
    private Dictionary<string, DeviceBattery> _shown = [];
    private int _generation;
    // Once its first read is told; listening only, it reads nothing.
    public bool Listed => !_running || _listed;
    private bool _listed;

    public void Start(DeviceDemand demand)
    {
        if (demand != DeviceDemand.Watch) { Stop(); return; }
        if (_running) return;
        _running = true; _listed = false;
        try
        {
            RawGameController.RawGameControllerAdded += Changed;
            RawGameController.RawGameControllerRemoved += Changed;
        }
        catch { }
        _poll ??= DevicePolling.Ask.Timer(dispatcher, () => Read(atOnce: false));
        _poll.Start();
        Read(atOnce: true);
    }

    public void Stop()
    {
        if (!_running) return;
        _generation++;
        _running = false;
        _reading = false;
        _rerun = _rerunAtOnce = false;
        while (_asked.TryDequeue(out var asked)) asked.Done.TrySetResult();
        _shown = [];
        try
        {
            RawGameController.RawGameControllerAdded -= Changed;
            RawGameController.RawGameControllerRemoved -= Changed;
        }
        catch { }
        _poll?.Stop();
        report(DeviceSource.Gaming, []);
    }

    public void Refresh() { if (_running) Read(atOnce: false); }
    public void ReadNow(bool woke) { if (_running) Read(atOnce: woke); }
    // The controllers the user asked for, by key or, one without an entry here, by its vendor and product; read with none other.
    private readonly Queue<(HashSet<string> Keys, string? Hardware, CancellationToken End, TaskCompletionSource Done)> _asked = [];
    public Task ReadOne(DeviceBattery device, IReadOnlyList<DeviceBattery> behind, CancellationToken end)
    {
        if (!_running) return Task.CompletedTask;
        var keys = behind.Where(entry => entry.Source == DeviceSource.Gaming).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
        if (keys.Count == 0 && (device.Kind != DeviceKind.Controller || device.Hardware is null)) return Task.CompletedTask;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _asked.Enqueue((keys, keys.Count == 0 ? device.Hardware : null, end, done));
        ReadAsked();
        return done.Task;
    }
    private void ReadAsked()
    {
        if (_reading) return;
        (HashSet<string> Keys, string? Hardware, CancellationToken End, TaskCompletionSource Done) one;
        do { if (!_asked.TryDequeue(out one)) return; if (one.End.IsCancellationRequested) one.Done.TrySetResult(); }
        while (one.End.IsCancellationRequested);
        _reading = true;
        int generation = _generation;
        var shown = _shown;
        _ = Task.Run(() =>
        {
            var devices = ReadBackground(shown, atOnce: true, (key, hardware) => one.Keys.Contains(key) || hardware == one.Hardware, one.End);
            // Answered too late, it is passed over: what showed before stands.
            dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (Ended(generation, one.End.IsCancellationRequested ? null : devices)) Next(); one.Done.TrySetResult(); });
        });
    }
    // A read is over: its list, if any, is what shows. False when the source has stopped meanwhile.
    private bool Ended(int generation, List<DeviceBattery>? devices)
    {
        if (generation != _generation) return false;
        _reading = false;
        if (!_running) return false;
        if (devices is null) return true;
        _shown = devices.GroupBy(device => device.Key).ToDictionary(group => group.Key, group => group.First());
        report(DeviceSource.Gaming, devices);
        _listed = true;
        return true;
    }
    // What was asked for meanwhile: the controllers of the user's, then a read of all.
    private void Next()
    {
        if (_asked.Count > 0) ReadAsked();
        else if (_rerun) { bool again = _rerunAtOnce; _rerun = _rerunAtOnce = false; Read(again); }
    }
    private void Changed(object? sender, RawGameController controller) => dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (_running) Read(atOnce: true); });

    // atOnce: every controller whatever its use (one came or went, the computer woke).
    private void Read(bool atOnce)
    {
        if (!_running) return;
        if (_reading) { _rerun = true; _rerunAtOnce |= atOnce; return; }
        _reading = true;
        int generation = _generation;
        var shown = _shown;
        _ = Task.Run(() =>
        {
            var devices = ReadBackground(shown, atOnce);
            dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (Ended(generation, devices)) Next(); });
        });
    }

    // only: the controllers (by key, vendor and product) the user asked for; every other keeps the reading shown, asked nothing.
    private static List<DeviceBattery> ReadBackground(IReadOnlyDictionary<string, DeviceBattery> shown, bool atOnce, Func<string, string, bool>? only = null, CancellationToken end = default)
    {
        var devices = new List<DeviceBattery>();
        bool any = false;
        try
        {
            foreach (var controller in RawGameController.RawGameControllers)
            {
                if (end.IsCancellationRequested) return devices;
                any = true;
                if (!controller.IsWireless) continue;
                string key = "gip:" + (controller.NonRoamableId ?? Devices.Hardware(controller.HardwareVendorId, controller.HardwareProductId));
                if (only is not null && !only(key, Devices.Hardware(controller.HardwareVendorId, controller.HardwareProductId)))
                {
                    if (shown.TryGetValue(key, out var other)) devices.Add(other);
                    continue;
                }
                // Turned off, it is asked nothing; it stays listed.
                string ids = Devices.Hardware(controller.HardwareVendorId, controller.HardwareProductId);
                string named = controller.DisplayName is { Length: > 0 } display ? display : Loc.T("游戏手柄", "Game controller");
                var bare = new DeviceBattery(key, named, DeviceKind.Controller, DeviceSource.Gaming, null) { Hardware = ids };
                if (DeviceReadSwitches.Off(DeviceLink.Of(bare)) is not null) { devices.Add(bare with { Off = true }); continue; }
                // Read before and not played since it was last asked: its reading stands, nothing is asked.
                if (shown.TryGetValue(key, out var standing) && standing is { Off: false, Quiet: false })
                {
                    string? pad = DeviceUse.PadWith(controller.HardwareVendorId, controller.HardwareProductId);
                    if (atOnce) DeviceUse.Asked(pad, InputFrom.Pad, "gaming");
                    else if (!DeviceUse.Due(pad, InputFrom.Pad, "gaming")) { devices.Add(standing); continue; }
                }
                if (end.IsCancellationRequested) return devices;
                var battery = controller.TryGetBatteryReport();
                if (battery is null || battery.Status == Windows.System.Power.BatteryStatus.NotPresent)
                {
                    // A read the user asked for that gives nothing leaves the reading there was.
                    if (only is not null && standing is { Percent: not null }) devices.Add(standing);
                    // Connected without a level, one the settings remember is listed there all the same.
                    else if (DeviceReadSwitches.Devices.Any(known => known.Key == key)) devices.Add(bare with { Quiet = true });
                    continue;
                }
                // A Flydigi pad's report is a constant placeholder (Flydigi.WindowsPlaceholder): a pad the Flydigi family reads over
                // HID is listed there, any other (the Vader 4 Pro) is listed here without a level.
                int vendor = controller.HardwareVendorId, product = controller.HardwareProductId;
                int? left = battery.RemainingCapacityInMilliwattHours, capacity = battery.FullChargeCapacityInMilliwattHours;
                bool xbox360 = vendor == Flydigi.MicrosoftVendor && product == Flydigi.Xbox360Product && left == 1000 && capacity == 1000;
                bool placeholder = Flydigi.WindowsPlaceholder(vendor, product, xbox360 ? HidName(vendor, product) : null, left, capacity);
                if (placeholder && Flydigi.ReadOverHid(vendor, product)) continue;
                var read = placeholder ? new BatteryRead(null) : GamepadBattery.Read(vendor, product, left, capacity, battery.DesignCapacityInMilliwattHours);
                if (read.Percent is null && only is not null && standing is { Percent: not null }) { devices.Add(standing); continue; }
                devices.Add(bare with { Percent = read.Percent, Charging = battery.Status == Windows.System.Power.BatteryStatus.Charging, Accuracy = read.Accuracy });
            }
        }
        catch { if (only is not null) devices.AddRange(shown.Values.Where(other => devices.All(device => device.Key != other.Key))); }
        // The Xbox 360 wireless receiver's controllers, through XInput (XInputBattery): asked only while some controller is
        // there, and not when Windows.Gaming.Input already gave the receiver's battery.
        string receiver = Devices.Hardware(XInputBattery.Microsoft, XInputBattery.Receiver360);
        if (any && !end.IsCancellationRequested && !devices.Any(device => device.Hardware == receiver))
            try { devices.AddRange(XInput.Receiver360(receiver, shown, only, end)); } catch { }
        return devices;
    }

    // The product strings of the USB HID collections with these ids, joined, or null: Windows.Gaming.Input's DisplayName for a pad
    // on an Xbox 360 id is Windows' own ("Xbox 360 Controller for Windows"), the HID collection's is the maker's. Asked only for
    // a placeholder report on 045E:028E; each collection is opened with no access, once for its path.
    private static readonly Dictionary<string, string> HidNames = new(StringComparer.OrdinalIgnoreCase);
    private static string? HidName(int vendor, int product)
    {
        var names = new List<string>();
        try
        {
            foreach (var path in Hid.Paths())
            {
                if (Hid.IsBluetooth(path) || Hid.Ids(path) != (vendor, product)) continue;
                if (HidNames.TryGetValue(path, out var name)) names.Add(name);
                else if (Hid.Query(path)?.ProductName is { Length: > 0 } read) names.Add(HidNames[path] = read);
            }
        }
        catch { }
        return names.Count > 0 ? string.Join(" | ", names) : null;
    }

    // xinput1_4 (Windows 8 and later), loaded once: XInputGetCapabilitiesEx by its ordinal (108), as SDL loads it, and
    // XInputGetBatteryInformation by name. Each call answers at once for an empty slot.
    private static class XInput
    {
        private const uint Success = 0;
        private const byte GamepadBattery = 0x00;

        [StructLayout(LayoutKind.Sequential)]
        private struct CapabilitiesEx
        {
            public byte Type, SubType;
            public ushort Flags;
            public ushort Buttons;
            public byte LeftTrigger, RightTrigger;
            public short LeftX, LeftY, RightX, RightY;
            public ushort LeftMotor, RightMotor;
            public ushort VendorId, ProductId, ProductVersion, Unknown1;
            public uint Unknown2;
        }
        [StructLayout(LayoutKind.Sequential)] private struct BatteryInformation { public byte Type, Level; }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint GetCapabilitiesEx(uint reserved, uint user, uint flags, out CapabilitiesEx capabilities);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint GetBatteryInformation(uint user, byte type, out BatteryInformation information);
        [DllImport("kernel32.dll")] private static extern IntPtr GetProcAddress(IntPtr module, IntPtr ordinal);

        private static readonly Lazy<(GetCapabilitiesEx Capabilities, GetBatteryInformation Battery)?> Api = new(() =>
        {
            if (!NativeLibrary.TryLoad("xinput1_4.dll", typeof(XInput).Assembly, DllImportSearchPath.System32, out var library)) return null;
            IntPtr capabilities = GetProcAddress(library, 108);
            if (capabilities == IntPtr.Zero || !NativeLibrary.TryGetExport(library, "XInputGetBatteryInformation", out var battery)) return null;
            return (Marshal.GetDelegateForFunctionPointer<GetCapabilitiesEx>(capabilities), Marshal.GetDelegateForFunctionPointer<GetBatteryInformation>(battery));
        });

        public static IEnumerable<DeviceBattery> Receiver360(string hardware, IReadOnlyDictionary<string, DeviceBattery> shown, Func<string, string, bool>? only, CancellationToken end)
        {
            if (Api.Value is not { } api) yield break;
            for (uint slot = 0; slot < 4 && !end.IsCancellationRequested; slot++)
            {
                string key = $"xinput:{hardware}:{slot}";
                var bare = new DeviceBattery(key, Loc.T("Xbox 360 无线手柄", "Xbox 360 Wireless Controller"), DeviceKind.Controller, DeviceSource.Gaming, null) { Hardware = hardware };
                if (DeviceReadSwitches.Off(DeviceLink.Of(bare)) is not null)
                {
                    if (api.Capabilities(1, slot, 0, out var there) == Success && XInputBattery.Receiver360Slot(there.ProductId, there.Flags)) yield return bare with { Off = true };
                    continue;
                }
                if (only is not null && !only(key, hardware)) { if (shown.TryGetValue(key, out var other)) yield return other; continue; }
                if (api.Capabilities(1, slot, 0, out var capabilities) != Success || !XInputBattery.Receiver360Slot(capabilities.ProductId, capabilities.Flags)) continue;
                if (api.Battery(slot, GamepadBattery, out var information) != Success || XInputBattery.Battery(information.Type, information.Level) is not { } read)
                {
                    if (only is not null && shown.TryGetValue(key, out var before) && before.Percent is not null) yield return before;
                    continue;
                }
                yield return bare with { Percent = read.Percent, Charging = read.Charging, Accuracy = read.Accuracy };
            }
        }
    }

    public void Dispose() => Stop();
}
