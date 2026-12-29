using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

// Every quota and usage source has an icon built into BrimDeck, so the settings show one whether its application is installed or
// not (AgentIcons.For): the reference ends at a built-in icon, and that icon is there and can be drawn. The custom source, no
// brand, has a glyph. Square icons are cut to rounded corners (NoticeIcons.Rounded), those with a shape of their own are not.
// With a folder, the built-in icons are also drawn there as the settings show them, on a light and a dark background.
//   dotnet run -c Release --project tests/BrimDeck.IslandChecks -- agent-icons [folder]
internal static class SourceIconChecks
{
    // The sources whose maker publishes no icon, which show their letter: none (2026-12-29).
    private static readonly ProviderId[] s_without = [];

    public static int Run(string? folder)
    {
        var icons = new List<(string Name, BitmapSource? Icon, string Ref)>();
        var wrong = new List<string>();
        foreach (var source in ProviderCatalog.Sources.Union(ProviderCatalog.UsageSources).Except(s_without))
        {
            string iconRef = AgentIcons.For(source), name = ProviderCatalog.Name(source);
            if (NoticeLetter.GlyphOf(iconRef) is not null)
            {
                if (source != ProviderId.Custom) wrong.Add($"{source} has the custom source's glyph, not an icon of its own");
                icons.Add((name, null, iconRef)); continue;
            }
            // An installed application's icon comes before the built-in one, which is the last.
            string last = AgentIcons.Sources(iconRef)?.LastOrDefault() ?? iconRef;
            if (!last.StartsWith("brand:", StringComparison.Ordinal)) { wrong.Add($"{source} has no built-in icon"); continue; }
            if (AppBrandIcons.Read(last[6..]) is not { } bytes || NoticeIcons.Decode(bytes) is not { } icon) { wrong.Add($"{source}: {last} cannot be read"); continue; }
            var kept = BitmapFrame.Create(new MemoryStream(bytes));
            // 48 pixels are the settings' 24 units at 200 %; more than 128 is never shown.
            if (kept.PixelWidth != kept.PixelHeight || kept.PixelWidth is < 48 or > 128) wrong.Add($"{source}: {last} is {kept.PixelWidth}x{kept.PixelHeight}, not a square of 48 to 128");
            icon = NoticeIcons.Rounded(icon);
            if (Alpha(icon, 0, 0) > 0) wrong.Add($"{source}: {last} has a square corner");
            icons.Add((name, icon, iconRef));
        }
        var square = Square(clearCorner: false); var cut = NoticeIcons.Rounded(square); var shaped = Square(clearCorner: true);
        if (Alpha(cut, 0, 0) != 0 || Alpha(cut, 127, 127) != 0 || Alpha(cut, 64, 0) != 255 || Alpha(cut, 0, 64) != 255 || Alpha(cut, 64, 64) != 255) wrong.Add("a square icon should lose its corners alone");
        if (!ReferenceEquals(NoticeIcons.Rounded(shaped), shaped)) wrong.Add("an icon with a clear corner should keep its shape");
        // An installed application's own icon first; one that cannot be drawn leaves the built-in icon.
        var own = AppBrandIcons.Read("agent-claude")!; var builtIn = AppBrandIcons.Read("agent-kimi")!;
        byte[]? Read(byte[]? logo) => new NoticeIcons(System.Windows.Threading.Dispatcher.CurrentDispatcher, _ => Task.FromResult(logo), _ => false).ReadAsync("agent:kimi").GetAwaiter().GetResult();
        if (Read(own)?.SequenceEqual(own) != true) wrong.Add("an installed application's icon should come first");
        if (Read(null)?.SequenceEqual(builtIn) != true || Read([1, 2, 3])?.SequenceEqual(builtIn) != true) wrong.Add("the built-in icon should show without an icon that can be drawn");
        if (folder is not null) { Draw(icons, dark: false, Path.Combine(folder, "source-icons-light.png")); Draw(icons, dark: true, Path.Combine(folder, "source-icons-dark.png")); }
        foreach (var line in wrong) Console.Error.WriteLine("FAIL: " + line);
        if (wrong.Count == 0) Console.WriteLine($"PASS: {icons.Count} quota and usage sources show an icon without their application, square ones with rounded corners");
        return wrong.Count == 0 ? 0 : 1;
    }

    private static byte Alpha(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel[3];
    }

    private static BitmapSource Square(bool clearCorner)
    {
        var pixels = new byte[128 * 128 * 4];
        Array.Fill(pixels, (byte)255);
        if (clearCorner) Array.Clear(pixels, 0, 4);
        return BitmapSource.Create(128, 128, 96, 96, PixelFormats.Pbgra32, null, pixels, 128 * 4);
    }

    // Each icon at 24 units, the size of the list of applications to add, with the name beside it, at 100, 150 and 200 %.
    private static void Draw(List<(string Name, BitmapSource? Icon, string Ref)> icons, bool dark, string file)
    {
        var palette = new SettingsPalette(dark);
        Brush Paint(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        foreach (double scale in new[] { 1, 1.5, 2 })
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Width = 920, Background = Paint(palette.Card) };
            foreach (var (name, icon, iconRef) in icons)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 10, 0, 10) };
                FrameworkElement picture = icon is null ? NoticeLetter.Plate(name, 24, (Color)ColorConverter.ConvertFromString(palette.Accent), iconRef: iconRef) : new Image { Source = icon, Width = 24, Height = 24, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                row.Children.Add(picture);
                row.Children.Add(new TextBlock { Text = name, FontSize = 13, FontFamily = new FontFamily("Microsoft YaHei UI"), Foreground = Paint(palette.Primary), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                grid.Children.Add(row);
            }
            grid.Measure(new Size(920, double.PositiveInfinity)); grid.Arrange(new Rect(grid.DesiredSize)); grid.UpdateLayout();
            var drawn = new RenderTargetBitmap((int)(grid.ActualWidth * scale), (int)(grid.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            drawn.Render(grid);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(drawn));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            using var stream = File.Create(Path.ChangeExtension(file, null) + $"-{scale * 100:0}.png"); encoder.Save(stream);
        }
    }
}
