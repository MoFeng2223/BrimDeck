using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

// The font's preview on the settings' appearance page (SettingsWindow.FontPreview), its collapsed side: the cover, the song and the
// time on a notch. It is there to show the chosen font as the collapsed row draws it, so it is measured against the row: drawn off
// screen at 100 to 200 %, in a dark and a light theme, in Chinese and in English, in the app's own fonts and in others, wide and so
// narrow that the song gives way. It is built and first laid out as its row is, inside Fonts.Plain(), and drawn again after it.
//   - The song is the preview's own words, whole where there is room and cut short with an ellipsis where there is not.
//   - The song is drawn through CompactText and the time by the row's own clock, with their lines on the row's midline where the
//     window's own layout puts the row in the island (MainWindow.xaml: Compact, centred), which at the scales Windows offers is
//     the notch's own middle; the ink of each piece of the song's kind lies within the row's tolerance of it (as
//     CompactLineChecks measures it).
//   - Each piece of the song stands as high in the picture as its own words do drawn alone from a whole pixel: the two halves of
//     "晚风邮局 · 纸灯乐队" share a baseline wherever the second one starts.
//   - The cover, the song and the time lie as far from the midline as the row's own parts do (MainWindow.RenderCompactMusic): the
//     cover where CompactLine.Top puts it, the song where the title's marquee draws it, the time where the clock's face draws it
//     in the row. The time is as wide as the row's clock measures itself in the chosen font, whichever fonts were asked for when
//     it was measured.
// Nothing is shown and no settings are read. With a folder given, every preview is saved enlarged, the midline drawn in.
//   dotnet run -c Release --project tests/BrimDeck.IslandChecks -- font-preview [folder]
// BRIMDECK_PREVIEW_FONTS: the fonts, separated by "|" (the app's own is the empty name); those this PC lacks fall back to the app's own.
internal static class FontPreviewChecks
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    // How far a middle may lie from its line (CompactText.Tolerance), a line from the midline, and the middle of one drawing's ink
    // from that of another's of the same words (Apart).
    private const double Allowed = CompactText.Tolerance, Placed = .01, Same = .35;
    private static void Set(object owner, string key, object value) => owner.GetType().GetField($"<{key}>k__BackingField", Any)!.SetValue(owner, value);

    public static int Run(string? folder)
    {
        _ = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        Console.OutputEncoding = Encoding.UTF8;
        Motion.Enabled = false;
        if (folder is not null) Directory.CreateDirectory(folder);
        // The settings window with nothing behind it: the preview reads the font, the theme and the language.
        string empty = Path.Combine(AppContext.BaseDirectory, "empty-settings");
        var app = (App)RuntimeHelpers.GetUninitializedObject(typeof(App));
        var settings = new DeckSettings { Animations = false };
        Set(app, "Settings", settings); Set(app, "Exiting", true); Set(app, "Displays", Array.Empty<BrimDeck.Native.DisplayInfo>());
        using var prices = new Pricing(empty);
        Set(app, "Prices", prices); Set(app, "Updates", new AppUpdates(new ThemeInteractionChecks.NoUpdates(), empty)); Set(app, "Store", new SettingsStore(empty));
        var notices = (NoticeCenter)RuntimeHelpers.GetUninitializedObject(typeof(NoticeCenter));
        typeof(NoticeCenter).GetField("_app", Any)!.SetValue(notices, app);
        Set(notices, "Icons", new NoticeIcons(Dispatcher.CurrentDispatcher, _ => Task.FromResult<byte[]?>(null), _ => false));
        Set(notices, "Hub", new NoticeHub()); Set(app, "Notices", notices);

        // The app's own fonts; a Chinese face with bitmap strikes; a Latin one, whose Chinese comes from the app's own; a wide one.
        var fonts = (Environment.GetEnvironmentVariable("BRIMDECK_PREVIEW_FONTS") ?? "|SimSun|Georgia|Microsoft JhengHei UI").Split('|');
        var failures = new List<string>();
        var report = new StringBuilder();
        int previews = 0;
        try
        {
            foreach (string font in fonts)
            foreach (string language in new[] { Loc.Chinese, Loc.English })
            foreach (string theme in new[] { PanelThemes.Dark, PanelThemes.Light })
            // The preview's width in the window at its default and at its narrowest width, and one in which the song gives way.
            foreach (double width in new[] { 700d, 520, 360 })
            // The scales Windows offers up to 200 %, and three between them (132, 156 and 180 DPI) at which the row is an odd number
            // of pixels tall in an island an even number tall; at 156 the box the window keeps the row in moves it by another pixel
            // than the island alone would.
            foreach (double dpi in new[] { 1, 1.25, 1.375, 1.5, 1.625, 1.75, 1.875, 2 })
            {
                Loc.Use(language); settings.UiFont = font; settings.PanelTheme = theme; settings.Theme = theme == PanelThemes.Dark ? SettingsTheme.Dark : SettingsTheme.Light;
                PanelTheme.Main.Use(settings); BrimDeck.Fonts.Use(font);
                string at = $"{(font.Length == 0 ? "default" : font)} {language} {theme} {width:0} {dpi * 100:0.#}%";
                var lines = new List<string>();
                int before = failures.Count;
                One(app, width, dpi, folder is null ? null : Path.Combine(folder, at.Replace(' ', '-').Replace("%", "") + ".png"), lines, what => failures.Add($"{at}: {what}"));
                previews++;
                report.AppendLine(at + (failures.Count > before ? "  FAIL" : ""));
                foreach (string line in lines) report.AppendLine("  " + line);
            }
        }
        finally { CompactText.Drawn = null; Loc.Use(Loc.Chinese); BrimDeck.Fonts.Use(""); PanelTheme.Main.Use(new DeckSettings { PanelTheme = PanelThemes.Dark }); }
        if (folder is not null) File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString(), new UTF8Encoding(true));
        foreach (string failure in failures.Take(60)) Console.WriteLine("FAIL " + failure);
        if (failures.Count > 60) Console.WriteLine($"... and {failures.Count - 60} more");
        Console.WriteLine(failures.Count == 0
            ? $"PASS: in {previews} previews of the font, the song and the time stand on the row's midline in the notch, each piece on the row of its words drawn alone, and the cover, the song and the time lie where the collapsed row's own parts do"
            : $"{failures.Count} font preview checks failed");
        return failures.Count == 0 ? 0 : 1;
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var item in Tree(VisualTreeHelper.GetChild(root, i))) yield return item;
    }

    private static T? Ancestor<T>(DependencyObject from) where T : DependencyObject
    {
        for (var at = VisualTreeHelper.GetParent(from); at is not null; at = VisualTreeHelper.GetParent(at)) if (at is T found) return found;
        return null;
    }

    // A picture in device pixels (BGRA, premultiplied).
    private sealed record Picture(byte[] Pixels, int Width, int Height)
    {
        public static Picture Of(Visual visual, double width, double height, double dpi)
        {
            int w = (int)Math.Ceiling(width * dpi), h = (int)Math.Ceiling(height * dpi);
            var bitmap = new RenderTargetBitmap(w, h, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[w * h * 4];
            bitmap.CopyPixels(pixels, w * 4, 0);
            return new(pixels, w, h);
        }

        // The ink between two columns and two rows: where its first row begins and its last one ends, each counted for as much of it
        // as is covered (its most covered pixel). covered: how much of a pixel the ink covers, 0 to 1. The columns the two ends lie
        // in are left out: what stands beside a piece reaches into them.
        public (double Top, double Bottom)? Ink(double left, double right, double top, double bottom, Func<int, double> covered)
        {
            int fromX = Math.Max(0, (int)Math.Floor(left) + 1), toX = Math.Min(Width - 1, (int)Math.Ceiling(right) - 2), fromY = Math.Max(0, (int)Math.Ceiling(top)), toY = Math.Min(Height - 1, (int)Math.Floor(bottom) - 1);
            var rows = new double[Height];
            for (int y = fromY; y <= toY; y++)
                for (int x = fromX; x <= toX; x++) rows[y] = Math.Max(rows[y], covered((y * Width + x) * 4));
            int first = Array.FindIndex(rows, v => v > .1), last = Array.FindLastIndex(rows, v => v > .1);
            return first < 0 ? null : (first + 1 - rows[first], last + rows[last]);
        }
        // On nothing: by its opacity.
        public double Alpha(int at) => Pixels[at + 3] / 255.0;
        // On a ground of one colour: by how far the channels have gone from the ground's to the ink's, all three together (the
        // edges of text smoothed for an LCD differ by channel, and their mean is what text on nothing is smoothed by).
        public Func<int, double> On(Color ground, Color ink) => at =>
        {
            double sum = 0; int counted = 0;
            foreach (var (channel, from, to) in new[] { (0, ground.B, ink.B), (1, ground.G, ink.G), (2, ground.R, ink.R) })
                if (Math.Abs(to - from) >= 48) { sum += Math.Clamp((Pixels[at + channel] - from) / (double)(to - from), 0, 1); counted++; }
            return counted == 0 ? 0 : sum / counted;
        };
        public Color At(int x, int y) { int at = (y * Width + x) * 4; return Color.FromRgb(Pixels[at + 2], Pixels[at + 1], Pixels[at]); }
    }

    private static void One(App app, double width, double dpi, string? saved, List<string> lines, Action<string> fail)
    {
        const double height = 220;
        string F(double value) => value.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture);
        var look = PanelTheme.Main;
        var window = new SettingsWindow(app);
        var drawn = new List<CompactText.Piece>();
        try
        {
            FrameworkElement preview; Border root;
            void Lay() { root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout(); }
            // As the font's row is built, which keeps the app's own fonts (RowSpec.PlainFonts), and laid out at once, as some of
            // the window's ways to build a page do: the time is first measured while the app's own fonts are asked for.
            using (BrimDeck.Fonts.Plain())
            {
                preview = (FrameworkElement)typeof(SettingsWindow).GetMethod("FontPreview", Any)!.Invoke(window, [])!;
                // What the window hands down to its content, at a place that is not a whole number of DIPs from the corner.
                root = new Border { Child = preview, Width = width, Height = height, Padding = new Thickness(23, 17, 23, 0), Resources = window.Resources, UseLayoutRounding = true, SnapsToDevicePixels = true };
                System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily); TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
                VisualTreeHelper.SetRootDpi(root, new DpiScale(dpi, dpi));
                Lay();
            }
            // The song gives way once the wall has its width, which asks for another layout.
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });
            CompactText.Drawn = drawn.Add;
            foreach (var element in Tree(root).OfType<UIElement>()) element.InvalidateVisual();
            Lay();
            CompactText.Drawn = null;

            // The song, and the row's own clock after it (a time written as text beside the song is measured as one all the same).
            var parts = Tree(root).Where(part => part is CompactWords or ClockFace).Cast<FrameworkElement>().ToList();
            if (parts is not [CompactWords song, var time]) { fail("the notch does not hold the song, drawn through CompactText, and the time"); return; }
            if (time is not ClockFace) fail("the time is not drawn by the row's own clock");
            var island = Ancestor<IslandBorder>(song)!; var wall = Ancestor<Border>(Ancestor<Grid>(island)!)!;
            Rect Box(FrameworkElement element) { var box = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize)); return new(box.X * dpi, box.Y * dpi, box.Width * dpi, box.Height * dpi); }
            var notch = Box(island);
            // The row the preview stands for: its parts where the window puts them (MainWindow.RenderCompactMusic), and the row
            // itself where the window's layout puts it in the island.
            var layout = CompactMusicLayout.Calculate(CompactMusicLayout.TextSlot, true, 0, true);
            double row = layout.RowHeight, rowMiddle = CompactLine.Middle(row, dpi) * dpi, rowDown = WindowRowTop(row, dpi);
            double midline = notch.Top + rowDown + rowMiddle, centre = notch.Top + notch.Height / 2;
            lines.Add($"notch {notch.Height:0.##} px tall, the row {row * dpi:0.##}: the window puts the row {rowDown:0.##} px down it, its midline {F(midline - centre)} px off the notch's middle");
            // At a scale Windows offers (a multiple of 25 %) the row's midline is the notch's middle.
            if (dpi * 4 == Math.Floor(dpi * 4) && Math.Abs(midline - centre) > Placed) fail($"the row's midline lies {F(midline - centre)} px off the notch's middle");
            var picture = Picture.Of(root, width, height, dpi);
            if (saved is not null) Save(picture, Box(preview), midline, saved);
            // The notch's own colour, at its start on the midline, before the cover; its rim along the foot is left out of the ink.
            var ground = picture.At((int)(notch.Left + 14 * dpi), (int)midline);
            double foot = notch.Bottom - Math.Ceiling(3 * dpi);

            (Canvas Host, Picture Picture) Row(FrameworkElement part, double partWidth)
            {
                var host = new Canvas { Width = partWidth + 8, Height = row, UseLayoutRounding = false };
                part.UseLayoutRounding = false;
                Canvas.SetLeft(part, Math.Round(4 * dpi) / dpi); Canvas.SetTop(part, CompactLine.Top(row, part.Height, dpi));
                host.Children.Add(part);
                VisualTreeHelper.SetRootDpi(host, new DpiScale(dpi, dpi));
                host.Measure(new Size(host.Width, row)); host.Arrange(new Rect(0, 0, host.Width, row)); host.UpdateLayout();
                return (host, Picture.Of(host, host.Width, row + 2, dpi));
            }

            // The cover: its box, which the row puts with CompactLine.Top.
            var cover = (FrameworkElement)((Panel)VisualTreeHelper.GetParent(song)).Children[0];
            // By its top and its height: where its height is not a whole number of pixels the layout rounds the box it reports, by
            // up to half a pixel.
            double coverOff = Box(cover).Top - midline, coverRow = CompactLine.Top(row, layout.CoverSize, dpi) * dpi - rowMiddle, coverTall = Box(cover).Height;
            lines.Add($"cover: {coverTall:0.##} px tall (the row's {layout.CoverSize * dpi:0.##}), its top {F(coverOff)} px from the midline, its middle {F(coverOff + layout.CoverSize * dpi / 2)}; the row's top {F(coverRow)}");
            if (Math.Abs(coverOff - coverRow) > Placed) fail($"the cover begins {F(coverOff)} px from the midline, the collapsed row's {F(coverRow)}");
            if (Math.Abs(coverTall - layout.CoverSize * dpi) > .5 + Placed) fail($"the cover is {coverTall:0.##} px tall, the collapsed row's {layout.CoverSize * dpi:0.##}");

            // The song's words: all of them where the notch has room (the widest preview has, in every font here), else as many as
            // fit before an ellipsis; and all of what it holds is drawn.
            string words = Loc.IsEnglish ? "Evening Post · Paper Lanterns" : "晚风邮局 · 纸灯乐队", held = song.Text;
            static string Dense(string text) => string.Concat(text.Where(letter => !char.IsWhiteSpace(letter)));
            bool whole = held == words, cut = held.EndsWith('…') && held.Length > 1 && words.StartsWith(held[..^1], StringComparison.Ordinal);
            lines.Add($"song: \"{held}\"");
            if (!whole && !cut) fail($"the song reads \"{held}\", neither \"{words}\" nor a start of it before an ellipsis");
            if (!whole && width >= 700) fail($"the song is cut short to \"{held}\" where the notch has room for all of it");
            string shown = Dense(string.Concat(drawn.Where(piece => ReferenceEquals(piece.Owner, song)).Select(piece => piece.Text)));
            if (shown != Dense(held)) fail($"the song holds \"{held}\" and draws \"{shown}\"");

            // The song and the time: each piece's line; of the song's, its kind's ink, and its own ink in the picture beside that of
            // its words alone.
            if (!drawn.Any(piece => ReferenceEquals(piece.Owner, time))) fail("the clock drew no time");
            foreach (var piece in drawn.Where(piece => piece.Text.Trim().Length > 0))
            {
                var start = piece.Owner.TransformToAncestor(root).Transform(new Point(piece.Left, piece.Middle));
                double line = start.Y * dpi, left = start.X * dpi;
                var ink = ((SolidColorBrush)UI.Brush(look.Hex("textPrimary"))).Color;
                if (Math.Abs(line - midline) > Placed) fail($"\"{piece.Text}\" has its line {F(line - midline)} px off the row's midline in the notch");
                if (!ReferenceEquals(piece.Owner, song)) continue;
                // Its kind's sample where it starts, as the row's check measures it.
                double kind = Alone(CompactText.Sample(piece.Kind), piece, left, dpi) is var (sampleTop, sampleBottom) ? (sampleTop + sampleBottom) / 2 : double.NaN;
                if (!(Math.Round(Math.Abs(kind), 10) <= Allowed)) fail($"\"{piece.Text}\" ({piece.Kind}) has its ink's middle {F(kind)} px off its line");
                // Its own words from a whole pixel, and in the picture.
                var alone = Alone(piece.Text, piece, 0, dpi);
                var inked = picture.Ink(left, left + piece.Width * dpi, notch.Top + 1, foot, picture.On(ground, ink));
                if (alone is not var (aloneTop, aloneBottom) || inked is not var (top, bottom)) { fail($"\"{piece.Text}\" left no ink to measure"); continue; }
                // A dot or an ellipsis is a few pixels of faint ink, whose edges on a coloured ground say little: its line and its kind speak for it.
                if (aloneBottom - aloneTop < piece.Size * dpi / 3) continue;
                lines.Add($"\"{piece.Text}\" {piece.Kind}: line {F(line - midline)}, kind's ink {F(kind)}, own ink {F(top - midline)} to {F(bottom - midline)} px about the midline; alone from a whole pixel {F(aloneTop)} to {F(aloneBottom)}");
                if (Apart(top - midline, bottom - midline, aloneTop, aloneBottom))
                    fail($"\"{piece.Text}\" reaches from {F(top - midline)} to {F(bottom - midline)} px about the midline, its words alone from {F(aloneTop)} to {F(aloneBottom)}: on another row");
            }

            // The row's title with the song's words: each piece as far from the row's midline as in the preview.
            var marked = new List<CompactText.Piece>();
            var title = new MusicMarquee { Text = song.Text, Width = Math.Ceiling(song.WordsWidth) + 24, Height = layout.TextHeight, FontSize = layout.TextFont, Middle = CompactLine.Middle(layout.TextHeight, dpi) };
            CompactText.Drawn = marked.Add;
            var (titleHost, titlePicture) = Row(title, title.Width);
            CompactText.Drawn = null;
            if (Dense(string.Concat(marked.Select(piece => piece.Text))) != Dense(held)) fail($"the row's title, given \"{held}\", draws \"{string.Concat(marked.Select(piece => piece.Text))}\"");
            foreach (var piece in marked.Where(piece => piece.Text.Trim().Length > 0))
            {
                var start = piece.Owner.TransformToAncestor(titleHost).Transform(new Point(piece.Left, piece.Middle));
                var twin = drawn.FirstOrDefault(other => ReferenceEquals(other.Owner, song) && other.Text == piece.Text);
                if (twin.Owner is null) { fail($"the row's title draws \"{piece.Text}\", the preview does not"); continue; }
                if (Math.Abs(start.Y * dpi - rowMiddle) > Placed) fail($"the row's title has \"{piece.Text}\" {F(start.Y * dpi - rowMiddle)} px off the row's midline");
                var there = titlePicture.Ink(start.X * dpi, (start.X + piece.Width) * dpi, 0, titlePicture.Height, titlePicture.Alpha);
                var twinStart = song.TransformToAncestor(root).Transform(new Point(twin.Left, twin.Middle));
                var here = picture.Ink(twinStart.X * dpi, (twinStart.X + twin.Width) * dpi, notch.Top + 1, foot, picture.On(ground, ((SolidColorBrush)UI.Brush(look.Hex("textPrimary"))).Color));
                if (there is not var (rowTop, rowBottom) || here is not var (top, bottom)) { fail($"\"{piece.Text}\" left no ink to compare with the row's title"); continue; }
                if (rowBottom - rowTop < piece.Size * dpi / 3) continue;
                lines.Add($"row's title \"{piece.Text}\": ink {F(rowTop - rowMiddle)} to {F(rowBottom - rowMiddle)} px about the row's midline");
                if (Apart(top - midline, bottom - midline, rowTop - rowMiddle, rowBottom - rowMiddle))
                    fail($"\"{piece.Text}\" reaches from {F(top - midline)} to {F(bottom - midline)} px about the midline, in the row's title from {F(rowTop - rowMiddle)} to {F(rowBottom - rowMiddle)}");
            }

            // The row's clock in its plain style, which is set in the panel's font: its digits as far from the midline as the preview's.
            // It measures its width anew, in the fonts current now; the preview's time took its own while the page's were asked for
            // (Fonts.Plain), and both are drawn in the chosen one: a width from another font would leave the digits wider than
            // their room, here and, kept for every clock of this look (ClockFace.Reserved), on the panel.
            ((System.Collections.IDictionary)typeof(ClockFace).GetField("Reserved", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!).Clear();
            var clock = new ClockFace(ClockStyle.Minimal, true, false, [look.ColorOf("clock")], new DateTime(2026, 12, 2, 15, 4, 0), 1, look) { Effect = null, Dpi = dpi };
            clock.Width = clock.ReservedWidth;
            double took = time is ClockFace face ? face.ReservedWidth : time.DesiredSize.Width;
            lines.Add($"time: {took:0.###} DIPs wide; the row's clock {clock.ReservedWidth:0.###}");
            if (Math.Abs(took - clock.ReservedWidth) > Placed) fail($"the time took {took:0.###} DIPs for its digits, the row's clock in this font takes {clock.ReservedWidth:0.###}");
            var (_, clockPicture) = Row(clock, clock.Width);
            var hands = clockPicture.Ink(0, clockPicture.Width, 0, clockPicture.Height, clockPicture.Alpha);
            var figures = picture.Ink(Box(time).Left, Box(time).Right, notch.Top + 1, foot, picture.On(ground, look.ColorOf("clock")));
            if (hands is not var (clockTop, clockBottom) || figures is not var (timeTop, timeBottom)) fail("the time left no ink to compare with the row's clock");
            else
            {
                lines.Add($"row's clock: ink {F(clockTop - rowMiddle)} to {F(clockBottom - rowMiddle)} px about the row's midline; the preview's time {F(timeTop - midline)} to {F(timeBottom - midline)}");
                if (Apart(timeTop - midline, timeBottom - midline, clockTop - rowMiddle, clockBottom - rowMiddle))
                    fail($"the time reaches from {F(timeTop - midline)} to {F(timeBottom - midline)} px about the midline, the row's clock from {F(clockTop - rowMiddle)} to {F(clockBottom - rowMiddle)}");
            }
        }
        finally { CompactText.Drawn = null; window.Close(); }
    }

    // How far below the island's top the window's layout puts a row this tall, in device pixels: the row's grid in CompactRings in
    // Compact, each centred down the island (MainWindow.xaml), Compact as tall as the window makes it (ApplyCompactGeometry), with
    // the layout's rounding. Where the room left is an odd number of pixels the layout gives the row a whole pixel of its own
    // choosing, which the row's midline (CompactLine.Middle) follows.
    private static double WindowRowTop(double row, double dpi)
    {
        var grid = new Grid { Width = 40, Height = row };
        var rings = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        rings.Children.Add(grid);
        var compact = new Grid { Height = Math.Max(1, CompactMusicLayout.Whole(26)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        compact.Children.Add(rings);
        var layer = new Grid(); layer.Children.Add(compact);
        var content = new Grid(); content.Children.Add(layer);
        var island = new IslandBorder { Width = 238, Height = CollapsedLimits.BaseHeight, Child = content, UseLayoutRounding = true };
        VisualTreeHelper.SetRootDpi(island, new DpiScale(dpi, dpi));
        island.Measure(new Size(island.Width, island.Height)); island.Arrange(new Rect(0, 0, island.Width, island.Height)); island.UpdateLayout();
        return grid.TransformToAncestor(island).Transform(new Point()).Y * dpi;
    }

    // Whether two drawings of the same words stand on different rows: the middles of their inks apart. A row apart is a whole
    // pixel; a start on another part of a pixel across or a coloured ground changes how much of one edge row is covered.
    private static bool Apart(double top, double bottom, double otherTop, double otherBottom) => Math.Abs((top + bottom) / 2 - (otherTop + otherBottom) / 2) > Same;

    // Words drawn by CompactText alone, in a piece's font and size, about a line on a whole pixel, starting on the part of a pixel
    // across that left does (0: a whole one): where their ink begins and ends below the line, in device pixels.
    private static (double Top, double Bottom)? Alone(string text, CompactText.Piece piece, double left, double dpi)
    {
        double middle = Math.Ceiling(2 * piece.Size * dpi) / dpi;
        // At the scale and in the smoothing the piece was drawn with: a visual alone would keep the first scale this process set.
        var visual = new DrawingVisual();
        VisualTreeHelper.SetRootDpi(visual, new DpiScale(dpi, dpi)); TextOptions.SetTextRenderingMode(visual, TextOptions.GetTextRenderingMode(piece.Owner));
        double advance;
        using (var dc = visual.RenderOpen())
            advance = CompactText.Draw(dc, visual, text, piece.Face!, piece.Size, Brushes.White, (Math.Ceiling(4 * dpi) + PixelGrid.Phase(left)) / dpi, middle, dpi);
        var picture = Picture.Of(visual, advance + 8, 2 * middle, dpi);
        return picture.Ink(0, picture.Width, 0, picture.Height, picture.Alpha) is var (top, bottom) ? (top - middle * dpi, bottom - middle * dpi) : null;
    }

    // The preview four times enlarged, the notch's midline dashed in red.
    private static void Save(Picture picture, Rect preview, double midline, string path)
    {
        const int Zoom = 4;
        int left = Math.Max(0, (int)Math.Floor(preview.Left)), top = Math.Max(0, (int)Math.Floor(preview.Top));
        int width = Math.Min(picture.Width - left, (int)Math.Ceiling(preview.Width)), height = Math.Min(picture.Height - top, (int)Math.Ceiling(preview.Height));
        var sheet = new byte[width * Zoom * height * Zoom * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int at = ((top + y) * picture.Width + left + x) * 4;
                for (int dy = 0; dy < Zoom; dy++)
                    for (int dx = 0; dx < Zoom; dx++)
                    {
                        int to = ((y * Zoom + dy) * width * Zoom + x * Zoom + dx) * 4;
                        // The settings page's own ground behind what is not opaque.
                        int alpha = picture.Pixels[at + 3];
                        bool line = Math.Abs((top + y) * Zoom + dy - midline * Zoom) < .5 && x % 4 < 2 && x < width / 2;
                        for (int channel = 0; channel < 3; channel++) sheet[to + channel] = line ? (byte)(channel == 2 ? 0xFF : 0x30) : (byte)(picture.Pixels[at + channel] + 0x80 * (255 - alpha) / 255);
                        sheet[to + 3] = 255;
                    }
            }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width * Zoom, height * Zoom, 96, 96, PixelFormats.Bgra32, null, sheet, width * Zoom * 4)));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
