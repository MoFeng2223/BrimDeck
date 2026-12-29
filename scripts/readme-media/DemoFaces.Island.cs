using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The pictures of the demonstrations in SettingsDemos.Island.cs (DemoFacesScene).
internal sealed partial class Renderer
{
    private async Task DemoFacesIsland()
    {
        // Music joins the row with its title, which widens it far more than the cover and the bars alone; then the music has gone and the row keeps that width as its own.
        foreach (var style in new[] { CompactStyle.Notch, CompactStyle.Capsule })
        {
            string name = "i-" + style.ToString().ToLowerInvariant(); _settings.Style = style; _settings.MusicText = CompactMusicText.Title; DemoSong(); Refresh(); await Settle(); double width = DemoWidth; await DemoFilm(name + "-music", 4, 32, 20, DemoBars);
            DemoMusic(null); _settings.SetCompactAutoWidth(style, false); _settings.SetCompactWidth(style, width); Refresh(); await DemoFace(name + "-loose", 4);
            await DemoFresh();
        }

        // Everything the row can show but the readings: wider than every page.
        DemoSong(); _settings.MusicText = CompactMusicText.Title;
        _settings.NotchDevices = _settings.NotchTransfer = _settings.NotchAgenda = true; Refresh(); await DemoFilm("i-wide", 3, 32, 20, DemoBars);
        await DemoFresh();

        // The row with its title, and where the frames lie that mark what the panel would open on.
        DemoSong(); _settings.MusicText = CompactMusicText.Title; Refresh(); await DemoFilm("i-parts", 4, 32, 20, DemoBars);
        var film = System.Text.Json.JsonSerializer.SerializeToNode(_faces["i-parts"])!; film["parts"] = System.Text.Json.JsonSerializer.SerializeToNode(DemoParts()); _faces["i-parts"] = film;
        await DemoFresh();

        DemoSong(); await DemoPage(DeckPage.Music); DemoVolume(); await DemoFilm("i-music", 2, 32, 20, DemoBars);
        await DemoFresh();
        // With the README's invented reading, handed over as in Monitor().
        (_settings.MonitorWidth, _settings.MonitorHeight) = MonitorSizes.Default; var reading = MonitorSample() with { Processes = DemoProcesses() };
        await DemoPage(DeckPage.Monitor); Program.Call(_deck, "MonitorUpdated", [typeof(MonitorSnapshot)], reading); await DemoFace("i-monitor", 2);
        await DemoFresh();
        await DemoPage(DeckPage.Weather); await DemoWeather(); await DemoFace("i-weather", 2);
        await DemoFresh();
        // The notch at a height of 40 for the whole desktop: along the top, and on a side edge, where its content stands in a column, the same on both sides.
        _settings.NotchHeight = 40; Refresh(); await DemoFace("i-notch-high", 4); _settings.NotchEdge = ScreenEdge.Left; Refresh(); await DemoFace("i-side-high", 4);
        await DemoFresh();
        await DemoSizes();
    }

    // The busiest applications, all of them Windows' own.
    private static ProcessList DemoProcesses()
    {
        var prepare = Type.GetType("BrimDeck.ProcessIcons, BrimDeck")!.GetMethod("Prepare", Program.Any)!; string system = Environment.SystemDirectory;
        ProcessSample App(int pid, string name, string path, double percent, ulong megabytes) { prepare.Invoke(null, [path]); return new(pid, name, percent, megabytes << 20, name.ToLowerInvariant(), path); }
        List<ProcessSample> apps =
        [
            App(7740, Loc.T("Windows 资源管理器", "Windows Explorer"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), 182, 330), App(1876, Loc.T("桌面窗口管理器", "Desktop Window Manager"), Path.Combine(system, "dwm.exe"), 126, 210),
            App(4120, Loc.T("任务管理器", "Task Manager"), Path.Combine(system, "Taskmgr.exe"), 74, 96), App(6388, Loc.T("控制面板", "Control Panel"), Path.Combine(system, "control.exe"), 41, 148), App(9012, Loc.T("记事本", "Notepad"), Path.Combine(system, "notepad.exe"), 18, 62),
            App(3304, "Windows PowerShell", Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe"), 12, 160)
        ];
        return new(ProcessSample.Folded(apps, ProcessSort.Cpu), ProcessSample.Folded(apps, ProcessSort.Memory), ProcessSample.Folded(apps, ProcessSort.Gpu));
    }

    // Each part of the row in order: the page it opens (none for the clock), from where to where it answers for the pointer, and its frame.
    private List<object> DemoParts()
    {
        var layer = (FrameworkElement)_deck.FindName("ContentLayer")!; var content = (FrameworkElement)_deck.FindName("IslandContent")!; var surface = (Rect)Program.Call(_deck, "SurfaceOnStage", [])!;
        var moved = layer.TransformToAncestor(content).Transform(new Point()); var parts = new List<(double From, double To, string? Page, Rect? Frame)>(); var seen = new HashSet<string>();
        for (double along = surface.Left; along < surface.Right; along++)
        {
            object found = Program.Call(_deck, "HoverPartAt", [typeof(double)], along)!; object groups = found.GetType().GetField("Item1")!.GetValue(found)!, part = found.GetType().GetField("Item2")!.GetValue(found)!; string? page = Member(part, "Page")?.ToString();
            if (!seen.Add(page ?? "")) continue;
            var frames = new List<Rect>();
            if (page is not null) { Program.Call(_deck, "ShowHoverFrame", [groups.GetType()], groups); frames.AddRange((List<Rect>)Program.Field(_deck, "_hoverFrameAt")!); Program.Call(_deck, "HideHoverFrame", []); }
            int i = 0;
            foreach (var group in (List<List<FrameworkElement>>)groups)
            {
                var box = Rect.Empty; foreach (var element in group) box.Union(element.TransformToAncestor(layer).TransformBounds(new Rect(element.RenderSize)));
                parts.Add((box.Left, box.Right, page, page is null ? null : Rect.Offset(frames[i++], -moved.X, -moved.Y)));
            }
        }
        return [.. parts.OrderBy(part => part.From).Select(part => (object)new { page = part.Page, from = Math.Round(part.From, 2), to = Math.Round(part.To, 2), x = part.Frame?.X ?? 0, y = part.Frame?.Y ?? 0, w = part.Frame?.Width ?? 0, h = part.Frame?.Height ?? 0 })];
    }

    private double DemoWidth => ((FrameworkElement)_deck.FindName("ContentLayer")!).ActualWidth;

    // The song from the same moment whenever its picture is taken.
    private void DemoSong() => DemoMusic(_track with { PositionAt = DateTimeOffset.UtcNow });
    // The speaker of a player that plays, at a volume of 60 percent; the invented one has none to read.
    private void DemoVolume() { Program.SetField(_deck, "_volumeLevel", (float?).6f); Program.Call(_deck, "PaintVolumeIcon", [typeof(float), typeof(bool)], .6f, true); ((UIElement)Program.Field(_deck, "_musicVolume")!).IsEnabled = true; }

    // The equalizers at a moment of a signal that starts over after 1.6 seconds, 75 ms later from bar to bar as the real ones are.
    private Task DemoBars(double time)
    {
        static double Signal(double t) { double turn = t / 1.6 * 2 * Math.PI; return Math.Clamp(.5 + .2 * Math.Sin(turn * 2) + .17 * Math.Sin(turn * 3 + 1.3) + .13 * Math.Sin(turn * 5 + .4), .08, 1); }
        foreach (var name in new[] { "_musicEqualizer", "_compactEqualizer" })
        {
            if (Program.Field(_deck, name) is not { } equalizer) continue;
            var levels = (double[])Program.Field(equalizer, "_levels")!; for (int i = 0; i < levels.Length; i++) levels[i] = Signal(time - i * .075);
            Program.SetProperty(equalizer, "Playing", true); Program.Call(equalizer, "Redraw", [typeof(bool)], true);
        }
        return Task.CompletedTask;
    }

    // The usage page at every ten DIPs of being dragged wider and then taller (SettingsDemos.Island's DemoSized), each in the top middle of
    // a cell as large as the last, on the panel's own black, in as many colors as one byte holds: a third of the size, and no
    // difference to be seen.
    private async Task DemoSizes()
    {
        const double scale = 2; const int columns = 3;
        (double W, double H)[] sizes = [.. Enumerable.Range(0, 13).Select(i => (520d + i * 10, 200d)), .. Enumerable.Range(1, 6).Select(i => (640d, 200d + i * 10))];
        var (most, deep) = sizes[^1]; int w = (int)(most * scale), h = (int)(deep * scale), rows = (sizes.Length + columns - 1) / columns;
        var drawn = new DrawingVisual();
        using (var drawing = drawn.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, most * columns, deep * rows));
            for (int i = 0; i < sizes.Length; i++)
            {
                (_settings.Width, _settings.Height) = sizes[i]; await DemoPage(DeckPage.Usage); SetSyncRing(.4); await Settle(); await DemoReady(scale);
                var picture = DemoTake(scale, out var size); if (size != new Size(sizes[i].W, sizes[i].H)) throw new InvalidOperationException($"The panel is {size}, not {sizes[i]}.");
                drawing.DrawImage(picture, new Rect(i % columns * most + (most - size.Width) / 2, i / columns * deep, size.Width, size.Height));
            }
        }
        var sheet = new RenderTargetBitmap(w * columns, h * rows, 96 * scale, 96 * scale, PixelFormats.Pbgra32); sheet.Render(drawn);
        var pixels = new int[w * columns * h * rows]; sheet.CopyPixels(pixels, w * columns * 4, 0);
        var palette = new BitmapPalette(sheet, 256); var near = new Dictionary<int, byte>(); var bytes = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            if (!near.TryGetValue(pixels[i], out byte index))
            {
                int r = pixels[i] >> 16 & 255, g = pixels[i] >> 8 & 255, b = pixels[i] & 255, least = int.MaxValue;
                for (int c = 0; c < palette.Colors.Count; c++) { var color = palette.Colors[c]; int far = (color.R - r) * (color.R - r) + (color.G - g) * (color.G - g) + (color.B - b) * (color.B - b); if (far < least) (least, index) = (far, (byte)c); }
                near[pixels[i]] = index;
            }
            bytes[i] = index;
        }
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w * columns, h * rows, 96 * scale, 96 * scale, PixelFormats.Indexed8, palette, bytes, w * columns)));
        using (var stream = File.Create(Path.Combine(output, "i-sizes.png"))) encoder.Save(stream);
        _faces["i-sizes"] = new { w = most, h = deep, films = new[] { new { x = 0, y = 0, w = most, h = deep, frames = sizes.Length, columns, rate = 0 } } };
        Console.WriteLine($"i-sizes: {sizes.Length} of {w} x {h} pixels");
    }

    // The weather page with invented weather that agrees with the collapsed row and the desktop's clock: cloudy, 21 °C, four minutes past
    // three on 24 November. Nothing is fetched (DemoOffline), and the view takes nothing but this.
    private async Task DemoWeather()
    {
        var view = Program.Field(_deck, "_weatherView")!; var now = new DateTimeOffset(2026, 11, 24, 15, 4, 0, TimeSpan.FromHours(8));
        Program.SetProperty(view, "Frozen", true); Program.SetProperty(view, "Clock", (Func<DateTimeOffset>)(() => now));
        Program.SetField(view, "_hourShift", int.MinValue); Program.SetField(view, "_warning", null);
        // The sample of the weather scene, a day earlier and eight degrees warmer.
        var sample = SampleWeather(); double warmer = 21 - sample.Current!.Temperature!.Value;
        static string Before(string time, string form) => DateTime.Parse(time, CultureInfo.InvariantCulture).AddDays(-1).ToString(form, CultureInfo.InvariantCulture);
        sample.Name = Loc.T("西湖区 · 杭州市 · 浙江省 · 中国", "Mission · San Francisco · California · United States"); sample.Today = "2026-11-24"; if (_english) sample.Sources["Current"] = sample.Sources["Daily"] = "Open-Meteo"; sample.FetchedAt = now.AddMinutes(-4);
        sample.Current.Temperature = 21; sample.Current.FeelsLike = 21; sample.Current.ObservedAt = now.AddMinutes(-10);
        foreach (var hour in sample.Hours.Concat(sample.Earlier ?? [])) { hour.Time = Before(hour.Time, "yyyy-MM-ddTHH:mm"); hour.Temperature += warmer; }
        foreach (var day in sample.Days)
        {
            day.Date = Before(day.Date, "yyyy-MM-dd"); day.HighC += warmer; day.LowC += warmer;
            if (day.Sunrise is { } rise) day.Sunrise = Before(rise, "yyyy-MM-ddTHH:mm"); if (day.Sunset is { } set) day.Sunset = Before(set, "yyyy-MM-ddTHH:mm");
        }
        Program.Call(view, "Present", [typeof(WeatherSnapshot), typeof(bool), typeof(bool), typeof(string)], sample, false, false, null); await Settle();
    }
}
