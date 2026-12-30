using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The settings window as it opens on a page, for checking, not for the README; runs only when named (settings-window). What to
// draw is asked for in BRIMDECK_SETTINGS_SHOTS, separated by semicolons: page[/below][#section], then light or dark, the width, and
// the height or "tall" (as high as the whole page), each optional after a comma: "Look,light,1080,780;Controls/pages,dark,840,tall".
// "all" draws every page. "row=id" goes to a row; "find=words" types them into the search field. "demo=name[/argument][@row][:choice[:step[:seconds]]]"
// in place of the page draws a demonstration's dialog at a step (counted from 1), without a choice one picture of all its choices' steps;
// the name is a row's demonstration or a section's. BRIMDECK_DEMO_WIDTH: the stage's width, as a smaller screen would have it (480 to 880).
internal sealed partial class Renderer
{
    // What the pages that read something show in every picture and timing.
    private void SettingsWindowData()
    {
        // The applications' and tools' icons come from the notices.
        if (Program.GetProperty(app, "Notices") is null) Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        // Nothing is located or fetched for the weather page.
        Type.GetType("BrimDeck.WeatherData, BrimDeck")!.GetProperty("Offline", Program.Any)!.SetValue(null, true);
        // The planner's calendars as in China, whatever the time zone of this PC.
        DeckTime.Use("China Standard Time"); BrimDeck.Core.Agenda.AgendaLocale.Use(_settings, "CN");
        // The rows under it show only while it does something.
        _settings.Idle = IdleBehavior.Fade;
    }

    private async Task SettingsWindowScene()
    {
        _settings.Animations = false;
        SettingsWindowData();
        string asked = Environment.GetEnvironmentVariable("BRIMDECK_SETTINGS_SHOTS") is { Length: > 0 } given ? given : "all";
        foreach (var shot in asked.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = shot.Split(',', StringSplitOptions.TrimEntries);
            var theme = parts.Contains("dark") ? SettingsTheme.Dark : SettingsTheme.Light;
            var sizes = parts.Skip(1).Select(part => double.TryParse(part, out var number) ? number : 0).Where(number => number > 0).ToList();
            if (parts[0].StartsWith("demo=")) { await SettingsDemoShot(parts[0][5..], theme); continue; }
            double width = sizes.Count > 0 ? sizes[0] : 1040, height = sizes.Count > 1 ? sizes[1] : 780;
            string? row = parts.FirstOrDefault(part => part.StartsWith("row="))?[4..], find = parts.FirstOrDefault(part => part.StartsWith("find="))?[5..];
            foreach (var name in parts[0] == "all" ? Enum.GetNames<BrimDeck.SettingsPage>() : [parts[0]])
            {
                var place = name.Split('#')[0].Split('/', 2);
                await SettingsWindowShot(new(Enum.Parse<BrimDeck.SettingsPage>(place[0]), name.Contains('#') ? name.Split('#')[1] : null, place.Length > 1 ? place[1] : null, row), theme, width, height, parts.Contains("tall"), find);
            }
        }
    }

    private async Task SettingsWindowShot(SettingsPlace place, SettingsTheme theme, double width, double height, bool tall, string? find = null, string? called = null, Action<SettingsWindow>? prepare = null, Action<Visual>? drawn = null)
    {
        const double scale = 1.5;
        _settings.Theme = theme;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var window = new SettingsWindow(app); prepare?.Invoke(window);
        long opened = clock.ElapsedMilliseconds; clock.Restart();
        prepare?.Invoke(window); window.Go(place); long built = clock.ElapsedMilliseconds;
        var root = window.RootVisual; var resources = window.Resources; window.Content = null; root.Resources = resources;
        // The font the window passes on to its lists and buttons.
        System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily);
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        // Taken out of its window, the content no longer inherits the window's font.
        System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily);
        void Lay() { root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout(); }
        Lay(); await Settle();
        // What a page reads away from the UI thread arrives a little later.
        if (prepare is not null) { await Task.Delay(120); await Settle(); }
        Program.Call(window, "RefreshRows", []); Lay();
        var scroll = (ScrollViewer)Program.Field(window, "_scroll")!;
        if (tall) { height = Math.Min(9000, height + scroll.ScrollableHeight + 2); Lay(); await Settle(); Lay(); }
        if (place.Section is not null || place.Row is not null) { window.Go(place); await Settle(); Lay(); }
        if (find is not null) { ((TextBox)Program.Field(window, "_searchBox")!).Text = find; Lay(); await Settle(); Lay(); }
        // What a picture is to show changed once the page is laid out.
        if (drawn is not null) { drawn(root); Lay(); }
        string name = called is not null ? called + (Loc.IsEnglish && !called.EndsWith("-en") ? "-en" : "") : $"{place.Page}{(place.Sub is null ? "" : "-" + string.Concat(place.Sub.Split(Path.GetInvalidFileNameChars())))}{(place.Section is null ? "" : "-" + place.Section)}{(place.Row is null ? "" : "-" + place.Row)}{(find is null ? "" : "-find")}-{(theme == SettingsTheme.Dark ? "dark" : "light")}-{width}{(tall ? "-tall" : "")}{(Loc.IsEnglish ? "-en" : "")}";
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze(); Write(bitmap, Path.Combine(output, name + ".png"));
        Console.WriteLine($"{name}: window {opened} ms, page {built} ms, {height:0} high");
        // Anything wider than the page is cut off or pushes its neighbours.
        foreach (var element in Wider(scroll)) Console.WriteLine("  too wide: " + element);
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    private async Task SettingsDemoShot(string asked, SettingsTheme theme)
    {
        const double scale = 1.5;
        _settings.Theme = theme;
        var parts = asked.Split(':'); var whose = parts[0].Split('@', 2); var place = whose[0].Split('/', 2); string? id = whose.Length > 1 ? whose[1] : null; string name = place[0]; string? argument = place.Length > 1 ? place[1] : null;
        double Part(int index, double otherwise) => parts.Length > index ? double.Parse(parts[index], System.Globalization.CultureInfo.InvariantCulture) : otherwise;
        var window = new SettingsWindow(app);
        object? Get(object target, string property) => target.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(target);
        var row = ((System.Collections.IDictionary)Program.Field(window, "_rows")!).Values.Cast<object>().FirstOrDefault(row => Get(row, "DemoShown") is ValueTuple<string, string?> shown && shown.Item1 == name && (argument is null || shown.Item2 == argument) && (id is null || (string)Get(row, "Id")! == id));
        // Closed however this ends: the window listens to the application until it is.
        // A section's demonstration is about no row.
        try { if (row is null && !SectionDemos(window).Contains(name)) Console.WriteLine($"neither a row nor a section shows the demonstration {asked}"); else await Draw(row); }
        finally { try { window.Close(); } catch (ArgumentOutOfRangeException) { } }

        async Task Draw(object? row)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var view = window.GetType().GetMethod("ViewDemo", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [name, argument ?? (row is null ? null : ((ValueTuple<string, string?>)Get(row, "DemoShown")!).Item2), row, () => { }, double.TryParse(Environment.GetEnvironmentVariable("BRIMDECK_DEMO_WIDTH"), out var asWide) ? asWide : 0d])!;
            long made = clock.ElapsedMilliseconds;
            var frame = (FrameworkElement)Get(view, "Frame")!; var stage = (FrameworkElement)Get(view, "Stage")!; frame.Resources = window.Resources;
            TextOptions.SetTextFormattingMode(frame, TextFormattingMode.Ideal);
            var options = ((System.Collections.IEnumerable)Get(Program.Field(view, "_demo")!, "Options")!).Cast<object>().ToList();
            double worst = 0; string slowest = "";
            async Task<BitmapSource> Picture(int option, int step, double seconds, bool whole)
            {
                void Lay() { frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); frame.Arrange(new Rect(frame.DesiredSize)); frame.UpdateLayout(); }
                clock.Restart(); view.GetType().GetMethod("Show", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(view, [step, seconds]); Lay();
                if (clock.Elapsed.TotalMilliseconds > worst) { worst = clock.Elapsed.TotalMilliseconds; slowest = $"{option + 1}:{step + 1}"; }
                await Settle(); view.GetType().GetMethod("Show", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(view, [step, seconds]); Lay();
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(frame.ActualWidth * scale), (int)Math.Ceiling(frame.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(frame); bitmap.Freeze(); if (whole) return bitmap;
                var at = stage.TranslatePoint(new Point(0, 0), frame);
                return new CroppedBitmap(bitmap, new Int32Rect((int)(at.X * scale), (int)(at.Y * scale), (int)(stage.ActualWidth * scale), (int)(stage.ActualHeight * scale)));
            }
            void Choose(int option) => view.GetType().GetMethod("Choose")!.Invoke(view, [option]);
            List<object> Steps(int option) => [.. ((System.Collections.IEnumerable)Get(options[option], "Steps")!).Cast<object>()];
            string file = $"demo-{asked.Replace('/', '-').Replace(':', '-').Replace('@', '-')}-{(theme == SettingsTheme.Dark ? "dark" : "light")}{(Loc.IsEnglish ? "-en" : "")}";
            if (parts.Length > 1)
            {
                int option = (int)Part(1, 1) - 1, step = (int)Part(2, 1) - 1; Choose(option);
                Write(await Picture(option, step, Part(3, (double)Get(Steps(option)[step], "Still")!), whole: true), Path.Combine(output, file + ".png"));
            }
            else
            {
                const double wide = 510, gap = 12, words = 34; double high = Math.Round(wide * stage.Height / stage.Width); int columns = Enumerable.Range(0, options.Count).Max(option => Steps(option).Count); double down = gap; var drawn = new DrawingVisual();
                using (var drawing = drawn.RenderOpen())
                {
                    double Say(string text, double x, double y, bool bold = false) { var said = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), 13, Brushes.Black, 1) { MaxTextWidth = bold ? columns * wide : wide }; drawing.DrawText(said, new Point(x, y)); return said.Height; }
                    columns = Math.Min(columns, 4); drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, columns * (wide + gap) + gap, 9000));
                    for (int option = 0; option < options.Count; option++)
                    {
                        Choose(option); var steps = Steps(option); down += Say($"{Get(options[option], "Name")} | {Get(options[option], "Note")}", gap, down, bold: true) + 6;
                        for (int step = 0; step < steps.Count; step++)
                        {
                            double x = gap + step % columns * (wide + gap), y = down + step / columns * (high + words);
                            drawing.DrawImage(await Picture(option, step, (double)Get(steps[step], "Still")!, whole: false), new Rect(x, y, wide, high)); Say($"{step + 1} {Get(steps[step], "Caption")}", x, y + high + 4);
                        }
                        down += (steps.Count + columns - 1) / columns * (high + words) + 4;
                    }
                }
                var sheet = new RenderTargetBitmap((int)(columns * (wide + gap) + gap), (int)(down + gap), 96, 96, PixelFormats.Pbgra32); sheet.Render(drawn); sheet.Freeze(); Write(sheet, Path.Combine(output, file + ".png"));
            }
            Console.WriteLine($"{file}: dialog {made} ms, slowest step {worst:0.0} ms ({slowest}), {frame.ActualWidth:0} by {frame.ActualHeight:0}");
        }
    }

    private static IEnumerable<string> Wider(ScrollViewer scroll)
    {
        var content = (FrameworkElement)scroll.Content; double right = Math.Min(scroll.ViewportWidth, 848) + .6; var found = new List<string>();
        void Walk(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                if (VisualTreeHelper.GetChild(parent, i) is not UIElement { IsVisible: var shown } child || child.Visibility != Visibility.Visible) continue;
                if (child is FrameworkElement { ActualWidth: > 0 } element && element.TranslatePoint(new Point(element.ActualWidth, 0), content).X > right && element is TextBlock or Button or Border { Background: not null })
                { found.Add($"{element.GetType().Name} {(element as TextBlock)?.Text} to {((FrameworkElement)element).TranslatePoint(new Point(((FrameworkElement)element).ActualWidth, 0), content).X:0}"); continue; }
                Walk(child);
            }
        }
        Walk(content);
        return found.Take(8);
    }
}
