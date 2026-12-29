using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// Two profiles that show different applications of the AI usage (UsageColumn): the panel of each, expanded and collapsed, the second
// one's as a display that shows another profile than the one in use has it, and the settings' list with either in use. For checking,
// not for the README.
internal sealed partial class Renderer
{
    private async Task UsageColumnsScene()
    {
        _settings.Animations = false; _settings.NotchClock = _settings.NotchMusic = _settings.NotchMonitor = false;
        _settings.Normalize(); Profiles.Keep(_settings);
        var second = Profiles.Duplicate(_settings, _settings.CurrentProfile, "second"); _settings.Profiles.Add(second); _settings.Normalize();
        // The one in use: three applications in another order; the second: two of them.
        var apps = _settings.Apps;
        _settings.UsageColumns = UsageColumn.Each([apps[2], apps[0], apps[1]]); // The fourth is listed hidden.
        var other = Profiles.For(_settings, second.Id); other.UsageColumns = UsageColumn.Each([apps[0], apps[1]]);
        var stored = Profiles.Store(_settings, second.Id, other); stored.Normalize(); Profiles.Keep(stored);
        Use(stored);
        await Panels("columns-first"); await List("columns-first");
        // The panel of a display with the second profile, while the first stays in use.
        _deck.Profile = second.Id; await Panels("columns-second-display"); _deck.Profile = null;
        Use(Profiles.Switch(_settings, second.Id));
        await Panels("columns-second"); await List("columns-second");

        void Use(DeckSettings settings)
        {
            _settings = settings; Program.SetProperty(app, "Settings", settings);
            ((Dictionary<Guid, DeckSettings>)Program.Field(app, "_profileSettings")!).Clear();
        }
        async Task Panels(string name)
        {
            foreach (var open in new[] { true, false })
            {
                Refresh(); SelectPage(DeckPage.Usage); _deck.SetSnapshots(Snapshots()); _deck.SetExpanded(open, true);
                await Settle(); _deck.RenderCompact(); _deck.RenderUsage(); await Settle();
                Write(Capture(2), Path.Combine(output, name + (open ? "-open.png" : "-row.png"))); Console.WriteLine(name + (open ? "-open" : "-row"));
            }
        }
        async Task List(string name)
        {
            const double width = 960, height = 700, scale = 1.5;
            var window = new SettingsWindow(app); window.Go(new(BrimDeck.SettingsPage.Usage));
            var root = window.RootVisual; var resources = window.Resources; window.Content = null; root.Resources = resources;
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
            root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height));
            await Settle(); root.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(root); bitmap.Freeze(); Write(bitmap, Path.Combine(output, name + "-list.png")); Console.WriteLine(name + "-list");
            try { window.Close(); } catch (ArgumentOutOfRangeException) { }
        }
    }
}
