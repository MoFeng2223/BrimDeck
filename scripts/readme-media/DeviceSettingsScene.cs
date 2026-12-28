using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The "设备电量" settings page in its states: devices connected with long names, a renamed one, one asleep, one stopped and one turned off,
// with and without disconnected ones under them; many devices; none; still looking; the feature off; the narrowest window; the refresh
// buttons hovered and turned; and changed values with their restore buttons. The devices do not exist and nothing is read. For checking,
// not for the README.
internal sealed partial class Renderer
{
    private async Task DeviceSettingsScene()
    {
        _settings.Animations = false; _settings.DevicesPage = _settings.NoticesPage = true;
        var demand = _devices.GetType().GetField("_running", Program.Any)!;
        async Task Shot(string name, List<DeviceBattery> devices, List<DeviceChoice>? choices = null, bool settled = true, double height = 1000, (SettingsTheme Theme, double Width)[]? sizes = null, Action<System.Windows.Media.Visual>? drawn = null)
        {
            foreach (var group in _roster.All.Select(device => device.Source).Distinct().ToList()) _roster.Set(group, []);
            _settings.DeviceChoices = choices ?? []; DeviceReadSwitches.Use(_settings.DeviceChoices);
            foreach (var group in devices.GroupBy(device => device.Source)) _roster.Set(group.Key, [.. group]);
            Program.SetProperty(_devices, "Settled", settled); Program.SetProperty(_devices, "Searched", settled); demand.SetValue(_devices, Enum.ToObject(demand.FieldType, settled ? 0 : 1));
            foreach (var (theme, width) in sizes ?? [(SettingsTheme.Light, 1040), (SettingsTheme.Dark, 840)])
                await SettingsWindowShot(new(BrimDeck.SettingsPage.Devices), theme, width, height, false, null, $"device-settings-{name}-{width}", drawn: drawn);
        }
        var some = InventedDevices(); var hid = some[1] with { Hardware = "373B:1040", Name = "ATK Z87 Pro Wireless Mechanical Keyboard" };
        DeviceChoice mouse = new() { Key = "demo:mouse", Name = "MX Master 3S", Kind = DeviceKind.Mouse, Label = Loc.T("书房里那只用了很多年的灰色鼠标", "The old gray mouse in the study"), Color = "#6FA0F2" },
            off = new() { Key = "hid:0B05:19B6", Name = "ROG STRIX SCOPE II 96 WIRELESS", Kind = DeviceKind.Keyboard, Hardware = "0B05:19B6", Collapsed = false, Expanded = false };
        List<DeviceChoice> gone =
        [
            new() { Key = "gone", Name = "Xbox Elite Wireless Controller Series 2", Kind = DeviceKind.Controller, Collapsed = false, CriticalColor = "#A88DEE" },
            new() { Key = "gone2", Name = "FreeBuds Pro", Kind = DeviceKind.Earbuds, Label = new string('W', 58) }
        ];
        DeviceBattery there = new(off.Key, off.Name, off.Kind, DeviceSource.Hid, null) { Hardware = off.Hardware, Off = true }, quiet = new("hid:3151:4015", "M720 Triathlon", DeviceKind.Mouse, DeviceSource.Logitech, null) { Quiet = true };
        List<DeviceBattery> now = [some[0], hid, .. some.Skip(2), there, quiet];
        DeviceChoice asleep = new() { Key = quiet.Key, Name = quiet.Name, Kind = quiet.Kind };
        _settings.NotchDevices = _settings.CapsuleDevices = true;
        await Shot("here-gone", now, [mouse, off, asleep, .. gone]);
        await Shot("here", now, [mouse, off, asleep]);
        await Shot("gone", [], gone, height: 700);
        await Shot("none", [], height: 700);
        await Shot("looking", [], gone, settled: false, height: 700);
        await Shot("narrow", now, [mouse, off, asleep, .. gone], sizes: [(SettingsTheme.Light, 720)]);
        // The buttons pointed at; then the one beside the title and two rows' being read, each part of the way round.
        var over = (System.Windows.DependencyPropertyKey)typeof(System.Windows.UIElement).GetField("IsMouseOverPropertyKey", Program.Any)!.GetValue(null)!;
        List<System.Windows.Controls.Button> Refreshes(System.Windows.Media.Visual window)
            => [.. Buttons(window).Where(button => button.ActualWidth == 24 && button.Content is System.Windows.Shapes.Path { RenderTransform: System.Windows.Media.RotateTransform })];
        await Shot("hovered", now, [mouse, off, asleep], sizes: [(SettingsTheme.Light, 1040), (SettingsTheme.Dark, 840)], drawn: window => { foreach (var button in Refreshes(window)) button.SetValue(over, button.IsEnabled); });
        var reads = new DeviceReadRuns(() => { }); _devices.GetType().GetField("_reads", Program.Any)!.SetValue(_devices, reads);
        var running = (Dictionary<string, CancellationTokenSource>)typeof(DeviceReadRuns).GetField("_running", Program.Any)!.GetValue(reads)!;
        foreach (var key in new[] { "", now[0].Key, now[2].Key }) running[key] = new();
        await Shot("turning", now, [mouse, off, asleep], sizes: [(SettingsTheme.Light, 1040)], drawn: window =>
        {
            int nth = 1;
            foreach (var button in Refreshes(window).Where(button => System.Windows.Automation.AutomationProperties.GetItemStatus(button).Length > 0))
                ((System.Windows.Media.RotateTransform)((System.Windows.Shapes.Path)button.Content).RenderTransform).Angle = 40 * nth++;
        });
        running.Clear();
        await Shot("many", [.. Enumerable.Range(0, 14).Select(i => some[i % 5] with { Key = "demo:" + i, Name = some[i % 5].Name + " " + i })], height: 1400);
        _settings.DeviceLowPercent = 30; _settings.DeviceWarningPercent = 35; _settings.DeviceFigures = false; _settings.DeviceBatteryEstimates = true; _settings.NoticesPage = _settings.NotchNotices = _settings.CapsuleNotices = false;
        await Shot("values", some, height: 1500);
        _settings.NotchDevices = _settings.CapsuleDevices = _settings.DevicesPage = false;
        await Shot("off", [], [mouse, off, .. gone]);
        await Shot("off-none", [], height: 700);
        DeviceReadSwitches.Use([]);

        static IEnumerable<System.Windows.Controls.Button> Buttons(System.Windows.DependencyObject from)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(from); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(from, i);
                if (child is System.Windows.Controls.Button button) yield return button;
                foreach (var inner in Buttons(child)) yield return inner;
            }
        }
    }
}
