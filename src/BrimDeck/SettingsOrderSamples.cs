using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// What stands for each part of the collapsed island and each page of the panel where the settings show their order: one graphic each,
// drawn by the classes that draw it on the island. It never changes, whatever the user has set: it only says which one it is. All of
// them are about Size high, so that they read as one row.
internal static class OrderSamples
{
    // The music's cover, which always stands first; the parts and pages are their own keys.
    public static readonly object Cover = "cover";
    private const double Size = 20, Icon = 23; // an icon leaves a margin inside its own box
    private static readonly PanelLook Look = PanelLook.Of(PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!));
    public static readonly Brush Ground = UI.Brush("#000000"), Lifted = UI.Brush("#2A2A30");

    public static FrameworkElement Create(object key, double dpi)
    {
        var made = key switch
        {
            DeckPage page => PageIcons.Create(page, UI.Brush(Look.Primary), Icon),
            CompactPart part => Part(part, dpi),
            _ => new Border { Width = Size, Height = Size, CornerRadius = new CornerRadius(5), Background = Dusk }
        };
        made.HorizontalAlignment = HorizontalAlignment.Center; made.VerticalAlignment = VerticalAlignment.Center;
        return made;
    }

    private static FrameworkElement Part(CompactPart part, double dpi)
    {
        switch (part)
        {
            case CompactPart.Rings:
                var layout = CompactMusicLayout.Calculate(10000, 1.4, true, 2, true, 0, 0, true, 3, ring: QuotaRing.Diameter(QuotaRingStyle.Single));
                return new QuotaCarousel([.. new[] { (ProviderId.Claude, 66d), (ProviderId.Codex, 42) }.Select(one => ((IReadOnlyList<double?>)[one.Item2], Look.QuotaTheme(new AppEntry { QuotaSource = one.Item1 }), "", "", false))],
                    layout.RingSize, layout.RingThickness, layout.RingScale, 5, 2, 0, animate: false, rowHeight: layout.RowHeight);
            case CompactPart.Music: return Words(Loc.T("晴天", "Clair"));
            case CompactPart.Clock: return Words("14:32");
            case CompactPart.Monitor:
                double[] load = [.62, .35, .8, .3, .5];
                var columns = new MonitorStrip([new CompactReading { Item = CompactMonitorItems.Columns }], MonitorThemeColors.Strip(Fixed, Look), 1.4, false, new StripPresence(), dpi, coreCount: load.Length);
                columns.Update(new MonitorSnapshot(DateTimeOffset.Now, 2, new CpuSample([.. load.Select((share, i) => new CoreSample(i, 0, CoreTier.Performance, 1, share, 2000d, 4000))], 3000d), Reading<MemorySample>.Unavailable("sample"), Reading<NetworkSample>.Unavailable("sample"),
                    Reading<GpuSample>.Unavailable("sample"), Reading<ProcessList>.Unavailable("sample")), false);
                columns.Width = columns.PreferredWidth; return columns;
            case CompactPart.Transfer: return PageIcons.CreateTray(UI.Brush(Look.Primary), Icon);
            case CompactPart.Devices:
                var inks = new DeviceInks(MonitorThemeColors.For(Fixed), Fixed.DeviceChoices, Fixed.DeviceWarningPercent, Fixed.DeviceLowPercent);
                var device = new DeviceStrip(new([StripDevice.Of(new DeviceBattery("mouse", "Mouse", DeviceKind.Mouse, default, 81), inks)], false), 1.3);
                device.Width = device.PreferredWidth; return device;
            case CompactPart.Notices: return CompactStacks.Bell(Size + 3, 1.2, Look);
            case CompactPart.Agenda: return PageIcons.Create(DeckPage.Agenda, UI.Brush(Look.Primary), Icon);
            case CompactPart.Weather: return new WeatherIcon(WeatherIcons.For(2, true), WeatherInks.For(Look), Size + 2);
            default:
                var bars = CompactMusicLayout.Calculate(10000, 1.4, true, 0, false, 0, 0, true, 3);
                var equalizer = new MusicEqualizer { Bars = 3, Width = bars.EqualizerSize, Height = bars.EqualizerHeight, BarWidth = bars.EqualizerBar, OnRowLine = true, Color = UI.Brush(Look.Primary) };
                equalizer.Show([.. Enumerable.Range(0, CompactMusicLayout.MaximumBars).Select(bar => (bar % 4) switch { 0 => .55, 1 => .95, 2 => .7, _ => .35 })], true); return equalizer;
        }
        static BrowserLabel Words(string text) => new() { Text = text, FontFamily = Fonts.PlainOf(UiFontRole.Panel), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(Look.Primary) };
    }
    private static readonly DeckSettings Fixed = new();

    // A cover of no song in particular: a sky at dusk.
    private static readonly Brush Dusk = Sky();
    private static LinearGradientBrush Sky()
    {
        var sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (color, at) in new[] { ("#4B3F72", 0d), ("#C06C84", .45), ("#F2A07B", .68), ("#23395B", .7), ("#2F4B73", 1) }) sky.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(color), at));
        sky.Freeze(); return sky;
    }
}

// A sample above its name, dragged as one. The samples of a list of these stand on one dark strip behind them.
internal sealed class OrderColumn : SortItem
{
    // The strip's height, and the width a column has where there is room; below Narrow a name of four characters takes two lines.
    public const double Strip = 44, Widest = 62;
    private const double Narrow = 58;
    private readonly Border _tile, _under;
    private readonly BrowserLabel _words;
    private readonly string _name;
    private readonly object _key;
    private readonly Brush _hover;

    public OrderColumn(object key, string name, string ink, Brush hover, bool moves)
    {
        _key = key; _name = name; _hover = hover; Background = Brushes.Transparent; CornerRadius = new CornerRadius(8); Width = Widest;
        _tile = new Border { Height = Strip - 8, Margin = new Thickness(4), CornerRadius = new CornerRadius(7), Child = OrderSamples.Create(key, VisualTreeHelper.GetDpi(this).DpiScaleX) };
        _words = new BrowserLabel { FontSize = 12, LineHeight = 16, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap }; _words.SetResourceReference(TextBlock.ForegroundProperty, ink);
        _under = new Border { Child = _words, Margin = new Thickness(1, 1, 1, 0), Padding = new Thickness(0, 5, 0, 5), CornerRadius = new CornerRadius(7) };
        var both = new StackPanel(); both.Children.Add(_tile); both.Children.Add(_under); Child = both; Fit(Widest);
        if (moves) { MouseEnter += (_, _) => Mark(); MouseLeave += (_, _) => Mark(); }
    }
    public bool Up { get; set { field = value; Mark(); } }
    private void Mark() { bool on = Up || IsMouseOver; _tile.Background = on ? OrderSamples.Lifted : null; _under.Background = on ? _hover : null; }

    public void Fit(double width)
    {
        Width = width; bool narrow = width < Narrow, wide = _name.Length > 0 && _name[0] > 0x2E80;
        _words.FontSize = narrow && !wide ? 11 : 12; _words.Text = narrow && wide && _name.Length == 4 ? _name[..2] + "\n" + _name[2..] : _name;
    }
    protected override void OnDpiChanged(DpiScale before, DpiScale now) { base.OnDpiChanged(before, now); _tile.Child = OrderSamples.Create(_key, now.DpiScaleX); }
}
