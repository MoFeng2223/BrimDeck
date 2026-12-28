using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;

namespace BrimDeck;

// A window on the demonstrations' desktop: a word processor, a browser, a video, a folder, BrimDeck's own settings or a chat, each
// as Windows 11 shows such a program in its light mode. It glides from its place at one step to its place at the next, and fades
// where it opens or closes. What is in it is laid out for its size of the moment and never stretched: bars reach across, a page
// keeps its width and its middle, what has no room is left out.
internal sealed class DemoWindowView(bool casts) : FrameworkElement
{
    private DemoWindow? _shown;
    private double _bar = DemoWindow.Bar, _hit, _added = 1, _lift, _pin;
    // How many of a folder's files were there before this step.
    private int _before;
    // What does not change with the window's size, made once and only moved afterwards: words are what costs time in a frame.
    private readonly Dictionary<string, Drawing> _kept = [];
    private readonly Dictionary<string, BitmapSource> _pictures = [];
    public DemoWindowView() : this(casts: true) { IsHitTestVisible = false; Visibility = Visibility.Collapsed; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); }

    // lift: how far the window is raised towards the viewer, which makes it a little larger and its shadow wider.
    public void Show(DemoWindow? from, DemoWindow? to, double way, double t, double lift = 0)
    {
        bool opens = from is null || to is null;
        var window = to ?? from;
        double shown = to is null ? from is null ? 0 : 1 - Math.Clamp(t / .16, 0, 1) : opens ? Math.Clamp(t / .2, 0, 1) : 1;
        if (window is null || shown <= 0) { Visibility = Visibility.Collapsed; _shown = null; return; }
        Visibility = Visibility.Visible; Opacity = shown;
        var box = opens ? window.Box : DemoStage.Mix(from!.Box, to!.Box, way);
        double bar = DemoStage.Mix((opens ? window : from!).Full ? 0 : DemoWindow.Bar, window.Full ? 0 : DemoWindow.Bar, way);
        // A click arrives a moment into its step; what it did stays while the following steps show it.
        double hit = !window.Hit ? 0 : !opens && from!.Hit ? 1 : Math.Clamp((t - .15) / .12, 0, 1);
        int before = opens ? window.Files : from!.Files; double added = before < window.Files ? Math.Clamp((t - .1) / .18, 0, 1) : 1;
        double pin = DemoStage.Mix((opens ? window : from!).Pinned ? 1 : 0, window.Pinned ? 1 : 0, Math.Clamp(t / .12, 0, 1));
        Canvas.SetLeft(this, box.X); Canvas.SetTop(this, box.Y); RenderTransform = lift == 0 ? Transform.Identity : new ScaleTransform(1 + .05 * lift, 1 + .05 * lift, box.Width / 2, box.Height / 2);
        if (window == _shown && lift == _lift && pin == _pin && bar == _bar && hit == _hit && before == _before && added == _added && Width == box.Width && Height == box.Height) return;
        _shown = window; _bar = bar; _hit = hit; _before = before; _added = added; _lift = lift; _pin = pin; Width = box.Width; Height = box.Height; InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_shown is not { } window) return;
        double w = Width, h = Height; bool maximized = w >= DemoStage.W - .5; double radius = maximized ? 0 : 8;
        var all = new Rect(0, 0, w, h);
        if (!maximized && casts) Cast(drawing, all, radius, _lift);
        drawing.DrawRoundedRectangle(DemoInk.Paper, maximized ? null : Rim, Rect.Inflate(all, .5, .5), radius, radius);
        drawing.PushClip(new RectangleGeometry(all, radius, radius));
        switch (window.Kind)
        {
            case DemoWindowKind.Document: Document(drawing, window, w, h); break;
            case DemoWindowKind.Browser: Browser(drawing, w, h); break;
            case DemoWindowKind.Video when w < DemoWindow.Little: Player(drawing, new Rect(0, _bar, w, h - _bar), .8); Little(drawing, window, w); break;
            case DemoWindowKind.Video: Video(drawing, w, h); break;
            case DemoWindowKind.Folder: Folder(drawing, window, w, h); break;
            case DemoWindowKind.Settings: Settings(drawing); break;
            case DemoWindowKind.Chat: Chat(drawing, window, w, h); break;
        }
        drawing.Pop();
    }

    // ---- What the windows are drawn with ----
    private static readonly Pen Rim = Line("#8A97A3AF", 1), Hair = Line("#E3E6EA", 1);
    private static readonly Brush Pale = UI.Brush("#F5F7FA"), Field = UI.Brush("#EFF2F6"), Chosen = UI.Brush("#1F0067C0"), Faint = UI.Brush("#8A9099"), Desk = UI.Brush("#ECEEF1"), Knob = UI.Brush("#B4BAC3");
    private static Pen Line(string color, double thick) { var pen = new Pen(UI.Brush(color), thick); pen.Freeze(); return pen; }

    // The window's shadow, in enough layers that none of them shows on a white page beneath.
    private static readonly Brush Shade = UI.Brush("#03000000");
    private static void Cast(DrawingContext drawing, Rect box, double radius, double lift)
    {
        const int layers = 28;
        for (int i = layers; i >= 1; i--)
        {
            double share = i / (double)layers, reach = 38 * (1 + .5 * lift) * share * share; var around = Rect.Inflate(box, reach, reach); around.Offset(0, 11 + 10 * lift);
            drawing.DrawRoundedRectangle(Shade, null, around, radius + reach, radius + reach);
        }
    }

    // Draws what is kept under a name at a place, making it the first time.
    private void Put(DrawingContext drawing, string name, double x, double y, Action<DrawingContext> make)
    {
        if (!_kept.TryGetValue(name, out var kept))
        {
            var made = new DrawingGroup(); using (var into = made.Open()) make(into);
            made.Freeze(); _kept[name] = kept = made;
        }
        drawing.PushTransform(new TranslateTransform(x, y)); drawing.DrawDrawing(kept); drawing.Pop();
    }
    private static void Box(DrawingContext drawing, Brush fill, double x, double y, double w, double h, double radius = 0)
    { if (w > 0 && h > 0) drawing.DrawRoundedRectangle(fill, null, new Rect(x, y, w, h), radius, radius); }
    // Words over several lines, line high each; returns how far down they reach.
    private static double Words(DrawingContext drawing, string text, double size, Brush brush, double x, double y, double wide, double line, int lines = 40, bool bold = false)
    {
        var words = DemoInk.Words(text, size, brush, bold, wide, lines); words.LineHeight = line; drawing.DrawText(words, new Point(x, y));
        return y + words.Height;
    }
    private static void Row(DrawingContext drawing, string glyphs, double size, Brush brush, double x, double middle, double step) { for (int i = 0; i < glyphs.Length; i++) DemoInk.Glyph(drawing, glyphs[i].ToString(), size, brush, new Point(x + i * step, middle)); }

    // The three buttons at a title bar's right end, 46 wide each.
    private void Caption(DrawingContext drawing, double w, bool maximized) => Put(drawing, maximized ? "caption-max" : "caption", w - 138, 0, into =>
    {
        foreach (var (glyph, i) in new[] { ("\uE921", 0), (maximized ? "\uE923" : "\uE922", 1), ("\uE8BB", 2) }) DemoInk.Glyph(into, glyph, 10, DemoInk.Text, new Point(46 * i + 23, DemoWindow.Bar / 2));
    });
    private bool Filled => Width >= DemoStage.W - .5;

    private BitmapSource Photo(string file)
    {
        if (_pictures.TryGetValue(file, out var picture)) return picture;
        // Four small ones share a sheet.
        if (file.StartsWith("thumb")) { var sheet = DemoPictures.Shared("thumbs.jpg"); int wide = sheet.PixelWidth / 4; picture = new CroppedBitmap(sheet, new Int32Rect((file[^1] - '0') * wide, 0, wide, sheet.PixelHeight)); picture.Freeze(); }
        else picture = DemoPictures.Shared(file);
        return _pictures[file] = picture;
    }
    // A picture that fills a box, cut off where its shape differs.
    private void Picture(DrawingContext drawing, string file, Rect box, double radius = 0)
    {
        if (box.Width <= 0 || box.Height <= 0) return;
        var picture = Photo(file); double scale = Math.Max(box.Width / picture.PixelWidth, box.Height / picture.PixelHeight), w = picture.PixelWidth * scale, h = picture.PixelHeight * scale;
        drawing.PushClip(new RectangleGeometry(box, radius, radius)); drawing.DrawImage(picture, new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h)); drawing.Pop();
    }
    private static void Avatar(DrawingContext drawing, string letter, string color, double x, double y, double size, double radius)
    {
        Box(drawing, UI.Brush(color), x, y, size, size, radius); DemoInk.Write(drawing, letter, size * .46, Brushes.White, x + (size - DemoInk.Wide(letter, size * .46, true)) / 2, y + size / 2, true);
    }
    // A scroll bar as Windows 11 rests it: a thin line.
    private static void Scroll(DrawingContext drawing, double x, double top, double high, double share, double at = 0) => Box(drawing, Knob, x - 2, top + 4 + (high - 8) * (1 - share) * at, 3, (high - 8) * share, 1.5);

    // ---- A word processor ----
    private void Document(DrawingContext drawing, DemoWindow window, double w, double h)
    {
        const double bar = DemoWindow.Bar, tabs = 30, ribbon = 40, status = 24, page = 560, text = 432;
        double top = bar + tabs + ribbon, foot = h - status;
        Box(drawing, Desk, 0, top, w, Math.Max(0, foot - top));
        double left = Math.Round((w - page) / 2), sheet = top + 16;
        drawing.PushClip(new RectangleGeometry(new Rect(0, top, w, Math.Max(0, foot - top))));
        drawing.DrawRectangle(DemoInk.Paper, Hair, new Rect(left, sheet, page, 794));
        double x = left + (page - text) / 2, y = sheet + 40;
        Put(drawing, "page", x, y, Report);
        drawing.Pop();
        Scroll(drawing, w - 6, top, foot - top, .3);

        Box(drawing, DemoInk.Mica, 0, 0, w, bar + tabs); Box(drawing, DemoInk.Mica, 0, bar + tabs, w, ribbon);
        Put(drawing, "doc-title", 0, 0, into =>
        {
            into.PushTransform(new TranslateTransform(12, bar / 2 - 9)); into.PushTransform(new ScaleTransform(.75, .75)); DemoTaskbar.Notes(into); into.Pop(); into.Pop();
            Row(into, "\uE74E\uE7A7\uE7A6", 13, DemoInk.Quiet, 50, bar / 2, 26);
            DemoInk.Write(into, window.Title is { Length: > 0 } title ? title : Loc.T("季度报告.docx", "Report.docx"), 12, DemoInk.Text, 124, bar / 2);
        });
        Caption(drawing, w, Filled);
        Put(drawing, "doc-tabs", 0, bar, into =>
        {
            string[] names = Loc.IsEnglish ? ["File", "Home", "Insert", "Layout", "References", "Review", "View"] : ["文件", "开始", "插入", "布局", "引用", "审阅", "视图"]; double at = 16;
            for (int i = 0; i < names.Length; i++) { double wide = DemoInk.Write(into, names[i], 12.5, i == 1 ? DemoInk.Accent : DemoInk.Text, at, 14, i == 1); if (i == 1) Box(into, DemoInk.Accent, at, 25, wide, 2.4, 1.2); at += wide + 24; }
        });
        // The ribbon in one row, its groups leaving from the right where the window is narrow.
        drawing.DrawRoundedRectangle(DemoInk.Paper, Hair, new Rect(8, bar + tabs + 1, w - 16, ribbon - 7), 6, 6);
        double middle = bar + tabs + 17.5;
        Put(drawing, "ribbon", 0, middle, into =>
        {
            Row(into, "\uE77F\uE8C6\uE8C8", 14, DemoInk.Text, 28, 0, 28); into.DrawLine(Hair, new Point(103, -10), new Point(103, 10));
            foreach (var (words, at, wide) in new[] { (Loc.T("微软雅黑", "Segoe UI"), 113d, 104d), ("11", 223, 46) })
            { into.DrawRoundedRectangle(Pale, Hair, new Rect(at, -11.5, wide, 23), 4, 4); DemoInk.Write(into, words, 11.5, DemoInk.Text, at + 9, 0); DemoInk.Glyph(into, "\uE70D", 8, DemoInk.Quiet, new Point(at + wide - 11, 0)); }
            Row(into, "\uE8DD\uE8DB\uE8DC", 14, DemoInk.Text, 288, 0, 26); DemoInk.Glyph(into, "\uE8D3", 14, DemoInk.Text, new Point(368, 0)); into.DrawLine(Hair, new Point(387, -10), new Point(387, 10));
            Row(into, "\uE8E4\uE8E3\uE8E2\uE8FD", 14, DemoInk.Text, 406, 0, 27); into.DrawLine(Hair, new Point(507, -10), new Point(507, 10));
        });
        string[] styles = [Loc.T("正文", "Normal"), Loc.T("标题 1", "Heading 1"), Loc.T("标题 2", "Heading 2"), Loc.T("引用", "Quote")];
        for (int i = 0; i < styles.Length && 520 + (i + 1) * 84 <= w - 14; i++)
        {
            int one = i; Put(drawing, "style" + i, 517 + i * 84, middle, into =>
            { into.DrawRoundedRectangle(one == 0 ? Chosen : DemoInk.Paper, Hair, new Rect(0, -11.5, 78, 23), 4, 4); DemoInk.Write(into, styles[one], 11.5, one is 1 or 2 ? DemoInk.Accent : DemoInk.Text, (78 - DemoInk.Wide(styles[one], 11.5)) / 2, 0); });
        }
        Box(drawing, DemoInk.Mica, 0, foot, w, status); drawing.DrawLine(Hair, new Point(0, foot), new Point(w, foot));
        Put(drawing, "doc-words", 14, foot + status / 2, into => DemoInk.Write(into, Loc.T("第 1 页，共 6 页      2,486 个字      中文（中国）", "Page 1 of 6      1,240 words      English (United States)"), 11, DemoInk.Quiet, 0, 0));
        Put(drawing, "doc-zoom", w - 168, foot + status / 2, into =>
        {
            DemoInk.Glyph(into, "\uE738", 8, DemoInk.Quiet, new Point(6, 0)); Box(into, UI.Brush("#B9BFC8"), 18, -1, 88, 2, 1); Box(into, DemoInk.Quiet, 60, -5, 4, 10, 2); DemoInk.Glyph(into, "\uE710", 8, DemoInk.Quiet, new Point(118, 0)); DemoInk.Write(into, "100%", 11, DemoInk.Quiet, 130, 0);
        });
    }

    private static void Report(DrawingContext into)
    {
        const double wide = 432; string first = Loc.IsEnglish ? "" : "\u3000\u3000";
        DemoInk.Write(into, Loc.T("第三季度工作报告", "Third Quarter Report"), 24, DemoInk.Text, 0, 12, true);
        DemoInk.Write(into, Loc.T("产品部　　2026 年 10 月 12 日", "Product team  |  12 October 2026"), 11.5, DemoInk.Quiet, 0, 42);
        DemoInk.Write(into, Loc.T("一、总体情况", "1. Overview"), 15, DemoInk.Accent, 0, 76, true);
        Words(into, first + Loc.T("本季度共发布三个版本，按计划完成了文件中转、歌词显示与系统监控的改进。用户反馈的问题平均在两天内得到答复，其中八成在下一个版本中解决。", "Three versions were released this quarter, with the planned work on file transfer, lyrics and system monitoring finished. Reported problems were answered within two days on average, and four in five were solved in the next version."), 12.5, DemoInk.Text, 0, 98, wide, 22, 4);
        double y = Loc.IsEnglish ? 204 : 182;
        DemoInk.Write(into, Loc.T("二、主要数据", "2. Figures"), 15, DemoInk.Accent, 0, y + 8, true); y += 30;
        // The feedback handled each month, as a chart and as a table.
        string[] months = Loc.IsEnglish ? ["Jul", "Aug", "Sep"] : ["7 月", "8 月", "9 月"]; int[] came = [86, 104, 128], done = [71, 92, 119];
        for (int i = 0; i < 4; i++) into.DrawLine(Hair, new Point(0, y + 8 + i * 28), new Point(192, y + 8 + i * 28));
        for (int i = 0; i < 3; i++)
        {
            double at = 18 + i * 62; Box(into, UI.Brush("#9CC3E8"), at, y + 92 - came[i] * .62, 18, came[i] * .62); Box(into, DemoInk.Accent, at + 20, y + 92 - done[i] * .62, 18, done[i] * .62);
            DemoInk.Write(into, months[i], 10.5, DemoInk.Quiet, at + 19 - DemoInk.Wide(months[i], 10.5) / 2, y + 102);
        }
        string[][] rows = [[Loc.T("月份", "Month"), Loc.T("收到", "Received"), Loc.T("解决", "Solved")], .. months.Select((month, i) => new[] { month, came[i].ToString(), done[i].ToString() })];
        Box(into, Pale, 216, y, 216, 27); for (int i = 0; i <= rows.Length; i++) into.DrawLine(Hair, new Point(216, y + i * 27), new Point(wide, y + i * 27));
        for (int i = 0; i < rows.Length; i++) for (int j = 0; j < 3; j++) DemoInk.Write(into, rows[i][j], 11.5, DemoInk.Text, 228 + j * 72, y + 13.5 + i * 27, i == 0);
        y += 128;
        DemoInk.Write(into, Loc.T("三、下季度计划", "3. Next quarter"), 15, DemoInk.Accent, 0, y + 8, true);
        Words(into, first + Loc.T("继续完善计划页与天气页，减少后台占用，并整理用户文档。十一月中旬完成测试版本，十二月初发布正式版本。各项工作的负责人与完成时间见附表，进度每周五更新一次。", "Work goes on with the planner and the weather page, with less use of the computer in the background and with the user guide. A test version is due in mid-November and the release in early December. The table attached names who does what, and is brought up to date every Friday."), 12.5, DemoInk.Text, 0, y + 30, wide, 22, 8);
        y += Loc.IsEnglish ? 150 : 128;
        DemoInk.Write(into, Loc.T("四、需要协助的事项", "4. Help needed"), 15, DemoInk.Accent, 0, y + 8, true);
        Words(into, first + Loc.T("测试设备仍缺少两种型号的耳机，请采购部门在本月内确认。", "Two models of headphones are still missing for the tests; please confirm the purchase this month."), 12.5, DemoInk.Text, 0, y + 30, wide, 22, 4);
    }

    // ---- A browser ----
    private const double Strip = 40, Tools = 40;
    // The tabs, the address and the buttons beside it; it leaves over the top as the page fills the screen.
    private void Chrome(DrawingContext drawing, double w, (string Name, string Color)[] tabs, int active, string address)
    {
        Box(drawing, UI.Brush("#DEE4EC"), 0, 0, w, Strip);
        double wide = Math.Clamp((w - 246) / tabs.Length, 72, 220);
        for (int i = 0; i < tabs.Length; i++)
        {
            double x = 8 + i * wide; var (name, color) = tabs[i]; bool on = i == active; var under = on ? DemoInk.Paper : UI.Brush("#DEE4EC");
            if (on) { drawing.DrawRoundedRectangle(under, null, new Rect(x, 6, wide, Strip), 8, 8); }
            else if (i + 1 != active) Box(drawing, UI.Brush("#B7C0CC"), x + wide - 1, 15, 1, 16);
            drawing.PushClip(new RectangleGeometry(new Rect(x, 0, wide - (on ? 24 : 8), Strip)));
            Put(drawing, "tab" + name, x + 12, Strip / 2 + 3, into => { Box(into, UI.Brush(color), 0, -7, 14, 14, 4); Box(into, Brushes.White, 4, -3, 6, 6, 3); DemoInk.Write(into, name, 12, DemoInk.Text, 22, 0); });
            drawing.Pop();
            // The name runs out softly.
            double end = x + wide - (on ? 24 : 8); drawing.DrawRectangle(on ? FadeWhite : FadeStrip, null, new Rect(end - 14, 10, 14, 24));
            if (on) Put(drawing, "tab-close", x + wide - 16, Strip / 2 + 3, into => DemoInk.Glyph(into, "\uE8BB", 8, DemoInk.Quiet, default));
        }
        Put(drawing, "tab-new", 8 + tabs.Length * wide + 18, Strip / 2 + 2, into => DemoInk.Glyph(into, "\uE710", 11, DemoInk.Quiet, default));
        Caption(drawing, w, Filled);
        Box(drawing, DemoInk.Paper, 0, Strip, w, Tools); drawing.DrawLine(Hair, new Point(0, Strip + Tools - .5), new Point(w, Strip + Tools - .5));
        double middle = Strip + Tools / 2;
        Put(drawing, "travel", 0, middle, into => { Row(into, "\uE72B\uE72A\uE72C", 13, DemoInk.Text, 24, 0, 32); });
        Box(drawing, Field, 112, middle - 14, w - 228, 28, 14);
        Put(drawing, "address" + address, 112, middle, into => { DemoInk.Glyph(into, "\uE72E", 11, DemoInk.Quiet, new Point(18, 0)); DemoInk.Write(into, address, 12, DemoInk.Text, 32, 0); });
        Put(drawing, "tools", w - 100, middle, into => { DemoInk.Glyph(into, "\uE734", 13, DemoInk.Quiet, new Point(-34, 0)); Avatar(into, Loc.T("林", "L"), "#6C7BD0", 14, -11, 22, 11); DemoInk.Glyph(into, "\uE712", 13, DemoInk.Text, new Point(74, 0)); });
    }
    private static readonly Brush FadeWhite = DemoInk.Slope("#00FFFFFF", "#FFFFFFFF", 0), FadeStrip = DemoInk.Slope("#00DEE4EC", "#FFDEE4EC", 0);

    private void Browser(DrawingContext drawing, double w, double h)
    {
        const double top = Strip + Tools, main = 560, aside = 240;
        // The click falls on the third tab and brings its page forward.
        (string, string)[] tabs = [(Loc.T("整理书桌的三个步骤 - 居家笔记", "Three steps to a tidy desk"), "#1F8A8C"), (Loc.T("天气 - 杭州", "Weather - San Francisco"), "#3D8FE0"), (Loc.T("我的照片", "My photos"), "#E08A3C")];
        // The article keeps its width; what goes beside it comes in as room allows.
        double beside = Math.Clamp((w - 760) / 260, 0, 1), left = Math.Round(DemoStage.Mix((w - main) / 2, (w - main - 40 - aside) / 2, beside));
        Put(drawing, "site", left, top, into =>
        {
            DemoInk.Write(into, Loc.T("居家笔记", "Home Notes"), 17, UI.Brush("#1F8A8C"), 0, 24, true); double at = 116;
            foreach (var word in new[] { Loc.T("书房", "Study"), Loc.T("厨房", "Kitchen"), Loc.T("收纳", "Storage"), Loc.T("灯光", "Lighting") }) at += DemoInk.Write(into, word, 12.5, DemoInk.Quiet, at, 24) + 26;
        });
        drawing.DrawLine(Hair, new Point(0, top + 47.5), new Point(w, top + 47.5));
        Put(drawing, "article", left, top + 48, into =>
        {
            Words(into, Loc.T("整理书桌的三个步骤：清空、分类、留白", "Three steps to a tidy desk: clear, sort, leave room"), Loc.IsEnglish ? 19 : 23, DemoInk.Text, 0, 18, main, 30, 1, true);
            DemoInk.Write(into, Loc.T("小林　　2026 年 11 月 20 日　　阅读约 6 分钟", "By Lin  |  20 November 2026  |  6 min read"), 11.5, DemoInk.Quiet, 0, 62);
            Picture(into, "desk.jpg", new Rect(0, 80, main, 250), 8);
            Words(into, Loc.T("第一步是清空。把桌面上的物品全部移开，擦净桌面，再逐件判断是否每天都会用到。一周用不到一次的物品，放进抽屉或书架。这一步大约需要二十分钟，效果最明显。", "First, clear everything away and wipe the desk. Then decide which items you use every day. What you need less than once a week goes into a drawer or onto a shelf. It takes about twenty minutes."), 12.5, DemoInk.Text, 0, 346, 268, 21);
            Words(into, Loc.T("第二步是分类。书叠放在手边，笔放进笔筒，杯子放在不会碰倒的一侧。第三步是留白，在台灯旁边保留一块空处，用来写字或看书。每天花两分钟把物品放回原处，桌面就能保持整洁。", "Second, sort what stays: books in one stack, pens in a holder, and the mug where you will not knock it over. Third, leave the space beside the lamp empty for writing. Spend two minutes each evening putting everything back."), 12.5, DemoInk.Text, 292, 346, 268, 21);
        });
        if (beside > 0)
        {
            drawing.PushOpacity(beside);
            Put(drawing, "aside", left + main + 40, top + 48, into =>
            {
                DemoInk.Write(into, Loc.T("相关文章", "More to read"), 14, DemoInk.Text, 0, 34, true);
                string[] names = Loc.IsEnglish ? ["Sorting a full bookshelf", "Which side for the lamp", "Where to hang a clock", "An everyday mug"] : ["书太多时怎样分类", "台灯放在哪一侧", "挂钟的高度与位置", "挑选一只常用的杯子"];
                for (int i = 0; i < 4; i++) { Picture(into, "thumb" + i, new Rect(0, 56 + i * 82, 112, 70), 6); double end = Words(into, names[i], 12.5, DemoInk.Text, 124, 58 + i * 82, 116, 18, 2); DemoInk.Write(into, Loc.T($"{3 + i} 天前", $"{3 + i} days ago"), 11, DemoInk.Quiet, 124, end + 10); }
            });
            drawing.Pop();
        }
        Scroll(drawing, w - 6, top, h - top, .36);
        if (_hit > 0) { drawing.PushOpacity(_hit); Album(drawing, w, h, top); drawing.Pop(); }
        Chrome(drawing, w, tabs, _hit > .5 ? 2 : 0, _hit > .5 ? "photos.example/album" : "home.example/tidy-desk");
    }

    private void Album(DrawingContext drawing, double w, double h, double top)
    {
        Box(drawing, DemoInk.Paper, 0, top, w, h - top);
        Put(drawing, "album", 32, top, into => { DemoInk.Write(into, Loc.T("我的照片", "My photos"), 20, DemoInk.Text, 0, 32, true); DemoInk.Write(into, Loc.T("2026 年秋　　48 张照片", "Autumn 2026  |  48 photos"), 12, DemoInk.Quiet, Loc.IsEnglish ? 150 : 104, 34); });
        string[] files = ["desk.jpg", "thumb2", "video.jpg", "thumb3", "thumb1", "thumb0", "desk.jpg", "video.jpg", "thumb3", "thumb2", "thumb0", "thumb1"];
        int columns = w >= 900 ? 4 : 3; double wide = (w - 64 - 12 * (columns - 1)) / columns, high = Math.Round(wide * .62);
        for (int i = 0; i < files.Length && top + 60 + i / columns * (high + 12) < h; i++) Picture(drawing, files[i], new Rect(32 + i % columns * (wide + 12), top + 60 + i / columns * (high + 12), wide, high), 6);
        Scroll(drawing, w - 6, top, h - top, .4);
    }

    // ---- A video ----
    private const double Aside = 184, Around = 24, Paged = .85, Alone = 1.25;
    private static double PlayerWide(double w) => Math.Max(200, w - 2 * Around - Aside - 16);
    // The player's button that fills the screen, in a video's window that does not yet.
    public static Point FillButton(DemoWindow window) => new(window.Box.X + Around + PlayerWide(window.Box.Width) - 24 * Paged, window.Box.Y + Strip + Tools + 16 + PlayerWide(window.Box.Width) * 9 / 16 - 17 * Paged);
    private void Video(DrawingContext drawing, double w, double h)
    {
        // In full screen the picture has grown out of its place in the page over everything.
        double page = _bar / DemoWindow.Bar, slide = (1 - page) * (Strip + Tools);
        double top = Strip + Tools - slide, wide = PlayerWide(w), high = wide * 9 / 16;
        if (page > 0)
        {
            Put(drawing, "video-words", Around, top + 16 + high, into =>
            {
                DemoInk.Write(into, Loc.T("陶器入门：瓶、碗、杯、罐", "Pottery basics: four shapes"), 16, DemoInk.Text, 0, 22, true);
                Avatar(into, Loc.T("陶", "K"), "#C97B4A", 0, 42, 28, 14); DemoInk.Write(into, Loc.T("慢工陶艺", "Kiln Studio"), 12.5, DemoInk.Text, 38, 50, true); DemoInk.Write(into, Loc.T("12.6 万次观看", "126K views"), 11, DemoInk.Quiet, 38, 65);
                Box(into, DemoInk.Accent, 190, 44, 60, 25, 12.5); string follow = Loc.T("关注", "Follow"); DemoInk.Write(into, follow, 12, Brushes.White, 220 - DemoInk.Wide(follow, 12) / 2, 56.5);
            });
            Put(drawing, "video-next", w - Around - Aside, top + 16, into =>
            {
                string[] names = Loc.IsEnglish ? ["Three ways to cover a book", "Repairing an old lamp", "How a wall clock works", "Throwing three mugs", "Glazing and firing"] : ["包书皮的三种方法", "修好一盏旧台灯", "挂钟的内部结构", "拉坯练习：三只杯子", "上釉与烧制"]; string[] times = ["12:40", "08:15", "21:06", "05:52", "16:30"];
                for (int i = 0; i < names.Length; i++) { Picture(into, i < 4 ? "thumb" + i : "video.jpg", new Rect(0, i * 58, 88, 50), 5); double end = Words(into, names[i], 11.5, DemoInk.Text, 96, i * 58 + 1, Aside - 96, 15.5, 2); DemoInk.Write(into, times[i], 10.5, DemoInk.Quiet, 96, end + 8); }
            });
        }
        Player(drawing, DemoStage.Mix(new Rect(0, 0, w, h), new Rect(Around, top + 16, wide, high), page), DemoStage.Mix(Alone, Paged, page));
        if (page > 0) { drawing.PushTransform(new TranslateTransform(0, -slide)); Chrome(drawing, w, [(Loc.T("陶器入门：瓶、碗、杯、罐", "Pottery basics: four shapes"), "#D9534F"), (Loc.T("我的照片", "My photos"), "#E08A3C")], 0, "video.example/pottery"); drawing.Pop(); }
    }

    // The picture with its controls, so many times their usual size. A click on it pauses it.
    private void Player(DrawingContext drawing, Rect box, double scale)
    {
        Picture(drawing, "video.jpg", box);
        double wide = box.Width / scale; bool paused = _hit > .5;
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, box.X, box.Bottom));
        drawing.DrawRectangle(FadeDark, null, new Rect(0, -76, wide, 76));
        Box(drawing, UI.Brush("#70FFFFFF"), 14, -40, wide - 28, 3, 1.5); Box(drawing, UI.Brush("#B0FFFFFF"), 14, -40, (wide - 28) * .52, 3, 1.5); Box(drawing, UI.Brush("#4CA6F5"), 14, -40, (wide - 28) * .35, 3, 1.5); drawing.DrawEllipse(Brushes.White, null, new Point(14 + (wide - 28) * .35, -38.5), 5, 5);
        Put(drawing, paused ? "play" : "pause", 0, -17, into => { Row(into, (paused ? "\uE768" : "\uE769") + "\uE893\uE767", 14, Brushes.White, 24, 0, 30); DemoInk.Write(into, "06:24 / 18:05", 11.5, Brushes.White, 104, 0); });
        Put(drawing, _bar > 0 ? "player" : "player-full", wide, -17, into => Row(into, wide < 280 ? "\uE740" : _bar > 0 ? "\uE7F0\uE713\uE740" : "\uE7F0\uE713\uE73F", 14, Brushes.White, wide < 280 ? -24 : -84, 0, 30));
        drawing.Pop();
        if (_hit <= 0) return;
        var middle = new Point(box.X + box.Width / 2, box.Y + box.Height / 2); drawing.PushOpacity(_hit);
        drawing.DrawRectangle(UI.Brush("#38000000"), null, box); drawing.DrawEllipse(UI.Brush("#A8000000"), null, middle, 34 * scale, 34 * scale);
        Put(drawing, "paused", middle.X, middle.Y, into => into.DrawGeometry(Brushes.White, new Pen(Brushes.White, 4) { LineJoin = PenLineJoin.Round }, DemoInk.Frozen("M-9,-14 L15,0 L-9,14Z")));
        drawing.Pop();
    }
    private static readonly Brush FadeDark = DemoInk.Slope("#00000000", "#A8000000");

    // The little window's title bar, with the pin that keeps it above the others.
    private void Little(DrawingContext drawing, DemoWindow window, double w)
    {
        Box(drawing, DemoInk.Mica, 0, 0, w, _bar);
        Put(drawing, "little", 0, _bar / 2, into => { Box(into, UI.Brush("#D9534F"), 12, -7, 14, 14, 4); Box(into, Brushes.White, 16, -3, 6, 6, 3); DemoInk.Write(into, window.Title, 12, DemoInk.Text, 34, 0); });
        Put(drawing, "little-end", w, _bar / 2, into => DemoInk.Glyph(into, "\uE8BB", 10, DemoInk.Text, new Point(-23, 0)));
        if (_pin < 1) { drawing.PushOpacity(1 - _pin); Put(drawing, "little-pin", w - 67, _bar / 2, into => DemoInk.Glyph(into, "\uE718", 13, DemoInk.Text, new Point())); drawing.Pop(); }
        if (_pin > 0) { drawing.PushOpacity(_pin); Put(drawing, "little-pinned", w - 67, _bar / 2, into => { Box(into, Chosen, -15, -12, 30, 24, 4); DemoInk.Glyph(into, "\uE840", 13, DemoInk.Accent, new Point()); }); drawing.Pop(); }
    }

    // ---- A folder ----
    // The first is the file the shelf's page holds, which the demonstrations drag out.
    private static string[] FileNames => Loc.IsEnglish ? ["Release notes 1.4.0.docx", "Report.docx", "Minutes.docx", "Schedule.xlsx", "Cover.png", "Budget.xlsx"]
        : ["发布说明 1.4.0.docx", "季度报告.docx", "会议纪要.docx", "排期表.xlsx", "封面.png", "预算.xlsx"];
    private void Folder(DrawingContext drawing, DemoWindow window, double w, double h)
    {
        const double bar = DemoWindow.Bar, address = 38, cell = 96, high = 100;
        double commands = h >= 230 ? 36 : 0, foot = h >= 250 ? 22 : 0, side = w >= 400 ? 132 : 0, top = bar + address + commands, below = h - foot;
        Box(drawing, UI.Brush("#E4E9F0"), 0, 0, w, bar);
        double tab = Math.Min(196, w - 190); drawing.DrawRoundedRectangle(Pale, null, new Rect(8, 5, tab, bar + 4), 7, 7);
        drawing.PushClip(new RectangleGeometry(new Rect(8, 0, tab - 24, bar)));
        Put(drawing, "folder", 18, bar / 2 + 2, into => { into.PushTransform(new TranslateTransform(0, -8)); into.PushTransform(new ScaleTransform(16 / 24d, 16 / 24d)); DemoTaskbar.Folder(into); into.Pop(); into.Pop(); DemoInk.Write(into, window.Title, 12, DemoInk.Text, 23, 0); });
        drawing.Pop();
        Put(drawing, "folder-tab", 8 + tab, bar / 2 + 2, into => { DemoInk.Glyph(into, "\uE8BB", 8, DemoInk.Quiet, new Point(-14, 0)); DemoInk.Glyph(into, "\uE710", 10, DemoInk.Quiet, new Point(18, -1)); });
        Caption(drawing, w, Filled);
        Box(drawing, Pale, 0, bar, w, address + commands);
        double middle = bar + address / 2; double search = w >= 520 ? 132 : 0, from = w >= 400 ? 128 : 74;
        Put(drawing, side > 0 ? "folder-travel" : "folder-travel-few", 0, middle, into => Row(into, side > 0 ? "\uE72B\uE72A\uE74A\uE72C" : "\uE72B\uE74A", 12, DemoInk.Text, 22, 0, 28));
        Box(drawing, DemoInk.Paper, from, middle - 13, w - from - 12 - (search > 0 ? search + 8 : 0), 26, 4);
        drawing.PushClip(new RectangleGeometry(new Rect(from, middle - 13, Math.Max(0, w - from - 20 - (search > 0 ? search + 8 : 0)), 26)));
        Put(drawing, "folder-path", from + 10, middle, into =>
        {
            DemoInk.Glyph(into, "\uE8A5", 12, DemoInk.Accent, new Point(7, 0)); double at = 22;
            foreach (var word in new[] { Loc.T("文档", "Documents"), window.Title }) { DemoInk.Glyph(into, "\uE76C", 8, DemoInk.Quiet, new Point(at + 4, 0)); at += DemoInk.Write(into, word, 12, DemoInk.Text, at + 16, 0) + 26; }
        });
        drawing.Pop();
        if (search > 0) { Box(drawing, DemoInk.Paper, w - 12 - search, middle - 13, search, 26, 4); Put(drawing, "folder-search", w - 12 - search, middle, into => { DemoInk.Write(into, Loc.T("搜索", "Search"), 12, Faint, 10, 0); DemoInk.Glyph(into, "\uE721", 11, DemoInk.Quiet, new Point(search - 14, 0)); }); }
        if (commands > 0)
        {
            double at = bar + address + commands / 2 - 2;
            Put(drawing, "folder-commands", 0, at, into => { DemoInk.Glyph(into, "\uE710", 11, DemoInk.Accent, new Point(22, 0)); double end = 34 + DemoInk.Write(into, Loc.T("新建", "New"), 12, DemoInk.Text, 34, 0); Row(into, "\uE8C6\uE8C8\uE77F\uE8AC\uE74D", 13, DemoInk.Text, end + 30, 0, 32); });
            if (w >= 400) Put(drawing, "folder-view", w, at, into => { double wide = DemoInk.Wide(Loc.T("查看", "View"), 12), sort = DemoInk.Wide(Loc.T("排序", "Sort"), 12); DemoInk.Write(into, Loc.T("查看", "View"), 12, DemoInk.Text, -16 - wide, 0); DemoInk.Glyph(into, "\uE8A9", 12, DemoInk.Text, new Point(-28 - wide, 0)); DemoInk.Write(into, Loc.T("排序", "Sort"), 12, DemoInk.Text, -52 - wide - sort, 0); DemoInk.Glyph(into, "\uE8CB", 12, DemoInk.Text, new Point(-64 - wide - sort, 0)); });
        }
        drawing.DrawLine(Hair, new Point(0, top - .5), new Point(w, top - .5));
        if (side > 0)
        {
            drawing.PushClip(new RectangleGeometry(new Rect(0, top, side, Math.Max(0, below - top))));
            Put(drawing, "folder-side", 0, top + 6, into =>
            {
                (string Glyph, string Name)[] places = [("\uE80F", Loc.T("主文件夹", "Home")), ("\uE8B9", Loc.T("图库", "Gallery")), ("\uE7F4", Loc.T("桌面", "Desktop")), ("\uE896", Loc.T("下载", "Downloads")), ("\uE8A5", Loc.T("文档", "Documents")), ("\uE8B9", Loc.T("图片", "Pictures")), ("\uE8D6", Loc.T("音乐", "Music")), ("\uE714", Loc.T("视频", "Videos"))];
                for (int i = 0; i < places.Length; i++) { double at = 14 + i * 28; if (i == 4) { Box(into, UI.Brush("#E3EAF3"), 6, at - 13, 120, 26, 4); Box(into, DemoInk.Accent, 6, at - 7, 3, 14, 1.5); } DemoInk.Glyph(into, places[i].Glyph, 13, UI.Brush(i % 2 == 0 ? "#2B7BD0" : "#3E9A8E"), new Point(24, at)); DemoInk.Write(into, places[i].Name, 12, DemoInk.Text, 40, at); }
            });
            drawing.Pop(); drawing.DrawLine(Hair, new Point(side + .5, top), new Point(side + .5, below));
        }
        double room = w - side; int count = Math.Min(window.Files, FileNames.Length), columns = Math.Max(1, (int)((room - 16) / cell));
        if (count == 0 || count == 1 && _before == 0 && _added < 1)
        {
            drawing.PushOpacity(count == 0 ? 1 : 1 - _added); string words = Loc.T("此文件夹为空。", "This folder is empty.");
            Put(drawing, "folder-empty", side + room / 2, top + 34, into => DemoInk.Write(into, words, 12, DemoInk.Quiet, -DemoInk.Wide(words, 12) / 2, 0)); drawing.Pop();
        }
        drawing.PushClip(new RectangleGeometry(new Rect(side, top, room, Math.Max(0, below - top))));
        for (int i = 0; i < count; i++)
        {
            double x = side + 10 + i % columns * cell, y = top + 8 + i / columns * high; bool fresh = i >= _before; int one = i;
            if (fresh) drawing.PushOpacity(_added);
            // What has just arrived is selected, as Windows leaves it.
            if (fresh) drawing.DrawRoundedRectangle(Chosen, ChosenRim, new Rect(x + .5, y + .5, cell - 5, high - 5), 4, 4);
            Put(drawing, "file" + i, x, y, into =>
            {
                string name = FileNames[one]; double middle = (cell - 4) / 2;
                if (name.EndsWith(".png")) { into.DrawRectangle(DemoInk.Paper, Hair, new Rect(middle - 28, 13, 56, 36)); Picture(into, "video.jpg", new Rect(middle - 26, 15, 52, 32)); }
                else { DemoInk.File(into, new Rect(middle - 19, 6, 38, 46)); if (name.EndsWith(".xlsx")) { Box(into, UI.Brush("#2E8B57"), middle - 23, 30, 18, 18, 3); into.DrawGeometry(null, new Pen(Brushes.White, 1.3), DemoInk.Frozen($"M{middle - 19:0},36 h10 M{middle - 19:0},42 h10 M{middle - 14:0},33.5 v11")); } }
                var words = DemoInk.Words(name, 11.5, DemoInk.Text, wide: cell - 10, lines: 2); words.TextAlignment = TextAlignment.Center; words.LineHeight = 15; into.DrawText(words, new Point(3, 58));
            });
            if (fresh) drawing.Pop();
        }
        drawing.Pop();
        if (foot > 0) { Box(drawing, Pale, 0, below, w, foot); int seen = _added < .5 ? _before : count; Put(drawing, "folder-count" + seen, 14, below + foot / 2, into => DemoInk.Write(into, Loc.T($"{seen} 个项目", seen == 1 ? "1 item" : $"{seen} items"), 11, DemoInk.Quiet, 0, 0)); }
    }
    private static readonly Pen ChosenRim = Line("#660067C0", 1);

    // ---- BrimDeck's settings ----
    // A picture of the settings window itself (scripts/readme-media, DemoFaces.Window.cs) and of what it says once the button is used.
    private void Settings(DrawingContext drawing)
    {
        foreach (var name in _hit > 0 ? new[] { "settings", "settings-raised" } : ["settings"])
        {
            var entry = DemoPictures.Of(name); if (!_pictures.TryGetValue(name, out var picture)) _pictures[name] = picture = DemoPictures.Read(name);
            if (name == "settings") { drawing.DrawImage(picture, new Rect(0, 0, entry.W, entry.H)); continue; }
            var all = DemoPictures.Of("settings"); drawing.PushOpacity(_hit); drawing.DrawImage(picture, new Rect((all.W - entry.W) / 2, all.H - entry.H, entry.W, entry.H)); drawing.Pop();
        }
    }

    // ---- A chat ----
    // An application that is no real product: the people at the left where there is room, the conversation, and the field for a new message.
    private void Chat(DrawingContext drawing, DemoWindow window, double w, double h)
    {
        const double bar = DemoWindow.Bar, head = 44, high = 52, entry = 52; double list = w >= 400 ? Math.Clamp(w * .34, 150, 220) : 0, foot = h - entry, wide = w - list, top = bar + head;
        Box(drawing, DemoInk.Mica, 0, 0, w, bar);
        Put(drawing, "chat-title", 0, 0, into =>
        {
            into.PushTransform(new TranslateTransform(12, bar / 2 - 9)); into.PushTransform(new ScaleTransform(.75, .75)); DemoTaskbar.Chat(into); into.Pop(); into.Pop();
            DemoInk.Write(into, window.Title, 12, DemoInk.Text, 38, bar / 2);
        });
        Caption(drawing, w, Filled);
        if (list > 0)
        {
            Box(drawing, Pale, 0, bar, list, h - bar); Box(drawing, Field, 10, bar + 8, list - 20, 28, 14);
            Put(drawing, "chat-search", 10, bar + 22, into => { DemoInk.Glyph(into, "\uE721", 11, Faint, new Point(16, 0)); DemoInk.Write(into, Loc.T("搜索", "Search"), 12, Faint, 29, 0); });
            (string Name, string Letter, string Color, string Last, string Time)[] people = Loc.IsEnglish
                ? [("Mom", "M", "#E08A6D", "Coming home for dinner this weekend?", "15:04"), ("Product", "P", "#4C8FD6", "Lin: The review is moved to Wednesday", "14:32"), ("Testing", "T", "#4BA38A", "[Picture]", "13:50"), ("Lin", "L", "#8C7BD0", "Got it, thanks", "11:26"), ("Book club", "B", "#D0A04C", "This week: chapter five", "Mon"), ("Repairs", "R", "#7A8794", "The visit is booked", "Sun")]
                : [("妈妈", "妈", "#E08A6D", "周末回家吃饭吗？", "15:04"), ("产品群", "产", "#4C8FD6", "小林：评审改到周三上午", "14:32"), ("测试群", "测", "#4BA38A", "[图片]", "13:50"), ("小林", "林", "#8C7BD0", "收到，谢谢", "11:26"), ("读书会", "读", "#D0A04C", "本周读第五章", "星期一"), ("物业服务", "物", "#7A8794", "上门时间已确认", "星期日")];
            drawing.PushClip(new RectangleGeometry(new Rect(0, top, list, Math.Max(0, h - top))));
            for (int i = 0; i < people.Length && top + i * high < h; i++)
            {
                double y = top + i * high; var one = people[i]; if (i == 0) Box(drawing, Chosen, 6, y + 2, list - 12, high - 4, 6);
                Put(drawing, "chat-person" + i, 0, y, into =>
                {
                    Avatar(into, one.Letter, one.Color, 14, 9, 34, 17); double time = DemoInk.Wide(one.Time, 10);
                    DemoInk.Write(into, one.Name, 12.5, DemoInk.Text, 58, 18, wide: list - 76 - time); DemoInk.Write(into, one.Time, 10, Faint, list - 14 - time, 17); DemoInk.Write(into, one.Last, 11, Faint, 58, 35, wide: list - 72);
                });
            }
            drawing.Pop(); drawing.DrawLine(Hair, new Point(list + .5, bar), new Point(list + .5, h));
        }
        // The conversation, its last message above the field.
        Put(drawing, "chat-name", list + 16, bar + head / 2, into => { Avatar(into, Loc.T("妈", "M"), "#E08A6D", 0, -14, 28, 14); DemoInk.Write(into, Loc.T("妈妈", "Mom"), 14, DemoInk.Text, 38, 0, true); });
        if (wide >= 240) Put(drawing, "chat-calls", w, bar + head / 2, into => Row(into, "\uE717\uE714\uE712", 14, DemoInk.Quiet, -84, 0, 30));
        drawing.DrawLine(Hair, new Point(list, top + .5), new Point(w, top + .5));
        drawing.PushClip(new RectangleGeometry(new Rect(list, top + 1, wide, Math.Max(0, foot - top - 1))));
        (string Words, bool Mine)[] said = [("11:02", false), (Loc.T("快递收到了吗？", "Did the parcel arrive?"), false), (Loc.T("收到了，谢谢妈妈。", "It did, thank you, Mom."), true), ("14:20", false), (Loc.T("今天降温，多穿一件外套。", "It is cold today, put on a coat."), false), (Loc.T("已经穿上了，放心吧。", "Already did, don't worry."), true), ("15:04", false), (Loc.T("周末回家吃饭吗？", "Coming home for dinner this weekend?"), false)];
        double at = foot - 12;
        for (int i = said.Length - 1; i >= 0 && at > top; i--)
        {
            var (words, mine) = said[i];
            if (words is "11:02" or "14:20" or "15:04") { at -= 20; Put(drawing, "chat-said" + i, list + wide / 2, at + 8, into => DemoInk.Write(into, words, 10.5, Faint, -DemoInk.Wide(words, 10.5) / 2, 0)); at -= 6; continue; }
            // The room for words differs with the window; a chat keeps its size in a demonstration.
            double limit = Math.Max(90, Math.Min(320, wide - 96)); var text = DemoInk.Words(words, 12.5, mine ? Brushes.White : DemoInk.Text, wide: limit, lines: 4); double tall = Math.Max(32, text.Height + 14), broad = text.WidthIncludingTrailingWhitespace + 24; at -= tall;
            // The other's words begin beside their picture, one's own end at the right.
            Put(drawing, "chat-said" + i, mine ? w - 16 : list + 16, at, into =>
            {
                if (!mine) Avatar(into, Loc.T("妈", "M"), "#E08A6D", 0, tall - 28, 28, 14);
                double x = mine ? -broad : 36; Box(into, mine ? DemoTaskbar.ChatInk : Field, x, 0, broad, tall, Math.Min(14, tall / 2)); into.DrawText(text, new Point(x + 12, (tall - text.Height) / 2));
            });
            at -= 10;
        }
        drawing.Pop();
        drawing.DrawLine(Hair, new Point(list, foot + .5), new Point(w, foot + .5));
        // The field, with what is added to a message inside it and the button that sends it beside it.
        Box(drawing, Field, list + 14, foot + 10, wide - 72, 32, 16);
        Put(drawing, "chat-field", list + 14, foot + entry / 2, into => DemoInk.Glyph(into, "\uE76E", 15, DemoInk.Quiet, new Point(18, 0)));
        if (wide >= 200) Put(drawing, "chat-attach", w - 58, foot + entry / 2, into => DemoInk.Glyph(into, "\uE723", 14, DemoInk.Quiet, new Point(-18, 0)));
        Put(drawing, "chat-send", w - 30, foot + entry / 2, into => { into.DrawEllipse(DemoTaskbar.ChatInk, null, default, 16, 16); DemoInk.Glyph(into, "\uE724", 13, Brushes.White, default); });
    }
}
