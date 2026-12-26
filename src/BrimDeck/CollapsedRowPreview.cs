using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// The collapsed island as the settings make it: the parts that are switched on, in their order and in the chosen look, drawn by the
// classes that draw them on the island, with sample readings. For the settings window, on whose background it stands.
internal static class CollapsedRowPreview
{
    // The parts that show while they have something to say: those switched on, less those that need a page or a kind of their own.
    public static IReadOnlyList<CompactPart> Parts(DeckSettings settings) => [.. settings.NotchOrder.Where(part => Features.ShowsCollapsed(settings, part)
        && (part != CompactPart.Agenda || settings.AgendaStripEvents || settings.AgendaStripTodos || settings.AgendaStripNote)
        && (part != CompactPart.Monitor || settings.CompactReadings.Count > 0) && (part != CompactPart.Rings || settings.ConfiguredApps.Count > 0))];

    // The surface holding child: a capsule, or a notch hanging from the top of the frame. scale: enlarges its corners with its height.
    public static FrameworkElement Surface(DeckSettings settings, FrameworkElement child, double height, double padding, double scale = 1)
    {
        bool capsule = settings.Style == CompactStyle.Capsule; var look = PanelTheme.Main;
        child.VerticalAlignment = VerticalAlignment.Center; child.HorizontalAlignment = HorizontalAlignment.Center;
        var island = new IslandBorder
        {
            Background = UI.Brush(look.Hex("surface")), MaterialOpacity = 1, Height = height, Child = child, Padding = new Thickness(padding, 0, padding, 0),
            ShoulderRadius = capsule ? 0 : 8 * scale, CornerRadius = capsule ? new CornerRadius(height / 2) : new CornerRadius(0, 0, 12 * scale, 12 * scale),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = capsule ? VerticalAlignment.Center : VerticalAlignment.Top
        };
        PanelTheme.Dress(island);
        return island;
    }

    // A row longer than the room the preview is given is made smaller to fit it.
    public static FrameworkElement Create(DeckSettings settings, double dpi, string empty)
    {
        const double scale = 1; var look = PanelTheme.Main; var parts = Parts(settings);
        var layout = CompactMusicLayout.Calculate(10000, scale, true, settings.ConfiguredApps.Count, true, 0, 0, true, settings.EqualizerBars, ring: QuotaRing.Diameter(settings.QuotaRingStyle));
        double gap = CompactMusicLayout.Gap(scale), row = layout.RowHeight;
        var line = new StackPanel { Orientation = Orientation.Horizontal, Height = row };
        void Add(FrameworkElement? part, double? width = null)
        {
            if (part is null) return;
            if (width is { } wide) part.Width = wide;
            part.VerticalAlignment = VerticalAlignment.Center; part.Margin = new Thickness(line.Children.Count == 0 ? 0 : gap, 0, 0, 0); line.Children.Add(part);
        }
        if (parts.Contains(CompactPart.Music) && settings.MusicCompactCover) Add(new Border { Width = layout.CoverSize, Height = layout.CoverSize, CornerRadius = new CornerRadius(look.Corner(layout.CoverRadius)), Background = SampleCover });
        foreach (var part in parts)
            switch (part)
            {
                case CompactPart.Rings: Add(Rings(settings, layout, dpi, look)); break;
                case CompactPart.Music when settings.MusicText != CompactMusicText.None:
                    Add(new CompactWords(settings.MusicText == CompactMusicText.Title ? Loc.T("晴天 · 周杰伦", "Clair de Lune · Debussy") : Loc.T("正在播放的歌词", "The lyric being sung"), layout.TextFont, look.Primary) { Height = row }); break;
                case CompactPart.Monitor:
                    // Enough to tell the part by, as with the quotas written out; the island scrolls through the rest.
                    var strip = new MonitorStrip([.. settings.CompactReadings.Where(reading => reading.Visible).Take(3)], MonitorThemeColors.Strip(settings, look), scale, false, new StripPresence(), dpi, coreDisplay: settings.CoreDisplay, free: settings.MonitorShowFree, matrixColumns: settings.CoreMatrixColumns, coreCount: 8);
                    strip.Update(Readings, false); Add(strip, strip.PreferredWidth); break;
                case CompactPart.Transfer: Add(CompactStacks.Tray(3, scale, dpi, look)); break;
                case CompactPart.Devices:
                    var inks = new DeviceInks(MonitorThemeColors.For(settings), settings.DeviceChoices, settings.DeviceWarningPercent, settings.DeviceLowPercent);
                    var devices = new DeviceStrip(new([StripDevice.Of(new DeviceBattery("mouse", "Mouse", DeviceKind.Mouse, default, 81), inks), StripDevice.Of(new DeviceBattery("headset", "Headset", DeviceKind.Headphones, default, 64), inks)], settings.DeviceFigures), scale);
                    Add(devices, devices.PreferredWidth); break;
                case CompactPart.Notices:
                    Add(CompactStacks.Row(CompactStacks.Stack([(CompactStacks.Bell(CompactStacks.Diameter(scale), scale, look), 0)], scale), CompactStacks.Words("3", scale, look.Primary), scale, dpi)); break;
                case CompactPart.Agenda: Add(Agenda(settings, scale, dpi, look)); break;
                case CompactPart.Weather:
                    var weather = CompactWeatherBadge.Build(Loc.T("杭州", "Seattle"), 21, 20, 2, true, settings.Weather, scale, look.Primary, look.Secondary, WeatherInks.For(look), dpi, look);
                    weather.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); weather.Height = weather.DesiredSize.Height; Add(weather, Math.Ceiling(weather.DesiredSize.Width)); break;
                case CompactPart.Equalizer:
                    var bars = new MusicEqualizer { Bars = settings.EqualizerBars, Width = layout.EqualizerSize, Height = layout.EqualizerHeight, BarWidth = layout.EqualizerBar, OnRowLine = true };
                    bars.Show([.. Enumerable.Range(0, CompactMusicLayout.MaximumBars).Select(bar => (bar % 4) switch { 0 => .55, 1 => .95, 2 => .7, _ => .35 })], true); Add(bars); break;
                case CompactPart.Clock:
                    Add(new ClockFace(settings.ClockStyle, settings.Clock24Hour, settings.ClockSeconds, ClockFace.Palette(settings, null, look), DeckTime.Clock, scale, look, ClockDate.Of(settings)) { Dpi = dpi }); break;
            }
        if (line.Children.Count == 0) line.Children.Add(new CompactWords(empty, layout.TextFont, look.Secondary) { Height = row });
        var surface = Surface(settings, line, 32, 16); surface.IsHitTestVisible = false;
        return new Viewbox { Child = surface, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = surface.VerticalAlignment };
    }

    private static FrameworkElement Rings(DeckSettings settings, CompactMusicLayout layout, double dpi, PanelLook look)
    {
        double[] used = [34, 58, 21, 73, 46]; bool nested = settings.QuotaRingStyle == QuotaRingStyle.Nested;
        double Share(double percent) => settings.QuotaRingRemaining ? 100 - percent : percent;
        var apps = settings.ConfiguredApps.Take(settings.ShowsQuotaDetails ? 2 : AppPresets.MaximumShownApps).Select((app, i) => (App: app, Shares: (IReadOnlyList<double?>)(nested ? [Share(used[i % 5]), Share(used[(i + 2) % 5])] : [Share(used[i % 5])]),
            Letter: CompactMusicLayout.RingLetterFor(settings.QuotaRingLetters, app.Name))).ToList();
        if (!settings.ShowsQuotaDetails)
            return new QuotaCarousel([.. apps.Select(one => (one.Shares, look.QuotaTheme(one.App), one.App.Name, one.Letter, false))], layout.RingSize, layout.RingThickness, layout.RingScale, layout.RingGap, apps.Count, 0, animate: false, rowHeight: layout.RowHeight);
        return new QuotaStrip([.. apps.Select(one => new QuotaStripItem(one.Shares, look.QuotaTheme(one.App), one.App.Name, one.Letter, false, settings.WritesQuotaName ? one.App.Name : "",
            [new(settings.QuotaRingLabels ? "5h" : "", settings.WritesQuotaFigure ? $"{one.Shares[0]:0}%" : "", settings.QuotaRingResets ? "2h 15m" : "")], !settings.ShowsQuotaRings))], layout, Math.Round(12 * layout.Scale), dpi, look);
    }

    private static FrameworkElement Agenda(DeckSettings settings, double scale, double dpi, PanelLook look)
    {
        var now = new DateTime(2026, 11, 22, 16, 10, 0);
        var event1 = new AgendaEvent { Id = "preview", Title = Loc.T("取快递", "Pick up the parcel"), Start = now.AddMinutes(20), End = now.AddMinutes(50) };
        var content = new AgendaStripContent(new AgendaStripEvent(event1, AgendaStripState.Soon, 0), new AgendaStripTodos(3, 0, Loc.T("交房租", "Pay the rent"), 0), Loc.T("周报发给老陈", "Report to Chen"));
        var shown = AgendaStrip.Shown(content, settings.AgendaStripMode, settings.AgendaStripEvents, settings.AgendaStripTodos, settings.AgendaStripNote);
        return AgendaStripView.Row(content, shown, now, settings.AgendaStripEventForm, settings.AgendaStripTodoForm, 0, 0, scale, dpi, look).Element;
    }

    // A cover of no song in particular: a sky at dusk.
    private static readonly Brush SampleCover = Dusk();
    private static LinearGradientBrush Dusk()
    {
        var sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (color, at) in new[] { ("#4B3F72", 0d), ("#C06C84", .45), ("#F2A07B", .68), ("#23395B", .7), ("#2F4B73", 1) }) sky.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(color), at));
        sky.Freeze(); return sky;
    }

    // Readings that say something for every kind of reading the row can show.
    private static readonly MonitorSnapshot Readings = Sample();
    private static MonitorSnapshot Sample()
    {
        double[] load = [.62, .35, .8, .2, .45, .3, .15, .55];
        var drive = new StorageDrive(0, "sample", [new StorageVolume(CompactSources.Default[0], "", 1_000_000_000_000, 380_000_000_000)])
        { SolidState = true, Temperature = new DiskTemperature("sample", 41), Activity = new DiskActivity(.23, 12_400_000, 3_100_000) };
        return new MonitorSnapshot(DateTimeOffset.Now, 2, new CpuSample([.. load.Select((share, i) => new CoreSample(i, 0, CoreTier.Performance, 1, share, 2000d, 4000))], 3000d) { Temperature = 58 },
            new MemorySample(100, 47, 10, 100), new NetworkSample(118_000, 1_810_000) { DownTotalBytes = 3.4e9, UpTotalBytes = 2.1e8 },
            new GpuSample(.32, 4_000_000_000UL) { Temperature = 52, DedicatedTotal = 8_000_000_000, Engines = [.. new[] { ("3D", .32), ("Compute", .1), ("Copy", .05), ("VideoDecode", .2), ("VideoEncode", 0d), ("VideoProcessing", 0d) }.Select(one => new GpuEngine(one.Item1, one.Item2))] },
            Reading<ProcessList>.Unavailable("sample"))
        {
            Storage = [drive], Power = new PowerSample(42.5, PowerOrigin.Measured, PowerSource.Battery, []), Battery = new BatterySample(.76, BatteryState.Charging, 1), Frames = new FrameSample(144, "sample")
        };
    }
}
