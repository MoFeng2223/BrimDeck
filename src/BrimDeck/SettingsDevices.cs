using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The list of devices on the devices page, read while the page is open: each with a handle to reorder it, its name (click to
// rename it), its four colors, where it shows and whether it is read. A device the user changed anything for is remembered
// (DeviceLists.Remember) and stays listed while it is not connected, with a button to forget it.
public partial class SettingsWindow
{
    private const double DeviceRowHeight = 52;
    // The rows by their device's key. Look: what its words, colors and buttons were made from. A row is made again when that
    // changes, while a switch, the order or a reading is brought up to date in place, so a control keeps its focus and a switch
    // its slide.
    private readonly Dictionary<string, (string Look, Border Row, Action<DeviceChoice, DeviceBattery?> Update)> _deviceRows = [];
    // The hardware not read, for the rows' read switches.
    private HashSet<string> _deviceReadOff = [];
    private readonly List<Grid> _deviceGrids = [];
    private Grid? _deviceHeads;
    private bool _devicesNarrow, _devicesEditing;
    // Makes the rows still missing, or those that changed during a drag.
    private DispatcherTimer? _devicesLater;
    // With both switches of the feature off no device is read, not for this page either (App.UpdateDeviceDemand).
    private bool DevicesRead => Features.IsOn(S, SettingsPage.Devices);

    private Grid DeviceColumns()
    {
        // The handle, the name and the line under it, the four colors, the three switches, and the button that forgets.
        var grid = new Grid { Background = Brushes.Transparent };
        for (int i = 0; i < 10; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions[0].Width = new GridLength(24); _deviceGrids.Add(grid);
        return grid;
    }
    private void FitDeviceColumns(double width, bool forget)
    {
        _devicesNarrow = width < 600; bool english = Loc.IsEnglish;
        double[] wide = english ? [54, 58, 46, 54, 92, 72, 66] : [42, 42, 42, 52, 78, 64, 62], narrow = english ? [46, 48, 34, 48, 84, 64, 52] : [36, 36, 36, 46, 70, 52, 58];
        var widths = _devicesNarrow ? narrow : wide;
        foreach (var grid in _deviceGrids)
        {
            for (int i = 0; i < widths.Length; i++) grid.ColumnDefinitions[i + 2].Width = new GridLength(widths[i]);
            grid.ColumnDefinitions[9].Width = new GridLength(forget ? 26 : 0);
        }
    }

    private FrameworkElement DeviceTable()
    {
        _deviceGrids.Clear(); _deviceRows.Clear(); _devicesLater?.Stop(); _devicesLater = null;
        var heads = _deviceHeads = DeviceColumns(); heads.Height = 30;
        void Head(string title, int column, Func<string>? help = null)
        {
            var words = TextLine(title, 12, TextSecondary); words.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement head = help is null ? words : new HelpHeading(words, HelpIcon(title, help, 14)) { VerticalAlignment = VerticalAlignment.Center };
            head.HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center; heads.Children.Add(At(head, column));
        }
        Head(Loc.T("名称", "Name"), 0); Grid.SetColumnSpan(heads.Children[0], 2);
        Head(Loc.T("正常", "Normal"), 2); Head(Loc.T("充电", "Charge"), 3); Head(Loc.T("偏低", "Low"), 4); Head(Loc.T("低电量", "Critical"), 5);
        Head(Loc.T("收起时", "Collapsed"), 6, () => BarShowsDevices(S) ? Loc.T("在刘海或胶囊中显示这个设备。", "Shows this device in the notch or capsule.")
            : Loc.T("现在收起时没有显示设备电量，请先在“功能开关”中开启。", "Device batteries do not show while collapsed; turn that on under Features first."));
        Head(Loc.T("展开时", "Expanded"), 7);
        Head(Loc.T("读取", "Read"), 8, () => Loc.T("关闭后不再向该设备发送任何请求。读取时设备出现异常会自动关闭。耳机读取左右耳电量时会连接它的控制通道，可能与手机上的耳机应用冲突。",
            "Turned off, nothing is sent to the device. It turns off by itself if the device misbehaves while read. Earbuds are read over their control channel, which may conflict with their app on a phone."));
        var line = new Border { Child = heads, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, 1) };
        var rows = new StackPanel(); var table = new StackPanel(); table.Children.Add(line); table.Children.Add(rows);
        table.SizeChanged += (_, e) => { if (e.WidthChanged && !_devicesEditing) FillDeviceRows(rows); };
        _live.Add(() => { FillDeviceRows(rows); line.Visibility = _deviceRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed; });
        return table;
    }

    private static bool BarShowsDevices(DeckSettings settings) => settings.NotchDevices || settings.CapsuleDevices;

    // A row per device read now, and one per device remembered that is not connected.
    private void FillDeviceRows(StackPanel rows) => FillDevices(rows, whole: false);
    // A long list is made a few rows at a time, the room for the rest kept from the start. whole: the missing ones at once.
    private void FillDevices(StackPanel rows, bool whole)
    {
        if (_devicesEditing) return;
        // The rows being dragged among stay as they are until the drag ends.
        if (_appDrag?.List == rows) { FillLater(200); return; }
        var all = _app.Devices?.All ?? []; var listed = DeviceLists.Remember(all, S.DeviceChoices);
        _deviceReadOff = DeviceLists.ReadOff(S.DeviceChoices).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var read = all.DistinctBy(device => device.Key).ToDictionary(device => device.Key);
        foreach (string gone in _deviceRows.Keys.Except(listed.Select(choice => choice.Key)).ToList()) Remove(gone);
        if (listed.Count == 0)
        {
            string words = !DevicesRead ? Loc.T("开启设备电量后，已连接的无线设备会显示在这里。", "Connected wireless devices show here once device batteries are turned on.")
                : _app.Devices?.Settled == true ? Loc.T("没有已连接的无线设备。连接后会自动出现在这里。", "No wireless devices connected. They show here once connected.") : Loc.T("正在查找设备…", "Looking for devices…");
            rows.MinHeight = 0;
            if (rows.Children is [TextBlock said] && said.Text == words) return;
            rows.Children.Clear();
            using (OwnFonts())
            {
                var empty = TextLine(words, 12.5, TextSecondary);
                empty.TextWrapping = TextWrapping.Wrap; empty.Margin = new Thickness(0, 8, 0, 8); rows.Children.Add(empty);
            }
            return;
        }
        if (_deviceRows.Count == 0) rows.Children.Clear();

        var clock = Stopwatch.StartNew(); bool made = false, focused = false; int place = 0, ready = 0;
        foreach (var choice in listed)
        {
            var device = read.GetValueOrDefault(choice.Key);
            string look = string.Join('\n', choice.Name, choice.Label, choice.Color, choice.ChargeColor, choice.WarningColor, choice.CriticalColor, ReadSwitchable(device, choice), device is not null);
            bool there = _deviceRows.TryGetValue(choice.Key, out var one);
            if ((!there || one.Look != look && !whole) && (whole || !made || clock.ElapsedMilliseconds < 6))
            {
                if (there && one.Row.IsKeyboardFocusWithin) { RememberFocus(); focused = true; }
                if (there) Remove(choice.Key);
                using (OwnFonts()) { var (row, update) = DeviceRow(choice, device, rows); one = _deviceRows[choice.Key] = (look, row, update); }
                there = made = true;
            }
            if (!there) continue;
            if (one.Look == look) ready++;
            if (place >= rows.Children.Count || rows.Children[place] != one.Row) { rows.Children.Remove(one.Row); rows.Children.Insert(place, one.Row); }
            one.Update(choice, device); place++;
        }
        if (focused) RestoreFocus();
        FitDeviceColumns(rows.ActualWidth, listed.Any(choice => !read.ContainsKey(choice.Key)));
        UpdateDividers(rows);
        rows.MinHeight = _deviceRows.Count < listed.Count ? listed.Count * DeviceRowHeight : 0;
        if (ready < listed.Count) FillLater(0);

        void Remove(string key)
        {
            if (!_deviceRows.Remove(key, out var gone)) return;
            _deviceGrids.Remove((Grid)gone.Row.Child); rows.Children.Remove(gone.Row);
        }
        void FillLater(int milliseconds)
        {
            if (_devicesLater is not null) return;
            var later = _devicesLater = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            later.Tick += (_, _) => { later.Stop(); _devicesLater = null; FillDeviceRows(rows); };
            later.Start();
        }
    }

    private (Border Row, Action<DeviceChoice, DeviceBattery?> Update) DeviceRow(DeviceChoice choice, DeviceBattery? device, StackPanel rows)
    {
        string name = choice.Label ?? choice.Name;
        if (name.Length == 0) name = choice.Key;
        var row = DeviceColumns();
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6, 0, 0, 0), Child = Grip(TextTertiary) };
        row.Children.Add(handle);

        // The name, which a click turns into a box: Enter or leaving it keeps the new name, Esc the old; an empty name goes back to
        // the device's own.
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var title = new Button { Content = name, Style = (Style)FindResource("SettingsCardName"), HorizontalAlignment = HorizontalAlignment.Left, FontSize = 14,
            Foreground = UI.Brush(TextPrimary), Margin = new Thickness(-4, 0, 0, 0), ToolTip = name + "\n" + Loc.T("单击重命名", "Click to rename") };
        AutomationProperties.SetName(title, Loc.T("重命名 ", "Rename ") + name);
        var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 26, FontSize = 12.5, Padding = new Thickness(6, 0, 6, 0), MaxWidth = 260, Margin = new Thickness(-4, 0, 0, 0),
            Visibility = Visibility.Collapsed, MaxLength = DeviceLists.MaximumLabel };
        AutomationProperties.SetName(box, Loc.T("设备名称", "Device name"));
        var detail = TextLine("", 12, TextSecondary); detail.TextTrimming = TextTrimming.CharacterEllipsis;
        bool editing = false; var shown = device;
        // The way it is read is left out where there is little room; the whole line is in its tooltip.
        void Detail()
        {
            if (editing) return;
            string whole = shown is null ? DevicesRead ? Loc.T("未连接", "Not connected") : Loc.T("未读取", "Not read") : DeviceDetail(shown, true); detail.Text = shown is null || !_devicesNarrow ? whole : DeviceDetail(shown, false); detail.ToolTip = shown is null ? null : whole;
        }
        void Finish(bool keep)
        {
            if (!editing) return;
            editing = false;
            string text = box.Text.Trim();
            box.Visibility = Visibility.Collapsed; title.Visibility = Visibility.Visible; Detail();
            if (!keep || text == name) return;
            string? label = text.Length == 0 || text == choice.Name ? null : text;
            EditDevice(rows, choice, one => one.Label = label);
        }
        title.Click += (_, _) =>
        {
            editing = true; box.Text = name;
            title.Visibility = Visibility.Collapsed; box.Visibility = Visibility.Visible;
            // The device's own name stays in sight while renaming it.
            if (choice.Name.Length > 0) detail.Text = Loc.T("原名：", "Was: ") + choice.Name;
            box.Focus(); box.SelectAll();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => Finish(true);
        labels.Children.Add(title); labels.Children.Add(box); labels.Children.Add(detail);
        row.Children.Add(At(labels, 1));

        // The device's four colors; "默认" returns one to the default (DeviceInks).
        var colors = MonitorThemeColors.For(S);
        void Swatch(string label, string? own, string standard, Action<DeviceChoice, string?> set, int column)
        {
            var button = ColorSwatch(name, label, own ?? standard, own is null, value => EditDevice(rows, choice, one => set(one, value.Length > 0 ? value : null)), applied: () => { });
            button.HorizontalAlignment = HorizontalAlignment.Center; button.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(At(button, column));
        }
        Swatch(Loc.T("正常", "normal"), choice.Color, UI.Primary, (c, value) => c.Color = value, 2);
        Swatch(Loc.T("充电", "charging"), choice.ChargeColor, DevicesView.Charging, (c, value) => c.ChargeColor = value, 3);
        Swatch(Loc.T("偏低", "low"), choice.WarningColor, colors.Warning, (c, value) => c.WarningColor = value, 4);
        Swatch(Loc.T("低电量", "critical"), choice.CriticalColor, colors.Critical, (c, value) => c.CriticalColor = value, 5);

        bool syncing = false;
        CheckBox Switch(string label, Action<bool> set, int column)
        {
            var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(toggle, label + " " + name);
            void Changed(object sender, RoutedEventArgs e) { if (!syncing) set(toggle.IsChecked == true); }
            toggle.Checked += Changed; toggle.Unchecked += Changed;
            row.Children.Add(At(toggle, column));
            return toggle;
        }
        var collapsed = Switch(Loc.T("收起时显示", "Show when collapsed"), on => EditDevice(rows, choice, one => one.Collapsed = on), 6);
        var expanded = Switch(Loc.T("展开时显示", "Show when expanded"), on => EditDevice(rows, choice, one => one.Expanded = on), 7);
        CheckBox? reading = null;
        // Only the readers that send requests or listen (DeviceReadSwitches). The switch is the hardware's: every remembered key
        // of it takes it. A device stopped for misbehaving shows off, and turned on is tried afresh (DeviceReadBook.Resume).
        if (ReadSwitchable(device, choice) is { } hardware)
            reading = Switch(Loc.T("读取电量", "Read battery"), on => EditDevices(rows, (all, saved) => DeviceLists.Edit(all, saved, choice, (choices, one) =>
            {
                one.Hardware ??= hardware;
                DeviceLists.SetRead(choices, hardware, on);
                if (on) DeviceReadStore.Book.Resume(hardware);
            })), 8);
        else
        {
            var none = TextLine("—", 12.5, TextSecondary); none.HorizontalAlignment = HorizontalAlignment.Center; none.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(none, Loc.T("无需读取", "Nothing to read")); row.Children.Add(At(none, 8));
        }

        // A device not connected can be forgotten: it leaves the list, and shows everywhere again if it comes back.
        if (device is null)
        {
            var forget = GlyphButton("M 1,1 L 9,9 M 9,1 L 1,9", 10, 10, Loc.T("忘记 ", "Forget ") + name, () =>
            {
                int at = S.DeviceChoices.FindIndex(other => other.Key == choice.Key); if (at < 0) { RefreshRows(); return; }
                var gone = S.DeviceChoices[at].Copy();
                EditDevices(rows, (_, saved) => [.. saved.Where(other => other.Key != gone.Key)]);
                // Only this device comes back: the others may have been changed since.
                Toast(Loc.T($"已忘记“{name}”", $"Forgot “{name}”"), () => EditDevices(rows, (_, saved) => DeviceLists.PutBack(saved, gone, at)));
            });
            forget.Width = 24; forget.Height = 24; forget.HorizontalAlignment = HorizontalAlignment.Right; forget.VerticalAlignment = VerticalAlignment.Center; forget.Margin = new Thickness(0, 0, -6, 0);
            row.Children.Add(At(forget, 9));
        }

        void Update(DeviceChoice current, DeviceBattery? now)
        {
            shown = now; Detail();
            syncing = true;
            collapsed.IsChecked = current.Collapsed; expanded.IsChecked = current.Expanded;
            if (reading is not null) reading.IsChecked = ReadState(now, current) == true;
            syncing = false;
            // Its choice kept, while neither the notch nor the capsule shows the devices.
            collapsed.IsEnabled = BarShowsDevices(S); collapsed.Opacity = collapsed.IsEnabled ? 1 : .4;
        }
        AttachDrag(handle, name, () => rows, DeviceRowHeight, list =>
        {
            var order = list.Children.OfType<Border>().Where(b => b.Tag is string).Select(b => (string)b.Tag).ToList();
            EditDevices(rows, (all, saved) => DeviceLists.Fit(DeviceLists.Remember(all, saved, order), saved));
        }, starting: () => FillDevices(rows, whole: true)); // A drag moves among the rows there are.
        return (new Border { Child = row, Height = DeviceRowHeight, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = choice.Key, RenderTransform = new TranslateTransform() }, Update);
    }

    private void EditDevice(StackPanel rows, DeviceChoice device, Action<DeviceChoice> edit)
        => EditDevices(rows, (all, saved) => DeviceLists.Edit(all, saved, device, (_, one) => edit(one)));
    // Saves a change to the list, made from every device read now and the ones remembered; then shows it. Null: as many devices
    // as can be remembered have settings of their own, so this one's are not saved.
    private void EditDevices(StackPanel rows, Func<IReadOnlyList<DeviceBattery>, List<DeviceChoice>, List<DeviceChoice>?> edit)
    {
        if (edit(_app.Devices?.All ?? [], S.DeviceChoices) is { } choices)
        {
            _devicesEditing = true;
            try { Change(s => s.DeviceChoices = choices); }
            finally { _devicesEditing = false; }
        }
        else Toast(Loc.T($"已保存 {DeviceLists.MaximumRemembered} 台设备的设置，达到上限。请先忘记不再使用的设备", $"The settings of {DeviceLists.MaximumRemembered} devices are saved, which is the limit. Forget a device you no longer use first"));
        // Out of the drag or the click that made it, so the row it came from is not replaced under the pointer.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { if (rows.IsLoaded) RefreshRows(); });
    }

    // The hardware whose reading the user can turn off: a device read through its USB collections (a choice keeps hardware
    // only for those, DeviceLists.Remember).
    private static string? ReadSwitchable(DeviceBattery? device, DeviceChoice choice)
        => device is null ? choice.Hardware : DeviceLists.ReadSwitchable(device.Source) ? device.Hardware ?? choice.Hardware
            : BudsLinks.Readable(device) ? BudsLinks.SwitchKey(device) : null;
    // Whether the device is read: not turned off for its hardware by any of its keys, and not stopped for misbehaving; null
    // where it has no switch.
    private bool? ReadState(DeviceBattery? device, DeviceChoice choice)
        => ReadSwitchable(device, choice) is { } hardware
            ? !_deviceReadOff.Contains(hardware) && !DeviceReadStore.Book.Stopped(hardware) : null;

    // source: with the way it is read.
    private static string DeviceDetail(DeviceBattery device, bool source) => string.Join(" · ", new[] { Devices.KindName(device.Kind), source ? Devices.SourceName(device.Source) : "",
        device.Parts.Count > 0 ? string.Join("  ", device.Parts.Select(part => Devices.PartName(part.Part) + " " + Devices.Figure(part.Percent)))
            : device.Lowest is not null ? Devices.Figure(device.Lowest)
            : device.Hardware is { } hardware && DeviceReadStore.Book.Stopped(hardware) ? Loc.T("读取时设备异常，已停止读取", "Stopped: the device misbehaved while read")
            : device.Hardware is { } off && DeviceReadSwitches.IsOff(off) ? Loc.T("已关闭读取", "Reading off")
            : Loc.T("未报告电量", "No battery reported"), device.Charging ? Loc.T("充电中", "Charging") : "" }.Where(part => part.Length > 0));

    // The collapsed row's devices as they would show, in a capsule of the panel's own colors.
    private FrameworkElement DevicePreview()
    {
        var holder = new Border(); _live.Add(() => { using (OwnFonts()) holder.Child = Fill(); });
        return PreviewFrame(holder);

        FrameworkElement Fill()
        {
            var devices = DeviceLists.Collapsed(_app.Devices?.All ?? [], S.DeviceChoices, DeviceReadStore.Book.Stopped);
            if (devices.Count == 0)
            {
                var words = TextLine(_app.Devices?.Settled == true || !DevicesRead ? Loc.T("没有要显示的设备", "No devices to show") : Loc.T("正在查找设备…", "Looking for devices…"), 12.5, TextSecondary);
                words.HorizontalAlignment = HorizontalAlignment.Center; words.VerticalAlignment = VerticalAlignment.Center;
                return words;
            }
            var inks = new DeviceInks(MonitorThemeColors.For(S), S.DeviceChoices, S.DeviceWarningPercent, S.DeviceLowPercent);
            var strip = new DeviceStrip(new([.. devices.Select(device => StripDevice.Of(device, inks))], S.DeviceFigures), 1) { VerticalAlignment = VerticalAlignment.Center };
            strip.Width = strip.PreferredWidth;
            var capsule = new Border { Height = 30, CornerRadius = new CornerRadius(15), Background = UI.Brush(PanelTheme.Hex("surface")), Padding = new Thickness(13, 0, 13, 0), Child = strip };
            AutomationProperties.SetName(capsule, Loc.T("收起时的预览", "Collapsed preview"));
            // Many devices are drawn smaller rather than cut off.
            return new Viewbox { Child = capsule, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
        }
    }
}
