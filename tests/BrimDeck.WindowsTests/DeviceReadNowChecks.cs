using System.Collections.Concurrent;
using System.IO;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

// The USB devices' worker (HidBatteries) with two invented mice of one model: which of them is asked once one is turned off, and the
// reads the user asks for. No collection of this machine is opened: the listing, the attributes and the reads are all invented.
internal static class DeviceReadNowChecks
{
    private const string Hardware = "3434:D060";
    private static string PathOf(string id) => $@"\\?\hid#vid_3434&pid_d060&mi_01&col02#7&{id}&0&0001#{{4d1e55b2-f16f-11cf-88cb-001111000030}}";

    public static void Run(Action<string, bool> check)
    {
        var (paths, describe, carry) = (HidBatteries.ListPaths, HidBatteries.Describe, HidBatteries.Carry);
        var asked = new ConcurrentQueue<string>(); int under = 0, most = 0;
        // What a read of several requests asks before each of them (HidDevice).
        Action between = () => { }, sending = () => { };
        Func<string, string, BatteryRead?> answer = (device, _) => new BatteryRead(device == "aaaa" ? 80 : 60);
        HidBatteries.ListPaths = () => [PathOf("aaaa"), PathOf("bbbb")];
        HidBatteries.Describe = (path, _) => new HidInfo
        {
            Path = path, Vendor = path.Contains("dddd", StringComparison.Ordinal) ? 0x1234 : 0x3434, Product = path.Contains("cccc", StringComparison.Ordinal) ? 0xD061 : 0xD060, UsagePage = 0xFFC1, Usage = 1, InputLength = 64, OutputLength = 64, FeatureLength = 64,
            ProductName = "Keychron M6", Serial = path.Contains("aaaa", StringComparison.Ordinal) ? "A" : "B", InputIds = [0xB4], OutputIds = [0xB3], FeatureIds = [0xB3]
        };
        HidBatteries.Carry = (info, way) =>
        {
            string device = new[] { "aaaa", "cccc" }.FirstOrDefault(id => info.Path.Contains(id, StringComparison.Ordinal)) ?? "bbbb";
            most = Math.Max(most, Interlocked.Increment(ref under));
            asked.Enqueue(device);
            try { between = () => HidDevice.ThrowIfHalted(info); sending = () => HidDevice.Send(info); return answer(device, way.Name); }
            finally { Interlocked.Decrement(ref under); }
        };
        var roster = new DeviceRoster(); HidBatteries? source = null;
        var dispatcher = Dispatcher.CurrentDispatcher;
        bool Until(Func<bool> met, int ms = 5000)
        {
            long end = Environment.TickCount64 + ms;
            while (!met() && Environment.TickCount64 < end) { dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); Thread.Sleep(5); }
            return met();
        }
        DeviceBattery? A() => roster.All.FirstOrDefault(device => device.Key.EndsWith(":A", StringComparison.Ordinal));
        DeviceBattery? B() => roster.All.FirstOrDefault(device => device.Key.EndsWith(":B", StringComparison.Ordinal));
        Task Read(CancellationToken end = default) { var device = A()!; return source!.ReadOne(device, roster.Behind(device.Key), end); }
        try
        {
            DeviceReadSwitches.Use([]);
            source = new HidBatteries(dispatcher, (from, devices) => roster.Set(from, devices)); source.Start(DeviceDemand.Watch);
            check("Devices: two of one model are read each by itself", Until(() => A()?.Percent == 80 && B()?.Percent == 60));
            string key = A()!.Key, way = DeviceReadStore.Book.Entry(Hardware)?.Way ?? "";

            // One of the two turned off, with a record of the model left on that is not connected.
            DeviceReadSwitches.Use([new() { Key = key, Name = "M6", Hardware = Hardware, Collapsed = false, Expanded = false }, new() { Key = "hid:3434:D060:C", Name = "Keychron M6", Hardware = Hardware }]);
            source.ReadNow(woke: true);
            Until(() => A()?.Off == true); asked.Clear(); var found = source.Find(default); Until(() => found.IsCompleted);
            check("Devices: with one turned off nothing is sent to it while the other is read; it stays listed",
                A() is { Off: true, Percent: null } && asked.Contains("bbbb") && !asked.Contains("aaaa") && B()?.Percent == 60 && roster.All.Count == 2);
            DeviceReadSwitches.Use([new() { Key = key, Name = "M6", Hardware = Hardware }]); source.Refresh();
            check("Devices: turned on again it is read at once", Until(() => A() is { Off: false, Percent: 80 }));

            // Read now: found, without an answer, and called off.
            var ways = new ConcurrentQueue<string>(); asked.Clear();
            answer = (device, name) => { if (device == "aaaa") ways.Enqueue(name); return device == "aaaa" ? null : new BatteryRead(60); };
            var read = Read(); bool ended = Until(() => read.IsCompleted);
            check("Read now: every read of the device is tried, no other device is asked, and without an answer its level and its read stay",
                ended && ways.Distinct().Count() > 1 && !asked.Contains("bbbb") && A()?.Percent == 80 && B()?.Percent == 60 && DeviceReadStore.Book.Entry(Hardware)?.Way == way);
            ways.Clear();
            using (var hold = new ManualResetEventSlim())
            {
                using var end = new CancellationTokenSource();
                answer = (device, name) => { if (device == "aaaa") { ways.Enqueue(name); hold.Wait(3000); return new BatteryRead(77); } return new BatteryRead(60); };
                read = Read(end.Token); Until(() => !ways.IsEmpty); end.Cancel();
                hold.Set(); ended = Until(() => read.IsCompleted);
                check("Read now: a level that comes after it was called off is passed over, and the read it was known by stays",
                    ended && ways.Count == 1 && A()?.Percent == 80 && DeviceReadStore.Book.Entry(Hardware)?.Way == way);
                answer = (device, _) => new BatteryRead(device == "aaaa" ? 42 : 60);
                read = Read(); ended = Until(() => read.IsCompleted);
                check("Read now: nothing is held against the device, and the next one gives the new level",
                    ended && A()?.Percent == 42 && most == 1 && DeviceReadStore.Book.Entry(Hardware) is { Stopped: false, Bad.Count: 0 });
            }
            way = DeviceReadStore.Book.Entry(Hardware)?.Way ?? "";
            foreach (bool off in new[] { false, true })
            {
                using var hold = new ManualResetEventSlim(); using var end = new CancellationTokenSource(); int requests = 0;
                answer = (device, _) => { if (device != "aaaa") return new BatteryRead(60); requests++; hold.Wait(3000); between(); requests++; return new BatteryRead(11); };
                read = Read(end.Token); Until(() => requests > 0);
                if (off) DeviceReadSwitches.Use([new() { Key = key, Name = "M6", Hardware = Hardware, Collapsed = false, Expanded = false }]); else end.Cancel();
                hold.Set(); ended = Until(() => read.IsCompleted && (!off || A()?.Off == true));
                check(off ? "Read now: a device turned off half way through a read is sent nothing more" : "Read now: called off half way through a read, nothing more is sent and its level and its read stay",
                    ended && requests == 1 && (off ? A()?.Percent is null : A()?.Percent == 42) && DeviceReadStore.Book.Entry(Hardware) is { Stopped: false, Bad.Count: 0, Way: { } stays } && stays == way);
            }

            // Two devices pulled out just after a read each was tried anew with: one that was sent a request, one whose read gave a kept
            // answer and sent none.
            DeviceReadSwitches.Use([]); answer = (device, _) => { if (device == "cccc") sending(); return new BatteryRead(50); };
            HidBatteries.ListPaths = () => [PathOf("aaaa"), PathOf("cccc")]; source.Dispose(); roster.Clear();
            source = new HidBatteries(dispatcher, (from, devices) => roster.Set(from, devices)); source.Start(DeviceDemand.Watch); Until(() => roster.All.Any(device => device.Hardware == "3434:D061"));
            foreach (var device in roster.All.ToList()) { read = source.ReadOne(device, roster.Behind(device.Key), default); Until(() => read.IsCompleted); }
            var tried = DeviceReadStore.Book.Entry("3434:D061")?.Way;
            HidBatteries.ListPaths = () => [PathOf("dddd")]; found = source.Find(default); Until(() => found.IsCompleted);
            check("Read now: a device that goes just after is held against a read that was sent, and not against a kept answer",
                tried is not null && DeviceReadStore.Book.Entry("3434:D061")?.Bad.Contains(tried) == true && DeviceReadStore.Book.Entry(Hardware)?.Bad.Count == 0);
        }
        finally
        {
            source?.Dispose(); DeviceReadSwitches.Use([]);
            (HidBatteries.ListPaths, HidBatteries.Describe, HidBatteries.Carry) = (paths, describe, carry);
        }
    }
}
