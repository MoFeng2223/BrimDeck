using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;

namespace BrimDeck;

// What the demonstrations' desktop is drawn with: Windows 11 in its light mode, the same for everyone.
internal static class DemoInk
{
    public static readonly Brush Accent = UI.Brush("#0067C0"), Text = UI.Brush("#1B1B1B"), Quiet = UI.Brush("#5F6368"), Edge = UI.Brush("#C9CED6"), Paper = UI.Brush("#FFFFFF"), Mica = UI.Brush("#F1F4F9");
    private static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
    private static readonly Typeface Plain = new(Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Bold = new(Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
        Glyphs = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    // The desktop is shown smaller or closer than it is, so its words are outlines that follow that, not pictures for one size.
    public static FormattedText Words(string text, double size, Brush brush, bool bold = false, double wide = 0, int lines = 1)
    {
        var words = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? Bold : Plain, size, brush, null, TextFormattingMode.Ideal, 2);
        if (wide > 0) { words.MaxTextWidth = wide; words.MaxLineCount = lines; words.Trimming = TextTrimming.CharacterEllipsis; }
        return words;
    }
    // One line about a middle; returns its width.
    public static double Write(DrawingContext drawing, string text, double size, Brush brush, double x, double middle, bool bold = false, double wide = 0)
    {
        var words = Words(text, size, brush, bold, wide); drawing.DrawText(words, new Point(x, middle - words.Height / 2));
        return words.WidthIncludingTrailingWhitespace;
    }
    public static double Wide(string text, double size, bool bold = false) => Words(text, size, Brushes.Black, bold).WidthIncludingTrailingWhitespace;
    // One of Windows' own symbols, about its middle.
    public static void Glyph(DrawingContext drawing, string glyph, double size, Brush brush, Point middle)
    {
        var words = new FormattedText(glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Glyphs, size, brush, null, TextFormattingMode.Ideal, 2);
        drawing.DrawText(words, new Point(middle.X - words.Width / 2, middle.Y - words.Height / 2));
    }

    // A box that floats over the desktop, with a soft shadow.
    public static void Card(DrawingContext drawing, Rect box, double radius, Brush? fill = null)
    {
        Shadow(drawing, box, radius, 14, 5, .2); drawing.DrawRoundedRectangle(fill ?? Paper, new Pen(Edge, 1), Rect.Inflate(box, -.5, -.5), radius, radius);
    }
    // Thin layers one over another, darkest at the box, which cost less than a blur. reach: how far it spreads; down: how far it lies below.
    public static void Shadow(DrawingContext drawing, Rect box, double radius, double reach, double down, double strength)
    {
        const int layers = 9; var shade = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * strength / layers), 0, 0, 0)); shade.Freeze();
        for (int i = layers; i >= 1; i--)
        {
            double out_ = reach * (i / (double)layers) * (i / (double)layers); var around = Rect.Inflate(box, out_, out_); around.Offset(0, down);
            drawing.DrawRoundedRectangle(shade, null, around, radius + out_, radius + out_);
        }
    }
    internal static Geometry Frozen(string data) { var shape = Geometry.Parse(data); shape.Freeze(); return shape; }
    public static LinearGradientBrush Slope(string from, string to, double angle = 90)
    {
        var brush = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), angle); brush.Freeze(); return brush;
    }

    // A document's page in a box 28 wide to 34 high.
    private static readonly Geometry Sheet = Frozen("M3,0 H18 L28,10 V31 A3,3 0 0 1 25,34 H3 A3,3 0 0 1 0,31 V3 A3,3 0 0 1 3,0Z"), Fold = Frozen("M18,0 V7 A3,3 0 0 0 21,10 H28Z");
    public static void File(DrawingContext drawing, Rect box)
    {
        drawing.PushTransform(new MatrixTransform(box.Width / 28, 0, 0, box.Height / 34, box.X, box.Y));
        drawing.DrawGeometry(Paper, new Pen(UI.Brush("#A9B3BF"), .8) { LineJoin = PenLineJoin.Round }, Sheet); drawing.DrawGeometry(UI.Brush("#E4E9EF"), new Pen(UI.Brush("#A9B3BF"), .8) { LineJoin = PenLineJoin.Round }, Fold);
        for (int i = 0; i < 4; i++) drawing.DrawRoundedRectangle(UI.Brush(i == 0 ? "#2B6CC4" : "#B9C5D3"), null, new Rect(5.5, 13.5 + i * 4.4, i is 0 or 3 ? 11 : 17, 1.7), .8, .8);
        drawing.Pop();
    }
}

// The desktop's picture, made for BrimDeck's own videos, with a few icons on it.
internal sealed class DemoWallpaper : FrameworkElement
{
    private static readonly WeakReference<BitmapSource?> Kept = new(null);
    private static readonly Brush NameShade = UI.Brush("#48101820");
    private readonly BitmapSource _picture;
    public DemoWallpaper()
    {
        Width = DemoStage.W; Height = DemoStage.H;
        if (!Kept.TryGetTarget(out var picture)) Kept.SetTarget(picture = DemoPictures.Shared("wallpaper.jpg"));
        _picture = picture!;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawImage(_picture, new Rect(0, 0, Width, Height));
        string[] names = [Loc.T("回收站", "Recycle Bin"), Loc.T("项目资料", "Project"), Loc.T("季度报告.docx", "Report.docx")];
        for (int i = 0; i < names.Length; i++)
        {
            // Windows' grid: 76 wide, 84 high, the icon 40.
            var box = new Rect(24, 16 + i * 84, 40, 40);
            if (i == 0) Bin(drawing, box); else if (i == 1) { drawing.PushTransform(new MatrixTransform(40 / 24d, 0, 0, 40 / 24d, box.X, box.Y)); DemoTaskbar.Folder(drawing); drawing.Pop(); } else DemoInk.File(drawing, new Rect(box.X + 4, box.Y, 32, 39));
            // The name in white over a soft shadow, as Windows writes it, so that it reads on a light wallpaper too.
            void Name(Brush brush, double right, double down) { var words = DemoInk.Words(names[i], 12, brush, wide: 76); words.TextAlignment = TextAlignment.Center; drawing.DrawText(words, new Point(box.X - 18 + right, box.Bottom + 4 + down)); }
            foreach (var (right, down) in new[] { (-1.1, .4), (1.1, .4), (-.7, 1.2), (.7, 1.2), (0, 1.8), (0, -.5) }) Name(NameShade, right, down);
            Name(Brushes.White, 0, 0);
        }
    }
    private static void Bin(DrawingContext drawing, Rect box)
    {
        drawing.PushTransform(new TranslateTransform(box.X, box.Y));
        drawing.DrawGeometry(DemoInk.Slope("#F2F8FD", "#B9D3EA"), new Pen(UI.Brush("#7E9CB8"), 1) { LineJoin = PenLineJoin.Round }, DemoInk.Frozen("M6,6 H34 L30.6,36 A3,3 0 0 1 27.6,38.6 H12.4 A3,3 0 0 1 9.4,36Z"));
        drawing.DrawEllipse(UI.Brush("#DCEAF6"), new Pen(UI.Brush("#7E9CB8"), 1), new Point(20, 6.4), 14, 3.4);
        drawing.DrawGeometry(null, new Pen(UI.Brush("#2F7FCB"), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Triangle, LineJoin = PenLineJoin.Round }, DemoInk.Frozen("M16.4,20 L20,15 L23.6,20 M25,23 L27,28.5 H21.6 M17.4,28.5 H12.8 L15,23"));
        drawing.Pop();
    }
}

// Windows 11's taskbar: its applications in the middle, the tray and the clock at the right.
internal sealed class DemoTaskbar : FrameworkElement
{
    // The windows open, the one in front last.
    private DemoWindowKind?[] _open = [];
    public void Show(params DemoWindow?[] windows)
    {
        // A little window of its own stands for a program that is not among the icons.
        var open = windows.Where(window => window is not null).Select(window => window!.Kind == DemoWindowKind.Video && window.Box.Width < DemoWindow.Little ? null : (DemoWindowKind?)window.Kind).ToArray();
        if (open.SequenceEqual(_open)) return;
        _open = open; InvalidateVisual();
    }
    private static int Icon(DemoWindowKind? kind) => kind switch { DemoWindowKind.Folder => 2, DemoWindowKind.Browser or DemoWindowKind.Video => 3, DemoWindowKind.Chat => 5, DemoWindowKind.Document => 7, _ => -1 };

    public DemoTaskbar() { Width = DemoStage.W; Height = DemoStage.Taskbar; Canvas.SetTop(this, DemoStage.Desktop); RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); }

    protected override void OnRender(DrawingContext drawing)
    {
        double middle = Height / 2;
        drawing.DrawRectangle(UI.Brush("#EBE9EEF5"), null, new Rect(0, 0, Width, Height)); drawing.DrawRectangle(UI.Brush("#38808A98"), null, new Rect(0, 0, Width, 1));
        // The buttons are 44 wide, their icons 24.
        var icons = new Action<DrawingContext>[] { Start, Search, Folder, Browser, Mail, Chat, Calendar, Notes };
        double left = Width / 2 - icons.Length * 44 / 2d;
        for (int i = 0; i < icons.Length; i++)
        {
            drawing.PushTransform(new TranslateTransform(left + i * 44 + 10, middle - 12)); icons[i](drawing); drawing.Pop();
            // What is open has a short line under it, longer and blue for the window in use. The chat runs without a window.
            bool used = _open.Length > 0 && Icon(_open[^1]) == i;
            if (used || i == 5 || _open.Any(kind => Icon(kind) == i)) drawing.DrawRoundedRectangle(UI.Brush(used ? "#0067C0" : "#8A9099"), null, new Rect(left + i * 44 + 22 - (used ? 8 : 3), Height - 5, used ? 16 : 6, 3), 1.5, 1.5);
        }
        double right = Width - 14;
        DemoInk.Glyph(drawing, "\uEA8F", 14, DemoInk.Text, new Point(right - 8, middle));
        string time = "15:04", date = "2026/11/24"; double wide = DemoInk.Wide(date, 12); right -= 28;
        DemoInk.Write(drawing, time, 12, DemoInk.Text, right - DemoInk.Wide(time, 12), middle - 8); DemoInk.Write(drawing, date, 12, DemoInk.Text, right - wide, middle + 8);
        right -= wide + 20;
        foreach (var glyph in new[] { "\uE83F", "\uE767", "\uE701" }) { DemoInk.Glyph(drawing, glyph, 15, DemoInk.Text, new Point(right, middle)); right -= 24; }
        right -= 6; DemoInk.Write(drawing, Loc.T("中", "ENG"), Loc.IsEnglish ? 11.5 : 14, DemoInk.Text, right - (Loc.IsEnglish ? 12 : 7), middle); right -= 30;
        DemoInk.Glyph(drawing, "\uE70E", 10, DemoInk.Text, new Point(right, middle));
    }

    // Each icon in a box of 24.
    private static void Start(DrawingContext drawing)
    {
        foreach (var (x, y) in new[] { (2d, 2d), (12.5, 2), (2, 12.5), (12.5, 12.5) }) drawing.DrawRoundedRectangle(DemoInk.Slope("#4CB5F5", "#0B74D1", 60), null, new Rect(x, y, 9.5, 9.5), 1.2, 1.2);
    }
    private static void Search(DrawingContext drawing)
    {
        var pen = new Pen(UI.Brush("#3C4654"), 2.2) { EndLineCap = PenLineCap.Round, StartLineCap = PenLineCap.Round };
        drawing.DrawEllipse(DemoInk.Slope("#F7FAFD", "#CFE0F2"), pen, new Point(10.5, 10.5), 7, 7); drawing.DrawLine(pen, new Point(16, 16), new Point(21, 21));
    }
    internal static void Folder(DrawingContext drawing)
    {
        drawing.DrawGeometry(UI.Brush("#E2A013"), null, DemoInk.Frozen("M1,5.5 A2,2 0 0 1 3,3.5 H8.6 A2,2 0 0 1 10,4.1 L11.8,5.8 H21 A2,2 0 0 1 23,7.8 V19 H1Z"));
        drawing.DrawGeometry(DemoInk.Slope("#FFE08A", "#FFC637"), null, DemoInk.Frozen("M1,9 A1.6,1.6 0 0 1 2.6,7.6 H21.4 A1.6,1.6 0 0 1 23,9 V18.6 A2,2 0 0 1 21,20.6 H3 A2,2 0 0 1 1,18.6Z"));
        drawing.DrawRoundedRectangle(DemoInk.Slope("#3FA0EA", "#1B73C4"), null, new Rect(6.5, 15.4, 11, 5.2), 1.4, 1.4);
    }
    internal static void Browser(DrawingContext drawing)
    {
        drawing.DrawEllipse(DemoInk.Slope("#4FB3F6", "#1C5FC4", 60), null, new Point(12, 12), 11, 11); var pen = new Pen(UI.Brush("#EAF4FF"), 1.3);
        drawing.DrawEllipse(null, pen, new Point(12, 12), 4.6, 10.3); drawing.DrawLine(pen, new Point(1.6, 12), new Point(22.4, 12)); drawing.DrawGeometry(null, pen, DemoInk.Frozen("M3.4,6.6 C8,9 16,9 20.6,6.6 M3.4,17.4 C8,15 16,15 20.6,17.4"));
    }
    private static void Mail(DrawingContext drawing)
    {
        drawing.DrawRoundedRectangle(DemoInk.Slope("#36A3F0", "#0F6CBD"), null, new Rect(1, 4, 22, 16.5), 2.6, 2.6);
        drawing.DrawGeometry(UI.Brush("#D9ECFC"), null, DemoInk.Frozen("M1.6,5.4 A2.6,2.6 0 0 1 3.6,4 H20.4 A2.6,2.6 0 0 1 22.4,5.4 L13,13 A1.6,1.6 0 0 1 11,13Z"));
    }
    internal static void Notes(DrawingContext drawing)
    {
        drawing.DrawRoundedRectangle(DemoInk.Slope("#FDFEFF", "#DDE7F1"), new Pen(UI.Brush("#9FB2C6"), .8), new Rect(3, 2.5, 18, 20), 2, 2); drawing.DrawRoundedRectangle(UI.Brush("#2F8FD8"), null, new Rect(3, 2.5, 18, 4.6), 2, 2);
        for (int i = 0; i < 3; i++) drawing.DrawRoundedRectangle(UI.Brush("#8FA4B8"), null, new Rect(6.2, 10.4 + i * 3.6, i == 2 ? 7 : 11.6, 1.5), .7, .7);
    }
    // A chat application that is no real product: a speech bubble on a tile. corner: the tile's; 0 where what shows the icon cuts it to a shape of its own.
    public static readonly Brush ChatInk = UI.Brush("#5B4FD6");
    internal static void Chat(DrawingContext drawing) => Chat(drawing, 5.5);
    internal static void Chat(DrawingContext drawing, double corner)
    {
        drawing.DrawRoundedRectangle(DemoInk.Slope("#9C8CFF", "#5B4FD6", 60), null, new Rect(1, 1, 22, 22), corner, corner);
        drawing.DrawGeometry(Brushes.White, null, DemoInk.Frozen("M8.7,6.4 H15.3 A3.2,3.2 0 0 1 18.5,9.6 V12.2 A3.2,3.2 0 0 1 15.3,15.4 H11.6 L8.4,18.4 V15.386 A3.2,3.2 0 0 1 5.5,12.2 V9.6 A3.2,3.2 0 0 1 8.7,6.4Z"));
        foreach (double x in new[] { 9.2, 12, 14.8 }) drawing.DrawEllipse(ChatInk, null, new Point(x, 10.9), .95, .95);
    }
    private static void Calendar(DrawingContext drawing)
    {
        foreach (double x in new[] { 6.6, 15.6 }) drawing.DrawRoundedRectangle(UI.Brush("#7C8DA1"), null, new Rect(x, 2, 1.8, 3.8), .9, .9);
        drawing.DrawRoundedRectangle(DemoInk.Slope("#FDFEFF", "#DDE7F1"), new Pen(UI.Brush("#9FB2C6"), .8), new Rect(2.5, 3.6, 19, 18), 3, 3);
        drawing.DrawGeometry(DemoInk.Slope("#F27B6C", "#DB4F3F"), null, DemoInk.Frozen("M2.5,9.2 V6.6 A3,3 0 0 1 5.5,3.6 H18.5 A3,3 0 0 1 21.5,6.6 V9.2Z"));
        for (int i = 0; i < 6; i++) drawing.DrawRoundedRectangle(UI.Brush(i == 4 ? "#DB4F3F" : "#8FA4B8"), null, new Rect(6 + i % 3 * 4.4, 11.8 + i / 3 * 4.4, 3.2, 3.2), .8, .8);
    }
}

// The volume as Windows shows it while it changes, over the taskbar.
internal sealed class DemoVolume : FrameworkElement
{
    private double _volume;
    public DemoVolume() { Width = 192; Height = 48; Visibility = Visibility.Collapsed; Canvas.SetLeft(this, (DemoStage.W - Width) / 2); Canvas.SetTop(this, DemoStage.Desktop - 12 - Height); }

    public void Show(double? from, double? to, double t)
    {
        double shown = to is null ? 0 : from is null ? Math.Clamp(t / .16, 0, 1) : 1; Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed; Opacity = shown;
        if (to is not { } volume) return;
        _volume = DemoStage.Mix(from ?? volume, volume, Soft.Out.Ease(Math.Clamp(t / .5, 0, 1))); InvalidateVisual();
    }
    protected override void OnRender(DrawingContext drawing)
    {
        DemoInk.Card(drawing, new Rect(0, 0, Width, Height), 8, DemoInk.Mica); double middle = Height / 2;
        DemoInk.Glyph(drawing, _volume < 33 ? "\uE993" : _volume < 66 ? "\uE994" : "\uE995", 16, DemoInk.Text, new Point(24, middle));
        var track = new Rect(44, middle - 2, 104, 4); drawing.DrawRoundedRectangle(UI.Brush("#8A9099"), null, track, 2, 2); drawing.DrawRoundedRectangle(DemoInk.Accent, null, new Rect(track.X, track.Y, track.Width * _volume / 100, 4), 2, 2);
        string number = Math.Round(_volume).ToString("0"); DemoInk.Write(drawing, number, 14, DemoInk.Text, 170 - DemoInk.Wide(number, 14) / 2, middle);
    }
}
