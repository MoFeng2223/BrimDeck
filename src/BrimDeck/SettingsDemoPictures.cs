using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;

namespace BrimDeck;

// The pictures a demonstration shows on its small desktop (Assets\Demos): what the collapsed island and the open panel hold, taken
// from the panel itself with made-up content by scripts/readme-media (the demo-faces scene). They are the same for everyone,
// whatever theme, pages and applications this BrimDeck is set to; only the language follows the interface. The island around them,
// its outline, light and motion, is drawn by DemoIslandView with the panel's own code.
internal static class DemoPictures
{
    // A part of a picture that moves: frames laid out in rows on a sheet of their own, shown one after another over the part's place.
    // Where: in DIPs from the picture's top left corner. Once: it stays on its last frame rather than starting over.
    public sealed record Film(double X, double Y, double W, double H, int Frames, int Columns, double Rate, bool Once = false);
    // A part of the collapsed row: the page it opens (null for the clock), where it is along the row, and the frame that marks it.
    public sealed record Part(string? Page, double From, double To, double X, double Y, double W, double H);
    public sealed record Entry(double W, double H, IReadOnlyList<Film>? Films = null, IReadOnlyList<Part>? Parts = null);

    private static string Language => Loc.IsEnglish ? "en" : "zh";
    private static readonly Dictionary<string, Dictionary<string, Entry>> Lists = [];
    private static readonly JsonSerializerOptions Reading = new() { PropertyNameCaseInsensitive = true };

    public static Entry Of(string name)
    {
        if (!Lists.TryGetValue(Language, out var list))
        {
            list = [];
            // Each group of demonstrations has a list of its own, as the scene that takes its pictures writes it.
            string start = $"BrimDeck.Demos.{Language}.faces";
            foreach (var resource in typeof(DemoPictures).Assembly.GetManifestResourceNames().Where(name => name.StartsWith(start, StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal)))
                using (var stream = typeof(DemoPictures).Assembly.GetManifestResourceStream(resource)!)
                    foreach (var (key, entry) in JsonSerializer.Deserialize<Dictionary<string, Entry>>(stream, Reading)!) list[key] = entry;
            Lists[Language] = list;
        }
        return list.TryGetValue(name, out var found) ? found : throw new InvalidOperationException($"There is no demonstration picture \"{name}\" ({Language}).");
    }

    public static BitmapSource Read(string name) => Open($"{Language}.{name}.png");
    // One for both languages. wide: how many pixels wide it is read; 0 for all it has.
    public static BitmapSource Shared(string file, int wide = 0) => Open(file, wide);
    private static BitmapSource Open(string file, int wide = 0)
    {
        using var stream = typeof(DemoPictures).Assembly.GetManifestResourceStream("BrimDeck.Demos." + file) ?? throw new InvalidOperationException($"There is no demonstration picture {file}.");
        if (wide > 0)
        {
            var small = new BitmapImage(); small.BeginInit(); small.StreamSource = stream; small.CacheOption = BitmapCacheOption.OnLoad; small.DecodePixelWidth = wide; small.EndInit(); small.Freeze();
            return small;
        }
        var picture = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        picture.Freeze();
        return picture;
    }
}

// One of the pictures, with its films running. Nothing keeps a picture once the dialog that shows it is gone.
internal sealed class DemoPicture : FrameworkElement, IDemoLive
{
    private readonly DemoPictures.Entry _entry;
    private readonly BitmapSource _picture;
    private readonly (DemoPictures.Film Film, BitmapSource[] Frames)[] _films;
    private readonly int[] _shown;

    public DemoPicture(string name)
    {
        _entry = DemoPictures.Of(name); _picture = DemoPictures.Read(name); Width = _entry.W; Height = _entry.H;
        _films = [.. (_entry.Films ?? []).Select((film, i) => (film, Cut(DemoPictures.Read($"{name}.{i}"), film)))]; _shown = new int[_films.Length];
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); IsHitTestVisible = false;
    }

    // Cut apart, so that no frame shows the edge of the next one when it is scaled.
    private static BitmapSource[] Cut(BitmapSource sheet, DemoPictures.Film film)
    {
        int rows = (film.Frames + film.Columns - 1) / film.Columns, w = sheet.PixelWidth / film.Columns, h = sheet.PixelHeight / rows;
        return [.. Enumerable.Range(0, film.Frames).Select(i => { var frame = new CroppedBitmap(sheet, new Int32Rect(i % film.Columns * w, i / film.Columns * h, w, h)); frame.Freeze(); return (BitmapSource)frame; })];
    }

    public void At(double seconds)
    {
        bool changed = false;
        for (int i = 0; i < _films.Length; i++)
        {
            var film = _films[i].Film; int frame = Math.Max(0, (int)(seconds * film.Rate));
            frame = film.Once ? Math.Min(frame, film.Frames - 1) : frame % film.Frames;
            if (frame != _shown[i]) { _shown[i] = frame; changed = true; }
        }
        if (changed) InvalidateVisual();
    }

    // A page that gives way to another or takes over from it: how much of what is under its header shows, how far that is moved and how
    // large it is, and how much wider than the page the panel is on either side, where the ends of the header go; null without it.
    private (double Shown, double Moved, double Scale, double? Wider) _turn = (1, 0, 1, 0);
    public void Turn(double shown, double moved, double scale, double? wider) { if (_turn == (shown, moved, scale, wider)) return; _turn = (shown, moved, scale, wider); InvalidateVisual(); }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_turn == (1, 0, 1, 0)) { Draw(drawing); return; }
        // The switch and the clock keep to the left end of the header, the other buttons to the right.
        double header = PanelHeader.ToolbarFor(_entry.H) + 4, split = _entry.W * .6;
        void Part(Rect part, Transform place, double shown) { drawing.PushTransform(place); drawing.PushClip(new RectangleGeometry(part)); drawing.PushOpacity(shown); Draw(drawing); drawing.Pop(); drawing.Pop(); drawing.Pop(); }
        Part(new Rect(0, header, _entry.W, _entry.H - header), new MatrixTransform(_turn.Scale, 0, 0, _turn.Scale, _entry.W * (1 - _turn.Scale) / 2 + _turn.Moved, header * (1 - _turn.Scale)), _turn.Shown);
        if (_turn.Wider is not { } wider) return;
        Part(new Rect(0, 0, split, header), new TranslateTransform(-wider, 0), 1); Part(new Rect(split, 0, _entry.W - split, header), new TranslateTransform(wider, 0), 1);
    }
    private void Draw(DrawingContext drawing)
    {
        drawing.DrawImage(_picture, new Rect(0, 0, _entry.W, _entry.H));
        for (int i = 0; i < _films.Length; i++) { var film = _films[i].Film; drawing.DrawImage(_films[i].Frames[_shown[i]], new Rect(film.X, film.Y, film.W, film.H)); }
    }
}
