using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// A temporary notice (IslandNotice.PopupReturn.cs) going back and coming in, over time: to the indicator, and, on a hidden panel, to
// the edge the panel hangs from, for the notch and the capsule on each edge and wherever the capsule is. An orange line marks the edge.
// The outline is measured at many more moments than are drawn: hidden, it must reach the edge without a jump or a turn back and
// leave nothing there. For checking, not for the README. The window is never shown.
internal sealed partial class Renderer
{
    private async Task NoticeReturnScene()
    {
        const double scale = 2, pad = 8, labelHeight = 16;
        const int moments = 48;
        double[] drawn = [0, .15, .3, .45, .55, .65, .75, .85, .94, 1];
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        var type = Type.GetType("BrimDeck.IslandNotice, BrimDeck")!;
        var use = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!;
        var anchor = _settings.LineAnchor;
        var before = (_settings.Style, _settings.NotchEdge, _settings.LineEdge, _settings.CapsuleTop, _settings.CapsuleOffsetX, _settings.PanelTheme);
        _settings.NoticePopupsEnabled = true;
        double tall = ((DipRect)Program.GetProperty(_deck, "MonitorBoundsDip")!).Height;
        // Rests: the panel's own style; Shows: the notice's. Bottom: the edge the capsule goes to.
        var cases = new List<(string Name, bool Hidden, CompactStyle Rests, CompactStyle Shows, ScreenEdge Edge, double Top, double Offset, NoticeEffect Effect, string Theme)>();
        foreach (var edge in Enum.GetValues<ScreenEdge>())
            foreach (var shows in new[] { CompactStyle.Notch, CompactStyle.Capsule })
                foreach (bool hidden in new[] { false, true })
                    cases.Add(($"{shows} at the indicator, {edge}", hidden, CompactStyle.Line, shows, edge, 5, 0, NoticeEffect.Glow, PanelThemes.Dark));
        foreach (var edge in Enum.GetValues<ScreenEdge>())
            cases.Add(($"Notch, {edge}", true, CompactStyle.Notch, CompactStyle.Notch, edge, 5, 0, NoticeEffect.Glow, PanelThemes.Dark));
        foreach (var (name, top, offset) in new[] { ("near the top, to one side", 5d, 500d), ("lowered", 150, 0), ("nearer the bottom", tall - 240, 0), ("over a bottom taskbar", CollapsedLimits.CapsuleTopMax, 0) })
            cases.Add(($"Capsule, {name}", true, CompactStyle.Capsule, CompactStyle.Capsule, ScreenEdge.Top, top, offset, NoticeEffect.Glow, PanelThemes.Dark));
        foreach (bool hidden in new[] { false, true })
            cases.Add(("Capsule at the indicator over a bottom taskbar", hidden, CompactStyle.Line, CompactStyle.Capsule, ScreenEdge.Bottom, 5, 0, NoticeEffect.Glow, PanelThemes.Dark));
        foreach (var shows in new[] { CompactStyle.Notch, CompactStyle.Capsule })
        {
            cases.Add(($"{shows}, rebound", true, shows, shows, ScreenEdge.Top, 5, 0, NoticeEffect.Rebound, PanelThemes.Dark));
            cases.Add(($"{shows}, pixels", true, shows, shows, ScreenEdge.Top, 5, 0, NoticeEffect.Glow, PanelThemes.PixelBlocks));
        }
        var rows = new List<(string Label, List<BitmapSource> Frames, Size Size, Rect Edge)>();
        var failures = new List<string>();
        foreach (var (name, hidden, rests, shows, edge, top, offset, effect, theme) in cases)
            foreach (bool arrives in new[] { false, true })
            {
                bool entering = arrives;
                string label = $"{name}, {(hidden ? "hidden" : "indicator")}, {(entering ? "coming in" : "going back")}";
                (_settings.Style, _settings.NotchEdge, _settings.LineEdge, _settings.CapsuleTop, _settings.CapsuleOffsetX, _settings.PanelTheme) = (rests, edge, edge, top, offset, theme);
                _settings.LineAnchor = name.Contains("over a bottom taskbar") ? EdgeAnchor.Screen : anchor;
                _settings.HiddenNoticeStyle = _settings.IndicatorNoticeStyle = shows == CompactStyle.Notch ? NoticePopupStyle.Notch : NoticePopupStyle.Capsule;
                use.Invoke(null, [_settings, false, false]);
                Program.SetProperty(app, "UserHidden", hidden);
                Program.SetField(_deck, "_noticePopup", null);
                Refresh(); await Settle();
                Program.SetField(_deck, "_noticePopup", (CompactStyle?)shows);
                Refresh(); await Settle();
                var window = (Window)Activator.CreateInstance(type, Program.Any, null, [_deck, app], null)!;
                var notice = new Notice { AppKey = "windows:Chat", AppName = "QQ", Title = Loc.T("产品群", "Product team"), Body = Loc.T("收到", "Got it"), ReceivedAt = _now, CreatedAt = _now };
                var item = new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = notice.Id, Payload = notice, Level = NoticeLevel.Glow, Duration = TimeSpan.FromSeconds(6),
                    Style = new NoticeStyle { Light = effect != NoticeEffect.Rebound, Motion = effect == NoticeEffect.Rebound ? NoticeShapeMotion.Rebound : NoticeShapeMotion.None } };
                Program.SetField(window, "_item", item);
                Program.Call(_deck, "SetIslandCovered", [typeof(bool), typeof(bool), typeof(bool)], true, false, false);
                Program.Call(window, "Layout", [typeof(bool)], false); Program.Call(window, "Dress", []); Program.Call(window, "BuildContent", []); Program.Call(window, "KeepAt", [typeof(double)], scale);
                bool springs = (bool)Program.Field(window, "_reboundUsed")!;
                if (springs != (effect == NoticeEffect.Rebound)) failures.Add(label + ": the wrong effect");
                if (springs) { Program.SetField(window, "_drawnWidth", Program.Field(window, "_targetWidth")); }
                if (entering) Program.Call(window, "PreparePopupEntrance", []);
                else
                {
                    Program.SetField(window, "_item", null); Program.SetField(window, "_leaving", true);
                    Program.Call(window, "StartPopupReturn", []);
                }
                var stage = (FrameworkElement)window.Content;
                var size = new Size(window.Width, window.Height);
                double started = (double)Program.Field(window, "_returnStarted")!, lasts = (double)Program.Field(window, "_returnDuration")!;
                BitmapSource Take(double t)
                {
                    if (entering && springs) Program.Call(window, "OpenPopupFrame", [typeof(double)], t);
                    else Program.Call(window, "StepPopupTransition", [typeof(double)], started + t * lasts);
                    stage.Measure(size); stage.Arrange(new Rect(size)); stage.UpdateLayout();
                    var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    picture.Render(stage); picture.Freeze();
                    return picture;
                }
                var frame = (EdgeFrame)Program.GetProperty(_deck, "Frame")!;
                var monitor = (DipRect)Program.GetProperty(_deck, "MonitorBoundsDip")!;
                var placed = new DipRect(window.Left - monitor.X, window.Top - monitor.Y, size.Width, size.Height);
                var stageRect = (Rect)Program.Field(window, "_stageRect")!;
                var to = (Rect)Program.Field(window, "_returnTo")!; to.Offset(stageRect.X, stageRect.Y);
                // The edge the outline goes to: across it, how near and how far the outline reaches.
                var goal = frame.ToScreen(new DipRect(to.X, to.Y, to.Width, to.Height));
                bool upright = goal.Height > goal.Width;
                double line = !hidden ? (edge switch { ScreenEdge.Bottom => goal.Bottom, ScreenEdge.Right => goal.Right, ScreenEdge.Left => goal.X, _ => goal.Y }) : upright ? goal.X : goal.Y;
                bool far = line > (upright ? frame.ScreenWidth : frame.ScreenHeight) / 2;
                (double Near, double Far, double Along, double Long)? Reach(BitmapSource picture)
                {
                    int w = picture.PixelWidth, h = picture.PixelHeight, x0 = w, y0 = h, x1 = -1, y1 = -1;
                    var pixels = new uint[w * h];
                    picture.CopyPixels(pixels, w * 4, 0);
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        if (pixels[y * w + x] >> 24 > 127) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x + 1); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y + 1); }
                    if (x1 < 0) return null;
                    var box = new Rect(placed.X + x0 / scale, placed.Y + y0 / scale, (x1 - x0) / scale, (y1 - y0) / scale);
                    double a = upright ? box.Left : box.Top, b = upright ? box.Right : box.Bottom;
                    return (far ? line - b : a - line, far ? line - a : b - line, upright ? box.Top + box.Height / 2 : box.Left + box.Width / 2, upright ? box.Height : box.Width);
                }
                var reaches = new List<(double Near, double Far, double Along, double Long)?>();
                for (int i = 0; i < moments; i++) reaches.Add(Reach(Take((double)i / moments)));
                var frames = drawn.Select(Take).ToList();
                var last = Reach(frames[^1]);
                if (entering) reaches.Reverse(); // From whole to gone, as the way back.
                if (hidden)
                {
                    var end = entering ? Reach(frames[0]) : last;
                    if (end is not null) failures.Add(label + ": something is left at the edge");
                    var seen = reaches.TakeWhile(reach => reach is not null).Select(reach => reach!.Value).ToList();
                    if (reaches.Skip(seen.Count).Any(reach => reach is not null)) failures.Add(label + ": gone in between");
                    if (seen.Count < moments - 8) failures.Add($"{label}: gone after {seen.Count} of {moments} moments");
                    double most = seen.Zip(seen.Skip(1)).Max(pair => pair.First.Far - pair.Second.Far), back = seen.Zip(seen.Skip(1)).Max(pair => pair.Second.Far - pair.First.Far);
                    if (back > .6) failures.Add($"{label}: turns back by {back:0.##}");
                    if (most > seen[0].Far * .09 + 1) failures.Add($"{label}: jumps by {most:0.##} of {seen[0].Far:0.##}");
                    if (seen[^1].Near > 1.01 || seen[^1].Far > 3 + seen[0].Far * .04) failures.Add($"{label}: ends {seen[^1].Near:0.##} to {seen[^1].Far:0.##} from the edge");
                    if (seen.Any(reach => reach.Near < -.01)) failures.Add(label + ": past the edge");
                }
                string Told((double Near, double Far, double Along, double Long)? r) => r is { } v ? string.Create(CultureInfo.InvariantCulture, $"{v.Near:0.#}-{v.Far:0.#}/{v.Long:0}") : "-";
                Console.WriteLine($"{label}: edge {(upright ? "x" : "y")}={line:0.#}; " + string.Join("  ", reaches.Where((_, i) => i % 6 == 0 || i > moments - 4).Select(Told)));
                if (entering)
                {
                    // Broken off half way in, it turns round where it is; and a notice that comes on the way back takes it over there.
                    Program.Call(window, "PreparePopupEntrance", []);
                    started = (double)Program.Field(window, "_returnStarted")!;
                    var opened = Reach(Take(.45));
                    Program.SetField(window, "_item", null); Program.SetField(window, "_leaving", true);
                    Program.Call(window, "StartPopupReturn", []);
                    entering = false;
                    started = (double)Program.Field(window, "_returnStarted")!;
                    var turned = Reach(Take(0));
                    var returned = Reach(Take(.1));
                    Program.SetField(window, "_popupFrom", Program.Field(window, "_returnProgress"));
                    // After a rebound, one that does not spring: it rests at another width.
                    var next = !springs ? item : new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = "next", Payload = notice, Level = NoticeLevel.Glow, Duration = item.Duration,
                        Style = new NoticeStyle { Motion = NoticeShapeMotion.None } };
                    Program.SetField(window, "_item", next); Program.SetField(window, "_leaving", false);
                    if (springs)
                    {
                        Program.Call(window, "ClearPopupReturn", []); Program.Call(window, "Layout", [typeof(bool)], false); Program.Call(window, "Dress", []);
                        size = new Size(window.Width, window.Height);
                        placed = new DipRect(window.Left - monitor.X, window.Top - monitor.Y, size.Width, size.Height);
                        springs = false;
                    }
                    Program.Call(window, "PreparePopupEntrance", []);
                    entering = true;
                    started = (double)Program.Field(window, "_returnStarted")!;
                    var taken = Reach(Take(0));
                    Program.SetField(window, "_popupFrom", 1d);
                    bool Same((double Near, double Far, double Along, double Long)? a, (double Near, double Far, double Along, double Long)? b)
                        => a is { } one && b is { } two && Math.Abs(one.Near - two.Near) < 1.1 && Math.Abs(one.Far - two.Far) < 1.1 && Math.Abs(one.Long - two.Long) < 2.1;
                    if (!Same(opened, turned)) failures.Add($"{label}: jumps from {Told(opened)} to {Told(turned)} when it ends on the way in");
                    if (!Same(returned, taken)) failures.Add($"{label}: jumps from {Told(returned)} to {Told(taken)} when another comes on the way back");
                }
                Program.Call(window, "StopMotion", [typeof(bool), typeof(bool)], true, false);
                Program.SetField(window, "_item", null); Program.SetField(window, "_leaving", false);
                window.Close();
                if (!entering && hidden && ((bool)Program.GetProperty(_deck, "IslandCovered")! || Program.Field(_deck, "_noticePopup") is not null || ((UIElement)Program.Field(_deck, "HoverZone")!).Opacity > 0 && _deck.IsVisible))
                    failures.Add(label + ": the closed panel shows once the notice has gone");
                var mark = upright ? new Rect(line - placed.X, 0, 0, size.Height) : new Rect(0, line - placed.Y, size.Width, 0);
                if (!entering || name.Contains("rebound") || name.Contains("lowered")) rows.Add((label, frames, size, mark));
                Program.Call(_deck, "SetIslandCovered", [typeof(bool), typeof(bool), typeof(bool)], false, false, false);
            }
        _settings.LineAnchor = anchor;
        Program.SetProperty(app, "UserHidden", false);
        Program.SetField(_deck, "_noticePopup", null);
        (_settings.Style, _settings.NotchEdge, _settings.LineEdge, _settings.CapsuleTop, _settings.CapsuleOffsetX, _settings.PanelTheme) = before;
        use.Invoke(null, [_settings, false, false]);
        _settings.NoticePopupsEnabled = false;
        Refresh(); await Settle();

        // Side by side in sheets of eight; tall windows are cut to the part between the edge and the notice.
        foreach (var (group, sheetIndex) in rows.Chunk(8).Select((group, i) => (group, i)))
        {
            double width = group.Max(row => row.Frames.Count * (row.Size.Width + pad)) + pad, height = group.Sum(row => labelHeight + row.Size.Height + pad) + pad;
            var sheet = new DrawingVisual();
            using (var context = sheet.RenderOpen())
            {
                context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xD8, 0xDC, 0xE2)), null, new Rect(0, 0, width, height));
                double y = pad;
                foreach (var (label, frames, size, mark) in group)
                {
                    context.DrawText(new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Brushes.Black, 1), new Point(pad, y));
                    y += labelHeight;
                    double x = pad;
                    foreach (var picture in frames)
                    {
                        context.DrawRectangle(Brushes.White, null, new Rect(x, y, size.Width, size.Height));
                        context.DrawImage(picture, new Rect(x, y, size.Width, size.Height));
                        context.DrawLine(new Pen(Brushes.OrangeRed, 1), new Point(x + mark.Left, y + mark.Top), new Point(x + mark.Right, y + mark.Bottom));
                        x += size.Width + pad;
                    }
                    y += size.Height + pad;
                }
            }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(sheet); bitmap.Freeze();
            Write(bitmap, Path.Combine(output, $"notice-return-{sheetIndex + 1}.png"));
        }
        foreach (var failure in failures) Console.WriteLine("FAILED: " + failure);
        if (failures.Count > 0) throw new InvalidOperationException($"notice-return: {failures.Count} failed");
        Console.WriteLine("notice-return: every hidden notice comes from and goes to the edge");
    }
}
