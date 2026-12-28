using System.Collections;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The pictures of the demonstrations in SettingsDemos.Notices.cs (DemoFacesScene): what the real notice (IslandNotice, whose window
// is never shown) puts on the island, without the island and its light, and the notices page with that notice in front.
// "demo-faces-notices,notices-compare" also draws the light and the motions of the demonstrations beside the real notice's, at the
// same moments, into the folder BRIMDECK_COMPARE.
internal sealed partial class Renderer
{
    private const double NoticeFaceScale = 4;

    private async Task DemoFacesNotices()
    {
        // The notices' icons come from the demonstrations' own application only while these pictures are taken.
        var others = DemoChatIcon();
        try { await DemoNoticePictures(); } finally { others(); }
    }

    private async Task DemoNoticePictures()
    {
        await DemoNoticesPage();
        // Notices scroll and spring only with animations.
        _settings.Animations = true;
        Notice message = DemoNotice(Loc.T("妈妈", "Mom"), Loc.T("周末回家吃饭吗？", "Coming home for dinner this weekend?")), call = DemoNotice(Loc.T("妈妈", "Mom"), Loc.T("邀请你语音通话", "Incoming voice call"));
        call.Call = true;
        var copied = new Notice { Origin = NoticeOrigin.Internal, AppKey = ClipboardNotice.AppKey, AppName = Loc.T("剪贴板", "Clipboard"), HideIcon = true, Title = Loc.T("已复制", "Copied"), Body = Loc.T("会议纪要", "Meeting notes"), ReceivedAt = _now, CreatedAt = _now };
        await Icon(message);
        foreach (var style in new[] { CompactStyle.Notch, CompactStyle.Capsule })
        {
            _settings.Style = style; Refresh(); await Settle();
            string end = style == CompactStyle.Capsule ? "-capsule" : "";
            await NoticeFace("notice-message" + end, message, NoticeLevel.Glow, NoticeShapeMotion.None); await NoticeFace("notice-call" + end, call, NoticeLevel.Persistent, NoticeShapeMotion.Liquid);
            if (style == CompactStyle.Notch)
            {
                await NoticeFace("notice-copied", copied, NoticeLevel.Plain, NoticeShapeMotion.None);
                // "打开" shows with this setting; hovering is the default way to open the panel.
                _settings.NoticeHoverStays = true; await NoticeFace("notice-open", message, NoticeLevel.Glow, NoticeShapeMotion.None); _settings.NoticeHoverStays = false;
            }
            else
            {
                await NoticeFace("notice-message-wide", message, NoticeLevel.Glow, NoticeShapeMotion.Rebound); await NoticeFace("notice-call-wide", call, NoticeLevel.Persistent, NoticeShapeMotion.Rebound);
            }
        }
        if (scenes.Contains("notices-compare")) await NoticesCompare(message);
        _settings.Animations = false; _settings.Style = CompactStyle.Notch; Refresh();

        async Task Icon(Notice notice)
        {
            var icons = Program.GetProperty(_noticeCenter!, "Icons")!; var get = icons.GetType().GetMethods(Program.Any).First(method => method.Name == "Get" && method.GetParameters().Length == 2);
            for (int i = 0; i < 50 && get.Invoke(icons, [notice.IconRef, null]) is null; i++) await Task.Delay(40);
        }
    }

    // The demonstrations' chat application, no real product and the same in every language: the one on their taskbar (DemoTaskbar.Chat),
    // whose window opens from a notice (SettingsDemos.Notices.cs).
    private const string DemoChatId = "BrimDeck.Demo.Chat", DemoChatRef = "aumid:" + DemoChatId;
    private static string DemoChatName => Loc.T("聊天", "Chat");

    // Its icon reaches the notices as a Windows application's logo does: the tile to the picture's corners, of which the island shows a
    // circle and the page a square. Returns what gives the logos back to the applications' own source.
    private Action DemoChatIcon()
    {
        const int size = 128; double scale = size / 22d; var drawn = new DrawingVisual();
        using (var drawing = drawn.RenderOpen()) { drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, -scale, -scale)); DemoTaskbar.Chat(drawing, 0); drawing.Pop(); }
        var picture = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32); picture.Render(drawn);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(picture)); using var stream = new MemoryStream(); encoder.Save(stream); byte[] png = stream.ToArray();
        var icons = Program.GetProperty(_noticeCenter!, "Icons")!; var logos = icons.GetType().GetFields(Program.Any).First(field => field.FieldType == typeof(Func<string, Task<byte[]?>>));
        var others = (Func<string, Task<byte[]?>>)logos.GetValue(icons)!;
        logos.SetValue(icons, (Func<string, Task<byte[]?>>)(id => id == DemoChatId ? Task.FromResult<byte[]?>(png) : others(id)));
        return () => logos.SetValue(icons, others);
    }

    // A message in it.
    private Notice DemoNotice(string title, string body) => new()
    {
        Origin = NoticeOrigin.Windows, AppKey = NoticeKeys.Windows(DemoChatId), AppName = DemoChatName, AppId = DemoChatId, IconRef = DemoChatRef, Title = title, Body = body,
        Capabilities = NoticeCapabilities.OpenApp, ReceivedAt = _now, CreatedAt = _now
    };

    // The page as it opens for this message. The mail and the message that name a day or a time are left out: the page would work out a date
    // from the day the pictures are taken.
    private async Task DemoNoticesPage()
    {
        var kept = (IList)Program.Field(_noticeHub!, "_notices")!; var before = kept.Cast<object>().ToList(); var at = DateTimeOffset.UtcNow;
        foreach (var notice in _noticeHub!.Notices.Where(notice => notice.AppKey == NoticeKeys.Windows(OutlookId) || notice.AppKey == NoticeKeys.Windows(Family.Id) || notice.Body.StartsWith(Loc.T("阿杰", "Jie"))).ToList()) _noticeHub.Delete(notice.Id);
        var shown = _noticeHub.Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = NoticeKeys.Windows(DemoChatId), AppName = DemoChatName, AppId = DemoChatId, IconRef = DemoChatRef, InstanceKey = "demo", Title = Loc.T("妈妈", "Mom"),
            Body = Loc.T("周末回家吃饭吗？", "Coming home for dinner this weekend?"), Capabilities = NoticeCapabilities.OpenApp, CreatedAt = at }, at).Notice;
        // The icons built into BrimDeck, not those of the applications on the computer that takes the pictures. The README's chats, which
        // differ with the language, are all in the demonstrations' own application here.
        var icons = _noticeHub.Notices.Select(notice => (Notice: notice, notice.IconRef, notice.AppName)).ToList();
        foreach (var (notice, icon, _) in icons)
        {
            if (icon?.StartsWith("agent:") == true) notice.IconRef = "brand:agent-" + icon["agent:".Length..];
            else if (icon == Team.Icon || icon == Testing.Icon) (notice.IconRef, notice.AppName) = (DemoChatRef, DemoChatName);
            if (notice.IconRef != DemoChatRef && notice.IconRef?.StartsWith("brand:") != true && notice.IconRef?.StartsWith("glyph:") != true) Console.WriteLine($"  the icon of {notice.AppName} is not built in: {notice.IconRef}");
        }
        await DemoPage(DeckPage.Notices); FocusNewest();
        // The icons arrive a moment later and redraw their rows.
        await Settle(); await Task.Delay(800); await Settle(); await DemoFace("notices", 2);
        foreach (var (notice, icon, app) in icons) (notice.IconRef, notice.AppName) = (icon, app);
        _deck.SetExpanded(false, true); kept.Clear(); foreach (var notice in before) kept.Add(notice);
        // With the list, what the hub keeps beside it: the notices by their ids, how many are unread, and the applications it has met.
        var byId = (IDictionary)Program.Field(_noticeHub, "_byId")!; if (shown is not null) byId.Remove(shown.Id); foreach (Notice notice in before) byId[notice.Id] = notice;
        ((IDictionary)Program.Field(_noticeHub, "_apps")!).Remove(NoticeKeys.Windows(DemoChatId)); Program.Call(_noticeHub, "Recount", []);
        SelectPage(DeckPage.Usage); Refresh(); await Settle();
    }

    // The real notice laid out for the island as it is now, in a window that is never shown.
    private (Window Window, FrameworkElement Stage) NoticeLaid(Notice notice, NoticeLevel level, NoticeShapeMotion motion, double scale)
    {
        notice.CreatedAt = DateTimeOffset.UtcNow;
        var window = (Window)Activator.CreateInstance(Type.GetType("BrimDeck.IslandNotice, BrimDeck")!, Program.Any, null, [_deck, app], null)!;
        Program.SetField(window, "_item", new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = notice.Id, Payload = notice, Level = level, Duration = TimeSpan.FromSeconds(3), Style = new NoticeStyle { Motion = motion, Light = level != NoticeLevel.Plain } });
        var stage = (FrameworkElement)window.Content;
        // Its words are drawn for the picture's scale and in gray, as DemoReady has it.
        VisualTreeHelper.SetRootDpi(stage, new DpiScale(scale, scale));
        var clear = (DependencyProperty)Type.GetType("BrimDeck.TextClarity, BrimDeck")!.GetField("ClearTypeProperty", Program.Any)!.GetValue(null)!;
        foreach (var part in new[] { "_content", "_hit" }) ((FrameworkElement)Program.Field(window, part)!).SetValue(clear, false);
        TextOptions.SetTextRenderingMode(stage, TextRenderingMode.Grayscale);
        Program.Call(window, "Layout", [typeof(bool)], false); Program.Call(window, "Dress", []); TextOptions.SetTextRenderingMode(stage, TextRenderingMode.Grayscale);
        Program.SetField(window, "_dpi", scale); Program.Call(window, "BuildContent", []);
        // The labels made just now have the screen's scale until they are given the picture's (UseScale); a rebound's words show whole at its full width.
        VisualTreeHelper.SetRootDpi(stage, new DpiScale(scale + .01, scale + .01)); VisualTreeHelper.SetRootDpi(stage, new DpiScale(scale, scale));
        if (motion == NoticeShapeMotion.Rebound) Program.Call(window, "SetReboundWidth", [typeof(double), typeof(bool)], Program.Field(window, "_targetWidth"), false);
        (Program.Field(window, "_scrollStop") as Action)?.Invoke(); Program.SetField(window, "_scrollStop", null);
        NoticeArranged(window, stage);
        return (window, stage);
    }
    private static void NoticeArranged(Window window, FrameworkElement stage)
    {
        var size = new Size(window.Width, window.Height); stage.Measure(size); stage.Arrange(new Rect(size)); stage.UpdateLayout(); RefreshLabels.Invoke(null, [stage, 0d]); stage.UpdateLayout();
    }

    // One notice's content (DemoNoticeFace): the icon, the words and the buttons; words that scroll, a call's mark and its time apart.
    private async Task NoticeFace(string name, Notice notice, NoticeLevel level, NoticeShapeMotion motion)
    {
        var (window, stage) = NoticeLaid(notice, level, motion, NoticeFaceScale); await Settle();
        var content = (Canvas)Program.Field(window, "_content")!; var buttons = (UIElement)Program.Field(window, "_buttons")!;
        foreach (var layer in (IEnumerable)Program.GetProperty(window, "Layers")!) ((UIElement)Program.GetProperty(layer, "Element")!).Visibility = Visibility.Collapsed;
        ((UIElement)Program.Field(window, "_reboundBackdrop")!).Visibility = Visibility.Collapsed;
        content.Opacity = buttons.Opacity = 1; content.Clip = null; double height = content.Height; var films = new List<object>(); bool scrolls = false;

        // The window over the words and, before it, the icon; a call's time comes first of all.
        var opening = content.Children.OfType<Canvas>().Last(); var line = (FrameworkElement)opening.Children[0]; var icon = content.Children[content.Children.IndexOf(opening) - 1];
        var clock = Program.Field(window, "_ringTime") as TextBlock;
        if (line.DesiredSize.Width > opening.Width)
        {
            double wide = Math.Ceiling(line.DesiredSize.Width), room = opening.Width, left = Canvas.GetLeft(opening);
            opening.Width = wide; Only(opening); Write(Taken(new Rect(left, 0, wide, height)), Path.Combine(output, $"{name}.{films.Count}.png"));
            films.Add(new { x = left, y = 0d, w = room, h = height, frames = 1, columns = 1, rate = 32d }); scrolls = true; Only(null);
        }
        if (clock is not null)
        {
            // The time's own place, a little roomier than its figures.
            const int seconds = 9; double left = Canvas.GetLeft(clock), wide = Math.Ceiling(clock.Width); Only(clock); (Program.Field(window, "_ringClock") as System.Windows.Threading.DispatcherTimer)?.Stop();
            int w = (int)(wide * NoticeFaceScale), h = (int)(height * NoticeFaceScale); var sheet = new byte[w * seconds * h * 4];
            for (int i = 0; i < seconds; i++)
            {
                clock.Text = "0:0" + i; var picture = Taken(new Rect(left, 0, wide, height)); var pixels = new byte[w * h * 4]; picture.CopyPixels(pixels, w * 4, 0);
                for (int y = 0; y < h; y++) Array.Copy(pixels, y * w * 4, sheet, (y * seconds + i) * w * 4, w * 4);
            }
            Write(BitmapSource.Create(w * seconds, h, 96 * NoticeFaceScale, 96 * NoticeFaceScale, PixelFormats.Pbgra32, null, sheet, w * seconds * 4), Path.Combine(output, $"{name}.{films.Count}.png"));
            films.Add(new { x = left, y = 0d, w = wide, h = height, frames = seconds, columns = seconds, rate = 1d }); Only(null); clock.Visibility = Visibility.Hidden;
            var mark = (FrameworkElement)icon; films.Add(new { x = Canvas.GetLeft(mark), y = Canvas.GetTop(mark), w = mark.Width, h = mark.Height, frames = 0, columns = 0, rate = 0d }); mark.Visibility = Visibility.Hidden;
        }
        Write(Taken(new Rect(0, 0, content.Width, height)), Path.Combine(output, name + ".png"));
        _faces[name] = films.Count > 0 ? new { w = content.Width, h = height, films } : new { w = content.Width, h = height };
        Console.WriteLine($"{name}: {content.Width} x {height}, {films.Count} parts"); Closed(window);

        void Only(UIElement? one) { foreach (UIElement child in content.Children) child.Visibility = (one is null ? child != opening || !scrolls : child == one) ? Visibility.Visible : Visibility.Hidden; buttons.Visibility = one is null ? Visibility.Visible : Visibility.Hidden; }
        BitmapSource Taken(Rect part)
        {
            NoticeArranged(window, stage); var at = content.TranslatePoint(new Point(part.X, part.Y), stage);
            // The part stands at the picture's own corner, so its pixels are the picture's.
            stage.Arrange(new Rect(new Point(-at.X, -at.Y), new Size(window.Width, window.Height))); stage.UpdateLayout(); RefreshLabels.Invoke(null, [stage, 0d]); stage.UpdateLayout();
            var picture = new RenderTargetBitmap((int)Math.Round(part.Width * NoticeFaceScale), (int)Math.Round(part.Height * NoticeFaceScale), 96 * NoticeFaceScale, 96 * NoticeFaceScale, PixelFormats.Pbgra32);
            picture.Render(stage); picture.Freeze(); return picture;
        }
    }
    private static void Closed(Window window) { Program.Call(window, "StopMotion", [typeof(bool), typeof(bool)], true, false); Program.SetField(window, "_item", null); window.Close(); }

    // The real notice and the demonstration's at the same moments after the light begins, on a light and on a dark ground.
    private async Task NoticesCompare(Notice message)
    {
        const double scale = 3; string folder = Path.Combine(Environment.GetEnvironmentVariable("BRIMDECK_COMPARE")!, language); Directory.CreateDirectory(folder);
        Type Named(string name) => Type.GetType($"BrimDeck.{name}, BrimDeck")!;
        object With(object island, string property, object? value) { var copy = island.GetType().GetMethod("<Clone>$")!.Invoke(island, null)!; copy.GetType().GetProperty(property)!.SetValue(copy, value); return copy; }
        var faceOf = Named("DemoFace"); var white = (Color)Named("IslandNotice").GetProperty("DefaultLight", Program.Any)!.GetValue(null)!;
        // Words longer than the island, carried by the real notice's own timers: where they stand, second by second.
        _settings.Style = CompactStyle.Notch; Refresh(); await Settle();
        {
            var (window, stage) = NoticeLaid(message, NoticeLevel.Glow, NoticeShapeMotion.None, scale); Program.Call(window, "BuildContent", []); NoticeArranged(window, stage);
            var opening = ((Canvas)Program.Field(window, "_content")!).Children.OfType<Canvas>().Last(); var words = (FrameworkElement)opening.Children[0]; var clock = System.Diagnostics.Stopwatch.StartNew(); var said = new List<string>();
            while (clock.Elapsed.TotalSeconds < 3.2) { await Task.Delay(200); said.Add($"{clock.Elapsed.TotalSeconds:0.0}s {((TranslateTransform)words.RenderTransform).X:0.0}"); }
            Console.WriteLine($"compare scrolling: words {words.DesiredSize.Width:0.0} in {opening.Width:0.0}: " + string.Join(", ", said)); Closed(window);
        }
        foreach (var (style, motion, name) in new[] { (CompactStyle.Notch, NoticeShapeMotion.None, "notch-none"), (CompactStyle.Notch, NoticeShapeMotion.Liquid, "notch-liquid"), (CompactStyle.Capsule, NoticeShapeMotion.None, "capsule-none"), (CompactStyle.Capsule, NoticeShapeMotion.Liquid, "capsule-liquid"), (CompactStyle.Capsule, NoticeShapeMotion.Rebound, "capsule-rebound"), (CompactStyle.Line, NoticeShapeMotion.None, "line") })
        {
            _settings.Style = style; Refresh(); await Settle();
            bool springs = motion == NoticeShapeMotion.Rebound, isLine = style == CompactStyle.Line; string face = style == CompactStyle.Notch ? "notice-message" : springs ? "notice-message-wide" : "notice-message-capsule";
            var row = isLine ? null : Named("DemoNoticeFace").GetMethod("Of")!.Invoke(null, [face]);
            var rest = Named("DemoIsland").GetMethod("Rest")!.Invoke(null, [style, isLine ? null : faceOf.GetMethod("Picture")!.Invoke(null, [style == CompactStyle.Capsule ? "capsule" : "notch"]), ScreenEdge.Top, false, 0d, null])!;
            var to = isLine ? rest : With(With(With(With(rest, "Face", row), "Notice", motion), "Liquid", motion == NoticeShapeMotion.Liquid), "Springs", springs);
            if (springs) to = to.GetType().GetMethod("Widened")!.Invoke(to, [((Size)row!.GetType().GetProperty("Size")!.GetValue(row)!).Width])!;
            to = With(to, "Light", (Color?)white); double begins = (double)to.GetType().GetProperty("EffectsAt")!.GetValue(to)!; var box = (Rect)to.GetType().GetProperty("Box")!.GetValue(to)!;
            var times = isLine ? new[] { .2, .45, .7, .9, 1.35 } : [.1, .3, .42, .6, 1.0, 1.4]; const double around = 34; double w = Math.Ceiling(box.Width) + 2 * around, h = Math.Ceiling(box.Bottom) + around;
            var sheet = new DrawingVisual(); double most = 0, sum = 0; int cells = 0;
            using (var drawing = sheet.RenderOpen())
            {
                int line = 0;
                foreach (var ground in new[] { Color.FromRgb(0xE6, 0xEA, 0xF0), Color.FromRgb(0x2A, 0x36, 0x48) })
                    foreach (double time in times)
                    {
                        // The demonstration's.
                        var view = (Canvas)Activator.CreateInstance(Named("DemoIslandView"), true)!; view.GetType().GetMethod("Show")!.Invoke(view, [rest, to, null, begins + time, begins + time]);
                        view.Measure(new Size(w, h)); view.Arrange(new Rect(around - box.X, 0, w, h)); view.UpdateLayout(); view.GetType().GetMethod("Show")!.Invoke(view, [rest, to, null, begins + time, begins + time]); view.UpdateLayout();
                        // The real one, whose rebound is set to the width and the light it has at this moment.
                        var (window, stage) = NoticeLaid(message, NoticeLevel.Glow, motion, scale); Program.Call(window, "KeepAt", [typeof(double)], scale); Program.SetField(window, "_reboundShadowOpacity", 1d);
                        if (springs)
                        {
                            var from = (Rect)rest.GetType().GetProperty("Box")!.GetValue(rest)!; Program.Call(window, "SetReboundWidth", [typeof(double), typeof(bool)], NoticeRebound.Enter(from.Width, box.Width, 0, 1).At(begins + time).Width, false);
                            Program.Call(window, "SetGlowForSnapshot", [typeof(double)], IslandLiquid.GlowAt(time));
                        }
                        else { Program.Call(window, "StartMotion", [typeof(bool)], false); Program.SetField(window, "_start", 0d); Program.Call(window, "Step", [typeof(double)], time); }
                        if (!springs && !isLine && time > 1.2) ((Canvas)Program.Field(window, "_content")!).Children.OfType<Canvas>().Last().Children[0].RenderTransform = new TranslateTransform(-32 * (time - 1.2), 0);
                        NoticeArranged(window, stage); var island = (Rect)Program.Field(window, "_restIsland")!; if (isLine) island = (Rect)Program.Field(window, "_island")!; double middle = island.X + island.Width / 2;
                        stage.Arrange(new Rect(new Point(w / 2 - middle, box.Y - island.Y), new Size(window.Width, window.Height))); stage.UpdateLayout();
                        BitmapSource On(Visual visual)
                        {
                            var picture = new RenderTargetBitmap((int)(w * scale), (int)(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); var under = new DrawingVisual(); using (var fill = under.RenderOpen()) fill.DrawRectangle(new SolidColorBrush(ground), null, new Rect(0, 0, w, h));
                            picture.Render(under); picture.Render(visual); picture.Freeze(); return picture;
                        }
                        BitmapSource real = On(stage), made = On(view); Program.Call(window, "StopMotion", [typeof(bool), typeof(bool)], true, false);
                        byte[] a = new byte[real.PixelWidth * real.PixelHeight * 4], b = new byte[a.Length], apart = new byte[a.Length]; real.CopyPixels(a, real.PixelWidth * 4, 0); made.CopyPixels(b, real.PixelWidth * 4, 0); double total = 0;
                        for (int i = 0; i < a.Length; i++) { int off = i % 4 == 3 ? 255 : Math.Abs(a[i] - b[i]); apart[i] = (byte)(i % 4 == 3 ? 255 : Math.Min(255, off * 3)); if (i % 4 != 3) total += off; }
                        double mean = total / (a.Length * .75); most = Math.Max(most, mean); sum += mean; cells++;
                        double y = 10 + line++ * (h + 22); drawing.DrawText(new FormattedText($"{time:0.00} s   real | demonstration | difference x3, mean {mean:0.00}", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Brushes.Black, 1), new Point(10, y));
                        drawing.DrawImage(real, new Rect(10, y + 16, w, h)); drawing.DrawImage(made, new Rect(20 + w, y + 16, w, h)); drawing.DrawImage(BitmapSource.Create(real.PixelWidth, real.PixelHeight, 96, 96, PixelFormats.Bgra32, null, apart, real.PixelWidth * 4), new Rect(30 + 2 * w, y + 16, w, h));
                        Closed(window);
                    }
            }
            const double shown = 1.5; double wide = 40 + 3 * w, high = 20 + 2 * times.Length * (h + 22); var paper = new DrawingVisual(); using (var fill = paper.RenderOpen()) fill.DrawRectangle(Brushes.White, null, new Rect(0, 0, wide, high));
            var result = new RenderTargetBitmap((int)(wide * shown), (int)(high * shown), 96 * shown, 96 * shown, PixelFormats.Pbgra32); result.Render(paper); result.Render(sheet); result.Freeze(); Write(result, Path.Combine(folder, name + ".png"));
            Console.WriteLine($"compare {name}: difference {sum / cells:0.00} on average, {most:0.00} at most (of 255)");
        }
    }
}
