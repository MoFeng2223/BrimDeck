using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The pictures of the demonstrations in SettingsDemos.Content.cs (DemoFacesScene).
internal sealed partial class Renderer
{
    private async Task DemoFacesContent()
    {
        await DemoRings(); await DemoFresh();
        await DemoHeat(); await DemoFresh();
        await DemoBars(); await DemoFresh();
        var cover = _cover;
        try { await DemoTracks(); }
        finally { _cover = cover; }
        await DemoFresh();
        await DemoSinging(); await DemoFresh();
        await DemoFiles();
    }

    // ---- Films of several parts ----
    // One moving part of a picture: where it is (DIPs from the picture's corner), its frames, and what shows each moment. Parts that
    // move at their own pace (the bars, a lyric, the progress) each have a sheet of their own.
    private sealed record DemoPart(Rect Where, int Frames, double Rate, Func<double, Task> Pose, bool Once = false);

    // As DemoFilm, for any number of parts. crop: the piece of the content to take, all of it by default.
    private async Task DemoFilms(string name, double scale, Rect? crop, params DemoPart[] parts)
    {
        await Settle(); await DemoReady(scale);
        BitmapSource Take()
        {
            DemoClock(); _stage.UpdateLayout(); RefreshLabels.Invoke(null, [_stage, 0d]); _stage.UpdateLayout();
            var whole = DemoTake(scale, out _);
            return crop is { } piece ? new CroppedBitmap(whole, new Int32Rect((int)Math.Round(piece.X * scale), 0, (int)Math.Round(piece.Width * scale), whole.PixelHeight)) : whole;
        }
        // Every part at its beginning.
        foreach (var part in parts) await part.Pose(0);
        var still = Take(); int w = still.PixelWidth, h = still.PixelHeight; var picture = new byte[w * h * 4]; still.CopyPixels(picture, w * 4, 0);
        BitmapSource Made(byte[] pixels, int wide, int high) => BitmapSource.Create(wide, high, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, pixels, wide * 4);
        var films = new List<object>();
        for (int index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            int x0 = Math.Max(0, (int)Math.Floor(part.Where.X * scale)), y0 = Math.Max(0, (int)Math.Floor(part.Where.Y * scale)), x1 = Math.Min(w, (int)Math.Ceiling(part.Where.Right * scale)), y1 = Math.Min(h, (int)Math.Ceiling(part.Where.Bottom * scale));
            var taken = new List<byte[]>();
            for (int i = 0; i < part.Frames; i++)
            {
                await part.Pose(i / part.Rate); var pixels = new byte[w * h * 4]; Take().CopyPixels(pixels, w * 4, 0); taken.Add(pixels);
            }
            int left = w, top = h, right = -1, bottom = -1;
            for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++)
            {
                int at = (y * w + x) * 4, first = BitConverter.ToInt32(taken[0], at);
                if (taken.All(pixels => BitConverter.ToInt32(pixels, at) == first)) continue;
                left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            }
            if (right < 0) throw new InvalidOperationException($"Nothing moves in part {index} of {name}.");
            left = Math.Max(0, left - 1); top = Math.Max(0, top - 1); right = Math.Min(w - 1, right + 1); bottom = Math.Min(h - 1, bottom + 1);
            int fw = right - left + 1, fh = bottom - top + 1, columns = Math.Max(1, Math.Min(part.Frames, 4096 / fw)), rows = (part.Frames + columns - 1) / columns; var sheet = new byte[columns * fw * rows * fh * 4];
            for (int i = 0; i < part.Frames; i++) for (int y = 0; y < fh; y++) Array.Copy(taken[i], ((top + y) * w + left) * 4, sheet, ((i / columns * fh + y) * columns * fw + i % columns * fw) * 4, fw * 4);
            for (int y = top; y <= bottom; y++) Array.Clear(picture, (y * w + left) * 4, fw * 4);
            WriteSheet(sheet, columns * fw, rows * fh, scale, Path.Combine(output, $"{name}.{index}.png"));
            films.Add(new { x = left / scale, y = top / scale, w = fw / scale, h = fh / scale, frames = part.Frames, columns, rate = part.Rate, once = part.Once });
            Console.WriteLine($"{name}: part {index}, {part.Frames} frames of {fw} x {fh} pixels");
        }
        Write(Made(picture, w, h), Path.Combine(output, name + ".png"));
        _faces[name] = new { w = w / scale, h = h / scale, films };
        Console.WriteLine($"{name}: {w / scale:0.##} x {h / scale:0.##}");
    }

    // A film's sheet holds a few inks at every strength, so 256 colors hold it at a quarter of the size. It always lies on the
    // demonstrations' black island, so each pixel takes the least opacity that looks the same there, which leaves one color where
    // there were many; the strengths are then told apart in as many steps as leave no more than 256. Below 32 steps it would show,
    // and the sheet keeps all its colors.
    private static void WriteSheet(byte[] pixels, int wide, int high, double scale, string path)
    {
        for (int steps = 256; steps >= 32; steps -= steps / 8)
        {
            var levels = new byte[256]; for (int i = 0; i < 256; i++) levels[i] = (byte)Math.Round(Math.Round(i * (steps - 1) / 255d) * 255 / (steps - 1));
            var known = new Dictionary<int, byte>(); var colors = new List<Color>(); var picture = new byte[wide * high]; bool fits = true;
            for (int i = 0; i < picture.Length && fits; i++)
            {
                int b = levels[pixels[i * 4]], g = levels[pixels[i * 4 + 1]], r = levels[pixels[i * 4 + 2]], a = Math.Max(b, Math.Max(g, r)), key = a == 0 ? 0 : a << 24 | r << 16 | g << 8 | b;
                if (!known.TryGetValue(key, out byte place))
                {
                    if (colors.Count == 256) { fits = false; break; }
                    byte Full(int value) => a == 0 ? (byte)0 : (byte)Math.Min(255, Math.Round(value * 255d / a));
                    known[key] = place = (byte)colors.Count; colors.Add(Color.FromArgb((byte)a, Full(r), Full(g), Full(b)));
                }
                picture[i] = place;
            }
            if (!fits) continue;
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(wide, high, 96 * scale, 96 * scale, PixelFormats.Indexed8, new BitmapPalette(colors), picture, wide)));
            using var stream = File.Create(path); encoder.Save(stream);
            Console.WriteLine($"{Path.GetFileName(path)}: {colors.Count} colors, {steps} steps"); return;
        }
        Write(BitmapSource.Create(wide, high, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, pixels, wide * 4), path);
    }

    // Where a part of the content lies, in DIPs from its corner.
    private Rect DemoPlace(object part)
    {
        var element = (FrameworkElement)part; var layer = (Visual)_deck.FindName("ContentLayer")!;
        return element.TransformToAncestor(layer).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
    }
    private static readonly Rect Everywhere = new(-1e4, -1e4, 2e4, 2e4);
    private static double Between(double from, double to, double share) => from + (to - from) * Math.Clamp(share, 0, 1);

    // ---- The quota rings ----
    // Some use of Claude in front of the camera: each frame is another reading of its quotas, as a day's readings
    // come in one after another. The rings themselves do not ease: the row takes each reading at once.
    private async Task DemoRings()
    {
        async Task Film(string name, double scale, double rate, params (double Five, double Week, double Model)[] stops)
        {
            // Wide enough for the widest figures: written in words, the quotas ask for a little more or less with each one.
            _settings.NotchAutoWidth = true; double wide = 0;
            foreach (var stop in stops) { DemoClaude(stop.Five, stop.Week, stop.Model); Refresh(); await Settle(); wide = Math.Max(wide, ((FrameworkElement)_deck.FindName("ContentLayer")!).ActualWidth); }
            _settings.NotchWidth = Math.Ceiling(wide) + (_settings.QuotaRingStyle == QuotaRingStyle.None ? 2 : 0); _settings.NotchAutoWidth = false; Refresh();
            await DemoFilms(name, scale, null, new DemoPart(Everywhere, (int)(stops.Length * 2 * rate), rate, t =>
            {
                // Each stop is a step of two seconds, reached in its first; a quota that was reset is empty at once. The moment between
                // two steps is still the first one's, which rests there when it is played alone.
                int at = Math.Max(0, (int)Math.Ceiling(t / 2 - 1e-6) - 1); var to = stops[at]; var from = at > 0 ? stops[at - 1] : to; double share = t - at * 2;
                double Use(double a, double b) => Math.Round(b < a ? b : Between(a, b, share));
                DemoClaude(Use(from.Five, to.Five), Use(from.Week, to.Week), Use(from.Model, to.Model)); Refresh(); return Task.CompletedTask;
            }, Once: true));
        }
        foreach (var style in new[] { QuotaRingStyle.Single, QuotaRingStyle.Nested, QuotaRingStyle.None })
        {
            // A figure of another width moves all that stands beside it, so the words change less often and take a smaller picture.
            bool words = style == QuotaRingStyle.None; _settings.QuotaRingStyle = style; await Film("ring-" + style.ToString().ToLowerInvariant(), words ? 3 : 4, words ? 4 : 10, (34, 58, 20), (62, 70, 28), (3, 70, 28));
        }
        _settings.QuotaRingStyle = QuotaRingStyle.Single;
        foreach (var left in new[] { false, true }) { _settings.QuotaRingRemaining = left; await Film(left ? "share-left" : "share-used", 4, 10, (0, 2, 0), (0, 50, 0), (0, 92, 0)); }
        _deck.SetSnapshots(Snapshots());
    }
    private void DemoClaude(double five, double week, double model)
    {
        var all = Snapshots(); var now = all[0].Quotas;
        all[0].Quotas = [now[0] with { UsedPercent = five }, now[1] with { UsedPercent = week }, new Quota("Fable · 每周", model, now[1].ResetAt, 10080)];
        _deck.SetSnapshots(all);
    }

    // ---- The processor's temperature ----
    // The processor and the memory among the collapsed readings, the temperature beside the usage, at the usual limits.
    private async Task DemoHeat()
    {
        _settings.NotchMonitor = true;
        _settings.CompactReadings =
        [
            new CompactReading { Item = CompactMonitorItems.Cpu, Figures = [CompactFigures.Usage, CompactFigures.Temperature], FiguresInLine = true }, new CompactReading { Item = CompactMonitorItems.Memory },
            .. CompactMonitor.Order.Where(item => item is not (CompactMonitorItems.Cpu or CompactMonitorItems.Memory)).Select(item => new CompactReading { Item = item, Visible = false })
        ];
        var usual = MonitorSample();
        void Feed(double degrees, double load)
        {
            var cpu = usual.Cpu.OrDefault!;
            Program.Call(_deck, "MonitorUpdated", [typeof(MonitorSnapshot)], usual with { Cpu = cpu with { Temperature = degrees, Cores = [.. cpu.Cores.Select(core => core with { Usage = load })] } });
        }
        Refresh(); Feed(62, .3); await Settle(); Feed(62, .3); await Settle();
        (double Degrees, double Load)[] stops = [(62, .3), (85, .58), (95, .72)];
        await DemoFilms("heat", 4, null, new DemoPart(Everywhere, 30, 5, t =>
        {
            int at = Math.Max(0, (int)Math.Ceiling(t / 2 - 1e-6) - 1); var to = stops[at]; var from = at > 0 ? stops[at - 1] : to; double share = t - at * 2;
            Feed(Math.Round(Between(from.Degrees, to.Degrees, share)), Between(from.Load, to.Load, share)); return Task.CompletedTask;
        }, Once: true));
    }

    // ---- The equalizer ----
    // The bars of so many seconds of a made-up song, by BrimDeck's own analysis of its sound (EqualizerSignal).
    private static double[][] DemoSound(EqualizerMode mode, int bars, double seconds, double rate)
    {
        const int hz = 48000, steps = 60; const double warm = 12; int length = (int)(seconds * hz), each = hz / steps, total = (int)Math.Round(seconds * steps), turns = (int)Math.Ceiling(warm / seconds) + 1;
        var song = DemoSong(length, hz); var signal = new EqualizerSignal(hz); var levels = new double[bars]; var frames = new List<double[]>(); var piece = new float[each];
        // The song goes round until the analysis knows its loudness; the last round is the one shown, so that it ends where it began.
        signal.Fill(levels, 0, mode);
        for (int step = 0; step < turns * total; step++)
        {
            double now = (step + 1) / (double)steps; int shown = step - (turns - 1) * total;
            for (int i = 0; i < each; i++) piece[i] = song[(int)(((long)step * each + i) % length)];
            signal.Push(piece, 1, now); signal.Advance(now);
            if (shown >= 0 && Math.Floor(shown * rate / steps + 1e-9) > Math.Floor((shown - 1) * rate / steps + 1e-9)) { signal.Fill(levels, now, mode); frames.Add([.. levels]); }
        }
        return [.. frames];
    }
    // Drums, a bass, chords and a tune at 120 beats a minute. What still sounds at the end rings on at the beginning.
    private static float[] DemoSong(int length, int hz)
    {
        const double beat = .5; var song = new double[length]; var random = new Random(7); int beats = (int)Math.Round(length / (hz * beat));
        void Add(double at, double lasts, Func<double, double> sound) { int start = (int)(at * hz); for (int i = 0; i < lasts * hz; i++) song[(start + i) % length] += sound(i / (double)hz); }
        static double Tone(double t, double f) => Math.Sin(2 * Math.PI * f * t);
        double[] bass = [55, 55, 65.4, 55, 49, 49, 73.4, 82.4], tune = [440, 523.3, 659.3, 587.3, 523.3, 784, 659.3, 440];
        for (int b = 0; b < beats; b++)
        {
            double at = b * beat;
            if (b % 2 == 0) Add(at, .3, t => .9 * Math.Exp(-t / .07) * Math.Sin(2 * Math.PI * (52 * t + 3.2 * (1 - Math.Exp(-t / .03)))));
            else Add(at, .25, t => Math.Exp(-t / .06) * (.35 * (random.NextDouble() * 2 - 1) + .3 * Tone(t, 190)));
            for (int half = 0; half < 2; half++)
            {
                double last = 0, loud = half == 0 ? .07 : .14, note = bass[(b * 2 + half) % 8], sung = tune[(b * 3 + half * 2) % 8];
                Add(at + half * beat / 2, .1, t => { double noise = random.NextDouble() * 2 - 1, high = noise - last; last = noise; return loud * Math.Exp(-t / .025) * high; });
                Add(at + half * beat / 2, .28, t => .28 * Math.Exp(-t / .16) * (Tone(t, note) + .4 * Tone(t, 2 * note) + .2 * Tone(t, 3 * note)));
                if ((b + half) % 3 != 2) Add(at + half * beat / 2, .5, t => .13 * Math.Min(1, t / .01) * Math.Exp(-t / .2) * (Tone(t, sung) + .5 * Tone(t, 2 * sung) + .3 * Tone(t, 4 * sung) + .15 * Tone(t, 7 * sung)));
            }
            if (b % 4 == 0) foreach (double f in new[] { 220d, 277.2, 329.6 }) Add(at, 1.8, t => .05 * Math.Min(1, t / .05) * Math.Exp(-t / .9) * (Tone(t, f) + .4 * Tone(t, 2 * f)));
        }
        return [.. song.Select(value => (float)(value * .5))];
    }
    private Func<double, Task> DemoBounce(string field, double[][] sound, double rate) => t =>
    {
        var equalizer = Program.Field(_deck, field)!; var levels = (double[])Program.Field(equalizer, "_levels")!; var now = sound[(int)Math.Round(t * rate) % sound.Length];
        for (int i = 0; i < levels.Length; i++) levels[i] = i < now.Length ? now[i] : 0;
        Program.SetProperty(equalizer, "Playing", true); Program.Call(equalizer, "Redraw", [typeof(bool)], true); return Task.CompletedTask;
    };
    // The row's bars while a song plays, for the pictures that are about something else: two seconds that go round.
    private DemoPart DemoRowBars(double left = 0)
    {
        const double rate = 15; var at = DemoPlace(Program.Field(_deck, "_compactEqualizer")!); at.Offset(-left, 0); at.Inflate(1, 1);
        return new(at, 30, rate, DemoBounce("_compactEqualizer", DemoSound(EqualizerMode.Flow, _settings.EqualizerBars, 2, rate), rate));
    }
    private async Task DemoBars()
    {
        DemoMusic(_track); Refresh(); await Settle();
        foreach (var mode in new[] { EqualizerMode.Flow, EqualizerMode.Spectrum })
        {
            const double rate = 30; var at = DemoPlace(Program.Field(_deck, "_compactEqualizer")!); at.Inflate(1, 1);
            await DemoFilms("bars-" + mode.ToString().ToLowerInvariant(), 4, null, new DemoPart(at, 120, rate, DemoBounce("_compactEqualizer", DemoSound(mode, _settings.EqualizerBars, 4, rate), rate)));
        }
    }

    // ---- The title and the lyric in the row ----
    // The row in three pieces (DemoRow): what stands left of the text, the text, and what stands right of it. When the text's room
    // changes, the two ends move apart as the row's own do (MainWindow.SlideCompactRow).
    private const double TextScale = 3;
    private async Task DemoTracks()
    {
        MediaTrack Song(MediaTrack track, string title, string lyric) => track with { Title = title, State = BrimDeck.Core.MediaState.Playing, EmbeddedLyrics = "[00:10.00]" + lyric, ReportedPosition = TimeSpan.FromSeconds(83), PositionAt = DateTimeOffset.UtcNow };
        async Task Play(MediaTrack track) { DemoMusic(track); Refresh(); await Settle(); await DemoReady(TextScale); }
        Rect Room() { var at = DemoPlace(Program.Field(_deck, "_compactMarquee")!); double left = Math.Round(at.X * TextScale) / TextScale; return new(left, 0, Math.Round(at.Right * TextScale) / TextScale - left, 32); }
        double Whole() => ((FrameworkElement)_deck.FindName("ContentLayer")!).ActualWidth;
        async Task Piece(string name, double left, double right, params DemoPart[] parts) => await DemoFilms(name, TextScale, new Rect(left, 0, right - left, 32), parts);
        // Words that do not fit are carried along by their own cycle: rest, glide, rest.
        async Task Words(string name)
        {
            var room = Room(); var title = Program.Field(_deck, "_compactMarquee")!; double overflow = (double)Program.Field(title, "_overflow")!;
            if (overflow <= 0) { await Piece(name, room.X, room.Right); return; }
            const double rate = 24; double glides = new MarqueeCycle(overflow, rate, 0, 0).GlideEnd; int frames = (int)Math.Ceiling((glides + .1) * rate);
            await Piece(name, room.X, room.Right, new DemoPart(Everywhere, frames, rate, t =>
            {
                var cycle = new MarqueeCycle((double)Program.Field(title, "_overflow")!, 24, (double)Program.GetProperty(title, "EdgeWidth")!, (double)Program.GetProperty(title, "EdgeStop")!);
                Program.Call(title, "Place", [typeof(MarqueeCycle), typeof(double)], cycle, Math.Min(t, cycle.GlideEnd)); return Task.CompletedTask;
            }, Once: true));
            Console.WriteLine($"{name}: {overflow:0.#} too long, glides until {glides:0.00} s");
        }

        string first = _track.Title, line = Loc.T("寄往没有地址的明天", "Sent without an address"), next = Loc.T("车窗外的云走得很慢", "Clouds drift past slowly");
        var playing = Song(_track, first, line); var other = Song(_other, _other.Title, next) with { Id = _track.Id, Source = _track.Source }; var cover = _cover;

        // Both ends, with the first song's cover and the next one's, and the lyric of each.
        _settings.MusicText = CompactMusicText.Lyrics; await Play(playing);
        var at = Room(); await Piece("row-left", 0, at.X); await Piece("row-right", at.Right, Whole(), DemoRowBars(at.Right)); await Piece("track-lyric", at.X, at.Right);
        _cover = DemoSecondCover(); await Play(other);
        at = Room(); await Piece("row-left-next", 0, at.X); await Piece("row-right-next", at.Right, Whole(), DemoRowBars(at.Right)); await Piece("track-lyric-next", at.X, at.Right);
        _settings.MusicText = CompactMusicText.Title; await Play(other); at = Room(); await Piece("track-title", at.X, at.Right);
        await DemoTrackNotice(other);

        // A short text and one that does not fit, in the fixed room and in a room of their own size.
        string lyricBrief = Loc.T("晚安", "Good night"), lyricLong = Loc.T("路灯一盏一盏亮起，替我数着回家的时间", "The lamps come on and count the hours"), titleLong = Loc.T("晚风邮局（海边音乐会现场版）", "Evening Post (Live)");
        foreach (var fits in new[] { false, true })
        {
            string end = fits ? "-fits" : ""; _settings.MusicTitleAutoWidth = _settings.MusicLyricAutoWidth = fits;
            _settings.MusicText = CompactMusicText.Lyrics; _cover = cover;
            await Play(Song(_track, first, lyricBrief)); await Words("lyric-brief" + end); await Play(Song(_track, first, lyricLong)); await Words("lyric-long" + end);
            _settings.MusicText = CompactMusicText.Title; await Play(Song(_track, titleLong, line)); await Words("title-long" + end);
            _cover = DemoSecondCover(); await Play(other); await Words("title-brief" + end);
        }
    }

    // The song as the island shows it on a track change: the notice's own content (IslandNotice), at the island's own width.
    private async Task DemoTrackNotice(MediaTrack track)
    {
        if (Program.GetProperty(app, "Notices") is null) Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        var window = (Window)Activator.CreateInstance(Type.GetType("BrimDeck.IslandNotice, BrimDeck")!, Program.Any, null, [_deck, app], null)!;
        var item = new AttentionItem
        {
            Lane = "main", Kind = AttentionKind.Track, Key = "track", Level = NoticeLevel.Plain, Duration = TimeSpan.FromSeconds(NoticeStyle.DefaultSeconds), Style = _settings.NoticeStyles.For(NoticeLevel.Plain),
            Payload = Activator.CreateInstance(Type.GetType("BrimDeck.TrackNoticeContent, BrimDeck")!, Program.Any, null, [track.Title, track.Artist, _cover], null)
        };
        Program.SetField(window, "_item", item);
        Program.Call(window, "Layout", [typeof(bool)], false); Program.Call(window, "Dress", []); Program.Call(window, "BuildContent", []);
        var content = (Canvas)Program.Field(window, "_content")!; var island = (Rect)Program.Field(window, "_island")!; var stage = (FrameworkElement)window.Content; var size = new Size(window.Width, window.Height);
        content.SetValue((DependencyProperty)Type.GetType("BrimDeck.TextClarity, BrimDeck")!.GetField("ClearTypeProperty", Program.Any)!.GetValue(null)!, false); TextOptions.SetTextRenderingMode(content, TextRenderingMode.Grayscale);
        Program.Call(window, "KeepAt", [typeof(double)], TextScale); VisualTreeHelper.SetRootDpi(window, new DpiScale(TextScale + .01, TextScale + .01)); VisualTreeHelper.SetRootDpi(window, new DpiScale(TextScale, TextScale));
        content.Opacity = 1; stage.Measure(size); stage.Arrange(new Rect(size)); stage.UpdateLayout(); await Settle(); RefreshLabels.Invoke(null, [stage, 0d]); stage.UpdateLayout();
        // Only the cover and the words: the surface under them is the demonstration's own.
        int left = (int)Math.Round(island.X * TextScale), top = (int)Math.Round(island.Y * TextScale), wide = (int)Math.Round(island.Width * TextScale), high = (int)Math.Round(island.Height * TextScale);
        var whole = new RenderTargetBitmap((int)Math.Ceiling(size.Width * TextScale), (int)Math.Ceiling(size.Height * TextScale), 96 * TextScale, 96 * TextScale, PixelFormats.Pbgra32); whole.Render(content);
        Write(new CroppedBitmap(whole, new Int32Rect(left, top, wide, high)), Path.Combine(output, "track-notice.png")); _faces["track-notice"] = new { w = island.Width, h = island.Height };
        Console.WriteLine($"track-notice: {island.Width} x {island.Height}");
        Program.SetField(window, "_item", null); window.Close();
    }

    // Another made-up cover, plain shapes in another colour.
    private static BitmapSource DemoSecondCover()
    {
        static SolidColorBrush Ink(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Ink(0x2F, 0x7A, 0x72), null, new Rect(0, 0, 512, 512));
            drawing.DrawRectangle(Ink(0x1B, 0x4A, 0x4E), null, new Rect(0, 256, 512, 256));
            drawing.DrawEllipse(Ink(0xF3, 0xE6, 0xC4), null, new Point(256, 256), 132, 132);
            drawing.DrawGeometry(Ink(0xD9, 0xA4, 0x5B), null, Geometry.Parse("M124,256 A132,132 0 0 0 388,256Z"));
        }
        var bitmap = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); bitmap.Freeze();
        return bitmap;
    }

    // ---- The lyrics on the music page ----
    // A line ends and the next one is sung, on the page's own animations (AnimationTime). The lines are four seconds apart; the one sung begins where the song
    // has it (ChineseLyrics), so the pictures of the page agree on what is sung when.
    // A line lit at once does not change any more after it has settled.
    private async Task DemoSinging()
    {
        // Room for the English titles and lines.
        if (_english) _settings.MusicWidth = 560;
        const double begins = 84, change = .6, length = 4.5, settled = 1.2, pace = 20, page = 30;
        string[] lines = [.. (_english ? EnglishLyrics : ChineseLyrics).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 10).Skip(7).Take(6).Select(line => line[10..])];
        string lyrics = string.Join("\n", lines.Select((line, i) => { double at = begins + 4 * (i - 2); return $"[{(int)at / 60:00}:{at % 60:00.00}]{line}"; }));
        MediaTrack At(double t) => _track with { EmbeddedLyrics = lyrics, Rate = 0, ReportedPosition = TimeSpan.FromSeconds(begins - change + t), PositionAt = DateTimeOffset.UtcNow };
        foreach (bool on in new[] { true, false })
        {
            _settings.Animations = false; _settings.MusicSimulatedKaraoke = on; DemoMusic(At(0)); Refresh(); await DemoPage(DeckPage.Music); DemoSpeaker(); await DemoReady(2);
            var view = DemoPlace(Program.Field(_deck, "_lyricView")!); var bars = DemoPlace(Program.Field(_deck, "_musicEqualizer")!); var seek = DemoPlace(Program.Field(_deck, "_musicSeek")!);
            Console.WriteLine($"lyrics {view}, bars {bars}, seek {seek}"); bars.Inflate(1, 1);
            var time = new AnimationTime(Dispatcher.CurrentDispatcher); _settings.Animations = true;
            void Bars(double shown) => ((UIElement)Program.Field(_deck, "_musicEqualizer")!).Opacity = shown;
            var bounce = DemoBounce("_musicEqualizer", DemoSound(EqualizerMode.Flow, _settings.MusicEqualizerBars, 2, page), page);
            async Task Sing(double t)
            {
                await time.At(t);
                // The bars stand among the lyrics and have a film of their own.
                Bars(0);
                Program.SetField(_deck, "_mediaTrack", At(t)); Program.Call(_deck, "UpdateMusicPosition", []);
                // The sweep stands where the song is, not where it has eased to since the last frame was taken.
                var current = Program.Field(_deck, "_lyricCurrent")!; Program.SetField(current, "_sweep", ((LyricSweep)Program.Field(current, "_karaoke")!).Sung); Program.Call(current, "MoveSweep", []);
            }
            Task Seek(double t) { Program.SetField(_deck, "_mediaTrack", At(t)); Program.Call(_deck, "UpdateMusicPosition", []); return Task.CompletedTask; }
            // The progress moves four times a second, as on the page.
            await DemoFilms(on ? "sing-words" : "sing-line", 2, null,
                new DemoPart(view, (int)Math.Round((on ? length : settled) * pace), pace, Sing, Once: true),
                new DemoPart(bars, 60, page, t => { Bars(1); return bounce(t); }),
                new DemoPart(new Rect(0, seek.Y - 4, _settings.MusicWidth, seek.Height + 30), (int)Math.Round(length * 4), 4, Seek, Once: true));
            time.Dispose(); _settings.Animations = false; _deck.SetExpanded(false, true); DemoMusic(null); await Settle();
        }
    }

    // The speaker as it is while a player can be heard: the invented one has no volume to read, which shows as muted.
    private void DemoSpeaker()
    {
        Program.SetField(_deck, "_volumeLevel", (float?).6f); Program.Call(_deck, "PaintVolumeIcon", [typeof(float), typeof(bool)], .6f, true);
        var speaker = (UIElement)Program.Field(_deck, "_musicVolume")!; speaker.IsEnabled = true; speaker.Opacity = 1;
    }

    // ---- The file transfer ----
    // The files' icons as the demonstrations' desktop draws a document (DemoInk.File), beside the pointer and in the folder too, not
    // the icons of whatever is installed where the pictures are taken.
    private static void DemoPapers(IEnumerable<TransferFile> files)
    {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen()) Type.GetType("BrimDeck.DemoInk, BrimDeck")!.GetMethod("File", Program.Any)!.Invoke(null, [drawing, new Rect(20, 9, 88, 110)]);
        var icon = new RenderTargetBitmap(128, 128, 96, 96, PixelFormats.Pbgra32); icon.Render(visual); icon.Freeze();
        var type = Type.GetType("BrimDeck.ShelfFiles, BrimDeck")!; var paths = files.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[] { "Icons", "Larges" })
            foreach (System.Collections.DictionaryEntry known in (System.Collections.IDictionary)type.GetField(name, Program.Any)!.GetValue(null)!)
                if (paths.Contains(known.Key is ValueTuple<string, int> large ? large.Item1 : (string)known.Key)) known.Value!.GetType().GetField("Image")!.SetValue(known.Value, icon);
    }
    private async Task DemoFiles()
    {
        var data = (ShelfData)_shelf.GetType().GetProperty("Data", Program.Any)!.GetValue(_shelf)!; TransferFile[] all = [.. data.Files];
        // The desktop's date, whatever day the pictures are taken on.
        for (int i = 0; i < all.Length; i++) File.SetLastWriteTime(all[i].Path, new DateTime(2026, 11, 24, 14, 40, 0).AddHours(-2 * i));
        // Each file's facts are kept for a moment (ShelfFiles.Facts).
        await Task.Delay(800);
        void Keep(IEnumerable<TransferFile> files) { data.Files.Clear(); data.Files.AddRange(files); }
        Border Row(TransferFile file)
        {
            var row = ((System.Collections.IDictionary)Program.Field(_deck, "_shelfRows")!)[file.Id]!;
            return (Border)row.GetType().GetField("Item1")!.GetValue(row)!;
        }
        try
        {
            TransferFile[] three = [all[0], all[5], all[3]];
            async Task Page() { await DemoPage(DeckPage.Clipboard); Program.Call(_deck, "RenderShelf", [typeof(bool)], false); await DemoReady(2); await Settle(); DemoPapers(three); Program.Call(_deck, "RenderShelf", [typeof(bool)], false); await Settle(); }
            Keep(three); await Page();
            Console.WriteLine($"files: {string.Join(" | ", three.Select(file => DemoPlace(Row(file)).ToString()))}");
            var row = Row(three[0]); var at = DemoPlace(row);
            void Pointer(bool enters) => row.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = enters ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });
            // The row under the pointer, from when it arrives (SettingsDemos.Content.cs) until the drag begins.
            await DemoFilms("shelf-3", 2, null, new DemoPart(at, 12, 5, t => { Pointer(t is > 1.3 and < 1.9); return Task.CompletedTask; }, Once: true));
            _deck.SetExpanded(false, true); Keep([three[1], three[2]]); await Page(); await DemoFace("shelf-2", 2); _deck.SetExpanded(false, true);
        }
        finally { Keep(all); }
    }
}
