using System.IO;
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
// "all" draws every page. "row=id" goes to a row; "find=words" types them into the search field.
internal sealed partial class Renderer
{
    // What the pages that read something show in every picture and timing.
    private void SettingsWindowData()
    {
        // Nothing is located or fetched for the weather page.
        Type.GetType("BrimDeck.WeatherData, BrimDeck")!.GetProperty("Offline", Program.Any)!.SetValue(null, true);
        // The planner's calendars as in China, whatever the time zone of this PC.
        DeckTime.Use("China Standard Time"); BrimDeck.Core.Agenda.AgendaLocale.Use(_settings, "CN");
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
            double width = sizes.Count > 0 ? sizes[0] : 1040, height = sizes.Count > 1 ? sizes[1] : 780;
            string? row = parts.FirstOrDefault(part => part.StartsWith("row="))?[4..], find = parts.FirstOrDefault(part => part.StartsWith("find="))?[5..];
            foreach (var name in parts[0] == "all" ? Enum.GetNames<BrimDeck.SettingsPage>() : [parts[0]])
            {
                var place = name.Split('#')[0].Split('/', 2);
                await SettingsWindowShot(new(Enum.Parse<BrimDeck.SettingsPage>(place[0]), name.Contains('#') ? name.Split('#')[1] : null, place.Length > 1 ? place[1] : null, row), theme, width, height, parts.Contains("tall"), find);
            }
        }
    }

    private async Task SettingsWindowShot(SettingsPlace place, SettingsTheme theme, double width, double height, bool tall, string? find = null, string? called = null, Action<SettingsWindow>? prepare = null)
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
        string name = called is not null ? called + (Loc.IsEnglish && !called.EndsWith("-en") ? "-en" : "") : $"{place.Page}{(place.Sub is null ? "" : "-" + string.Concat(place.Sub.Split(Path.GetInvalidFileNameChars())))}{(place.Section is null ? "" : "-" + place.Section)}{(place.Row is null ? "" : "-" + place.Row)}{(find is null ? "" : "-find")}-{(theme == SettingsTheme.Dark ? "dark" : "light")}-{width}{(tall ? "-tall" : "")}{(Loc.IsEnglish ? "-en" : "")}";
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze(); Write(bitmap, Path.Combine(output, name + ".png"));
        Console.WriteLine($"{name}: window {opened} ms, page {built} ms, {height:0} high");
        // Anything wider than the page is cut off or pushes its neighbours.
        foreach (var element in Wider(scroll)) Console.WriteLine("  too wide: " + element);
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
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
