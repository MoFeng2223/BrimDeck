using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.Windows.Shapes.Path;
using BrimDeck.Core;

namespace BrimDeck;

// What the island and the panel show in a demonstration, in the current panel theme and with made-up content: a collapsed row put
// together from parts, and the pages of the panel. icon: a page's icon, as in the settings' list.
internal sealed class DemoFaces(DeckSettings settings, Func<SettingsPage, string> icon)
{
    // Makes one part of a row at so many times the usual size.
    public delegate FrameworkElement Part(double scale);

    public static string Song => Loc.T("晚风邮局", "Evening Post");
    public static string Band => Loc.T("纸灯乐队", "Paper Lanterns");
    public static string NextSong => Loc.T("海边书店", "Seaside Books");
    public static string Said => Loc.T("周末回家吃饭吗？", "Dinner at home this weekend?");
    private static string Mother => Loc.T("妈妈", "Mom");
    private static string City => Loc.T("杭州", "Hangzhou");
    private static string FiveHours => Loc.T("5 小时", "5 hours");
    private static string Weekly => Loc.T("每周", "Weekly");

    private const double Words = 12.5, Gap = 9;
    private static string Ink => PanelTheme.Hex("textPrimary");
    private static string Quiet => PanelTheme.Hex("textSecondary");

    // ---- The collapsed row ----
    public DemoFace Row(string key, params Part[] parts) => Row(key, 1, false, parts);
    // spread: the parts keep to the row's two ends and the space between them.
    public DemoFace Row(string key, double scale, bool spread, params Part[] parts) => new(key, () =>
    {
        var row = new Grid { Margin = new Thickness(14 * scale, 0, 14 * scale, 0) }; var made = parts.Select(part => part(scale)).ToList();
        if (spread) for (int i = 0; i < made.Count; i++)
        {
            var side = i == 0 ? HorizontalAlignment.Left : i == made.Count - 1 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            if (side == HorizontalAlignment.Center) row.Children.Add(new Grid { HorizontalAlignment = side, Children = { made[i], new DemoPartFrame(scale) } });
            else { made[i].HorizontalAlignment = side; row.Children.Add(made[i]); }
        }
        else
        {
            // Words among the parts take what the others leave.
            var line = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center }; int words = made.FindIndex(part => part is DemoWords);
            for (int i = 0; i < made.Count; i++) if (i > 0) made[i].Margin = new Thickness(Gap * scale, 0, 0, 0);
            var order = words < 0 ? made : [.. made.Take(words), .. made.Skip(words + 1).Reverse(), made[words]];
            foreach (var part in order) { DockPanel.SetDock(part, words >= 0 && made.IndexOf(part) > words ? Dock.Right : Dock.Left); line.Children.Add(part); }
            row.Children.Add(line);
        }
        foreach (var part in made) part.VerticalAlignment = VerticalAlignment.Center;
        return new Grid { Children = { row } };
    });

    // Down a side edge.
    public DemoFace Column() => new("column", () =>
    {
        var column = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var part in new[] { Quota(ProviderId.Claude, 34, 58)(.94), Quota(ProviderId.Codex, 22, 41)(.94), Text("15", Ink, FontWeights.SemiBold)(1), Text("04", Ink, FontWeights.SemiBold)(1) })
        {
            part.HorizontalAlignment = HorizontalAlignment.Center;
            part.Margin = new Thickness(0, column.Children.Count is 0 or 3 ? 0 : 8, 0, 0); column.Children.Add(part);
        }
        return new Grid { Children = { column } };
    });

    public DemoFace Usual => Row("usual", Quota(ProviderId.Claude, 34, 58), Quota(ProviderId.Codex, 22, 41), Clock);

    public Part Quota(ProviderId app, double five, double week) => scale => settings.QuotaRingStyle == QuotaRingStyle.Nested ? Rings(app, scale, five, week) : Rings(app, scale, Math.Max(five, week));
    public static FrameworkElement Rings(ProviderId app, double scale, params double[] shares)
    {
        double size = 17 * scale, stroke = (shares.Length > 2 ? 1.4 : 1.75) * scale, gap = (shares.Length > 2 ? .9 : 1.75) * scale;
        string color = PanelTheme.DefaultAppColor(app);
        return new CompactMark(shares.Length == 1 ? UI.Ring(shares[0], color, size, stroke) : UI.NestedRings([.. shares.Select(share => (double?)share)], color, size, stroke, gap));
    }
    public static FrameworkElement Clock(double scale) => new CompactWords("15:04", Words * scale, PanelTheme.Hex("clock"), FontWeights.SemiBold);
    public static Part Text(string words, string? color = null, FontWeight? weight = null) => scale => new CompactWords(words, Words * scale, color ?? Ink, weight);
    // Words that scroll where they do not fit.
    public static Part Scrolling(string words) => scale => new DemoWords(words, Words * scale, Ink);
    public static FrameworkElement Cover(double scale) => Artwork(18 * scale, 4 * scale);
    public static FrameworkElement Weather(double scale)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new WeatherIcon(WeatherIconKind.PartlyCloudyDay, WeatherInks.For(PanelTheme.Main), 17 * scale) { VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new CompactWords("21°", Words * scale, Ink) { Margin = new Thickness(5 * scale, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return row;
    }
    public static FrameworkElement WeChat(double scale) => Icon("wechat", 17 * scale);
    public static Part Button(string words) => scale => new SmoothBorder
    {
        Background = UI.Brush(PanelTheme.Hex("fillSelected")), CornerRadius = new CornerRadius(5 * scale), Padding = new Thickness(8 * scale, 0, 8 * scale, 0), Height = 20 * scale,
        Child = new CompactWords(words, 11.5 * scale, Ink, FontWeights.SemiBold) { VerticalAlignment = VerticalAlignment.Center }
    };
    // The bars beside the music, moving as the choice moves them.
    public static Part Bars(EqualizerMode mode, int count) => scale => new DemoBars(mode, count, scale);

    public DemoFace Message(string key, bool opens = false) => opens
        ? Row(key, WeChat, Scrolling(Loc.T($"{Mother}：{Said}", $"{Mother}: {Said}")), Button(Loc.T("打开", "Open")))
        : Row(key, WeChat, Scrolling(Loc.T($"{Mother}：{Said}六点开饭", $"{Mother}: {Said} We eat at six")));
    public DemoFace Call => Row("call", WeChat, Scrolling(Loc.T($"{Mother} 邀请你语音通话", $"{Mother} is calling you")));

    // The applications' icons, decoded away from the window the first time a demonstration opens; one that shows before then
    // takes its icon when it is ready.
    private static Task<Dictionary<string, BitmapSource>>? _icons;
    public static Task<Dictionary<string, BitmapSource>> Icons => _icons ??= Task.Run(() =>
    {
        var icons = new Dictionary<string, BitmapSource>();
        foreach (var name in new[] { "wechat", "feishu" })
            if (AppBrandIcons.Read(name) is { } png) { var icon = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); icon.Freeze(); icons[name] = icon; }
        return icons;
    });
    private static FrameworkElement Icon(string name, double size)
    {
        var picture = new Image { Width = size, Height = size }; RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        Fill();
        return picture;
        async void Fill() { if ((await Icons).TryGetValue(name, out var icon)) picture.Source = icon; }
    }

    // A sunset over the sea, the made-up song's cover.
    private static Border Artwork(double size, double radius) => new() { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = Sunset };
    private static readonly DrawingBrush Sunset = MakeSunset();
    private static DrawingBrush MakeSunset()
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x4B, 0x3F, 0x7A), Color.FromRgb(0xF2, 0xA0, 0x6B), 90), null, new Rect(0, 0, 100, 66));
            context.DrawEllipse(UI.Brush("#FFD9A0"), null, new Point(60, 56), 15, 15);
            context.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x5B, 0x5C, 0x93), Color.FromRgb(0x27, 0x2B, 0x52), 90), null, new Rect(0, 64, 100, 36));
            for (int i = 0; i < 3; i++) context.DrawRectangle(UI.Brush("#88FFD9A0"), null, new Rect(48 + i * 3, 70 + i * 8, 24 - i * 6, 2.5));
        }
        var brush = new DrawingBrush(drawing) { Viewbox = new Rect(0, 0, 100, 100), ViewboxUnits = BrushMappingMode.Absolute }; brush.Freeze();
        return brush;
    }

    // ---- The panel's pages ----
    private static BrowserLabel Label(string text, double size, string? color = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, FontFamily = UI.PanelFont, Foreground = UI.Brush(color ?? Ink), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    // A page under the panel's header: the page switch with this page lit, the clock and the settings button.
    private DemoFace Page(string key, SettingsPage page, Func<FrameworkElement> body, int switches = 6) => new(key, () =>
    {
        var pages = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var each in new[] { SettingsPage.Usage, SettingsPage.Music, SettingsPage.Monitor, SettingsPage.Shelf, SettingsPage.Weather, SettingsPage.Notices }.Take(switches))
        {
            bool lit = each == page;
            var mark = new Path { Data = Geometry.Parse(icon(each)), Stroke = UI.Brush(lit ? Ink : Quiet), StrokeThickness = 1.15, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            var canvas = new Canvas { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, LayoutTransform = new ScaleTransform(.86, .86) }; canvas.Children.Add(mark);
            pages.Children.Add(new SmoothBorder { Width = 26, Height = 22, CornerRadius = new CornerRadius(6), Background = lit ? UI.Brush(PanelTheme.Hex("fillSelected")) : null, Child = canvas });
        }
        var head = new Grid { Height = 24, Margin = new Thickness(0, 8, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        var time = Label("15:04", 12.5, PanelTheme.Hex("clock"), true); time.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(pages); head.Children.Add(time);
        head.Children.Add(new BrowserLabel { Text = "\uE713", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Foreground = UI.Brush(Quiet), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
        var content = body(); content.Margin = new Thickness(0, 40, 0, 12);
        var whole = new Grid { Margin = new Thickness(18, 0, 18, 0) }; whole.Children.Add(head); whole.Children.Add(content);
        return new Grid { Children = { whole } };
    });

    // Two applications make a narrow panel, whose switch has fewer pages.
    public DemoFace Usage(int apps = 3) => Page("usage" + apps, SettingsPage.Usage, () =>
    {
        var grid = new Grid();
        (string Name, ProviderId Id, double Five, double Week)[] all = [("Claude", ProviderId.Claude, 34, 58), ("Codex", ProviderId.Codex, 22, 41), ("Cursor", ProviderId.Cursor, 47, 16)];
        for (int i = 0; i < apps; i++)
        {
            var (name, id, five, week) = all[i]; string color = PanelTheme.DefaultAppColor(id);
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var column = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 10, 0, i == apps - 1 ? 0 : 10, 0), VerticalAlignment = VerticalAlignment.Center };
            column.Children.Add(Label(name, 13, null, true));
            foreach (var (title, share) in new[] { (FiveHours, five), (Weekly, week) })
            {
                double shown = settings.QuotaRingRemaining ? 100 - share : share;
                var line = new DockPanel { Margin = new Thickness(0, 7, 0, 4) }; var number = Label($"{shown:0}%", 11.5); DockPanel.SetDock(number, Dock.Right);
                line.Children.Add(number); line.Children.Add(Label(title, 11.5, Quiet)); column.Children.Add(line);
                column.Children.Add(new QuotaBar("demo" + name + title, shown / 100, color, animate: false) { Height = 4 });
            }
            Grid.SetColumn(column, i); grid.Children.Add(column);
        }
        return grid;
    }, apps < 3 ? 4 : 6);

    public DemoFace Music => Page("music", SettingsPage.Music, () =>
    {
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var cover = Artwork(84, 8); DockPanel.SetDock(cover, Dock.Left); row.Children.Add(cover);
        var side = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        side.Children.Add(Label(Song, 15, null, true)); var band = Label(Band, 12, Quiet); band.Margin = new Thickness(0, 3, 0, 9); side.Children.Add(band);
        var track = new Grid { Height = 4 }; track.Children.Add(new Border { Background = UI.Brush(PanelTheme.Hex("track")), CornerRadius = new CornerRadius(2) });
        track.Children.Add(new Border { Background = UI.Brush(Ink), CornerRadius = new CornerRadius(2), Width = 120, HorizontalAlignment = HorizontalAlignment.Left }); side.Children.Add(track);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 9, 0, 0) };
        foreach (var name in new[] { "previous", "pause", "next" }) { var mark = MusicVisuals.Icon(name, name == "pause" ? 18 : 15); mark.Margin = new Thickness(13, 0, 13, 0); mark.VerticalAlignment = VerticalAlignment.Center; controls.Children.Add(mark); }
        side.Children.Add(controls); row.Children.Add(side);
        return row;
    });

    // timed: the line is sung word by word, else it lights as a whole.
    public DemoFace Lyrics(bool timed) => Page(timed ? "lyrics-timed" : "lyrics", SettingsPage.Music, () =>
    {
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var cover = Artwork(104, 8); DockPanel.SetDock(cover, Dock.Left); row.Children.Add(cover);
        var side = new StackPanel { Margin = new Thickness(22, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        side.Children.Add(Label(Loc.T("路灯把信封照成了黄昏", "The street lamp turned the envelope to dusk"), 13, Quiet));
        side.Children.Add(new DemoSungLine(Loc.T("海浪替我盖上蓝色的邮戳", "And the waves stamped it blue for me"), 17, timed) { Margin = new Thickness(0, 13, 0, 13) });
        side.Children.Add(Label(Loc.T("寄往没有地址的明天", "Sent to a tomorrow without an address"), 13, Quiet)); row.Children.Add(side);
        return row;
    });

    public DemoFace Forecast => Page("weather", SettingsPage.Weather, () =>
    {
        var inks = WeatherInks.For(PanelTheme.Main);
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var now = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(now, Dock.Left);
        now.Children.Add(new WeatherIcon(WeatherIconKind.PartlyCloudyDay, inks, 50)); var degrees = Label("21°", 32); degrees.Margin = new Thickness(10, 0, 14, 0); now.Children.Add(degrees);
        var where = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        where.Children.Add(Label(City, 13.5, null, true)); var range = Label("24° / 17°", 11.5, Quiet); range.Margin = new Thickness(0, 4, 0, 0); where.Children.Add(range); now.Children.Add(where); row.Children.Add(now);
        var hours = new Grid { Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        (string Hour, WeatherIconKind Kind, string Degrees)[] next = [("16", WeatherIconKind.PartlyCloudyDay, "21°"), ("17", WeatherIconKind.Cloudy, "20°"), ("18", WeatherIconKind.RainLight, "19°"), ("19", WeatherIconKind.Rain, "18°")];
        for (int i = 0; i < next.Length; i++)
        {
            hours.ColumnDefinitions.Add(new ColumnDefinition()); var hour = new StackPanel();
            foreach (var part in new FrameworkElement[] { Label(next[i].Hour, 11, Quiet), new WeatherIcon(next[i].Kind, inks, 20) { Margin = new Thickness(0, 5, 0, 5) }, Label(next[i].Degrees, 11.5) }) { part.HorizontalAlignment = HorizontalAlignment.Center; hour.Children.Add(part); }
            Grid.SetColumn(hour, i); hours.Children.Add(hour);
        }
        row.Children.Add(hours);
        return row;
    });

    public DemoFace Notices => Page("notices", SettingsPage.Notices, () =>
    {
        var list = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (name, title, text, time) in new[] { ("wechat", Mother, Loc.T(Said + "六点开饭", Said + " We eat at six"), Loc.T("刚刚", "Now")), ("feishu", Loc.T("设计组", "Design team"), Loc.T("新图标已经放进共享文件夹", "The new icons are in the shared folder"), "14:40") })
        {
            var row = new DockPanel { Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 11, 0, 0) };
            var mark = Icon(name, 30); DockPanel.SetDock(mark, Dock.Left); row.Children.Add(mark);
            var when = Label(time, 11, Quiet); when.VerticalAlignment = VerticalAlignment.Top; when.Margin = new Thickness(10, 1, 0, 0); DockPanel.SetDock(when, Dock.Right); row.Children.Add(when);
            var words = new StackPanel { Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Label(title, 12.5, null, true)); var said = Label(text, 12, Quiet); said.Margin = new Thickness(0, 2, 0, 0); words.Children.Add(said); row.Children.Add(words);
            list.Children.Add(row);
        }
        return list;
    });

    // The first file's middle lies at FileAt from the panel's top left corner.
    public static readonly Point FileAt = new(18 + 40, 40 + 34);
    public DemoFace Shelf(int files) => Page("shelf" + files, SettingsPage.Shelf, () =>
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        string[] names = [Loc.T("合影.jpg", "Photo.jpg"), Loc.T("报价单.pdf", "Quote.pdf"), Loc.T("会议纪要.docx", "Minutes.docx")];
        foreach (var name in names.Skip(names.Length - files))
        {
            var tile = new StackPanel { Width = 80, Margin = new Thickness(0, 14, 0, 0) };
            var page = new DrawingGroup(); using (var context = page.Open()) DemoWindowView.File(context, new Point(0, 0));
            tile.Children.Add(new Image { Source = new DrawingImage(page), Width = 32, Height = 39 }); var label = Label(name, 11, Quiet); label.HorizontalAlignment = HorizontalAlignment.Center; label.Margin = new Thickness(0, 6, 0, 0); tile.Children.Add(label);
            row.Children.Add(tile);
        }
        return row;
    }, 4);
}

// The frame around the part the panel would open on, as MainWindow.Hover draws it.
internal sealed class DemoPartFrame : Border
{
    public DemoPartFrame(double scale)
    {
        var ink = PanelTheme.ColorOf("textPrimary");
        Height = 21 * scale; Margin = new Thickness(-7 * scale, 0, -7 * scale, 0); VerticalAlignment = VerticalAlignment.Center; CornerRadius = new CornerRadius(PanelTheme.Corner(5 * scale)); BorderThickness = new Thickness(1); Opacity = 0;
        Background = UI.Brush(Color.FromArgb(0x1C, ink.R, ink.G, ink.B)); BorderBrush = UI.Brush(Color.FromArgb(0x4A, ink.R, ink.G, ink.B));
    }
}

// Words in the collapsed row that scroll once where they are wider than the room they are given.
internal sealed class DemoWords : FrameworkElement, IDemoLive
{
    private readonly CompactWords _words;
    private double _shift, _over;
    public DemoWords(string text, double size, string color) { _words = new CompactWords(text, size, color); AddVisualChild(_words); AddLogicalChild(_words); ClipToBounds = true; }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _words;
    protected override Size MeasureOverride(Size available) { _words.Measure(new Size(double.PositiveInfinity, available.Height)); return new(Math.Min(_words.DesiredSize.Width, available.Width), _words.DesiredSize.Height); }
    protected override Size ArrangeOverride(Size size) { _over = Math.Max(0, _words.DesiredSize.Width - size.Width); _words.Arrange(new Rect(-_shift, 0, Math.Max(size.Width, _words.DesiredSize.Width), size.Height)); return size; }

    public void At(double seconds)
    {
        // Read first, then moved at the speed of the panel's own scrolling words.
        double shift = _over <= .5 ? 0 : Math.Clamp((seconds - .9) * 46, 0, _over);
        if (shift != _shift) { _shift = shift; InvalidateArrange(); }
        double room = ActualWidth; if (room <= 0) return;
        if (_over <= .5) { OpacityMask = null; return; }
        // The end that goes on fades out.
        double edge = Math.Min(.2, 14 / room);
        OpacityMask = new LinearGradientBrush([new(shift > 1 ? Colors.Transparent : Colors.Black, 0), new(Colors.Black, edge), new(Colors.Black, 1 - edge), new(shift < _over - 1 ? Colors.Transparent : Colors.Black, 1)], 0);
    }
}

// A lyric line as it is sung.
internal sealed class DemoSungLine : FrameworkElement, IDemoLive
{
    private readonly BrowserLabel _ahead, _sung; private readonly bool _timed;
    public const double Begins = .5, Lasts = 2.8;
    public DemoSungLine(string text, double size, bool timed)
    {
        _timed = timed;
        BrowserLabel Line(string color) => new() { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, FontFamily = UI.PanelFont, Foreground = UI.Brush(color) };
        var ink = ThemeColor.Parse(PanelTheme.Hex("textPrimary"));
        _ahead = Line(KaraokeColors.Faded(ink, PanelTheme.HighContrast, ThemeColor.Parse(PanelTheme.Hex("textTertiary"))).ToString()); _sung = Line(ink.ToString());
        foreach (var line in new[] { _ahead, _sung }) { AddVisualChild(line); AddLogicalChild(line); }
        At(0);
    }
    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _ahead : _sung;
    protected override Size MeasureOverride(Size available) { _ahead.Measure(available); _sung.Measure(available); return _ahead.DesiredSize; }
    protected override Size ArrangeOverride(Size size) { var box = new Rect(_ahead.DesiredSize); _ahead.Arrange(box); _sung.Arrange(box); return size; }
    public void At(double seconds)
    {
        double sung = _timed ? Math.Clamp((seconds - Begins) / Lasts, 0, 1) : 1, high = Math.Max(1, _ahead.DesiredSize.Height);
        _sung.Clip = new RectangleGeometry(new Rect(0, 0, _ahead.DesiredSize.Width * sung, high + 4)); _sung.Opacity = _timed ? 1 : Math.Clamp((seconds - Begins) / .2, 0, 1);
    }
}

internal sealed class DemoBars : Decorator, IDemoLive
{
    private readonly MusicEqualizer _bars; private readonly EqualizerMode _mode; private readonly double[] _levels;
    public DemoBars(EqualizerMode mode, int count, double scale)
    {
        _mode = mode; _levels = new double[count];
        Child = _bars = new MusicEqualizer { Bars = count, BarWidth = 2.6 * scale, Color = UI.Brush(PanelTheme.Hex("equalizer")), Width = (count * 2.6 + (count - 1) * 2.2) * scale, Height = 16 * scale };
        At(.4);
    }
    public void At(double seconds)
    {
        // Flow: one loudness that passes from bar to bar. Spectrum: every bar a pitch of its own, the low ones moving slower and higher.
        double Loud(double t) => .5 + .3 * Math.Sin(t * 5.1) + .2 * Math.Sin(t * 8.7 + 1);
        for (int i = 0; i < _levels.Length; i++)
            _levels[i] = _mode == EqualizerMode.Flow ? Math.Clamp(Loud(seconds - i * .16), .08, 1)
                : Math.Clamp((1 - .55 * i / Math.Max(1, _levels.Length - 1)) * (.55 + .45 * Math.Sin(seconds * (3.2 + i * 1.9) + i * 2.3)), .08, 1);
        _bars.Show(_levels, true);
    }
}
