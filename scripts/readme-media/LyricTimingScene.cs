using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The players' pages of Settings › Music with their lyrics timing in its states, what typing, the steppers and restoring make of it, and
// how late a line without word times comes in the collapsed row. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task LyricTimingScene()
    {
        _settings.Animations = false;
        // Lyrics that come with the song, so that no lookup replaces them; four seconds a line, each character timed.
        static string Stamp(double at) => TimeSpan.FromSeconds(at).ToString(@"mm\:ss\.ff");
        static string Timed(double at, string text) => $"[{Stamp(at)}]" + string.Concat(text.Select((c, i) => $"<{Stamp(at + i * 4.0 / text.Length)}>{c}")) + "\n";
        var apply = (MediaTrack track, string lyrics) =>
        {
            track = track with { EmbeddedLyrics = lyrics };
            Program.Call(_deck, "ApplyMediaUpdate", [typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool)], track, new List<MediaTrack> { track }, null!, false);
            Program.SetField(_deck, "_songChangedAt", DateTimeOffset.UtcNow.AddMinutes(-1));
        };
        MediaTrack Song(string source, string appId, string title, string artist, double at, bool timed = true) => new()
        {
            Id = "lyric-timing", Source = source, AppId = appId, Title = title, Artist = artist, State = BrimDeck.Core.MediaState.Paused, PositionKnown = timed,
            End = TimeSpan.FromSeconds(timed ? 200 : 0), ReportedPosition = TimeSpan.FromSeconds(at)
        };
        void Read(DependencyObject root)
        {
            foreach (var live in Descendants(root).Where(part => part.GetType().Name == "LyricLive").ToList()) Program.Call(live, "Follow", []);
        }
        // The lyrics of a song behind the panel's are looked up on another thread; this runs what comes back meanwhile.
        static void Wait(int milliseconds)
        {
            var frame = new DispatcherFrame();
            _ = Task.Delay(milliseconds).ContinueWith(_ => frame.Continue = false);
            Dispatcher.CurrentDispatcher.BeginInvoke(async () => { while (frame.Continue) await Task.Delay(10); });
            Dispatcher.PushFrame(frame);
        }
        Task Player(string shot, string player, SettingsTheme theme = SettingsTheme.Dark, double width = 1040, Action<SettingsWindow>? prepare = null, Action<DependencyObject>? shown = null) =>
            SettingsPage(shot, 0, height: 560, width: width, theme: theme, prepare: prepare, shown: root => { Read(root); Wait(150); Read(root); shown?.Invoke(root); }, setDpi: true, place: new(BrimDeck.SettingsPage.Music, "players", player));
        string lyrics = Timed(6, _english ? "I hear the mill wheel turning" : "送别") + Timed(10, _english ? "Down by the old mill stream" : "长亭外 古道边") + Timed(16, "芳草碧连天");
        _settings.PlayerLyricLeads = new() { ["Kugou"] = -.3, ["QqMusic"] = 3 };
        apply(Song("网易云音乐", "cloudmusic.exe", _english ? "Old Mill" : "送别", _english ? "Choir" : "李叔同", 11.5), lyrics);
        await Player("lyric-timing-playing", "pl_netease");
        await Player("lyric-timing-playing-light", "pl_netease", SettingsTheme.Light);
        await Player("lyric-timing-narrow", "pl_netease", width: 840);
        await Player("lyric-timing-later", "pl_kugou");
        await Player("lyric-timing-limit", "pl_qqmusic", SettingsTheme.Light);
        // Two players at once: the panel shows NetEase's song, and Chrome and Soda Music play theirs behind it, each with its own line.
        string soda = Timed(10, "晚风拂柳笛声残"), web = "[00:10.00]Second player's line\n[00:30.00]Next";
        _settings.LyricPlayers = [new("Chrome", "Google Chrome", "", .5)];
        var behind = new List<MediaTrack> { Song("汽水音乐", "汽水音乐", "送别二", "歌手", 11.5) with { Id = "soda", EmbeddedLyrics = soda }, Song("Google Chrome", "chrome.exe", "Web song", "Site", 9.6) with { Id = "web", EmbeddedLyrics = web } };
        foreach (var (shot, player, line) in new[] { ("lyric-timing-behind", "pl_sodamusic", "晚风拂柳笛声残"), ("lyric-timing-behind-added", "pm_Chrome", "Second player's line") })
            await Player(shot, player, prepare: window => Program.SetField(window, "PlayingTracks", (Func<IReadOnlyList<MediaTrack>>)(() => behind)), shown: root =>
            {
                var live = Descendants(root).Single(part => part.GetType().Name == "LyricLive");
                string now = (string)Program.GetProperty(Program.Field(live, "_line")!, "Text")!;
                Say($"{player} shows its own line behind the panel's: {now}", now == line);
            });
        _settings.LyricPlayers = [new("Chrome", "Google Chrome", @"C:\Windows\explorer.exe", .37), new("foobar2000.exe", "foobar2000", "", -1.25), new("x.exe", "一个名称特别特别长的本地音乐播放器桌面客户端专业版", "", .1)];
        apply(Song("Google Chrome", "chrome.exe", "送别（童声合唱版，管弦乐队伴奏，现场录音，为纪念演出三十周年重新制作并收录于特别专辑）", "城市少年儿童广播合唱团", 12),
            Timed(10, "长亭外 古道边 芳草碧连天 晚风拂柳笛声残 夕阳山外山 天之涯 地之角 知交半零落 一壶浊酒尽余欢 今宵别梦寒 长亭外 古道边 芳草碧连天"));
        await Player("lyric-timing-added", "pm_Chrome", width: 840);
        apply(Song("汽水音乐", "汽水音乐", "送别", "李叔同", 0, timed: false), lyrics);
        await Player("lyric-timing-untimed", "pl_sodamusic", SettingsTheme.Light);
        _settings.LyricPlayers = []; _settings.PlayerLyricLeads = [];
        await LyricTimingControl();
        await LyricTurns(apply, Song("网易云音乐", "cloudmusic.exe", "送别", "李叔同", 0));
        Environment.ExitCode = _lyricTimingFailed ? 1 : 0;
    }

    // The programs on this PC, each way between its file and the id its media session would report: the Start menu's entries with
    // a program of their own, then the programs that run without such an entry. Only reads.
    private static async Task MediaApps()
    {
        var find = Type.GetType("BrimDeck.Native.AppIdentity, BrimDeck")!.GetMethod("FindImage", Program.Any, [typeof(string), typeof(string)])!;
        var choose = Type.GetType("BrimDeck.Native.MediaSessions, BrimDeck")!.GetMethod("ForExecutableAsync", Program.Any)!;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var entries = new List<(string Id, string Path)>();
        foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
            if (item.ExtendedProperty("System.Link.TargetParsingPath") is string target && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(target))
                entries.Add((item.Path, target));
        var own = entries.Where(entry => !entry.Id.Contains('\\') && !entry.Id.StartsWith("Microsoft.AutoGenerated")).ToList();
        int found = 0;
        var clock = Stopwatch.StartNew();
        foreach (var (id, path) in own)
        {
            string image = (string)find.Invoke(null, [id, ""])!;
            if (string.Equals(image, path, StringComparison.OrdinalIgnoreCase)) found++; else Console.WriteLine($"  id {id}: '{image}', entry '{path}'");
        }
        Console.WriteLine($"{found} of {own.Count} ids of their own lead to their program, {clock.ElapsedMilliseconds} ms");
        clock.Restart(); find.Invoke(null, ["no.such.app", ""]); Console.WriteLine($"an unknown id kept in the settings: {clock.ElapsedMilliseconds} ms");
        var live = Type.GetType("BrimDeck.Native.AppIdentity, BrimDeck")!.GetMethod("FindImage", Program.Any, [typeof(MediaAppOwner), typeof(bool)])!;
        for (int i = 0; i < 2; i++) { clock.Restart(); live.Invoke(null, [new MediaAppOwner(null, "", "no.such.app"), true]); Console.WriteLine($"an unknown id that plays: {clock.ElapsedMilliseconds} ms"); }
        foreach (var (id, path) in own.Take(12).Concat(entries.Except(own).Take(4)))
        {
            var app = await (Task<IgnoredMediaApp>)choose.Invoke(null, [Array.Empty<IgnoredMediaApp>(), path, "name"])!;
            Console.WriteLine($"  {System.IO.Path.GetFileName(path)} -> {app.AppId} (entry {id})");
        }
    }
    private bool _lyricTimingFailed;
    private void Say(string name, bool passed) { _lyricTimingFailed |= !passed; Console.WriteLine((passed ? "PASS " : "FAIL ") + name); }

    // The row of a player whose lyrics come earlier by default. It writes straight into the renderer's settings: saving as the application
    // does would set up what surrounds it (hot keys, the tray icon).
    private async Task LyricTimingControl()
    {
        var window = new SettingsWindow(app);
        window.Go(new(BrimDeck.SettingsPage.Music, "players", "pl_applemusic"));
        var root = window.RootVisual; var resources = window.Resources; window.Content = null; root.Resources = resources;
        void Lay() { root.Measure(new Size(1040, 700)); root.Arrange(new Rect(0, 0, 1040, 700)); root.UpdateLayout(); }
        Lay(); await Settle(); Lay();
        var slider = Descendants(root).OfType<Slider>().Single(); var control = (Panel)VisualTreeHelper.GetParent(slider);
        var input = Descendants(control).OfType<TextBox>().Single(); var steppers = Descendants(control).OfType<RepeatButton>().Where(button => button.Content is string).ToArray();
        var row = ((System.Collections.IDictionary)Program.Field(window, "_rows")!)["lead.pl_applemusic"]!;
        Program.SetProperty(Program.GetProperty(row, "Value")!, "Outside", true);
        double Saved() => LyricLeads.Of(_settings, "AppleMusic");
        void Type(string text) { input.Text = text; input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, input, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent }); }
        void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        bool At(double value) => Math.Abs(slider.Value - value) < 1e-9 && Math.Abs(Saved() - value) < 1e-9 && input.Text == value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        Say("shows the default", At(.2));
        Type("0.37"); Say("takes a typed number to the hundredth", At(.37));
        Type("abc"); Say("keeps the value for text that is no number", At(.37));
        Click(steppers[1]); Say("+ moves by 0.05", At(.42));
        Click(steppers[0]); Click(steppers[0]); Say("− moves by 0.05", At(.32));
        Type("－1。25 秒"); Say("takes full-width characters and the unit", At(-1.25));
        Type("9"); Say("stops at the limit", At(3));
        slider.Value = -.05; Say("the slider saves what it is moved to", At(-.05));
        Program.Call(window, "ResetRow", [row.GetType()], row); Say("restoring the row brings the default back", At(.2));
        _settings.PlayerLyricLeads = [];
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    // Lines without word times in the collapsed row: when each comes against when it is due.
    private async Task LyricTurns(Action<MediaTrack, string> apply, MediaTrack song)
    {
        _settings.Style = CompactStyle.Notch; _settings.MusicText = CompactMusicText.Lyrics; _settings.MusicPage = true;
        _deck.SetExpanded(false, false); Refresh(); await Settle();
        double[] due = [1.13, 2.41, 3.78, 5.02, 6.37, 7.59, 8.94, 10.21];
        string lines = string.Concat(due.Select((at, i) => $"[00:{at:00.00}]第{i + 1}句\n"));
        foreach (double lead in new[] { 0, .37 })
        {
            _settings.PlayerLyricLeads = lead == 0 ? [] : new() { ["Netease"] = lead };
            var start = DateTimeOffset.UtcNow;
            apply(song with { Id = "turn" + lead, State = BrimDeck.Core.MediaState.Playing, PositionAt = start }, lines);
            Program.Call(_deck, "RefreshLyricLead", []); Program.Call(_deck, "UpdateMusicPosition", []);
            var late = new List<double>(); var held = new List<double>(); string shown = ""; double before = 0;
            while ((DateTimeOffset.UtcNow - start).TotalSeconds < 10.6)
            {
                await Task.Delay(1);
                // How long this thread was busy with other work since the last look: a line cannot come while it is.
                double at = (DateTimeOffset.UtcNow - start).TotalSeconds, gap = at - before; before = at;
                string now = (string)Program.Field(_deck, "_compactLyric")!;
                if (now == shown) continue;
                shown = now;
                int index = Enumerable.Range(0, due.Length).FirstOrDefault(i => now == $"第{i + 1}句", -1);
                if (index >= 0) { late.Add(at + lead - due[index]); held.Add(gap); }
            }
            Console.WriteLine($"lead {lead}: {late.Count} lines, late by ms: " + string.Join(" ", late.Select((value, i) => $"{value * 1000:0} ({held[i] * 1000:0} held)")));
            Say($"every line comes within 45 ms of its time, or of this thread being free, with a lead of {lead}", late.Count == due.Length && late.Select((value, i) => value >= 0 && value - held[i] < .045).All(ok => ok));
        }
    }
}
