using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The pictures on the settings' cards that show the panel on a desktop (src/BrimDeck/Assets/Previews/zh and en, DesktopPreview): the
// music page's backdrops, collapsed and expanded, and the three collapsed styles. Each is the panel itself with the README's invented
// song and BrimDeck's own effects, with its surface, outline and shadow, on a clear ground; the desktop is drawn behind it where it is
// shown. Take them again after a change to the panel, once for each language:
//   ReadmeMedia src/BrimDeck/Assets/Previews/zh zh-CN settings-cards
//   ReadmeMedia src/BrimDeck/Assets/Previews/en en-US settings-cards
internal sealed partial class Renderer
{
    private const double CardWide = 460;
    private async Task SettingsCardsScene()
    {
        Program.SetProperty(app, "Exiting", true); DemoOffline(); await DemoFresh();
        // The four applications the theme cards show, and the pages that have a place in the narrow panel.
        _settings.Apps = BuildSettings().Apps; _settings.NoticesPage = _settings.AgendaPage = false;
        (_settings.MusicWidth, _settings.MusicHeight) = _english ? (520, 222) : (CardWide, 212); _settings.MusicLyricsLayout = MusicLyricsLayout.Columns; _settings.MusicPageCover = _settings.LyricsEnabled = true;
        _settings.MusicText = CompactMusicText.Title; _settings.MusicTitleAutoWidth = false;
        // The English words are longer: the panel and the title's column as a user drags them wider, so that neither the title nor the line being sung is cut off. The
        // card shows the panel as wide as the other language's.
        if (_english) Program.SetField(_deck, "_musicInfoShare", .47);

        // The song's cover for the font's preview, which draws the row itself.
        Write(Cover(80, 80), Path.Combine(output, "cover.png"));
        CardParts("Music", "Equalizer", "Media", "AutoWidth"); _settings.Style = CompactStyle.Notch;
        // The first opening lays the page out twice, and what it draws then is cut off; nor is the shadow whole
        // before it has been drawn once at the pictures' scale. All of it is done once before any picture is taken.
        await CardMusic(MusicBackdrop.Glow, "");
        foreach (var backdrop in new[] { MusicBackdrop.None, MusicBackdrop.Cover, MusicBackdrop.Glow }) await CardMusic(backdrop, backdrop.ToString().ToLowerInvariant());

        // The styles as they are without music: no backdrop behind the row and no progress on the indicator.
        CardParts("Summary", "Clock", "AutoWidth"); _settings.MusicBackdrop = _settings.MusicCompactBackdrop = MusicBackdrop.None; _deck.SetExpanded(false, true); DemoMusic(null);
        foreach (var style in Enum.GetValues<CompactStyle>())
        {
            _settings.Style = style; Refresh(); await Settle();
            await CardPicture("style-" + style.ToString().ToLowerInvariant(), CardSize("StyleZoom"));
        }
    }

    // The sizes the cards show the pictures at.
    private static double CardSize(string name) => (double)Type.GetType("BrimDeck.DesktopPreview, BrimDeck")!.GetField(name, Program.Any)!.GetValue(null)!;

    // What the collapsed row holds: only these parts.
    private void CardParts(params string[] parts)
    {
        foreach (var form in new[] { "Notch", "Capsule" })
            foreach (var part in typeof(DeckSettings).GetProperties().Where(part => part.Name.StartsWith(form) && part.PropertyType == typeof(bool) && part.CanWrite))
                part.SetValue(_settings, parts.Contains(part.Name[form.Length..]));
    }

    // The collapsed row and the open page with a backdrop, 82 seconds into the song. An empty name takes no picture.
    private async Task CardMusic(MusicBackdrop backdrop, string name)
    {
        _settings.MusicBackdrop = _settings.MusicCompactBackdrop = backdrop; _deck.SetExpanded(false, true); Refresh();
        DemoMusic(_track with { ReportedPosition = TimeSpan.FromSeconds(82), PositionAt = DateTimeOffset.UtcNow, Rate = .01 }); await Settle();
        var wash = _deck.GetType().GetMethod("SyncMusicWash", Program.Any)!; wash.Invoke(_deck, [.. wash.GetParameters().Select(one => one.HasDefaultValue ? one.DefaultValue : false)]); await Settle();
        await CardPicture(name.Length == 0 ? "" : "closed-" + name, CardSize("ClosedZoom"));
        SelectPage(DeckPage.Music); _deck.SetExpanded(true, true); await Settle(); await Settle(); DemoVolume();
        await CardPicture(name.Length == 0 ? "" : "open-" + name, CardSize("OpenZoom") * CardWide / _settings.MusicWidth);
    }

    // The panel with its shadow, from the screen's edge down, as large as the card shows it (zoom) at DesktopPreview.Detail pixels a
    // DIP. It is drawn at four times its size and brought down, so its small words keep their shapes.
    private async Task CardPicture(string name, double zoom)
    {
        const double drawn = 4;
        await DemoReady(drawn); Equalizer(1.3); if (name.Length == 0) return;
        // Below the stage as well, where the shadow of a row without a backdrop ends.
        int w = (int)Math.Ceiling(_stage.ActualWidth * drawn), h = (int)Math.Ceiling((_stage.ActualHeight + 40) * drawn), left = w, right = -1, bottom = -1;
        var taken = new RenderTargetBitmap(w, h, 96 * drawn, 96 * drawn, PixelFormats.Pbgra32); taken.Render(_stage);
        var pixels = new byte[w * h * 4]; taken.CopyPixels(pixels, w * 4, 0);
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int at = (y * w + x) * 4;
            // The clear areas that only take the pointer.
            if (pixels[at + 3] <= 2) Array.Clear(pixels, at, 4); else { left = Math.Min(left, x); right = Math.Max(right, x); bottom = y; }
        }
        var whole = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        // Even on both sides of the island, so the picture's middle is the island's.
        var island = (FrameworkElement)_deck.FindName("Island")!; double middle = island.TranslatePoint(new Point(island.ActualWidth / 2, 0), _stage).X * drawn;
        double half = Math.Max(middle - left, right + 1 - middle), scale = zoom * CardSize("Detail") / drawn;
        int wide = 2 * (int)Math.Ceiling(half * scale), high = (int)Math.Ceiling((bottom + 1) * scale);
        var drawing = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
        using (var context = drawing.RenderOpen()) context.DrawImage(whole, new Rect(wide / 2d - middle * scale, 0, w * scale, h * scale));
        var picture = new RenderTargetBitmap(wide, high, 96, 96, PixelFormats.Pbgra32); picture.Render(drawing); picture.Freeze();
        Write(picture, Path.Combine(output, name + ".png")); Console.WriteLine($"{name}: {wide} x {high}, island {island.ActualWidth:0.#} x {island.ActualHeight:0.#}");
    }
}
