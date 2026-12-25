using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The "设备电量" settings page in its states: devices with long names, a renamed one, a disconnected one and one whose reading can be
// turned off; many devices; none; still looking; the feature off; and changed values with their restore buttons. The devices do not
// exist and nothing is read. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task DeviceSettingsScene()
    {
        _settings.Animations = false; _settings.DevicesPage = _settings.NoticesPage = true;
        async Task Shot(string name, List<DeviceBattery> devices, List<DeviceChoice>? choices = null, bool settled = true, double height = 900)
        {
            foreach (var group in _roster.All.Select(device => device.Source).Distinct().ToList()) _roster.Set(group, []);
            foreach (var group in devices.GroupBy(device => device.Source)) _roster.Set(group.Key, [.. group]);
            Program.SetProperty(_devices, "Settled", settled);
            _settings.DeviceChoices = choices ?? [];
            foreach (var (theme, width) in new[] { (SettingsTheme.Light, 1040.0), (SettingsTheme.Dark, 840) })
                await SettingsWindowShot(new(BrimDeck.SettingsPage.Devices), theme, width, height, false, null, $"device-settings-{name}-{width}");
        }
        var some = InventedDevices(); var hid = some[1] with { Hardware = "373B:1040", Name = "ATK Z87 Pro Wireless Mechanical Keyboard" };
        List<DeviceChoice> changed =
        [
            new() { Key = "demo:mouse", Name = "MX Master 3S", Kind = DeviceKind.Mouse, Label = Loc.T("书房里那只用了很多年的灰色鼠标", "The old gray mouse in the study"), Color = "#6FA0F2" },
            new() { Key = "gone", Name = "Xbox Elite Wireless Controller Series 2", Kind = DeviceKind.Controller, Collapsed = false, CriticalColor = "#A88DEE" }
        ];
        _settings.NotchDevices = _settings.CapsuleDevices = true;
        await Shot("changed", [some[0], hid, .. some.Skip(2)], changed);
        await Shot("many", [.. Enumerable.Range(0, 14).Select(i => some[i % 5] with { Key = "demo:" + i, Name = some[i % 5].Name + " " + i })], height: 1400);
        await Shot("none", []);
        await Shot("looking", [], settled: false);
        _settings.DeviceLowPercent = 30; _settings.DeviceWarningPercent = 35; _settings.DeviceFigures = false; _settings.DeviceBatteryEstimates = true; _settings.NoticesPage = _settings.NotchNotices = _settings.CapsuleNotices = false;
        await Shot("values", some, height: 1500);
        _settings.NotchDevices = _settings.CapsuleDevices = _settings.DevicesPage = false;
        await Shot("off", some, height: 1500);
    }
}
