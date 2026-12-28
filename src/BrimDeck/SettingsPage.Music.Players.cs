using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// "播放器": the players BrimDeck knows and those added by hand, each with its full control beside it and a page of its own for its
// settings, and the applications whose playback is left out.
public sealed partial class SettingsWindow
{
    private static readonly MusicPlayerKind[] PlayerKinds = [MusicPlayerKind.Netease, MusicPlayerKind.QqMusic, MusicPlayerKind.Kugou, MusicPlayerKind.AppleMusic, MusicPlayerKind.SodaMusic, MusicPlayerKind.Cloudy, MusicPlayerKind.Bodian];
    private static string PlayerSub(MusicPlayerKind kind) => "pl_" + kind.ToString().ToLowerInvariant();
    private const string AddedPlayers = "pm_";
    private static string AddedPlayerSub(string appId) => AddedPlayers + appId;
    private static string PlayerName(LyricPlayer player) => player.Name.Length > 0 ? player.Name : player.AppId;
    private static bool IsPlayer(LyricPlayer player, string appId) => string.Equals(player.AppId, appId, StringComparison.OrdinalIgnoreCase);
    private static string FullControlName => Loc.T("完整控制", "Full control");

    private SectionSpec PlayersSection() => new()
    {
        Id = "players", Title = Loc.T("播放器", "Players"),
        Words = ["网易云", "QQ 音乐", "酷狗", "Apple Music", "汽水音乐", "Cloudy", "波点音乐", "完整控制", "始终启用完整控制", "歌词时间", "歌词不同步", "提前", "延后", "播放来源", "full control", "lyrics timing", "playback sources"],
        Help = () => Loc.T("单击一行可以调整歌词时间。开启完整控制后，BrimDeck 可以获取更完整的播放信息，并提供更多播放控制，具体功能因播放器而异。",
            "Click a row to adjust its lyrics timing. With full control, BrimDeck gets fuller playback information and offers more playback controls; what they are varies by player."),
        Rows =
        [
            new RowSpec("playerList", "").Body(PlayerList, () => string.Join('\n', S.LyricPlayers.Select(player => player.AppId + "\t" + player.Name + "\t" + player.Path))),
            CustomRow("morePlayers", Loc.T("其他播放器", "Other players"), () => (MenuButton(Loc.T("添加播放器", "Add player"), LyricPlayerMenu), null),
                    new() { Get = s => s.LyricPlayers, Set = (s, value) => s.LyricPlayers = [.. (List<LyricPlayer>)value!], Refresh = DeckRefresh.LyricLead, Text = value => CountOf(((List<LyricPlayer>)value!).Count) })
                .Words("歌词时间", "add player", "lyrics timing").Buttons(Loc.T("添加播放器", "Add player"))
                .Help(Loc.T("添加上方没有列出的播放器后，可以调整它的歌词时间，并在没有媒体播放时从音乐页打开它。浏览器中所有网页的播放使用同一项设置。",
                    "Add a player that is not listed above to adjust its lyrics timing, and to open it from the music page while nothing plays. A browser uses one setting for all its pages.")),
            CustomRow("ignored", Loc.T("不显示这些应用的播放", "Leave out playback of these apps"), () => (MenuButton(Loc.T("添加应用", "Add app"), IgnoredAppMenu), null),
                    new() { Get = s => s.IgnoredMediaApps, Set = (s, value) => s.IgnoredMediaApps = [.. (List<IgnoredMediaApp>)value!], Text = value => CountOf(((List<IgnoredMediaApp>)value!).Count) })
                .Body(IgnoredApps).Words("忽略的应用", "播放来源", "浏览器", "Edge", "网页视频", "ignored apps", "browser").Buttons(Loc.T("添加应用", "Add app"))
                .Holds(() => S.IgnoredMediaApps.Select(app => new Held(app.Name.Length > 0 ? app.Name : app.AppId, app.AppId) { Words = [app.AppId] }))
                .Help(Loc.T("这些应用播放时，面板不显示它的歌曲，来源菜单中也不列出它。选择浏览器会忽略其中所有网页的播放。",
                    "While one of these apps plays, the panel does not show its songs and the source menu leaves it out. Choosing a browser leaves out playback in all its pages."))
        ]
    };
    private static string CountOf(int count) => count == 0 ? Loc.T("未添加", "None") : Loc.T($"{count} 个", count.ToString(System.Globalization.CultureInfo.InvariantCulture));

    // A button at a row's right that opens a menu under it.
    private Button MenuButton(string text, Action<Button> open)
    {
        Button button = null!;
        button = ActionButton(text, () => open(button)); button.Style = (Style)FindResource("SettingsOutlineButton"); button.FontSize = 12.5; button.MinHeight = 30; button.Padding = new Thickness(13, 0, 13, 0);
        return button;
    }

    // ---- The list ----
    private const int RowsAtOnce = 12;
    private FrameworkElement PlayerList()
    {
        var list = new StackPanel();
        void Add(FrameworkElement row)
        {
            if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            list.Children.Add(row);
        }
        foreach (var kind in PlayerKinds) Add(PlayerRow(kind));
        List<LyricPlayer> added = [.. S.LyricPlayers];
        // The room for the rows that come later is there from the start.
        if (added.Count > RowsAtOnce) list.MinHeight = (PlayerKinds.Length + added.Count) * 49 - 1;
        Gradually(added, RowsAtOnce, player => Add(AddedPlayerRow(player)));
        return list;
    }

    // A listed player: its icon and name, which lead to its page, how far its lyrics are moved, and at the right its full control with how
    // that goes. Only what changed is brought up to date, so a switch under way keeps its place.
    private FrameworkElement PlayerRow(MusicPlayerKind kind)
    {
        var words = TextLine("", 12, TextSecondary); words.VerticalAlignment = VerticalAlignment.Center; words.TextTrimming = TextTrimming.CharacterEllipsis;
        var right = new DockPanel { HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 146 };
        if (_fullControls.TryGetValue(kind, out var control))
        {
            var dot = new Ellipse { Width = 7, Height = 7, StrokeThickness = 1.4, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false, SnapsToDevicePixels = false };
            var toggle = FullControlSwitch(control); toggle.Element.Margin = new Thickness(8, 0, 0, 0); toggle.Element.VerticalAlignment = VerticalAlignment.Center; words.MaxWidth = 170;
            DockPanel.SetDock(toggle.Element, Dock.Right); right.Children.Add(toggle.Element);
            var state = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; state.Children.Add(dot); state.Children.Add(Inked(words)); right.Children.Add(state);
            _live.Add(() =>
            {
                toggle.Update();
                words.Text = control.Text.Length > 0 ? control.Text : FullControlName; words.ToolTip = control.Text.Length > 0 ? control.Text : null;
                dot.Visibility = control.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                // Nothing to look into where the player is not there: an empty ring.
                dot.Stroke = UI.Brush(control.Mood switch { MessageKind.Bad => _palette.Negative, MessageKind.Caution => _palette.Caution, _ => TextTertiary });
                dot.Fill = control.Mood == MessageKind.Plain ? Brushes.Transparent : dot.Stroke;
            });
        }
        else { words.Text = Loc.T("无需开启完整控制", "No full control needed"); words.HorizontalAlignment = HorizontalAlignment.Right; right.Children.Add(Inked(words)); }
        string key = kind.ToString();
        return PlayerLine(MusicLauncher.FullName(kind), KnownPlayerIcon(kind, 20), PlayerSub(kind), () => LyricLeads.Of(S, key), right);
    }

    private FrameworkElement KnownPlayerIcon(MusicPlayerKind kind, double size) => LateIcon(kind.ToString(), size, () => Task.Run(() => MusicLauncher.Art(kind)));
    private FrameworkElement? PlayerIcon(string sub)
    {
        var icon = PlayerKinds.Where(kind => PlayerSub(kind) == sub).Select(kind => KnownPlayerIcon(kind, 22)).FirstOrDefault()
            ?? (S.LyricPlayers.Find(player => AddedPlayerSub(player.AppId) == sub) is { } added ? AppIconOf(added.AppId, added.Path, 22) : null);
        if (icon is not null) icon.Margin = default;
        return icon;
    }
    private FrameworkElement AddedPlayerRow(LyricPlayer player)
    {
        string id = player.AppId, name = PlayerName(player);
        var cross = RemoveButton(name, () =>
        {
            int at = S.LyricPlayers.FindIndex(other => IsPlayer(other, id)); if (at < 0) return;
            var removed = S.LyricPlayers[at];
            Change(s => s.LyricPlayers.RemoveAll(other => IsPlayer(other, id)), DeckRefresh.LyricLead);
            Toast(Loc.T($"已移除“{name}”", $"{name} removed"), () => Change(s => { if (!s.LyricPlayers.Any(other => IsPlayer(other, id))) s.LyricPlayers.Insert(Math.Min(at, s.LyricPlayers.Count), removed); }, DeckRefresh.LyricLead));
        });
        // The cross itself, not its button, ends where the switches do.
        cross.Margin = new Thickness(0, 0, -8, 0);
        return PlayerLine(name, AppIconOf(id, player.Path, 20), AddedPlayerSub(id), () => S.LyricPlayers.Find(other => IsPlayer(other, id))?.Lead ?? 0, cross);
    }

    private FrameworkElement PlayerLine(string name, FrameworkElement icon, string sub, Func<double> lead, FrameworkElement right)
    {
        var title = TextLine(name, 14); title.TextTrimming = TextTrimming.CharacterEllipsis; title.VerticalAlignment = VerticalAlignment.Center;
        var moved = TextLine("", 12.5, TextSecondary); moved.VerticalAlignment = VerticalAlignment.Center; moved.Margin = new Thickness(12, 0, 0, 0);
        var arrow = Stroke("M 1,1 L 5,5 L 1,9", 6, 10, TextSecondary); arrow.Margin = new Thickness(10, 0, 0, 0);
        var content = new DockPanel(); var leadWords = Inked(moved); DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(arrow, Dock.Right); DockPanel.SetDock(leadWords, Dock.Right);
        content.Children.Add(icon); content.Children.Add(arrow); content.Children.Add(leadWords); content.Children.Add(Inked(title));
        var open = ActionButton("", () => Go(new(SettingsPage.Music, "players", sub))); Lined(open, content); open.Height = 40; open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        // The icon stands under the titles of the rows below; the pointer's fill reaches a little past it.
        open.Padding = new Thickness(7, 0, 7, 0); open.Margin = new Thickness(-8, 0, 14, 0);
        AutomationProperties.SetName(open, name);
        _live.Add(() => { double seconds = lead(); moved.Text = seconds == 0 ? "" : Loc.T("歌词", "Lyrics ") + LeadText(seconds); moved.Visibility = seconds == 0 ? Visibility.Collapsed : Visibility.Visible; AutomationProperties.SetHelpText(open, moved.Text); });
        var line = new Grid { MinHeight = 48 }; line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(open); Grid.SetColumn(right, 1); line.Children.Add(right);
        return line;
    }
    // The icons read so far, by player or application; null for one that has none, or could not be read. Each is read again after a while
    // (LearnApp), the one known showing until then.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (ImageSource? Art, long Until)> LateIcons = new(StringComparer.OrdinalIgnoreCase);
    // An icon that is read off the window's thread: its place is kept, and it comes in there. One without a picture shows a note.
    private FrameworkElement LateIcon(string key, double size, Func<Task<ImageSource?>> read)
    {
        // As with the notices' application icons, drawn with the best downscale filter, so its edges stay crisp.
        var picture = new Image { Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var place = new Border { Width = size, Height = size, UseLayoutRounding = false, SnapsToDevicePixels = false, Child = picture, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        void Show(ImageSource? art) { if (art is null) place.Child = MusicVisuals.Icon("music", size, UI.Brush(TextSecondary)); else picture.Source = art; }
        bool known = LateIcons.TryGetValue(key, out var kept); if (known) Show(kept.Art);
        if (!known || Environment.TickCount64 >= kept.Until) Read();
        return place;
        async void Read()
        {
            ImageSource? art = null;
            try { art = await read(); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or System.IO.IOException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception) { }
            if (LateIcons.Count >= FactsKept) LateIcons.Clear();
            LateIcons[key] = (art ?? kept.Art, Environment.TickCount64 + (art is null ? FactsRetry : FactsRest));
            if (known && (art is null || art == kept.Art)) return;
            place.Child = picture; Show(art); if (kept.Art is null) ComeIn(place);
        }
    }
    private FrameworkElement AppIconOf(string appId, string path, double size) => LateIcon(appId + "\n" + path, size, () => ShellAppIcon.RunOnStaAsync(() =>
    {
        string found = AppIdentity.FindImage(appId, path); LearnApp(found); return ProcessIcons.For(found);
    }));
    // What comes after the page is on screen does not pop in.
    private static void ComeIn(UIElement part) { if (Soft.Enabled) part.BeginAnimation(OpacityProperty, Soft.Fade(0, 1, Soft.Quick, Soft.Out)); }

    // ---- A player's page ----
    private SubSpec PlayerPage(MusicPlayerKind kind)
    {
        string key = kind.ToString(), name = MusicLauncher.FullName(kind); var rows = new List<RowSpec>();
        if (_fullControls.TryGetValue(kind, out var control)) rows.Add(FullControlRow(control, name));
        if (kind == MusicPlayerKind.Netease)
            rows.Add(NeedsPanel(SwitchRow("fcAuto", Loc.T("启动后自动启用完整控制", "Enable full control when it starts"), Bind(s => s.NeteaseAutoFullControl, (s, on) => s.NeteaseAutoFullControl = on),
                    // Switching it on is confirmed with the explanation of the debugging port.
                    () => new NeteaseControlWindow(S.Theme, NeteaseControlAction.Auto) { Owner = this }.ShowModal() == true), DeckPage.Music)
                .Need(_ => !FullControlOn(_fullControls[MusicPlayerKind.Netease]), "fc." + PlayerSub(MusicPlayerKind.Netease), Loc.T("已开启“[完整控制]”，不需要这一项", "Not needed while [Full control] is on"))
                .Help(Loc.T("不修改文件，改为每次以普通方式启动网易云音乐后，自动将它重启一次，通常需要几秒钟。", "Changes no file: each time NetEase Cloud Music is started the normal way, BrimDeck restarts it once with full control, which usually takes a few seconds.")));
        rows.Add(LeadRow("lead." + PlayerSub(kind), name, s => LyricLeads.Of(s, key), (s, seconds) => s.PlayerLyricLeads[key] = seconds, track => LyricLeads.Adapted(track.Source) == key));
        return new() { Id = PlayerSub(kind), Title = name, Section = "players", Sections = [new() { Rows = rows }] };
    }
    private SubSpec? AddedPlayerPage(string sub)
    {
        if (!sub.StartsWith(AddedPlayers, StringComparison.Ordinal) || S.LyricPlayers.Find(player => IsPlayer(player, sub[AddedPlayers.Length..])) is not { } player) return null;
        string id = player.AppId, name = PlayerName(player);
        var lead = LeadRow("lead." + AddedPlayerSub(id), name, s => s.LyricPlayers.Find(other => IsPlayer(other, id))?.Lead ?? 0,
            (s, seconds) => { int at = s.LyricPlayers.FindIndex(other => IsPlayer(other, id)); if (at >= 0) s.LyricPlayers[at] = s.LyricPlayers[at] with { Lead = seconds }; },
            track => LyricLeads.Adapted(track.Source) is null && LyricLeads.Added(S.LyricPlayers, track.AppId) is { } its && IsPlayer(its, id));
        return new() { Id = AddedPlayerSub(id), Title = name, Section = "players", Sections = [new() { Rows = [lead] }] };
    }
    private RowSpec FullControlRow(FullControl control, string name)
    {
        var kind = control.Kind;
        // What is on is told by the player's file too, which settings at their defaults know nothing of.
        var value = Bind(_ => FullControlOn(control), SetFullControl(kind)); value.Refresh = DeckRefresh.None; value.Default = _ => false;
        var row = NeedsPanel(new RowSpec("fc." + PlayerSub(kind), FullControlName) { Value = value, IsSwitch = true, Control = _ => FullControlSwitch(control) }, DeckPage.Music)
            .Message(() => control.Text.Length > 0 ? new(control.Text, control.Mood) : null).After(_app.StartMedia)
            // Turned on its page alone: the switch there explains first and changes or restores the player's file, and whether
            // that can be done is read as the page opens.
            .SwitchedThere();
        row.Help(kind switch
        {
            MusicPlayerKind.Netease => Loc.T("开启后显示实际进度，还可以拖动进度、切换播放模式，以及喜欢或取消喜欢当前歌曲。", "Shows the actual position and lets you seek, switch the playback mode and like or unlike the current song."),
            MusicPlayerKind.Kugou => Loc.T("在酷狗“设置 › 常规设置 › 播放”中勾选“支持系统播放控件，如锁屏界面”，即可显示曲目并控制播放。完整控制还会显示实际播放进度和更清晰的封面，歌词随进度滚动。",
                "Check \"支持系统播放控件，如锁屏界面\" in KuGou's 设置 › 常规设置 › 播放 to show the track and control playback. Full control also shows the actual position and a sharper cover, and the lyrics follow the song."),
            MusicPlayerKind.AppleMusic => Loc.T("开启后可以拖动进度、开关随机播放、切换重复模式。关闭后，重新启动 BrimDeck 才会停用。", "Lets you seek, turn shuffle on or off and switch the repeat mode. After you turn it off, it stops when BrimDeck is started again."),
            MusicPlayerKind.Cloudy => Loc.T("开启后可以切换播放模式，以及喜欢或取消喜欢当前歌曲。", "Lets you switch the playback mode and like or unlike the current song."),
            _ => Loc.T("开启后可以在 BrimDeck 中拖动进度；在波点音乐中拖动进度时，BrimDeck 也随之更新。", "Lets you seek in BrimDeck, and BrimDeck follows when you seek in Bodian Music.")
        });
        if (!control.OfFile) return row;
        // It changes the player's file, so it goes back by the switch's own way, which tells how that goes, and not along with a page.
        return row.Note(Loc.T($"会修改{name}的 libcef.dll，关闭时还原。开启时，如果{name}正在运行，会重启一次。", $"Changes the libcef.dll of {name}, and restores it when turned off. If {name} is running when you turn this on, it restarts once."))
            .ResetBy(() => TurnFullControl(control, false)).Keeps(Loc.T("网易云音乐和酷狗音乐的完整控制修改了播放器的文件，不会随整页恢复，需要时请单独关闭。", "Full control of NetEase Cloud Music and KuGou Music changes the player's file, so it is not restored with the page. Turn it off on its own if you need to."));
    }

    // ---- Full control ----
    // A player's full control: whether it can be switched now, and what its rows say about it (Text; Mood tells what stands beside it).
    // For NetEase and KuGou (OfFile) it is their changed libcef.dll, which makes every start of the player a full control start.
    private sealed class FullControl(MusicPlayerKind kind)
    {
        public MusicPlayerKind Kind { get; } = kind;
        public bool OfFile => Kind is MusicPlayerKind.Netease or MusicPlayerKind.Kugou;
        // Being switched to this.
        public bool? Turning;
        public (bool On, string Why)? Failed;
        // The file's state as last read for these rows, kept for the next time the window opens; null too when the player is not installed.
        public LibcefPatchState? File = FilesRead.GetValueOrDefault(kind);
        public bool FileRead = FilesRead.ContainsKey(kind);
        // Whether the player ran when last looked for, and whether it is being looked for.
        public bool Running, Looking;
        // On or off as last shown.
        public bool Turned;
        public bool Usable = true;
        public string Text = "";
        public MessageKind Mood;
    }
    private static readonly Dictionary<MusicPlayerKind, LibcefPatchState?> FilesRead = [];
    private readonly Dictionary<MusicPlayerKind, FullControl> _fullControls = new[] { MusicPlayerKind.Netease, MusicPlayerKind.Kugou, MusicPlayerKind.AppleMusic, MusicPlayerKind.Cloudy, MusicPlayerKind.Bodian }.ToDictionary(kind => kind, kind => new FullControl(kind));

    // A file another tool or an earlier change left changed is on as well: the player starts with full control either way.
    private bool FullControlOn(FullControl control) => control.Turning ?? control.Kind switch
    {
        MusicPlayerKind.Netease => S.NeteaseFullControl || control.File == LibcefPatchState.Patched,
        MusicPlayerKind.Kugou => S.KugouFullControl || control.File == LibcefPatchState.Patched,
        MusicPlayerKind.AppleMusic => S.AppleMusicFullControl,
        MusicPlayerKind.Cloudy => S.CloudyFullControl,
        _ => S.BodianFullControl
    };
    private static Action<DeckSettings, bool> SetFullControl(MusicPlayerKind kind) => kind switch
    {
        MusicPlayerKind.Netease => (s, on) => s.NeteaseFullControl = on,
        MusicPlayerKind.Kugou => (s, on) => s.KugouFullControl = on,
        MusicPlayerKind.AppleMusic => (s, on) => s.AppleMusicFullControl = on,
        MusicPlayerKind.Cloudy => (s, on) => s.CloudyFullControl = on,
        _ => (s, on) => s.BodianFullControl = on
    };
    private RowControl FullControlSwitch(FullControl control)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, MusicLauncher.FullName(control.Kind) + " · " + FullControlName);
        bool filling = false;
        toggle.Checked += (_, _) => { if (!filling) TurnFullControl(control, true); }; toggle.Unchecked += (_, _) => { if (!filling) TurnFullControl(control, false); };
        return new(toggle, () => { filling = true; toggle.IsChecked = FullControlOn(control); toggle.IsEnabled = control.Usable && S.MusicPage; toggle.Opacity = toggle.IsEnabled ? 1 : .42; filling = false; });
    }

    // On, for a player whose file is changed: after the explanation, the file is changed and a running player restarts. Off: the file is
    // restored and the player keeps running until its next start.
    private async void TurnFullControl(FullControl control, bool on)
    {
        if (control.Turning is not null || on == FullControlOn(control)) { RefreshRows(); return; }
        void Save() { Change(s => SetFullControl(control.Kind)(s, on), DeckRefresh.None); _app.StartMedia(); }
        if (!control.OfFile) { Save(); RefreshPlayers(); return; }
        bool netease = control.Kind == MusicPlayerKind.Netease;
        if (on && (netease ? new NeteaseFileControlWindow(S.Theme) { Owner = this }.ShowModal() : new KugouControlWindow(S.Theme) { Owner = this }.ShowModal()) != true) { RefreshRows(); return; }
        control.Turning = on; control.Failed = null; RefreshPlayers();
        string? why = null;
        try
        {
            var media = _app.Media;
            if (on)
            {
                if (media is null) await Task.Run(() => netease ? NeteaseInstall.EnableAsync(false, CancellationToken.None) : KugouInstall.EnableAsync(false, CancellationToken.None));
                else why = netease ? await media.EnableNeteaseFileControlAsync() : await media.EnableKugouFullControlAsync(start: false);
                if (why is null) Save();
            }
            else
            {
                // Saved before the file is restored, so the check that follows does not write the change back.
                Save(); media = _app.Media;
                if (netease && media is not null) why = await media.DisableNeteaseFileControlAsync();
                else await Task.Run(() => netease ? NeteaseInstall.ChangeFileAsync(false, CancellationToken.None) : KugouInstall.ChangeFileAsync(false, CancellationToken.None));
            }
        }
        catch (Exception ex) { why = ex.Message; }
        if (!netease) _app.Media?.CheckKugouInstall(now: true);
        await ReadPlayerFile(control);
        control.Failed = why is null ? null : (on, why); control.Turning = null; RefreshPlayers();
    }

    private static async Task ReadPlayerFile(FullControl control)
    {
        // The 150 MB file is searched only when it has changed since it was last read (LibcefFile), off the window's thread.
        try { control.File = await Task.Run(() => control.Kind == MusicPlayerKind.Netease ? NeteaseInstall.State() : KugouInstall.State()); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException) { control.File = LibcefPatchState.Unsupported; }
        control.FileRead = true; FilesRead[control.Kind] = control.File;
    }
    // Looking for a player's process goes through every process, so it is done off the window's thread.
    private async void LookForPlayer(FullControl control)
    {
        if (control.Looking) return;
        control.Looking = true; bool running = false;
        try { running = await Task.Run(() => control.Kind == MusicPlayerKind.Netease ? NeteaseInstall.Running() : KugouInstall.Running()); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        control.Looking = false;
        if (running == control.Running) return;
        control.Running = running; if (_playersWatched) RefreshPlayers(look: false);
    }

    private bool _playersWatched, _playersAsked;
    // The players are followed while the page is open. Their files are read as it opens, here for the switches, and by the media to change
    // them again where an update left them original while the setting is on.
    private async void WatchPlayers()
    {
        if (_playersWatched) { RefreshPlayers(); return; }
        _playersWatched = true; _app.MediaChanged += PlayersChanged;
        foreach (var control in _fullControls.Values) control.Failed = null;
        _app.Media?.CheckNeteaseFile(); _app.Media?.CheckKugouInstall(now: true);
        RefreshPlayers();
        await Task.WhenAll(_fullControls.Values.Where(control => control.OfFile && control.Turning is null).Select(ReadPlayerFile));
        RefreshPlayers();
    }
    private void LeavePlayers() { if (!_playersWatched) return; _playersWatched = false; _app.MediaChanged -= PlayersChanged; }
    private void PlayersChanged()
    {
        if (_playersAsked) return;
        _playersAsked = true; Dispatcher.BeginInvoke(() => { _playersAsked = false; if (_playersWatched) RefreshPlayers(); });
    }
    // Works out how each player's full control goes, and brings the rows up to date when that changed.
    private void RefreshPlayers(bool look = true)
    {
        bool changed = false;
        foreach (var control in _fullControls.Values)
        {
            var (usable, text, mood) = control.OfFile ? FileControlState(control, look) : control.Kind == MusicPlayerKind.Cloudy && _app.Media?.CloudyError is { Length: > 0 } error ? (true, error, MessageKind.Bad) : (true, "", MessageKind.Plain);
            bool on = FullControlOn(control);
            changed |= (on, usable, text, mood) != (control.Turned, control.Usable, control.Text, control.Mood);
            (control.Turned, control.Usable, control.Text, control.Mood) = (on, usable, text, mood);
        }
        if (changed) RefreshRows();
    }
    private (bool Usable, string Text, MessageKind Mood) FileControlState(FullControl control, bool look)
    {
        var media = _app.Media; bool netease = control.Kind == MusicPlayerKind.Netease;
        var state = (netease ? media?.NeteasePatchState : media?.KugouState) ?? control.File;
        if (control.Turning is not null || (netease ? media is { RestartingNetease: true } : media is { RestartingKugou: true })) return (false, Loc.T("正在处理…", "Working…"), MessageKind.Caution);
        bool supported = state is LibcefPatchState.Original or LibcefPatchState.Patched or LibcefPatchState.Partial;
        // Until the file has been read, nothing is known about the player.
        if (state is null && !control.FileRead) return (false, "", MessageKind.Plain);
        // NetEase is also found by its running process (MediaSessions.NeteaseInstalled), where the state may still be missing.
        bool installed = state is not null || netease && media is { NeteaseInstalled: true };
        if (!installed) return (false, netease ? Loc.T("未安装网易云音乐", "NetEase Cloud Music is not installed") : Loc.T("未安装酷狗音乐", "KuGou Music is not installed"), MessageKind.Plain);
        bool usable = supported || state is null;
        if (control.Failed is { } failed) return (usable, (failed.On ? Loc.T("启用失败：", "Could not turn on: ") : Loc.T("停用失败：", "Could not turn off: ")) + failed.Why, MessageKind.Bad);
        if (!netease && media?.KugouError is { Length: > 0 } error) return (usable, Loc.T("启用失败：", "Could not turn on: ") + error, MessageKind.Bad);
        if (!usable) return (false, Loc.T("不支持此版本", "This version is not supported"), MessageKind.Caution);
        // The port follows the file only from the player's next start.
        bool open = netease ? media is { NeteaseFullControl: true } : media is { KugouFullControl: true };
        if (!supported || state == LibcefPatchState.Patched == open) return (true, "", MessageKind.Plain);
        if (look) LookForPlayer(control);
        return !control.Running ? (true, "", MessageKind.Plain) : (true, netease ? Loc.T("网易云重启后生效", "Takes effect when NetEase Cloud Music restarts") : Loc.T("酷狗重启后生效", "Takes effect when KuGou restarts"), MessageKind.Caution);
    }

    // ---- Adding a player ----
    // The applications that play now, other than the listed players and the ones added, and any executable.
    private void LyricPlayerMenu(Button anchor)
    {
        var listed = (_app.Media?.Tracks ?? []).Where(track => LyricLeads.Adapted(track.Source) is not null).Select(track => track.AppId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        PlayingAppMenu(anchor, apps => apps.Where(app => !listed.Contains(app.AppId) && LyricLeads.AdaptedApp(app.AppId) is null && LyricLeads.Added(S.LyricPlayers, app.AppId) is null)
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase), Loc.T("没有正在播放的其他应用", "No other app is playing"), Loc.T("选择播放器", "Choose a player"), app => AddLyricPlayer(app.AppId, app.Name, app.Path));
    }
    // Opens at once and lists the applications that play now when they are known; any executable can be chosen under them.
    private async void PlayingAppMenu(Button anchor, Func<IReadOnlyList<IgnoredMediaApp>, IEnumerable<IgnoredMediaApp>> offered, string none, string choose, Action<IgnoredMediaApp> add)
    {
        var menu = AppMenu(anchor);
        var playing = _app.Media?.DetectedAppsAsync() ?? Task.FromResult<IReadOnlyList<IgnoredMediaApp>>([]);
        if (!playing.IsCompleted) menu.Items.Add(new MenuItem { Header = Loc.T("正在读取…", "Reading…"), IsEnabled = false });
        AddBrowseItem(menu, choose, async path =>
        {
            var app = await Task.Run(async () => await MediaSessions.ForExecutableAsync(await playing, path, AppName(System.IO.Path.GetFileNameWithoutExtension(path), path)));
            if (_at.Page == SettingsPage.Music) add(app);
        });
        PopupMotion.Open(menu);
        var apps = offered(await playing).ToList();
        if (!menu.IsOpen) return;
        if (menu.Items[0] is MenuItem { IsEnabled: false } reading) menu.Items.Remove(reading);
        for (int i = 0; i < apps.Count; i++) { var app = apps[i]; menu.Items.Insert(i, AppMenuItem(app.Name, IgnoredAppDetail(app), app.Path, () => add(app))); }
        if (apps.Count == 0) menu.Items.Insert(0, new MenuItem { Header = none, IsEnabled = false });
    }
    // One that is listed already is not added again; its page opens instead.
    private void AddLyricPlayer(string appId, string name, string path)
    {
        if (LyricLeads.AdaptedApp(appId) is { } listed && Enum.TryParse(listed, out MusicPlayerKind kind)) Go(new(SettingsPage.Music, "players", PlayerSub(kind)));
        else if (LyricLeads.Added(S.LyricPlayers, appId) is { } added) Go(new(SettingsPage.Music, "players", AddedPlayerSub(added.AppId)));
        else if (S.LyricPlayers.Count >= AppPresets.MaximumLyricPlayers) Toast(Loc.T($"最多可以添加 {AppPresets.MaximumLyricPlayers} 个播放器", $"Up to {AppPresets.MaximumLyricPlayers} players can be added"));
        else Change(s => s.LyricPlayers.Add(new(appId, name, path)), DeckRefresh.LyricLead);
    }

    // ---- Applications left out ----
    private static bool IsCloudyApp(IgnoredMediaApp app) =>
        MediaAppTarget.SessionOf(app.AppId, "Cloudy") || string.Equals(app.Name, "Cloudy", StringComparison.OrdinalIgnoreCase);
    // The executable's file name when it is known, otherwise the id the app's media session reports.
    private static string IgnoredAppDetail(IgnoredMediaApp app) => app.Path.Length > 0 ? System.IO.Path.GetFileName(app.Path) : app.AppId;
    private static bool IsIgnored(DeckSettings settings, string appId) => settings.IgnoredMediaApps.Any(entry => string.Equals(entry.AppId, appId, StringComparison.OrdinalIgnoreCase));

    private FrameworkElement? IgnoredApps()
    {
        if (S.IgnoredMediaApps.Count == 0) return null;
        var list = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        Gradually([.. S.IgnoredMediaApps.OrderBy(IsCloudyApp)], RowsAtOnce, app =>
        {
            string name = app.Name.Length > 0 ? app.Name : app.AppId;
            if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            var line = AppLine(name, IgnoredAppDetail(app), "", app.Path.Length > 0 ? app.Path : app.AppId, () =>
            {
                int at = S.IgnoredMediaApps.FindIndex(entry => string.Equals(entry.AppId, app.AppId, StringComparison.OrdinalIgnoreCase));
                Change(s => s.IgnoredMediaApps.RemoveAll(entry => string.Equals(entry.AppId, app.AppId, StringComparison.OrdinalIgnoreCase)));
                Toast(Loc.T($"已移除“{name}”", $"{name} removed"), () => Change(s => { if (!IsIgnored(s, app.AppId)) s.IgnoredMediaApps.Insert(Math.Clamp(at, 0, s.IgnoredMediaApps.Count), app); }));
            }, AppIconOf(app.AppId, app.Path, 16));
            line.Margin = new Thickness(0, 0, -8, 0); list.Children.Add(line);
        });
        return list;
    }

    // The apps that report playback now, and any executable, which is added under the id its media session reports
    // (MediaSessions.ForExecutableAsync).
    private void IgnoredAppMenu(Button anchor) =>
        PlayingAppMenu(anchor, apps => apps.Where(app => !IsIgnored(S, app.AppId)).OrderBy(IsCloudyApp).ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase),
            Loc.T("没有正在播放的应用", "No app is playing"), Loc.T("选择要忽略的应用", "Choose an app to leave out"), app =>
            {
                if (IsIgnored(S, app.AppId)) return;
                if (S.IgnoredMediaApps.Count >= AppPresets.MaximumIgnoredMediaApps) Toast(Loc.T($"最多可以添加 {AppPresets.MaximumIgnoredMediaApps} 个应用", $"Up to {AppPresets.MaximumIgnoredMediaApps} apps can be added"));
                else Change(s => s.IgnoredMediaApps.Add(app));
            });
}
