using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// Checks of the settings' demonstrations, not for the README; run only when named. demo-check: every step of every demonstration looks
// the same whatever is set and has its caption in full, a choice keeps one view through all its steps, the panel's own theme stays as it
// is, a dialog that was closed leaves nothing behind, and a dialog names the setting its demonstration needs while that is off.
// demo-compare: the demonstrations' island and panel beside the real ones, from the panel itself.
internal sealed partial class Renderer
{
    private static object? Member(object target, string name) => target.GetType().GetProperty(name, Program.Any)?.GetValue(target) ?? target.GetType().GetField(name, Program.Any)?.GetValue(target);
    private static readonly MethodInfo ViewDemo = typeof(SettingsWindow).GetMethod("ViewDemo", Program.Any)!;

    // Row: null for the demonstration of a section, which is about no row.
    private static List<(string Name, string? Argument, object? Row)> DemoRows(SettingsWindow window)
    {
        var rows = new List<(string, string?, object?)>();
        foreach (var row in ((System.Collections.IDictionary)Program.Field(window, "_rows")!).Values)
            if (Member(row!, "DemoShown") is ValueTuple<string, string?> shown) rows.Add((shown.Item1, shown.Item2, row!));
        foreach (string name in SectionDemos(window)) rows.Add((name, null, null));
        return rows;
    }
    private static IEnumerable<string> SectionDemos(SettingsWindow window)
        => ((System.Collections.IDictionary)Program.Field(window, "_pages")!).Values.Cast<object>().SelectMany(page => ((System.Collections.IEnumerable)Member(page, "Sections")!).Cast<object>()).Select(section => Member(section, "Demo")).OfType<string>();

    private async Task DemoCheckScene()
    {
        SettingsWindowData();
        var differing = new (string Name, Action<DeckSettings> Set)[]
        {
            ("as new", _ => { }),
            ("light theme, few pages, another font", s =>
            {
                s.PanelTheme = PanelThemes.Light; s.UiFont = "KaiTi"; s.MusicPage = s.WeatherPage = s.NoticesPage = s.AgendaPage = s.DevicesPage = false; s.ClickToExpand = true; s.QuotaRingStyle = QuotaRingStyle.None; s.QuotaRingRemaining = true;
                s.ExpandHotkey = "Ctrl+Shift+F9"; s.Style = CompactStyle.Capsule; s.ClickThroughTransparency = 60; s.EqualizerBars = 8; s.AnimationDuration = 900; s.Apps = []; s.DefaultPage = DefaultDeckPage.Weather; s.IndicatorNoticeStyle = NoticePopupStyle.Capsule;
            }),
            ("pixel theme, line, dark window", s =>
            {
                s.PanelTheme = PanelThemes.PixelBlocks; s.Theme = SettingsTheme.Dark; s.Style = CompactStyle.Line; s.LineOpens = IndicatorOpens.Capsule; s.NotchEdge = ScreenEdge.Left; s.CompactWarningColor = "#00FF00"; s.QuotaRingStyle = QuotaRingStyle.Nested;
                s.GripDoubleClick = GripDoubleClick.Off; s.ExpandedSurfaceTransparency = 50; s.NotchWidth = 500; s.NotchAutoWidth = false; s.NotchHeight = 60; s.UsagePage = false; s.MusicWidth = 900; s.NoticeOpensPage = false; s.Clock24Hour = false; s.ClockColor = ClockColor.Gradient;
            })
        };
        var first = new Dictionary<string, byte[]>(); int steps = 0, different = 0, moved = 0;
        var use = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!; var saved = new DeckSettings(); Copy(_settings, saved);
        foreach (var (kind, set) in differing)
        {
            Copy(saved, _settings); set(_settings); _settings.Animations = true; use.GetMethod("Use", Program.Any)!.Invoke(null, [_settings, false, false]);
            var window = new SettingsWindow(app); string surface = Theme();
            foreach (var (name, argument, row) in DemoRows(window))
            {
                var view = ViewDemo.Invoke(window, [name, argument, row, () => { }, 0d])!; var stage = (FrameworkElement)Member(view, "Stage")!; var show = view.GetType().GetMethod("Show", Program.Any)!; var options = ((System.Collections.IEnumerable)Member(Program.Field(view, "_demo")!, "Options")!).Cast<object>().ToList();
                for (int option = 0; option < options.Count; option++)
                {
                    view.GetType().GetMethod("Choose")!.Invoke(view, [option]); int step = 0;
                    if (((System.Collections.IEnumerable)Member(options[option], "Steps")!).Cast<object>().Select(one => (Rect)Member(one, "View")!).Distinct().Count() > 1) { moved++; Console.WriteLine($"VIEW CHANGES {name}/{argument}/{option + 1}"); }
                    foreach (var one in ((System.Collections.IEnumerable)Member(options[option], "Steps")!).Cast<object>().ToList())
                    {
                        foreach (double t in new[] { .1, (double)Member(one, "Still")! })
                        {
                            show.Invoke(view, [step, t]); var frame = (FrameworkElement)Member(view, "Frame")!; frame.Resources = window.Resources; frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); frame.Arrange(new Rect(frame.DesiredSize)); frame.UpdateLayout();
                            string key = $"{name}/{argument}/{(row is null ? "" : (string)Member(row, "Id")!)}/{option + 1}/{step + 1}/{t:0.##}"; var pixels = DemoPixels(stage); steps++;
                            if (!first.TryGetValue(key, out var before)) { if (kind == differing[0].Name) first[key] = pixels; else { Console.WriteLine($"DIFFERENT {key}: only with \"{kind}\""); different++; } }
                            else if (!before.AsSpan().SequenceEqual(pixels)) { different++; Console.WriteLine($"DIFFERENT {key} with \"{kind}\""); }
                        }
                        step++;
                    }
                }
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }
            if (Theme() != surface) { different++; Console.WriteLine("DIFFERENT: the panel's own theme changed"); }
            try { window.Close(); } catch (ArgumentOutOfRangeException) { }
        }
        Console.WriteLine($"{DemoRowsCount(first)} demonstrations, {steps} moments, {different} different, {moved} with a view that changes");
        Copy(saved, _settings); use.GetMethod("Use", Program.Any)!.Invoke(null, [_settings, false, false]);

        // On the narrowest stage, on what a screen of 1920 by 1080 leaves at 150 percent, and on the widest, every step has its words in full.
        var narrow = new SettingsWindow(app); int cut = 0, two = 0; double tallest = 0; string which = "";
        foreach (double wide in new[] { 480, 697, DemoStage.Widest })
            foreach (var (name, argument, row) in DemoRows(narrow))
            {
                var view = ViewDemo.Invoke(narrow, [name, argument, row, () => { }, wide])!; var frame = (FrameworkElement)Member(view, "Frame")!; frame.Resources = narrow.Resources; var caption = (TextBlock)Program.Field(view, "_caption")!;
                var options = ((System.Collections.IEnumerable)Member(Program.Field(view, "_demo")!, "Options")!).Cast<object>().ToList(); if (caption.Height > 20) two++;
                for (int option = 0; option < options.Count; option++)
                {
                    view.GetType().GetMethod("Choose")!.Invoke(view, [option]); int count = ((System.Collections.IEnumerable)Member(options[option], "Steps")!).Cast<object>().Count();
                    for (int step = 0; step < count; step++)
                    {
                        view.GetType().GetMethod("Show", Program.Any)!.Invoke(view, [step, 0d]); frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); frame.Arrange(new Rect(frame.DesiredSize)); frame.UpdateLayout();
                        var words = new TextBlock { Text = caption.Text, FontFamily = caption.FontFamily, FontSize = caption.FontSize, FontWeight = caption.FontWeight, TextWrapping = TextWrapping.Wrap }; words.Measure(new Size(caption.ActualWidth, double.PositiveInfinity));
                        if (words.DesiredSize.Height > caption.Height + .5) { cut++; Console.WriteLine($"CUT OFF at {wide:0}: {name}/{argument}/{option + 1}/{step + 1} ({caption.Text})"); }
                    }
                }
                // Apart from the stage, how high the dialog is: SettingsWindow.DemoDialog.Room keeps 280 for it.
                double rest = frame.DesiredSize.Height - ((FrameworkElement)Member(view, "Stage")!).Height; if (rest > tallest) (tallest, which) = (rest, $"{name}/{argument} at {wide:0}");
            }
        Console.WriteLine($"{cut} captions cut off, {two} dialogs with room for a second line, at most {tallest:0} high beside the stage ({which})");
        try { narrow.Close(); } catch (ArgumentOutOfRangeException) { }

        // Opened, played and closed again and again: neither the dialogs' stages nor their frames may stay.
        var settings = new SettingsWindow(app); var rows = DemoRows(settings); var gone = new List<WeakReference>();
        Open(3); await Settle(); long start = Used();
        for (int round = 0; round < 3; round++) { Open(rows.Count); await Settle(); Console.WriteLine($"round {round + 1}: {(Used() - start) / 1024.0 / 1024:0.0} MB more on the heap, {gone.Count(one => one.IsAlive)} of {gone.Count} stages alive"); }
        await Paused();
        // What a demonstration needs of the settings is named in its dialog while it is not so, and only then.
        foreach (bool on in new[] { false, true })
        {
            _settings.PanelHandles = on; var view = ViewDemo.Invoke(settings, ["layout", null, null, () => { }, 0d])!; string said = ((TextBlock)Program.Field(view, "_reason")!).Text;
            Console.WriteLine($"layout with the panel's handles {(on ? "on" : "off")}: {(said.Length > 0 == !on ? "right" : "WRONG")} (\"{said}\")");
        }
        _settings.PanelHandles = saved.PanelHandles;
        try { settings.Close(); } catch (ArgumentOutOfRangeException) { }

        string Theme() => string.Join(",", new[] { "surface", "textPrimary", "accent", "fill" }.Select(key => (string)use.GetMethod("Hex", Program.Any)!.Invoke(null, [key])!));
        // Paused while the lyrics are sung, it keeps the moment it has reached, and goes on from there.
        async Task Paused()
        {
            var (name, argument, row) = rows.First(one => one.Name == "karaoke"); var view = ViewDemo.Invoke(settings, [name, argument, row, () => { }, 0d])!; var stage = (FrameworkElement)Member(view, "Stage")!; var frame = (FrameworkElement)Member(view, "Frame")!; frame.Resources = settings.Resources;
            view.GetType().GetMethod("Choose")!.Invoke(view, [0]); view.GetType().GetMethod("Play")!.Invoke(view, null); var press = view.GetType().GetMethod("PlayOrPause", Program.Any)!;
            byte[] Now() { frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); frame.Arrange(new Rect(frame.DesiredSize)); frame.UpdateLayout(); return DemoPixels(stage); }
            await Task.Delay(700); var before = Now(); press.Invoke(view, null); var at = Now(); await Task.Delay(300); var later = Now(); double reached = (double)Program.Field(stage, "_reached")!;
            press.Invoke(view, null); bool playing = (bool)Member(stage, "Playing")!; await Task.Delay(300); var on = Now(); press.Invoke(view, null); double further = (double)Program.Field(stage, "_reached")!; view.GetType().GetMethod("Stop")!.Invoke(view, null);
            Console.WriteLine($"paused at {reached:0.00} s: {(at.AsSpan().SequenceEqual(later) && playing && !on.AsSpan().SequenceEqual(later) && further > reached + .25 && further < reached + .7 ? "stays and goes on" : "WRONG")}, on to {further:0.00} s");
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void Open(int count)
        {
            foreach (var (name, argument, row) in rows.Take(count))
            {
                var view = ViewDemo.Invoke(settings, [name, argument, row, () => { }, 0d])!; gone.Add(new(Member(view, "Stage")!));
                view.GetType().GetMethod("Play")!.Invoke(view, null); view.GetType().GetMethod("Stop")!.Invoke(view, null);
            }
        }
        static long Used() { for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); } return GC.GetTotalMemory(true); }
        static void Copy(DeckSettings from, DeckSettings to) { foreach (var property in typeof(DeckSettings).GetProperties(BindingFlags.Instance | BindingFlags.Public)) if (property is { CanRead: true, CanWrite: true } && property.GetIndexParameters().Length == 0) property.SetValue(to, property.GetValue(from)); }
        static int DemoRowsCount(Dictionary<string, byte[]> all) => all.Keys.Select(key => string.Join('/', key.Split('/').Take(2))).Distinct().Count();
    }

    private static byte[] DemoPixels(FrameworkElement stage)
    {
        var drawn = new DrawingVisual(); using (var drawing = drawn.RenderOpen()) drawing.DrawRectangle(new VisualBrush(stage) { Stretch = Stretch.None }, null, new Rect(0, 0, stage.ActualWidth, stage.ActualHeight));
        var picture = new RenderTargetBitmap((int)stage.ActualWidth, (int)stage.ActualHeight, 96, 96, PixelFormats.Pbgra32); picture.Render(drawn);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4]; picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return System.Security.Cryptography.SHA256.HashData(pixels);
    }

    // Each picture's island as the panel draws it on a plain ground, and under it as a demonstration does.
    private async Task DemoCompareScene()
    {
        const double scale = 2; Program.SetProperty(app, "Exiting", true); DemoOffline(); await ReadmeData(); await DemoFresh();
        var real = new List<(string Name, BitmapSource Picture)>();
        async Task Real(string name) { await Settle(); UseScale(scale); await Settle(); DemoClock(); _stage.UpdateLayout(); RefreshLabels.Invoke(null, [_stage, 0d]); _stage.UpdateLayout(); real.Add((name, Capture(scale))); }
        await Real("notch"); _settings.Style = CompactStyle.Capsule; Refresh(); await Real("capsule"); _settings.Style = CompactStyle.Notch; Refresh();
        await DemoPage(DeckPage.Usage); SetSyncRing(.4); await Real("usage");
        foreach (var page in new[] { DeckPage.Music, DeckPage.Weather, DeckPage.Notices, DeckPage.Clipboard }) { if (page == DeckPage.Music) DemoMusic(_track); await DemoPage(page); if (page == DeckPage.Weather) PresentWeather(); await Real(page.ToString()); }
        foreach (var (name, picture) in real)
        {
            // On the wallpaper's blue, cut to the middle.
            int wide = Math.Min(picture.PixelWidth, (int)(900 * scale)); var drawn = new DrawingVisual();
            using (var drawing = drawn.RenderOpen()) { drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x6E, 0x89, 0xA2)), null, new Rect(0, 0, wide / scale, picture.PixelHeight / scale)); drawing.DrawImage(new CroppedBitmap(picture, new Int32Rect((picture.PixelWidth - wide) / 2, 0, wide, picture.PixelHeight)), new Rect(0, 0, wide / scale, picture.PixelHeight / scale)); }
            var sheet = new RenderTargetBitmap(wide, picture.PixelHeight, 96 * scale, 96 * scale, PixelFormats.Pbgra32); sheet.Render(drawn); sheet.Freeze(); Write(sheet, Path.Combine(output, $"real-{name}.png")); Console.WriteLine(name);
        }
    }

    // The What's new window with one short version and with more than fits, in both looks; for checking.
    private async Task ReleaseNotesScene()
    {
        const double scale = 1.5; var all = ReleaseHistory.Bundled.Take(4).ToList(); var little = all.Count == 0 ? all : [all[^1] with { Notes = all[^1].Notes }];
        foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark }) foreach (var (name, entries) in new[] { ("empty", new List<ReleaseEntry>()), ("short", little), ("long", all) })
        {
            _settings.Theme = theme; var window = new SettingsWindow(app);
            var frame = (FrameworkElement)typeof(SettingsWindow).GetMethod("ReleaseNotesFrame", Program.Any)!.Invoke(window, [entries, null, () => { }])!; frame.Resources = window.Resources; System.Windows.Documents.TextElement.SetFontFamily(frame, window.FontFamily);
            void Lay() { frame.Measure(new Size(560, double.PositiveInfinity)); frame.Arrange(new Rect(new Size(560, frame.DesiredSize.Height))); frame.UpdateLayout(); }
            Lay(); await Settle(); Lay();
            var picture = new RenderTargetBitmap((int)(560 * scale), (int)(frame.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); picture.Render(frame); picture.Freeze();
            Write(picture, Path.Combine(output, $"notes-{name}-{theme}{(Loc.IsEnglish ? "-en" : "")}.png")); Console.WriteLine($"notes {name} {theme}: {frame.ActualHeight:0}");
            try { window.Close(); } catch (ArgumentOutOfRangeException) { }
        }
    }
}
