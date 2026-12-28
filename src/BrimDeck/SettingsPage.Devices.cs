using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// Device batteries: the lists of devices (SettingsDevices.cs), how the collapsed row shows them, the levels that count as low, the
// notices about them, and the page's size.
public sealed partial class SettingsWindow
{
    private PageSpec DevicesPage()
    {
        static string Percent(object? value) => value + "%";
        RowSpec Notified(RowSpec row) => row.Need(s => s.NoticesEnabled, InPanel(DeckPage.Notices), Loc.T("[通知]已关闭", "[Notices] are off")).Refresh(DeckRefresh.None);
        var bar = Features.All.First(feature => feature.Part == CompactPart.Devices);
        RowSpec low = ListRow<int>("devLow", Loc.T("低电量的标准", "Counts as critical"), () => [.. Devices.LowChoices.Select(percent => (percent, percent + "%"))], Bind(s => s.DeviceLowPercent, (s, percent) =>
        {
            s.DeviceLowPercent = percent;
            if (s.DeviceWarningPercent <= percent) s.DeviceWarningPercent = Devices.WarningChoices.First(choice => choice > percent);
        })).Words("告警阈值", "critical threshold", "没电").Help(Loc.T("电量不高于此值时使用告警颜色。", "At or under this level a battery shows in its critical color."));
        RowSpec warn = ListRow<int>("devWarn", Loc.T("电量偏低的标准", "Counts as low"), () => [.. Devices.WarningChoices.Where(percent => percent > S.DeviceLowPercent).Select(percent => (percent, percent + "%"))], Bind(s => s.DeviceWarningPercent, (s, percent) => s.DeviceWarningPercent = percent))
            .Words("预警阈值", "warning threshold").LinkedHelp(Loc.T("电量不高于此值时使用预警颜色。只能选择高于“[低电量的标准|devLow]”的数值。", "At or under this level a battery shows in its warning color. It has to be above “[Counts as critical|devLow]”."));
        warn.Value!.Text = low.Value!.Text = Percent;
        // The default does not stand above a raised critical level, which then goes back to its own default too.
        warn.ResetBy(() =>
        {
            if (S.DeviceLowPercent < Devices.DefaultWarningPercent) Restore([warn], Loc.T($"已恢复“{warn.Title}”", $"{warn.Title} restored"));
            else Restore([warn, low], Loc.T($"已恢复“{warn.Title}”和“{low.Title}”", $"{warn.Title} and {low.Title} restored"));
        });
        return new()
        {
            Id = SettingsPage.Devices, Title = Loc.T("设备电量", "Device batteries"), Group = FeaturesGroup,
            Icon = "M3 4.5H11.5A1.5 1.5 0 0 1 13 6V10A1.5 1.5 0 0 1 11.5 11.5H3A1.5 1.5 0 0 1 1.5 10V6A1.5 1.5 0 0 1 3 4.5ZM14.8 7V9M4.5 7V9M7 7V9",
            Feature = SettingsPage.Devices, Words = ["鼠标", "耳机", "键盘", "手柄", "蓝牙", "电池", "mouse", "headset", "earbuds", "keyboard", "controller", "Bluetooth", "battery"],
            Keeps = Loc.T("恢复默认不会改变设备列表中的名称和颜色。", "The names and colors in the list of devices are kept."),
            // The devices are read while this page is open, so the list is current even with the panel collapsed.
            Entered = () => { _app.DevicesChanged -= RefreshRows; _app.DevicesChanged += RefreshRows; _app.WatchDevicesForSettings(true); },
            Left = () => { _app.DevicesChanged -= RefreshRows; _app.WatchDevicesForSettings(false); _devicesLater?.Stop(); _devicesLater = null; _deviceRows.Clear(); _deviceGrids.Clear(); _deviceGone.Clear(); _deviceSought = null; },
            Sections =
            [
                new()
                {
                    Id = "list", Title = Loc.T("我的设备", "My devices"), Words = ["重命名", "设备颜色", "调整顺序", "读取电量", "立即读取", "关闭读取", "重新查找设备", "刷新", "rename", "device color", "order", "read battery", "read now", "find devices again", "refresh"],
                    Beside = FindDevicesButton,
                    Help = () => Loc.T("连接过的无线设备会自动出现在这里。拖动左侧的手柄调整顺序，单击名称可以重命名，清空后恢复原名。收起时和展开时都关闭后，不再读取这台设备。",
                        "Wireless devices show here once connected. Drag the handle at the left to reorder them. Click a name to change it; an empty name goes back to the device’s own. With both Collapsed and Expanded off, the device is no longer read."),
                    Rows = [new RowSpec("deviceList", "").Body(DeviceTable).Holds(HeldDevices)]
                },
                new()
                {
                    Id = "gone", Title = Loc.T("未连接的设备", "Disconnected devices"), Top = DevicesGoneNote,
                    Words = ["忘记", "删除记录", "断开", "离线", "forget", "delete record", "offline", "not connected"],
                    Rows = [new RowSpec("deviceGone", "").Body(DevicesGoneTable).Holds(() => DeviceGroups().Gone.Select(HeldDevice))]
                },
                new()
                {
                    Id = "bar", Title = Loc.T("收起时", "Collapsed"), Top = DevicePreview,
                    Rows = [NeedsBar(SwitchRow("devFigures", Loc.T("显示数字", "Show figures"), s => s.DeviceFigures, (s, on) => s.DeviceFigures = on), CompactPart.Devices).Words("百分比", "percentage")]
                },
                new() { Id = "level", Title = Loc.T("低电量", "Battery levels"), Words = ["电量阈值", "battery thresholds"], Rows = [warn, low] },
                new()
                {
                    Id = "tips", Title = Loc.T("提醒", "Notices"), Words = ["提示", "通知", "reminders"],
                    Rows =
                    [
                        Notified(SwitchRow("devConnect", Loc.T("设备接入时提示", "Notify when a device connects"), s => s.DeviceConnectNotice, (s, on) => s.DeviceConnectNotice = on)),
                        Notified(SwitchRow("devBattery", Loc.T("充满或电量低时提示", "Notify when charged or low"), s => s.DeviceBatteryNotice, (s, on) => s.DeviceBatteryNotice = on)).Words("电量提示", "battery notices")
                            .Help(Loc.T($"充电中的设备电量达到 {DeviceArrivals.ChargedPercent}%，或未充电的设备降到上面两个标准时，在岛上显示几秒。",
                                $"When a charging device reaches {DeviceArrivals.ChargedPercent}%, or a device not charging falls to one of the two levels above, it shows on the island for a few seconds.")),
                        ButtonRow("devHint", Loc.T("提醒的条件", "When notices come"), new RowButton(Loc.T("收起时显示设备电量", "Show while collapsed"), () => Change(s => bar.SetPart(s, true))))
                            .ShowIf(s => !BarShowsDevices(s))
                            .Note(Loc.T("BrimDeck 只在收起时显示设备电量，或打开设备电量页时读取设备。现在收起时没有显示，因此平时不会提醒。",
                                "BrimDeck reads the devices only while the collapsed island shows them or the devices page is open. The collapsed island does not show them now, so notices will rarely come.")),
                        SwitchRow("devEstimate", Loc.T("估计剩余使用时间", "Estimate the time left"), s => s.DeviceBatteryEstimates, (s, on) => s.DeviceBatteryEstimates = on).Words("还能用多久", "续航", "电量时间估计", "battery time estimates")
                            .Help(Loc.T("估计设备还能用多久、充满还需多久，显示在展开的设备电量页上。需要先收集一段时间的电量读数，读数保存在本机。",
                                "Estimates how long a device will last or take to charge, on the expanded devices page. Readings are collected for a while first, and are kept on this PC."))
                            .After(() =>
                            {
                                _app.SyncDevicePaceTick();
                                if (!S.DeviceBatteryEstimates || _app.Devices is not { } devices) return;
                                _app.DevicePace.Observe(devices.Showing, DateTimeOffset.UtcNow);
                                System.Threading.ThreadPool.QueueUserWorkItem(_ => DeviceBatteryPaceStore.Save(_app.DevicePace));
                            }),
                        // Turning the estimates off keeps the readings; only this erases them, for every profile (they are one file for all).
                        ButtonRow("devClear", Loc.T("清除历史读数", "Clear readings"), new RowButton(Loc.T("清除…", "Clear…"), async () =>
                        {
                            if (!Confirm(Loc.T("清除历史读数", "Clear readings"), Loc.T("将删除已保存的电量读数，之后需要重新收集一段时间才会显示估计。", "This deletes the saved battery readings. Estimates show again after a new period of collecting."), Loc.T("清除", "Clear"))) return;
                            Toast(await _app.ClearDevicePaceAsync() ? Loc.T("已清除历史读数", "Readings cleared")
                                : Loc.T("无法删除已保存的读数，请重试", "The saved readings could not be deleted. Try again"));
                        })).Under()
                    ]
                },
                PanelSize(DeckPage.Devices)
            ]
        };
    }
}
