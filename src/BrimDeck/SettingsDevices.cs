using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The devices on the devices page, read while the page is open: those connected, each with a handle to reorder it, its name (click to
// rename it), its four colors, where it shows and a button that reads it now; under them those remembered that are not connected, each
// with a button that deletes its record. A device the user changed anything for is remembered (DeviceLists.Remember).
public partial class SettingsWindow
{
    private const double DeviceRowHeight = 52;
    // The rows by their device's key. Look: what its words, colors and buttons were made from. A row is made again when that
    // changes, while a switch, the order or a reading is brought up to date in place, so a control keeps its focus and a switch
    // its slide.
    private readonly Dictionary<string, (string Look, Border Row, Action<DeviceChoice, DeviceBattery?> Update)> _deviceRows = [];
    private readonly List<Grid> _deviceGrids = [];
    private bool _devicesNarrow, _devicesEditing;
    // The rows of the devices not connected, by their key, and the device a search leads to that is not listed yet.
    private readonly Dictionary<string, Border> _deviceGone = [];
    private (DeviceChoice Device, long Until)? _deviceSought;
    // Makes the rows still missing.
    private DispatcherTimer? _devicesLater;
    // With both switches of the feature off no device is read, not for this page either (App.UpdateDeviceDemand).
    private bool DevicesRead => Features.IsOn(S, SettingsPage.Devices);

    // The two lists (DeviceLists.Groups). With none read, which are connected is not known: all of them stand in the first.
    private (List<DeviceChoice> Here, List<DeviceChoice> Gone) DeviceGroups()
        => DevicesRead ? DeviceLists.Groups(_app.Devices?.All ?? [], S.DeviceChoices, _app.Devices?.Searched == true) : ([.. S.DeviceChoices], []);
    // Those a search finds in the first list: until it is known which are connected, every one remembered. RevealDevice then finds the list it is in.
    private IEnumerable<Held> HeldDevices()
        => (!DevicesRead || _app.Devices?.Searched == true ? DeviceGroups().Here : DeviceLists.Remember(_app.Devices?.All ?? [], S.DeviceChoices)).Select(HeldDevice);
    private static string NameOf(DeviceChoice device) => device.Label is { Length: > 0 } label ? label : device.Name.Length > 0 ? device.Name : device.Key;
    private Held HeldDevice(DeviceChoice device) => new(NameOf(device), device.Key) { Words = [device.Name], Go = () => RevealDevice(device) };

    // Leads a search to a device's row, in the list it is in now. It may only be found a moment after the page opens.
    private void RevealDevice(DeviceChoice device)
    {
        if (_at.Page != SettingsPage.Devices || _at.Sub is not null) Go(new(SettingsPage.Devices));
        Reach("deviceList", () => { _deviceSought = (device, Environment.TickCount64 + 15_000); RefreshRows(); ShowSoughtDevice(); });
    }
    private void ShowSoughtDevice()
    {
        if (_deviceSought is not { } sought) return;
        if (Environment.TickCount64 > sought.Until) { _deviceSought = null; return; }
        string key = sought.Device.Key;
        // Found under another key, its record has taken that one (DeviceLists.Adopt).
        if (DeviceLists.Find(S.DeviceChoices, key) is null && DeviceLists.Adopt(_app.Devices?.All ?? [], [sought.Device]) is [var moved]) key = moved.Key;
        var line = _deviceRows.TryGetValue(key, out var one) ? one.Row : _deviceGone.GetValueOrDefault(key);
        if (line is null) return;
        _deviceSought = null;
        _scroll.UpdateLayout(); StopScroll();
        _scroll.ScrollToVerticalOffset(Math.Max(0, line.TranslatePoint(new Point(), _content).Y + _content.Margin.Top - _scroll.ViewportHeight / 3));
        _pinnedAt = _scroll.VerticalOffset; FlashRow(line); Land(line);
    }

    // An icon that asks for something to be read again; it turns, and cannot be clicked, while that goes on (Show), and for one whole
    // turn at least: a search can be over within a few hundredths of a second, which would look as if the click had done nothing. It
    // stops where it looks as it does at rest, at a half turn.
    private (Button Button, Action<bool, bool> Show) RefreshButton(string label, string name, Action action)
    {
        // Two arrows round the middle of the box, the same turned by half.
        var button = GlyphButton("M 1.75,7 A 5.25,5.25 0 0 1 10.5,3.1 L 12.25,4.67 M 12.25,1.75 V 4.67 H 9.33 M 12.25,7 A 5.25,5.25 0 0 1 3.5,10.9 L 1.75,9.33 M 1.75,12.25 V 9.33 H 4.67", 14, 14, label, action);
        AutomationProperties.SetName(button, name);
        button.Style = (Style)FindResource("SettingsMoreButton"); button.Width = 24; button.Height = 24; button.VerticalAlignment = VerticalAlignment.Center;
        var turn = new RotateTransform(); ((Path)button.Content).RenderTransform = turn; bool turning = false, focused = false;
        const int WholeTurn = 900; bool nowUsable = false, nowBusy = false; long since = 0;
        var whole = new DispatcherTimer(DispatcherPriority.Normal);
        void Turn(bool on)
        {
            if (on == turning) return;
            turning = on;
            turn.BeginAnimation(RotateTransform.AngleProperty, on ? new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(WholeTurn)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        }
        whole.Tick += (_, _) => { whole.Stop(); if (!nowBusy) since = 0; Look(nowUsable, nowBusy); };
        button.Unloaded += (_, _) => { whole.Stop(); since = 0; Turn(false); };
        return (button, (usable, busy) =>
        {
            nowUsable = usable; nowBusy = busy;
            if (busy && since == 0) since = Environment.TickCount64;
            if (!busy && since != 0)
            {
                if (usable)
                {
                    if (whole.IsEnabled) return;
                    long gone = Environment.TickCount64 - since;
                    whole.Interval = TimeSpan.FromMilliseconds(gone < WholeTurn ? WholeTurn - gone : WholeTurn / 2 - gone % (WholeTurn / 2));
                    whole.Start(); return;
                }
                whole.Stop(); since = 0;
            }
            Look(usable, busy);
        });
        void Look(bool usable, bool busy)
        {
            bool enabled = usable && !busy;
            if (button.IsEnabled && !enabled) focused = busy && button.IsKeyboardFocused;
            button.IsEnabled = enabled; button.Opacity = enabled ? 1 : .4;
            AutomationProperties.SetItemStatus(button, busy ? Loc.T("正在读取", "Reading") : "");
            Turn(busy && Soft.Enabled);
            // The keyboard comes back to the button that it was at.
            if (enabled && focused) { focused = false; if (Keyboard.FocusedElement is null or Window or ScrollViewer) button.Focus(); }
        }
    }
    private FrameworkElement FindDevicesButton()
    {
        string label = Loc.T("重新查找设备", "Find devices again");
        var (button, show) = RefreshButton(label, label, () => { _app.Devices?.FindAgain(); RefreshRows(); });
        AutomationProperties.SetAutomationId(button, "devices-find"); button.Margin = new Thickness(4, 0, 0, 0);
        _live.Add(() => show(DevicesRead && _app.Devices is not null, DevicesRead && _app.Devices?.Finding == true));
        return button;
    }

    private Grid DeviceColumns()
    {
        // The handle, the name and the line under it, the four colors, the two switches, and the button that reads the device now.
        var grid = new Grid { Background = Brushes.Transparent };
        for (int i = 0; i < 9; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions[0].Width = new GridLength(24); _deviceGrids.Add(grid);
        return grid;
    }
    private void FitDeviceColumns(double width)
    {
        _devicesNarrow = width < 600; bool english = Loc.IsEnglish;
        double[] wide = english ? [54, 58, 46, 54, 92, 72, 44] : [42, 42, 42, 52, 78, 64, 44], narrow = english ? [46, 48, 34, 48, 84, 64, 34] : [36, 36, 36, 46, 70, 52, 34];
        var widths = _devicesNarrow ? narrow : wide;
        foreach (var grid in _deviceGrids)
            for (int i = 0; i < widths.Length; i++) grid.ColumnDefinitions[i + 2].Width = new GridLength(widths[i]);
    }

    private FrameworkElement DeviceTable()
    {
        _deviceGrids.Clear(); _deviceRows.Clear(); _devicesLater?.Stop(); _devicesLater = null;
        var heads = DeviceColumns(); heads.Height = 30;
        void Head(string title, int column, Func<string>? help = null)
        {
            var words = TextLine(title, 12, TextSecondary); words.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement head = help is null ? Inked(words) : new HelpHeading(words, HelpIcon(title, help, 14));
            head.HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center; heads.Children.Add(At(head, column));
        }
        Head(Loc.T("名称", "Name"), 0); Grid.SetColumnSpan(heads.Children[0], 2);
        Head(Loc.T("正常", "Normal"), 2); Head(Loc.T("充电", "Charge"), 3); Head(Loc.T("偏低", "Low"), 4); Head(Loc.T("低电量", "Critical"), 5);
        Head(Loc.T("收起时", "Collapsed"), 6, () => BarShowsDevices(S) ? Loc.T("在刘海或胶囊中显示这个设备。", "Shows this device in the notch or capsule.")
            : Loc.T("现在收起时没有显示设备电量，请先在“功能开关”中开启。", "Device batteries do not show while collapsed; turn that on under Features first."));
        Head(Loc.T("展开时", "Expanded"), 7);
        var line = new Border { Child = heads, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, 1) };
        var rows = new StackPanel(); var table = new StackPanel(); table.Children.Add(line); table.Children.Add(rows);
        table.SizeChanged += (_, e) => { if (e.WidthChanged && !_devicesEditing) FillDeviceRows(rows); };
        _live.Add(() => { FillDeviceRows(rows); line.Visibility = _deviceRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed; ShowSoughtDevice(); });
        return table;
    }

    private static bool BarShowsDevices(DeckSettings settings) => settings.NotchDevices || settings.CapsuleDevices;

    // A row per device connected (DeviceGroups).
    // A long list is made a few rows at a time, the room for the rest kept from the start. The table's width and its own turns ask for
    // this too, not only the page (RefreshRows), which waits for a drag to end by itself.
    private void FillDeviceRows(StackPanel rows)
    {
        if (_devicesEditing || Dragging) return;
        // Before the rows are filled: what they say goes by the width.
        FitDeviceColumns(rows.ActualWidth);
        var all = DevicesRead ? _app.Devices?.All ?? [] : []; var listed = DeviceGroups().Here;
        var read = all.DistinctBy(device => device.Key).ToDictionary(device => device.Key);
        foreach (string gone in _deviceRows.Keys.Except(listed.Select(choice => choice.Key)).ToList()) Remove(gone);
        if (listed.Count == 0)
        {
            string words = !DevicesRead ? Loc.T("开启设备电量后，已连接的无线设备会显示在这里。", "Connected wireless devices show here once device batteries are turned on.")
                : _app.Devices?.Settled == true ? Loc.T("没有已连接的无线设备。连接后会自动出现在这里。", "No wireless devices connected. They show here once connected.") : Loc.T("正在查找设备…", "Looking for devices…");
            rows.MinHeight = 0;
            if (rows.Children is [TextBlock said] && said.Text == words) return;
            rows.Children.Clear();
            using (OwnFonts()) rows.Children.Add(NoDevices(words));
            return;
        }
        if (_deviceRows.Count == 0) rows.Children.Clear();

        var clock = Stopwatch.StartNew(); bool made = false, focused = false; int place = 0, ready = 0;
        foreach (var choice in listed)
        {
            var device = read.GetValueOrDefault(choice.Key);
            string look = string.Join('\n', choice.Name, choice.Label, choice.Color, choice.ChargeColor, choice.WarningColor, choice.CriticalColor);
            bool there = _deviceRows.TryGetValue(choice.Key, out var one);
            if ((!there || one.Look != look) && (!made || clock.ElapsedMilliseconds < 6))
            {
                if (there && one.Row.IsKeyboardFocusWithin) { RememberFocus(); focused = true; }
                if (there) Remove(choice.Key);
                using (OwnFonts()) { var (row, update) = DeviceRow(choice, rows); one = _deviceRows[choice.Key] = (look, row, update); }
                there = made = true;
            }
            if (!there) continue;
            if (one.Look == look) ready++;
            if (place >= rows.Children.Count || rows.Children[place] != one.Row) { rows.Children.Remove(one.Row); rows.Children.Insert(place, one.Row); }
            one.Update(choice, device); place++;
        }
        if (focused) RestoreFocus();
        FitDeviceColumns(rows.ActualWidth);
        UpdateDividers(rows);
        rows.MinHeight = _deviceRows.Count < listed.Count ? listed.Count * DeviceRowHeight : 0;
        if (ready < listed.Count) FillLater();

        void Remove(string key)
        {
            if (!_deviceRows.Remove(key, out var gone)) return;
            _deviceGrids.Remove((Grid)gone.Row.Child); rows.Children.Remove(gone.Row);
        }
        void FillLater()
        {
            if (_devicesLater is not null) return;
            var later = _devicesLater = new DispatcherTimer(DispatcherPriority.Background);
            later.Tick += (_, _) => { later.Stop(); _devicesLater = null; FillDeviceRows(rows); ShowSoughtDevice(); };
            later.Start();
        }
    }

    private (Border Row, Action<DeviceChoice, DeviceBattery?> Update) DeviceRow(DeviceChoice choice, StackPanel rows)
    {
        string name = NameOf(choice);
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
        bool editing = false; DeviceBattery? shown = null;
        // The way it is read is left out where there is little room; the whole line is in its tooltip.
        void Detail()
        {
            if (editing) return;
            string whole = shown is null ? Loc.T("未读取", "Not read") : DeviceDetail(shown, true); detail.Text = shown is null || !_devicesNarrow ? whole : DeviceDetail(shown, false); detail.ToolTip = shown is null ? null : whole;
        }
        void Finish(bool keep)
        {
            if (!editing) return;
            editing = false;
            string text = box.Text.Trim();
            box.Visibility = Visibility.Collapsed; title.Visibility = Visibility.Visible; Detail();
            if (!keep || text == name) return;
            string? label = text.Length == 0 || text == choice.Name ? null : text;
            EditDevice(choice, one => one.Label = label);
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
            var button = ColorSwatch(name, label, own ?? standard, own is null, value => EditDevice(choice, one => set(one, value.Length > 0 ? value : null)), applied: () => { });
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
        var collapsed = Switch(Loc.T("收起时显示", "Show when collapsed"), on => ShowDevice(choice, one => (on, one.Expanded)), 6);
        var expanded = Switch(Loc.T("展开时显示", "Show when expanded"), on => ShowDevice(choice, one => (one.Collapsed, on)), 7);
        // Turned off (neither shown collapsed nor expanded), the device is asked nothing, by this button either.
        var (reading, showReading) = RefreshButton(Loc.T("立即读取", "Read now"), Loc.T("立即读取 ", "Read now: ") + name, () => { _app.Devices?.Read(choice.Key); RefreshRows(); });
        reading.HorizontalAlignment = HorizontalAlignment.Center; row.Children.Add(At(reading, 8));

        void Update(DeviceChoice current, DeviceBattery? now)
        {
            shown = now; Detail();
            syncing = true;
            collapsed.IsChecked = current.Collapsed; expanded.IsChecked = current.Expanded;
            syncing = false;
            showReading(now is not null && !current.Off, _app.Devices?.Reading(current.Key) == true);
        }
        AttachDrag(handle, name, () => rows, DeviceRowHeight, list => EditDevices((all, saved) =>
            DeviceLists.Fit(SettingsSorting.Reorder(DeviceLists.Remember(all, saved), one => one.Key, list), saved)));
        return (new Border { Child = row, Height = DeviceRowHeight, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = choice.Key, RenderTransform = new TranslateTransform() }, Update);
    }

    private void EditDevice(DeviceChoice device, Action<DeviceChoice> edit)
        => EditDevices((all, saved) => DeviceLists.Edit(all, saved, device, (_, one) => edit(one)));
    private void ShowDevice(DeviceChoice device, Func<DeviceChoice, (bool Collapsed, bool Expanded)> shown)
        => EditDevices((all, saved) => DeviceLists.Edit(all, saved, device, (list, one) => { var (collapsed, expanded) = shown(one); DeviceLists.Show(list, one, collapsed, expanded); }));
    // Saves a change to the list, made from every device read now and the ones remembered; then shows it. Null: as many devices
    // as can be remembered have settings of their own, so this one's are not saved.
    private bool EditDevices(Func<IReadOnlyList<DeviceBattery>, List<DeviceChoice>, List<DeviceChoice>?> edit)
    {
        var choices = edit(_app.Devices?.All ?? [], S.DeviceChoices);
        if (choices is not null)
        {
            _devicesEditing = true;
            try { Change(s => s.DeviceChoices = choices); }
            finally { _devicesEditing = false; }
        }
        else Toast(Loc.T($"已保存 {DeviceLists.MaximumRemembered} 台设备的设置，达到上限。请先删除不再使用的设备的记录", $"The settings of {DeviceLists.MaximumRemembered} devices are saved, which is the limit. Delete the record of a device you no longer use first"));
        // Out of the drag or the click that made it, so the row it came from is not replaced under the pointer.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { if (_at.Page == SettingsPage.Devices) RefreshRows(); });
        return choices is not null;
    }

    // ----- The devices not connected -----

    private FrameworkElement DevicesGoneNote()
    {
        var note = TextLine(Loc.T("重新连接后会自动回到上面的列表。点击 × 会删除为它保存的名称和颜色。", "A device returns to the list above once reconnected. Click × to delete the name and colors saved for it."), 12.5, TextSecondary);
        note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, -6, 0, 10);
        _live.Add(() => note.Visibility = DeviceGroups().Gone.Count > 0 ? Visibility.Visible : Visibility.Collapsed);
        return note;
    }
    private FrameworkElement DevicesGoneTable()
    {
        var rows = new StackPanel(); string? made = null;
        _live.Add(() =>
        {
            var gone = DeviceGroups().Gone;
            string words = !DevicesRead ? Loc.T("开启设备电量后，未连接的设备会显示在这里。", "Disconnected devices show here once device batteries are turned on.")
                : _app.Devices?.Searched != true ? Loc.T("正在查找设备…", "Looking for devices…")
                : Loc.T("没有未连接的设备。修改过名称、颜色或显示开关的设备，断开后会保留在这里。", "No disconnected devices. A device whose name, colors or switches you changed stays here after it disconnects.");
            string look = gone.Count == 0 ? words : string.Join('\n', gone.Select(device => device.Key + "\t" + NameOf(device)));
            if (look != made)
            {
                made = look; rows.Children.Clear(); _deviceGone.Clear();
                using (OwnFonts())
                {
                    if (gone.Count == 0) rows.Children.Add(NoDevices(words));
                    else foreach (var device in gone) rows.Children.Add(_deviceGone[device.Key] = GoneRow(device));
                }
                UpdateDividers(rows);
            }
            ShowSoughtDevice();
        });
        return rows;
    }
    private TextBlock NoDevices(string words)
    {
        var empty = TextLine(words, 12.5, TextSecondary);
        empty.TextWrapping = TextWrapping.Wrap; empty.Margin = new Thickness(0, 8, 0, 8);
        return empty;
    }
    private Border GoneRow(DeviceChoice device)
    {
        string name = NameOf(device);
        var row = new Grid { Height = 44, Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = TextLine(name, 14, TextPrimary); title.VerticalAlignment = VerticalAlignment.Center; title.TextTrimming = TextTrimming.CharacterEllipsis; title.Margin = new Thickness(0, 0, 12, 0);
        // Said in full only where it is cut off.
        title.ToolTip = name;
        title.ToolTipOpening += (_, e) => { var whole = TextLine(name, 14, TextPrimary); whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); e.Handled = whole.DesiredSize.Width <= title.ActualWidth + .5; };
        row.Children.Add(title);
        var delete = GlyphButton("M 1,1 L 9,9 M 9,1 L 1,9", 10, 10, Loc.T("删除记录", "Delete record"), () => DeleteDevice(device.Key, name));
        AutomationProperties.SetName(delete, Loc.T("删除记录 ", "Delete record: ") + name);
        delete.Width = 24; delete.Height = 24; delete.VerticalAlignment = VerticalAlignment.Center; delete.Margin = new Thickness(0, 0, -6, 0);
        row.Children.Add(At(delete, 1));
        return new Border { Child = row, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0) };
    }
    // Deletes what is saved of a device not connected, and the read it was found to answer unless another device has the same one; both
    // come back with the undo. Connected again, it is a new device.
    private void DeleteDevice(string key, string name)
    {
        int at = S.DeviceChoices.FindIndex(other => other.Key == key); if (at < 0) { RefreshRows(); return; }
        var gone = S.DeviceChoices[at].Copy();
        var read = gone.Hardware is { } own && !DeviceLists.SharesRead(_app.Devices?.All ?? [], S.DeviceChoices, gone) ? DeviceReadStore.Book.Take(own) : null;
        EditDevices((_, saved) => [.. saved.Where(other => other.Key != key)]);
        // Only this device comes back: the others may have been changed since.
        Toast(Loc.T($"已删除“{name}”的记录", $"Deleted the record of “{name}”"), () =>
        {
            if (EditDevices((_, saved) => DeviceLists.PutBack(saved, gone, at)) && read is not null) DeviceReadStore.Book.PutBack(read);
        });
    }

    // source: with the way it is read.
    private static string DeviceDetail(DeviceBattery device, bool source) => string.Join(" · ", new[] { Devices.KindName(device.Kind), source ? Devices.SourceName(device.Source) : "",
        device.Parts.Count > 0 ? string.Join("  ", device.Parts.Select(part => Devices.PartName(part.Part) + " " + Devices.Figure(part.Percent)))
            : device.Lowest is not null ? Devices.Figure(device.Lowest)
            : device.Off ? Loc.T("已关闭读取", "Reading off")
            : DeviceLists.KeepsReads(device.Source) && device.Hardware is { } hardware && DeviceReadStore.Book.Stopped(hardware) ? Loc.T("读取时设备异常，已停止读取", "Stopped: the device misbehaved while read")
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
