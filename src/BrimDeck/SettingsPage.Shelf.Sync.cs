using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.ClipboardSync;

namespace BrimDeck;

// "多设备同步": this device's name, then a row for each way to sync. The row says where it stands with a dot and a few words and has
// the button that connects or disconnects it (SettingsSyncDialogs.cs); once connected, the switch that syncs stands under it. Syncing
// works on its own, whether or not the shelf is shown, so these rows can be used while the feature is off.
public sealed partial class SettingsWindow
{
    private enum SyncKind { Lan, WeType, Doubao }
    private bool SyncConnected(SyncKind kind) => kind == SyncKind.Lan ? _app.ClipboardSync.Accounts.Lan is not null : _app.ClipboardSync.Connected(kind == SyncKind.Doubao);
    private static bool SyncEnabled(DeckSettings s, SyncKind kind) => kind switch { SyncKind.Lan => s.LanClipboardSync, SyncKind.WeType => s.WeTypeClipboardSync, _ => s.DoubaoClipboardSync };
    private static void EnableSync(DeckSettings s, SyncKind kind, bool on)
    { if (kind == SyncKind.Lan) s.LanClipboardSync = on; else if (kind == SyncKind.WeType) s.WeTypeClipboardSync = on; else s.DoubaoClipboardSync = on; }

    private SectionSpec SyncSection()
    {
        FrameworkElement Manual()
        {
            var link = TextLink("", () => UI.OpenUrl(Updates.GitHubUpdates.RepositoryUrl + Loc.T("/blob/main/docs/zh-CN/clipboard-sync.md", "/blob/main/docs/en-US/clipboard-sync.md")));
            var words = TextLine(Loc.T("使用说明", "How it works"), 13, _palette.Link); var arrow = Stroke("M 6.5,3.5 H 3.5 V 12.5 H 12.5 V 9.5 M 9,3 H 13 V 7 M 13,3 L 7.5,8.5", 16, 16, _palette.Link);
            words.VerticalAlignment = VerticalAlignment.Center; arrow.Margin = new Thickness(4, 0, -3, 0); link.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { words, arrow } };
            AutomationProperties.SetName(link, Loc.T("多设备同步使用说明", "How syncing works")); return link;
        }
        return new()
        {
            Id = "sync", Title = Loc.T("多设备同步", "Sync between devices"), Tab = Loc.T("多设备同步", "Sync"), Action = Manual,
            Words = ["剪贴板同步", "手机", "另一台电脑", "跨设备", "clipboard sync", "phone", "another PC"],
            Help = () => Loc.T("只同步开启之后新复制的文字和图片。其他设备复制的内容会写入本机剪贴板。中转站关闭后，同步仍然有效。",
                "Only text and pictures copied after syncing is turned on are synced. What other devices copy is put on this PC's clipboard. Syncing keeps working while the shelf is off."),
            Rows =
            [
                DeviceNameRow(),
                SyncRow(SyncKind.Lan, "syncLan", Loc.T("局域网中的另一台电脑", "Another PC on your network"), Loc.T("两台装有 BrimDeck 的电脑在同一网络中直接同步，不经过互联网。", "Two PCs with BrimDeck on the same network sync directly, without the internet.")).Words("局域网", "配对", "local network", "pair"),
                SyncSwitch(SyncKind.Lan, "syncLan", Loc.T("局域网", "Local network")),
                SyncRow(SyncKind.WeType, "syncWe", Loc.T("微信输入法", "WeType"), Loc.T("与手机或其他电脑上的微信输入法同步文字和图片。", "Syncs text and pictures with WeType on your phone or other PCs.")).Words("微信", "关联设备", "匹配码", "link"),
                SyncSwitch(SyncKind.WeType, "syncWe", Loc.T("微信输入法", "WeType")),
                SyncRow(SyncKind.Doubao, "syncDou", Loc.T("豆包输入法", "Doubao IME"), Loc.T("与登录同一豆包账号的手机或电脑同步文字和图片。", "Syncs text and pictures with phones and PCs signed in to the same Doubao account.")).Words("豆包", "登录", "超级互传", "sign in"),
                SyncSwitch(SyncKind.Doubao, "syncDou", Loc.T("豆包输入法", "Doubao IME")),
                DoubaoDevicesRow()
            ]
        };
    }

    // ---- This device's name ----
    private RowSpec DeviceNameRow()
    {
        var service = _app.ClipboardSync; string title = Loc.T("本机名称", "This device's name"), standard = new ClipboardSyncAccounts().DeviceName;
        async void Rename(string name)
        {
            if (!service.CanRename) return;
            try { await service.RenameDeviceAsync(name); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException) { Toast(Loc.T("无法保存本机名称", "The name could not be saved")); }
        }
        var value = Outside(() => service.Accounts.DeviceName, Rename, standard);
        // While it cannot be changed there is nothing to restore either.
        value.Default = _ => service.CanRename ? standard : service.Accounts.DeviceName;
        return new RowSpec("syncName", title)
        {
            Value = value,
            Control = row =>
            {
                var box = Field(service.Accounts.DeviceName, title); box.Width = 220; box.MaxLength = 48;
                void Commit()
                {
                    string name = box.Text.Trim();
                    if (name.Length > 0 && !name.Any(char.IsControl) && name != service.Accounts.DeviceName) SetRow(row, name);
                    box.Text = service.Accounts.DeviceName;
                }
                box.LostKeyboardFocus += (_, _) => Commit();
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Escape) box.Text = service.Accounts.DeviceName; else if (e.Key != Key.Enter) return;
                    Keyboard.ClearFocus(); e.Handled = true;
                };
                return new(box, () => { if (!box.IsKeyboardFocusWithin) box.Text = service.Accounts.DeviceName; });
            }
        }.Free().Help(Loc.T("其他设备上显示的名称。", "The name other devices show."))
            .Need(_ => service.CanRename, "syncWe", Loc.T("已关联微信输入法或已登录豆包，解除后才能修改", "WeType is linked or Doubao is signed in; disconnect first to change it"));
    }

    // ---- One way to sync ----
    // Those whose connection is being ended, for which the button waits.
    private readonly HashSet<SyncKind> _syncLeaving = [];
    private bool _syncConnecting;

    private RowSpec SyncRow(SyncKind kind, string id, string title, string note)
    {
        var (connect, disconnect) = kind switch
        {
            SyncKind.Lan => (Loc.T("配对", "Pair"), Loc.T("解除配对", "Unpair")), SyncKind.WeType => (Loc.T("关联设备", "Link a device"), Loc.T("解除关联", "Unlink")),
            _ => (Loc.T("登录", "Sign in"), Loc.T("退出登录", "Sign out"))
        };
        return new RowSpec(id, title)
        {
            Control = _ =>
            {
                var dot = new Ellipse { Width = 7, Height = 7 }; var words = TextLine("", 12, TextSecondary); words.TextTrimming = TextTrimming.CharacterEllipsis;
                AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
                var status = new MarkedLine(dot, words, 6) { MaxWidth = 240, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
                var button = ActionButton("", async () => { if (SyncConnected(kind)) await DisconnectSyncAsync(kind); else await ConnectSyncAsync(kind); });
                button.Style = (Style)FindResource("SettingsOutlineButton"); button.FontSize = 12.5; button.MinHeight = 30; button.Padding = new Thickness(13, 0, 13, 0);
                return new(new StackPanel { Orientation = Orientation.Horizontal, Children = { status, button } }, () =>
                {
                    var (text, level) = SyncStatus(kind); words.Text = text; words.ToolTip = text;
                    dot.Fill = level switch { SyncLevel.Active => UI.Brush(_palette.Positive), SyncLevel.Attention => UI.Brush(_palette.Caution), _ => null };
                    dot.Stroke = level == SyncLevel.Idle ? UI.Brush(TextTertiary) : null; dot.StrokeThickness = level == SyncLevel.Idle ? 1.5 : 0;
                    string act = SyncConnected(kind) ? disconnect : connect; button.Content = act; button.IsEnabled = !_syncLeaving.Contains(kind);
                    AutomationProperties.SetName(button, title + " · " + act);
                });
            }
        }.Free().Note(note).Message(() => SyncDetail(kind));
    }

    // Off, the connection stays and syncing pauses. A pause is the user's: the page's restore leaves it, the row's own does not.
    private RowSpec SyncSwitch(SyncKind kind, string over, string of)
    {
        var value = Bind(s => SyncEnabled(s, kind), (DeckSettings s, bool on) => EnableSync(s, kind, on));
        value.Default = s => SyncConnected(kind) || SyncEnabled(s, kind);
        return SwitchRow(over + "Auto", Loc.T("自动同步", "Sync automatically"), value).Free().Under().NotSearched().Kind(of).ShowIf(_ => SyncConnected(kind), over)
            .Keeps(Loc.T("剪贴板的自动同步已暂停，恢复默认不会重新开启。", "Clipboard syncing is paused; restoring defaults does not turn it back on."))
            .Help((kind == SyncKind.Lan ? Loc.T("两台电脑都要开启。", "Turn this on on both PCs. ") : "") + Loc.T("关闭后暂停同步，配对和登录仍然保留。", "Off, syncing pauses; the pairing and the sign-in stay."));
    }

    private (string Text, SyncLevel Level) SyncStatus(SyncKind kind)
    {
        var service = _app.ClipboardSync;
        if (!SyncConnected(kind)) return (kind switch { SyncKind.Lan => Loc.T("未配对", "Not paired"), SyncKind.WeType => Loc.T("未关联", "Not linked"), _ => Loc.T("未登录", "Not signed in") }, SyncLevel.Idle);
        bool enabled = SyncEnabled(S, kind);
        if (kind == SyncKind.Doubao && !enabled && service.DoubaoCapability is { CanSync: false }) return (Loc.T("此设备的互传开关未开启", "Sync is turned off for this device"), SyncLevel.Attention);
        var (text, level) = !enabled ? (Loc.T("已暂停", "Paused"), SyncLevel.Idle) : kind == SyncKind.Lan ? (service.LanStatus, service.LanLevel) : (service.Status(kind == SyncKind.Doubao), service.Level(kind == SyncKind.Doubao));
        // Before the worker's first word.
        if (text.Length == 0) text = kind switch { SyncKind.Lan => Loc.T("已配对", "Paired"), SyncKind.WeType => Loc.T("已关联", "Linked"), _ => Loc.T("已登录", "Signed in") };
        return (text, level);
    }
    // What the other side shows, when there is something to say.
    private RowMessage? SyncDetail(SyncKind kind)
    {
        var service = _app.ClipboardSync;
        if (!SyncConnected(kind)) return null;
        if (kind == SyncKind.Lan) return service.Accounts.Lan?.DeviceName is { Length: > 0 } pc ? new(Loc.T("已配对：", "Paired: ") + pc) : null;
        if (kind == SyncKind.Doubao)
            return service.DoubaoCapability is { CanSync: false } ? new(Loc.T($"在手机或另一台电脑的豆包输入法中打开“超级互传”，在已关联设备中开启“{service.Accounts.DeviceName}”。",
                $"In Doubao IME on your phone or another PC, open its cross-device transfer and turn on “{service.Accounts.DeviceName}” among the linked devices."), MessageKind.Caution) : null;
        var identity = service.Accounts.WeType; var lines = new List<string>();
        if (identity.PeerNames.Count > 0) lines.Add(Loc.T("已关联：", "Linked: ") + string.Join(Loc.T("、", ", "), identity.PeerNames));
        // Another device renamed this one: the name it goes by there.
        if (identity.DisplayName.Length > 0 && identity.DisplayName != service.Accounts.DeviceName) lines.Add(Loc.T($"本机在微信输入法中显示为“{identity.DisplayName}”", $"WeType shows this PC as “{identity.DisplayName}”"));
        return lines.Count > 0 ? new(string.Join("\n", lines)) : null;
    }

    private async Task ConnectSyncAsync(SyncKind kind)
    {
        if (_syncConnecting) return;
        _syncConnecting = true;
        try
        {
            if (kind == SyncKind.Lan) await OpenLanPairingAsync();
            else if (kind == SyncKind.WeType) await ShowWeTypePairingAsync();
            else await ShowDoubaoLoginAsync();
        }
        finally { _syncConnecting = false; }
        if (!SyncConnected(kind)) return;
        if (kind == SyncKind.Doubao && _shelfWatching) _ = ReadDoubaoDevicesAsync();
        RefreshRows();
        Toast(kind switch { SyncKind.Lan => Loc.T("已配对，开始自动同步", "Paired; syncing is on"), SyncKind.WeType => Loc.T("已关联，开始自动同步", "Linked; syncing is on"), _ => Loc.T("已登录豆包，开始自动同步", "Signed in; syncing is on") });
    }

    private async Task DisconnectSyncAsync(SyncKind kind)
    {
        var service = _app.ClipboardSync;
        if (kind == SyncKind.WeType && !Confirm(Loc.T("解除与微信输入法的关联？", "Unlink WeType?"), Loc.T("其他设备的“我的设备”中也会删除本机。", "This PC is also removed from My devices on the other devices."), Loc.T("解除关联", "Unlink"), danger: false)) return;
        if (!_syncLeaving.Add(kind)) return;
        RefreshRows();
        try
        {
            if (kind == SyncKind.WeType)
            {
                string name = service.Accounts.WeType.DisplayName.Length > 0 ? service.Accounts.WeType.DisplayName : service.Accounts.DeviceName;
                // When WeType could not be told, the other devices still list this PC; the user decides whether to unlink anyway.
                if (!await service.LeaveWeTypeGroupAsync() && !Confirm(Loc.T("无法从其他设备中删除本机", "Could not remove this PC from the other devices"),
                    Loc.T($"仍要解除关联吗？解除后，请在其他设备的微信输入法“跨设备 → 我的设备”中删除“{name}”，否则再次关联后会出现两个本机。",
                        $"Unlink anyway? Then delete “{name}” under My devices in WeType's cross-device settings on the other devices, or linking again will list this PC twice."),
                    Loc.T("解除关联", "Unlink"), danger: false)) return;
            }
            switch (kind)
            {
                case SyncKind.Lan: await service.UnpairLanAsync(); Change(s => s.LanClipboardSync = false); break;
                case SyncKind.WeType: Change(s => s.WeTypeClipboardSync = false); await service.DisconnectAsync(false); break;
                default: Change(s => s.DoubaoClipboardSync = false); await service.SignOutDoubaoAsync(); _doubaoDevices = null; break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { Toast(Loc.T("无法保存更改，请重试", "The change could not be saved. Try again")); }
        finally { _syncLeaving.Remove(kind); RefreshRows(); }
    }

    // ---- While the page is open ----
    private DispatcherTimer? _syncNameTimer;
    private bool _syncWatching, _syncNamesReading;
    private void EnterSync()
    {
        if (!_syncWatching)
        {
            _syncWatching = true; _app.ClipboardSync.Changed += SyncChanged;
            // The names the paired WeType devices show can change on those devices at any time; they are read again only while the section is in view.
            _syncNameTimer = new(TimeSpan.FromSeconds(15), DispatcherPriority.Background, (_, _) => { if (_at is { Sub: null, Section: "sync" }) _ = ReadSyncNamesAsync(); }, Dispatcher);
            _ = ReadSyncNamesAsync();
        }
        if (_doubaoDevices is null && !_doubaoReading && _at.Sub is null) _ = ReadDoubaoDevicesAsync();
    }
    private void LeaveSync()
    {
        _doubaoStop?.Cancel(); _doubaoStop = null; _doubaoReading = false; _doubaoDevices = null; _doubaoRemoving.Clear(); _doubaoStuck.Clear();
        if (!_syncWatching) return;
        _syncWatching = false; _app.ClipboardSync.Changed -= SyncChanged; _syncNameTimer?.Stop(); _syncNameTimer = null;
    }
    private void SyncChanged() { if (Dispatcher.CheckAccess()) RefreshRows(); else Dispatcher.BeginInvoke(RefreshRows); }
    private async Task ReadSyncNamesAsync()
    {
        if (_syncNamesReading || !_app.ClipboardSync.Connected(false)) return;
        _syncNamesReading = true;
        try { await Task.Run(_app.ClipboardSync.RefreshWeTypeNamesAsync); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        finally { _syncNamesReading = false; }
        if (_syncWatching) RefreshRows();
    }

    // ---- The Doubao account's other devices ----
    // A device leaves the account's list by signing out on it; removing it here is for one that stayed, its sign-out not having reached
    // the service or its sign-in having been lost (a reinstall), which Doubao's own applications offer no way to remove.
    private IReadOnlyList<DoubaoDevice>? _doubaoDevices;
    private bool _doubaoReading;
    private CancellationTokenSource? _doubaoStop;
    private readonly HashSet<string> _doubaoRemoving = [], _doubaoStuck = [];

    private async Task ReadDoubaoDevicesAsync()
    {
        if (!_app.ClipboardSync.Connected(true)) return;
        _doubaoStop?.Cancel(); var stop = _doubaoStop = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token); stop.CancelAfter(TimeSpan.FromSeconds(10));
        _doubaoReading = true; _doubaoDevices = null; _doubaoStuck.Clear(); RefreshRows();
        IReadOnlyList<DoubaoDevice>? read = null;
        try { read = await Task.Run(() => _app.ClipboardSync.OtherDoubaoDevicesAsync(stop.Token)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        // Left, or asked again, meanwhile.
        if (_doubaoStop != stop) return;
        _doubaoReading = false; _doubaoDevices = read; RefreshRows();
    }
    private RowSpec DoubaoDevicesRow() => StatusRow("douDevs", Loc.T("账号下的其他设备", "The account's other devices"),
            () => _doubaoReading ? Loc.T("正在读取…", "Reading…") : _doubaoDevices is { } devices ? Loc.T($"{devices.Count} 台", devices.Count == 1 ? "1 device" : $"{devices.Count} devices") : "")
        .Free().Under().NotSearched().ShowIf(_ => SyncConnected(SyncKind.Doubao), "syncDou")
        .Help(Loc.T("在那台设备上退出登录后，它会从这里消失；退出后仍留在这里的设备，可以在这里移除。", "A device leaves this list when it signs out; one that stayed after signing out can be removed here."))
        .Message(() => _doubaoReading ? null : _doubaoDevices is null ? new(Loc.T("没有读取到设备，请检查网络。", "The devices could not be read. Check the network."), MessageKind.Bad, (Loc.T("重试", "Try again"), () => _ = ReadDoubaoDevicesAsync()))
            : _doubaoDevices.Count == 0 ? new(Loc.T("账号下没有其他设备。", "The account has no other devices.")) : null)
        .Body(() =>
        {
            if (_doubaoDevices is not { Count: > 0 } devices) return null;
            var list = new StackPanel();
            foreach (var device in devices)
            {
                if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
                string name = device.Name.Length > 0 ? device.Name : Loc.T("未命名的设备", "Unnamed device"); bool stuck = _doubaoStuck.Contains(device.Id);
                var words = TextLine(name, 13); words.TextTrimming = TextTrimming.CharacterEllipsis; words.VerticalAlignment = VerticalAlignment.Center; words.ToolTip = name;
                var remove = PlainButton(stuck ? Loc.T("重试", "Try again") : Loc.T("移除", "Remove"), () => _ = RemoveDoubaoDeviceAsync(device, name)); remove.IsEnabled = !_doubaoRemoving.Contains(device.Id);
                AutomationProperties.SetName(remove, Loc.T("移除 ", "Remove ") + name);
                var row = new DockPanel { Height = 40 }; DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
                if (stuck) { var failed = TextLine(Loc.T("没有移除成功", "Not removed"), 12, _palette.Negative); failed.VerticalAlignment = VerticalAlignment.Center; failed.Margin = new Thickness(12, 0, 4, 0); DockPanel.SetDock(failed, Dock.Right); row.Children.Add(failed); }
                row.Children.Add(words); list.Children.Add(row);
            }
            return list;
        }, () => string.Join('|', (_doubaoDevices ?? []).Select(device => (device.Id, device.Name, _doubaoRemoving.Contains(device.Id), _doubaoStuck.Contains(device.Id)))));

    private async Task RemoveDoubaoDeviceAsync(DoubaoDevice device, string name)
    {
        if (!Confirm(Loc.T($"从豆包账号中移除“{name}”？", $"Remove “{name}” from the Doubao account?"),
            Loc.T("它不再出现在已关联设备中。那台设备如果还在使用，需要在它上面重新登录豆包。", "It no longer appears among the linked devices. If that device is still in use, Doubao needs to be signed in to on it again."),
            Loc.T("移除", "Remove"), danger: false) || !_doubaoRemoving.Add(device.Id)) return;
        _doubaoStuck.Remove(device.Id); RefreshRows();
        bool gone = false;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token); limit.CancelAfter(TimeSpan.FromSeconds(15));
            gone = await Task.Run(() => _app.ClipboardSync.RemoveDoubaoDeviceAsync(device, limit.Token));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        _doubaoRemoving.Remove(device.Id);
        if (!_syncWatching) return;
        if (gone) { _doubaoDevices = _doubaoDevices?.Where(one => one.Id != device.Id).ToList(); Toast(Loc.T($"已移除“{name}”", $"{name} removed")); }
        else _doubaoStuck.Add(device.Id);
        RefreshRows();
    }
}
