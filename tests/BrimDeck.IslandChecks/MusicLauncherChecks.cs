using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Native;

// Run with "music-launchers". No player installation, running process or registry changes are needed.
internal static class MusicLauncherChecks
{
    public static int Run()
    {
        foreach (var kind in Enum.GetValues<MusicPlayerKind>())
            if (MusicLauncher.Art(kind) is not { IsFrozen: true } art || MusicLauncher.Art(kind) != art)
                throw new InvalidOperationException($"Missing or uncached launcher icon for {kind}.");
        if (MusicLauncher.FullName(MusicPlayerKind.Cloudy) != "Cloudy")
            throw new InvalidOperationException("The Cloudy tile should identify its player.");
        Console.WriteLine("PASS: every launcher has a cached icon and the Cloudy tile has its own name");

        Added().GetAwaiter().GetResult();
        EmptyPage();

        var folder = Directory.CreateTempSubdirectory("Cloudy test ");
        string player = Path.Combine(folder.FullName, "Cloudy.exe");
        string other = Path.Combine(folder.FullName, "Uninstall.exe");
        try
        {
            File.WriteAllBytes(player, []);
            File.WriteAllBytes(other, []);
            if (CloudyInstall.FromRegistry((_, name) => name == "DisplayIcon" ? $"\"{player}\",0" : null) != player)
                throw new InvalidOperationException("Cloudy's display icon should identify the executable.");
            if (CloudyInstall.FromRegistry((_, name) => name == "InstallLocation" ? folder.FullName : other) != player)
                throw new InvalidOperationException("An uninstaller icon should fall back to the installed player.");
            foreach (string extension in new[] { "mp3", "flac" })
            {
                string key = $@"HKEY_CLASSES_ROOT\io.github.nyaowo.cloudnya.{extension}\shell\open\command";
                if (CloudyInstall.FromRegistry((path, name) => path == key && name is null ? $"\"{player}\" \"%1\"" : null) != player)
                    throw new InvalidOperationException($"The {extension} handler should yield only Cloudy's path.");
            }
            File.Delete(player);
            if (CloudyInstall.FromRegistry((_, _) => player) is not null)
                throw new InvalidOperationException("A stale registration should not create a tile.");
            Console.WriteLine("PASS: Cloudy installation, file associations and stale registrations");
            return 0;
        }
        finally { folder.Delete(true); }
    }

    private static void EmptyPage()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources["PanelWideKeyboardFocus"] = new Style();
        var resources = new ResourceDictionary { Source = new Uri("/BrimDeck;component/MusicResources.xaml", UriKind.Relative) };
        var style = (Style)resources["MusicLauncherTile"];
        const string reason = "无法启动服务，原因可能是已被禁用或与其相关联的设备没有启动。";
        string error = MediaSessions.SessionReadError(reason + "\r\n\r\n" + reason);
        if (error != MediaSessions.SessionReadError(reason) || !error.EndsWith(reason) ||
            !MediaSessions.SessionReadError("First\nSecond").EndsWith("First Second"))
            throw new InvalidOperationException("Keep each distinct line of a Windows media error once.");
        var player = new MusicPlayerTarget(MusicPlayerKind.SodaMusic, null, null);
        int checks = 0;
        foreach (double dpi in new[] { 1, 1.25, 1.5, 2 })
        foreach (int panel in PanelScales.Choices)
        foreach (var (width, height, count, message, trimmed) in new (int, int, int, string?, bool)[]
        {
            (440, 140, 1, error, true), (440, 190, 1, error, false), (440, 140, 0, error, false),
            // The second line first fits at a body height of 108.
            (440, 160, 1, error, true), (440, 161, 1, error, false),
            (440, 140, 8, null, false), (440, 200, 1, new string('X', 500), true), (472, 300, 32, error, false)
        })
        {
            var layout = MusicLayout.Calculate(width, height, false, false);
            var page = MainWindow.EmptyMusicPage(layout, PanelTheme.Main, Enumerable.Repeat(player, count).ToList(), style, message);
            var body = new Grid { Children = { page } };
            var host = new Border { Child = body };
            VisualTreeHelper.SetRootDpi(host, new DpiScale(dpi, dpi));
            double scale = panel / 100d;
            UI.Scale(body, scale);
            var size = new Size(layout.BodyWidth * scale, layout.BodyHeight * scale);
            var note = page.Children.OfType<TextBlock>().Last();
            void CheckLayout()
            {
                host.Measure(size);
                host.Arrange(new Rect(size));
                host.UpdateLayout();
                var image = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi), (int)Math.Ceiling(size.Height * dpi),
                    96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
                image.Render(host);
                double top = page.TranslatePoint(new Point(), body).Y;
                if (top < -.01 || Math.Abs(top * 2 + page.ActualHeight - layout.BodyHeight) > .01 ||
                    note.ActualHeight > 32 || page.Children[0].RenderSize.Height < (count == 0 ? 26 : 54))
                    throw new InvalidOperationException($"Music {width}x{height} at {dpi}, {panel}%, {count} players: body {body.RenderSize}, page {page.RenderSize}, top {top}, detail {note.ActualHeight}.");
                if (note.Visibility == Visibility.Visible)
                {
                    int y = (int)Math.Floor(note.TranslatePoint(new Point(), host).Y * dpi);
                    var strip = new Int32Rect(0, y, image.PixelWidth, (int)(note.ActualHeight * dpi * scale));
                    var pixels = new int[strip.Width * strip.Height];
                    image.CopyPixels(strip, pixels, strip.Width * 4, 0);
                    if (pixels.All(p => p == 0)) throw new InvalidOperationException("The error was not drawn.");
                }
                checks++;
            }
            CheckLayout();
            if (note.Visibility != (message is null ? Visibility.Collapsed : Visibility.Visible) ||
                !Equals(note.ToolTip, trimmed ? message : null))
                throw new InvalidOperationException("Missing media error or full text of a trimmed message.");
            if (height != 140 || count != 1) continue;
            var rows = (StackPanel)page.Children[0];
            var tile = (Button)((StackPanel)rows.Children[0]).Children[0];
            // A target without a program fails without opening an actual player.
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.Invoke(() => tile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            long until = Environment.TickCount64 + 3000;
            while (!tile.IsEnabled && Environment.TickCount64 < until) dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            CheckLayout();
            if (!tile.IsEnabled || note.Text == message || note.Text.Length == 0 || note.ToolTip != null || page.Children.Count != 3)
                throw new InvalidOperationException("A launch failure should replace the session error.");
        }
        Console.WriteLine($"PASS: {checks} empty music page layouts and failed launches across DPI scales");
    }

    // The players added in the settings follow the detected ones: one that is there has its name and icon, one that is gone or
    // that was detected already has no tile of its own.
    private static async Task Added()
    {
        var known = await MusicLauncher.DetectAsync([]);
        string program = Environment.ProcessPath!;
        LyricPlayer here = new(Path.GetFileName(program), "Here", program);
        List<LyricPlayer> added = [here, new("gone.exe", "Gone", @"C:\no such folder\gone.exe"), new("No.Such.Package_0000000000000!App", "Not installed")];
        if (known.FirstOrDefault(player => player.Executable is not null) is { } detected) added.Add(new("same.player", "Same", detected.Executable!));
        var players = await MusicLauncher.DetectAsync(added);
        if (!players.Take(known.Count).SequenceEqual(known) || players.Skip(known.Count).ToList() is not [{ Name: "Here", Art.IsFrozen: true, AppUserModelId: null } tile]
            || tile.Executable != program)
            throw new InvalidOperationException("Added players: " + string.Join("; ", players.Skip(known.Count)));
        if (!(await MusicLauncher.DetectAsync(added)).SequenceEqual(players))
            throw new InvalidOperationException("Asking again without a change should give the same tiles.");
        if ((await MusicLauncher.DetectAsync([here with { Name = "" }]))[^1].Name != here.AppId || (await MusicLauncher.DetectAsync([])).Count != known.Count)
            throw new InvalidOperationException("The tiles should follow the settings.");
        Console.WriteLine("PASS: added players follow the detected ones, without those that are gone or detected already");
    }
}
