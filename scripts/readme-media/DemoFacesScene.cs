using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The pictures the settings' demonstrations show on their small desktop (src/BrimDeck/Assets/Demos/zh and en, DemoPictures): the
// collapsed island and the panel's pages, taken from the panel itself with the README's invented data and BrimDeck's own default
// settings. The applications in them are no real products and the same in both languages: the chat that sends the notices
// (DemoFaces.Notices.cs) and the player of the music. Only what the island holds is taken: its surface, outline, light and motion
// are drawn by the demonstration, with the panel's own code. Take them again after a change to these pages, once for each language:
//   ReadmeMedia src/BrimDeck/Assets/Demos/zh zh-CN demo-faces
//   ReadmeMedia src/BrimDeck/Assets/Demos/en en-US demo-faces
// Each group of demonstrations takes its own (DemoFaces.<group>.cs) and lists them in faces-<group>.json; "demo-faces-<group>" takes
// one group alone.
internal sealed partial class Renderer
{
    private readonly SortedDictionary<string, object> _faces = [];

    private async Task DemoFacesScene()
    {
        Program.SetProperty(app, "Exiting", true); DemoOffline();
        await ReadmeData();
        // The README's song comes from a player its readers know; here the music page names none.
        var readme = _track; _track = _track with { Source = Loc.T("音乐播放器", "Music player") };
        try
        {
            foreach (var (group, take) in new (string, Func<Task>)[] { ("common", DemoFacesCommon), ("island", DemoFacesIsland), ("content", DemoFacesContent), ("notices", DemoFacesNotices), ("window", DemoFacesWindow) })
            {
                if (!scenes.Contains("demo-faces") && !scenes.Contains("demo-faces-" + group)) continue;
                _faces.Clear(); await DemoFresh(); await take();
                if (_faces.Count > 0) File.WriteAllText(Path.Combine(output, $"faces-{group}.json"), JsonSerializer.Serialize(_faces, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        finally { _track = readme; }
    }

    // The weather page neither looks for this PC nor asks a source for its weather: these pictures ship with BrimDeck.
    private static void DemoOffline() => Type.GetType("BrimDeck.WeatherData, BrimDeck")!.GetProperty("Offline", Program.Any)!.SetValue(null, true);

    // What every group uses: the island at rest in each form, and the usage page.
    private async Task DemoFacesCommon()
    {
        await DemoFace("notch", 4);
        _settings.Style = CompactStyle.Capsule; Refresh(); await DemoFace("capsule", 4);
        _settings.Style = CompactStyle.Notch;
        // Off the screen's top edge the panel has a little more room above its header.
        foreach (var (edge, name) in new[] { (ScreenEdge.Bottom, "usage-off"), (ScreenEdge.Top, "usage") })
        {
            _settings.NotchEdge = edge; Refresh(); await DemoPage(DeckPage.Usage); SetSyncRing(.4); await DemoFace(name, 2); _deck.SetExpanded(false, true);
        }
    }

    // BrimDeck as it is when it is new, with three applications and nothing playing, whatever was set before.
    private async Task DemoFresh()
    {
        _deck.SetExpanded(false, true);
        var fresh = BuildSettings(); var usual = new DeckSettings();
        fresh.Apps = [fresh.Apps[0], fresh.Apps[1], fresh.Apps[3]];
        (fresh.Width, fresh.Height, fresh.MusicWidth, fresh.MusicHeight, fresh.MusicText, fresh.MonitorTemperatures) = (usual.Width, usual.Height, usual.MusicWidth, usual.MusicHeight, usual.MusicText, usual.MonitorTemperatures);
        (fresh.NotchWeather, fresh.CapsuleWeather) = (usual.NotchWeather, usual.CapsuleWeather);
        (fresh.WeatherCities, fresh.WeatherSelected) = (_settings.WeatherCities, _settings.WeatherSelected); fresh.Weather.LocationChosen = true;
        foreach (var property in typeof(DeckSettings).GetProperties(BindingFlags.Instance | BindingFlags.Public)) if (property is { CanRead: true, CanWrite: true } && property.GetIndexParameters().Length == 0) property.SetValue(_settings, property.GetValue(fresh));
        _settings.Animations = false;
        Program.SetProperty(_deck, "ReadingShown", Activator.CreateInstance(Type.GetType("BrimDeck.WeatherLive+Reading, BrimDeck")!, [Loc.T("西湖区 · 杭州市", "Mission · San Francisco · California"), 21.0, (double?)21.0, (int?)2, true, DateTimeOffset.UtcNow]));
        DemoMusic(null); Refresh(); await Settle();
    }

    // What is playing; null for nothing.
    private void DemoMusic(MediaTrack? track)
        => Program.Call(_deck, "ApplyMediaUpdate", [typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool)], track, track is null ? new List<MediaTrack>() : [track], track is null ? null : _cover, false);

    // Opens the panel on a page.
    private async Task DemoPage(DeckPage page) { SelectPage(page); Refresh(); await Settle(); _deck.SetExpanded(true, true); await Settle(); }

    // The island's content as it is now, upright and without the surface under it, at so many times its size: the collapsed row at
    // 4, which the demonstrations show close, the panel at 2.
    private async Task DemoFace(string name, double scale)
    {
        await Settle(); await DemoReady(scale);
        var picture = DemoTake(scale, out var size); Write(picture, Path.Combine(output, name + ".png"));
        _faces[name] = new { w = size.Width, h = size.Height };
        Console.WriteLine($"{name}: {size.Width} x {size.Height}");
    }

    // The same with a part that moves: pose shows each moment, and what differs between them becomes the picture's film
    // (DemoPictures.Film) on a sheet of its own. rate: frames a second. once: it ends on its last frame rather than starting over.
    private async Task DemoFilm(string name, double scale, int frames, double rate, Func<double, Task> pose, bool once = false)
    {
        await Settle(); await DemoReady(scale);
        var taken = new List<byte[]>(); int w = 0, h = 0; var size = new Size();
        for (int i = 0; i < frames; i++)
        {
            await pose(i / rate); DemoClock(); _stage.UpdateLayout(); RefreshLabels.Invoke(null, [_stage, 0d]); _stage.UpdateLayout();
            var picture = DemoTake(scale, out size); (w, h) = (picture.PixelWidth, picture.PixelHeight);
            var pixels = new byte[w * h * 4]; picture.CopyPixels(pixels, w * 4, 0); taken.Add(pixels);
        }
        int left = w, top = h, right = -1, bottom = -1;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            { int at = (y * w + x) * 4; int first = BitConverter.ToInt32(taken[0], at); if (taken.All(pixels => BitConverter.ToInt32(pixels, at) == first)) continue; left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
        if (right < 0) throw new InvalidOperationException($"Nothing moves in {name}.");
        // A clear pixel all around, so that the part's edge stays soft when it is scaled.
        left = Math.Max(0, left - 1); top = Math.Max(0, top - 1); right = Math.Min(w - 1, right + 1); bottom = Math.Min(h - 1, bottom + 1);
        int fw = right - left + 1, fh = bottom - top + 1, columns = Math.Max(1, Math.Min(frames, 4096 / fw)), rows = (frames + columns - 1) / columns; var sheet = new byte[columns * fw * rows * fh * 4];
        for (int i = 0; i < frames; i++) for (int y = 0; y < fh; y++) Array.Copy(taken[i], ((top + y) * w + left) * 4, sheet, ((i / columns * fh + y) * columns * fw + i % columns * fw) * 4, fw * 4);
        for (int y = top; y <= bottom; y++) Array.Clear(taken[0], (y * w + left) * 4, fw * 4);
        BitmapSource Made(byte[] pixels, int wide, int high) => BitmapSource.Create(wide, high, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, pixels, wide * 4);
        Write(Made(taken[0], w, h), Path.Combine(output, name + ".png")); Write(Made(sheet, columns * fw, rows * fh), Path.Combine(output, name + ".0.png"));
        _faces[name] = new { w = size.Width, h = size.Height, films = new[] { new { x = left / scale, y = top / scale, w = fw / scale, h = fh / scale, frames, columns, rate, once } } };
        Console.WriteLine($"{name}: {size.Width} x {size.Height}, {frames} frames of {fw} x {fh} pixels");
    }

    private async Task DemoReady(double scale)
    {
        var content = (FrameworkElement)_deck.FindName("IslandContent")!;
        // On a clear ground the panel draws its text in gray, as it does over a see-through surface.
        content.SetValue((DependencyProperty)Type.GetType("BrimDeck.TextClarity, BrimDeck")!.GetField("ClearTypeProperty", Program.Any)!.GetValue(null)!, false); TextOptions.SetTextRenderingMode(content, TextRenderingMode.Grayscale);
        UseScale(scale); await Settle();
        DemoClock(); UseScale(scale); _stage.UpdateLayout(); RefreshLabels.Invoke(null, [_stage, 0d]); _stage.UpdateLayout();
    }

    private BitmapSource DemoTake(double scale, out Size size)
    {
        var layer = (FrameworkElement)_deck.FindName("ContentLayer")!; size = new Size(layer.ActualWidth, layer.ActualHeight);
        var picture = new RenderTargetBitmap((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(layer); picture.Freeze();
        return picture;
    }

    // Four minutes past three, whenever the pictures are taken.
    private void DemoClock()
    {
        Program.SetProperty(_deck.FindName("ClockLabel")!, "Text", "15:04");
        if (Program.Field(_deck, "_compactClock") is { } clock) Program.SetProperty(clock, "Time", new DateTime(2026, 11, 24, 15, 4, 0));
    }
}
