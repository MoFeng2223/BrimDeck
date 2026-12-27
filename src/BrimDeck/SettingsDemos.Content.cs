using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// Demonstrations of what the island and the panel show: quota rings, readings, music and the file transfer. What stands in the
// island is close to the camera, where it is the island itself that is looked at. The pictures: scripts/readme-media,
// DemoFaces.Content.cs.
public sealed partial class SettingsWindow
{
    // The middle of the screen's top edge, so many times as large (SettingsWindow has a DemoView of its own, the dialog's content).
    private static Rect Close(double times) => BrimDeck.DemoView.Top(times);

    // ---- Quotas and readings ----
    // Their pictures go through all their steps in one film, two seconds for each step.
    private static DemoStep Reading(string caption, DemoFace face, double close, params (string, string)[] card)
        => new(caption, DemoIsland.Rest(CompactStyle.Notch, face)) { View = Close(close), Card = card, Seconds = 2 };
    private static string ShareUsed(double used) => Loc.T($"已用 {used:0}%", $"{used:0}% used");

    private Demo RingDemo(RowSpec row) => Compare(row, new[] { QuotaRingStyle.Single, QuotaRingStyle.Nested, QuotaRingStyle.None },
        style => style switch
        {
            QuotaRingStyle.Single => Loc.T("一个应用一个环，默认显示已用比例最高的额度。", "One ring for each app, by default for the quota used most."),
            QuotaRingStyle.Nested => Loc.T("一个应用一组环，最多三个：外环为 5 小时，中环为每周，内环为单个模型的每周额度，没有这项额度时不显示。", "A set of up to three rings for each app: the outer for 5 hours, the middle for the week, the inner for one model's week, left out where there is no such quota."),
            _ => Loc.T("不画圆环，改为文字。", "No rings, words instead.")
        },
        style =>
        {
            var face = DemoFace.Picture("ring-" + style.ToString().ToLowerInvariant());
            DemoStep Step(string caption, double five, double week, double model) => Reading(caption, face, style == QuotaRingStyle.None ? 2.7 : 4, style == QuotaRingStyle.Nested
                ? [(Loc.T("外环 · 5 小时", "Outer · 5 hours"), ShareUsed(five)), (Loc.T("中环 · 每周", "Middle · Weekly"), ShareUsed(week)), (Loc.T("内环 · 单个模型每周", "Inner · One model, weekly"), ShareUsed(model))]
                : [(Loc.T("Claude · 每周", "Claude · Weekly"), ShareUsed(week))]);
            return [Step(style == QuotaRingStyle.None ? Loc.T("左侧第一项是 Claude 的额度", "Claude's quota is the first on the left") : Loc.T("左侧第一个是 Claude 的配额环", "Claude's quota ring is the first on the left"), 34, 58, 20),
                Step(style == QuotaRingStyle.None ? Loc.T("使用一段时间后，数值变化", "After some use, the number changes") : Loc.T("使用一段时间后，环变长", "After some use, the ring is longer"), 62, 70, 28),
                Step(style == QuotaRingStyle.Nested ? Loc.T("5 小时额度重置后，外环从头开始", "Once the 5 hours reset, the outer ring starts over") : Loc.T("5 小时额度重置后，仍显示用得更多的每周额度", "Once the 5 hours reset, the weekly quota, used more, still shows"), 3, 70, 28)];
        }) with { Tall = .62 };

    private Demo RemainingDemo(RowSpec row) => Compare(row, new[] { false, true }, left => left ? Loc.T("环越短，剩下的越少。", "The shorter the ring, the less is left.") : Loc.T("环越长，用掉的越多。", "The longer the ring, the more is used."), left =>
    {
        var face = DemoFace.Picture(left ? "share-left" : "share-used");
        DemoStep Step(string caption, double used) => Reading(caption, face, 4, (Loc.T("Claude · 每周", "Claude · Weekly"), left ? Loc.T($"剩余 {100 - used:0}%", $"{100 - used:0}% left") : ShareUsed(used)));
        return [Step(Loc.T("重置后不久", "Not long after a reset"), 2), Step(Loc.T("用掉一半", "Half used"), 50), Step(Loc.T("快用完时", "Nearly used up"), 92)];
    }) with { Tall = .52 };

    private Demo LevelDemo()
    {
        // BrimDeck's own numbers and colors, whatever is set.
        const double warning = Temperatures.CpuWarning, critical = Temperatures.CpuCritical; var face = DemoFace.Picture("heat");
        DemoStep Step(string caption, double degrees, string level) => Reading(caption, face, 3.2, (Loc.T("CPU 温度", "CPU temperature"), $"{degrees:0}°C · {level}"));
        return new([new(null, "", Loc.T("每一项都可以单独设置预警值、告警值和颜色。这里以 CPU 温度的默认值为例。", "Every reading can have a warning number, a critical number and colors of its own. Here, the CPU temperature with the default ones."),
            [Step(Loc.T("温度正常", "A normal temperature"), 62, Loc.T("正常", "Normal")), Step(Loc.T($"达到 {warning:0}°C，变为预警颜色", $"From {warning:0}°C, the warning color"), warning, Loc.T("预警", "Warning")), Step(Loc.T($"达到 {critical:0}°C，变为告警颜色", $"From {critical:0}°C, the critical color"), critical, Loc.T("告警", "Critical"))])]) { Tall = .52, Applies = false };
    }

    // ---- Music ----
    private Demo EqualizerDemo(RowSpec row) => Compare(row, new[] { EqualizerMode.Flow, EqualizerMode.Spectrum }, mode => mode == EqualizerMode.Flow ? Loc.T("声音的起伏从左流到右。", "The rise and fall of the sound runs from left to right.") : Loc.T("每根条显示一段音高，左低右高。", "Each bar is a range of pitch, low at the left and high at the right."),
        mode => [new(mode == EqualizerMode.Flow ? Loc.T("起伏依次向右传递", "The rise and fall passes to the right") : Loc.T("各条分别跟随不同的音高", "Each bar follows its own pitch"),
            DemoIsland.Rest(CompactStyle.Notch, DemoFace.Picture("bars-" + mode.ToString().ToLowerInvariant()))) { View = Close(4.2), Seconds = 5 }]) with { Tall = .45 };

    private Demo KaraokeDemo(RowSpec row) => OnOff(row, Loc.T("歌词没有逐字时间时，按估算的进度逐字亮起，可能与演唱不同步。", "Lyrics without word times light word by word at an estimated pace, which may differ from the singing."),
        Loc.T("歌词没有逐字时间时，整句一起亮起。带逐字时间的歌词不受影响，仍逐字亮起。", "Lyrics without word times light a whole line at once. Those with word times still light word by word."),
        on =>
        {
            var panel = DemoIsland.Rest(CompactStyle.Notch, Usual).Opened(DemoFace.Picture(on ? "sing-words" : "sing-line"));
            return [new(on ? Loc.T("歌词逐字亮起", "The line lights word by word") : Loc.T("整句一起亮起", "The whole line lights at once"), panel) { View = Close(DemoStage.W / (panel.Box.Width + 46)), Seconds = 4.5 }];
        }) with { Tall = .84 };

    private Demo TrackDemo(RowSpec row) => Compare(row, new[] { false, true }, part => part ? Loc.T("只在音乐所在的位置显示，其他内容不变。收起时没有显示音乐，则显示在整个岛上。", "Only in the music's place; everything else stays. If music does not show while collapsed, the whole island is used.") : Loc.T("歌名和歌手显示在整个岛上，几秒后恢复。放不下时滚动显示。", "The title and artist take the whole island for a few seconds. Words that do not fit scroll."), part =>
    {
        // As long as BrimDeck shows it (NoticeStyle.DefaultSeconds).
        const double before = 1.4, shown = Core.Notices.NoticeStyle.DefaultSeconds;
        DemoRow.Stop playing = new(0, "row-left", "track-lyric", "row-right"), title = new(before, "row-left-next", "track-title", "row-right-next"), next = new(before + shown, "row-left-next", "track-lyric-next", "row-right-next");
        var view = Close(2.6);
        // In the music's place the row stays the same one throughout. Over the whole island its content gives way to the notice's and comes back.
        var whole = DemoFace.Picture("track-notice"); var all = DemoRow.Face("track", playing, title, next); var usual = part ? all : DemoRow.Face("track-before", playing);
        DemoIsland On(DemoFace face) => DemoIsland.Rest(CompactStyle.Notch, face, width: playing.Width);
        return [new(Loc.T("正在播放音乐，以显示歌词为例", "Music plays, here with its lyrics"), On(usual)) { View = view, Seconds = before }, new(Loc.T("切换到下一首", "The next song starts"), part ? On(all) : On(whole) with { Notice = Core.Notices.NoticeShapeMotion.None }) { View = view, Seconds = shown },
            new(Loc.T("几秒后恢复", "A few seconds later, as before"), On(part ? all : DemoRow.Face("track-after", next with { At = 0 }))) { View = view, Seconds = 1.6 }];
    }) with { Tall = .45 };

    private Demo FitDemo(RowSpec row)
    {
        bool lyric = row.Id == "mFitLyrics"; string word = lyric ? Loc.T("歌词", "lyric") : Loc.T("歌名", "title"), kind = lyric ? "lyric" : "title";
        const double before = 1.4;
        DemoRow.Stop[] Stops(bool fits) { string end = fits ? "-fits" : ""; return [new(0, lyric ? "row-left" : "row-left-next", $"{kind}-brief{end}", lyric ? "row-right" : "row-right-next"), new(before, "row-left", $"{kind}-long{end}", "row-right")]; }
        // Close enough for the widest, and the same for both choices.
        var view = Close(Math.Min(2.6, DemoStage.W / (Stops(true).Concat(Stops(false)).Max(stop => stop.Width) + 40)));
        return OnOff(row, Loc.T($"{word}较长时，岛随之变宽。", $"The island widens for a long {word}."), Loc.T($"宽度固定，放不下的{word}滚动显示。", $"The width is fixed, and a {word} that does not fit scrolls."), on =>
        {
            var stops = Stops(on); var face = DemoRow.Face(kind + on, stops); var film = DemoPictures.Of(stops[1].Text).Films is { Count: > 0 } films ? films[0] : null;
            DemoStep Step(string caption, int stop, double seconds) => new(caption, DemoIsland.Rest(CompactStyle.Notch, face, width: stops[stop].Width)) { View = view, Seconds = seconds };
            return [Step(Loc.T($"{word}较短", $"A short {word}"), 0, before), Step(on ? Loc.T($"{word}较长，岛变宽", $"A long {word}: the island widens") : Loc.T($"{word}较长，文字滚动", $"A long {word}: the words scroll"), 1, film is null ? 1.8 : film.Frames / film.Rate + .5)];
        }) with { Tall = .45 };
    }

    // ---- The file transfer ----
    private Demo DragOutDemo(RowSpec row) => Compare(row, new[] { TransferDragOut.Copy, TransferDragOut.Move }, left => left == TransferDragOut.Copy ? Loc.T("左键拖出后，中转站与原位置的文件都保留。按住右键拖出则为移动。", "Dragged out with the left button, the file stays in the file transfer and where it came from. The right button moves it.") : Loc.T("左键拖出后，原文件移到新位置，并从中转站移除。按住右键拖出则为复制。", "Dragged out with the left button, the file itself moves and leaves the file transfer. The right button copies it."), left =>
    {
        bool copies = left == TransferDragOut.Copy; var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var panel = rest.Opened(DemoFace.Picture("shelf-3")); var again = rest.Opened(DemoFace.Picture(copies ? "shelf-3" : "shelf-2"));
        var view = Close(1.2); var folder = new DemoWindow(DemoWindowKind.Folder, Loc.T("目标文件夹", "Target folder"), new Rect(560, 262, 420, 230)); var full = folder with { Files = 1 };
        // On the first file of the list in the picture, left of the buttons that appear on it, and an empty place in the folder.
        Point idle = new(panel.Box.X + 440, 20), file = new(panel.Box.X + 498, 102), there = new(folder.Box.X + 250, folder.Box.Y + 150);
        DemoStep Step(string caption, DemoIsland island, Point pointer, double seconds) => new(caption, island) { View = view, Window = folder, Pointer = pointer, Seconds = seconds };
        return [Step(Loc.T("中转站里有 3 个文件", "The file transfer holds 3 files"), panel, idle, 1.1),
            // The picture's film has the file's row lit from the pointer's arrival to the end of this step.
            Step(Loc.T("在一个文件上按住左键", "Press the left button on a file"), panel, file, .95) with { Act = DemoAct.Press },
            Step(Loc.T("拖到文件夹", "Drag it to a folder"), panel, there, 1.1) with { Drags = true, Carries = copies ? Loc.T("复制", "Copy") : Loc.T("移动", "Move") },
            Step(Loc.T("松开，文件放入文件夹，面板收起", "Let go: the file is in the folder, and the panel closes"), rest, there, 1.3) with { Window = full },
            // Shorter than the film takes to light the row.
            new(copies ? Loc.T("再次展开，中转站仍有 3 个文件", "Opened again, it still holds 3 files") : Loc.T("再次展开，中转站剩下 2 个文件", "Opened again, it holds 2 files"), again) { View = view, Window = full, Seconds = 1.3 }];
    });
}

// The collapsed row while a song plays, put together from pictures of its three pieces: what stands left of the text, the text, and
// what stands right of it. The text changes at once; where its room changes with it, the two ends move apart or together and the
// words show as far as the room holds them, from its middle outwards, as the row itself does it (MainWindow.SlideCompactRow).
internal sealed class DemoRow : FrameworkElement, IDemoLive
{
    // What shows from so many seconds on: the names of the three pictures.
    public sealed record Stop(double At, string Left, string Text, string Right)
    {
        public double Width => DemoPictures.Of(Left).W + DemoPictures.Of(Text).W + DemoPictures.Of(Right).W;
    }
    public static DemoFace Face(string key, params Stop[] stops) => new("row-" + key, new Size(stops.Max(stop => stop.Width), DemoPictures.Of(stops[0].Left).H), () => new DemoRow(stops));

    // How long the island takes to its new width, as the stage moves it.
    private const double Widening = .36;
    private readonly Stop[] _stops;
    private readonly Canvas _pieces = new(), _room = new() { ClipToBounds = true };
    private readonly Dictionary<string, DemoPicture> _made = [];

    private DemoRow(Stop[] stops)
    {
        _stops = stops; IsHitTestVisible = false; AddVisualChild(_pieces); _pieces.Children.Add(_room);
        foreach (var stop in stops)
            foreach (var (name, into) in new[] { (stop.Left, _pieces), (stop.Text, _room), (stop.Right, _pieces) })
                if (!_made.ContainsKey(name)) into.Children.Add(_made[name] = new DemoPicture(name));
        Height = DemoPictures.Of(stops[0].Left).H; At(0);
    }

    // The pictures are no logical children: they take their time from here, a text's from when it came.
    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _pieces;
    protected override Size MeasureOverride(Size room) { _pieces.Measure(room); return default; }
    protected override Size ArrangeOverride(Size size) { _pieces.Arrange(new Rect(size)); return size; }

    public void At(double seconds)
    {
        // The moment between two steps is still the first one's, which rests there when it is played alone.
        int now = Math.Max(0, Array.FindLastIndex(_stops, stop => stop.At < seconds - 1e-6)); var stop = _stops[now]; double since = seconds - stop.At;
        double width = now == 0 ? stop.Width : DemoStage.Mix(_stops[now - 1].Width, stop.Width, Soft.InOut.Ease(Math.Clamp(since / Widening, 0, 1)));
        DemoPicture left = _made[stop.Left], text = _made[stop.Text], right = _made[stop.Right];
        foreach (var picture in _made.Values) picture.Visibility = picture == left || picture == text || picture == right ? Visibility.Visible : Visibility.Collapsed;
        double start = (_stops.Max(each => each.Width) - width) / 2, room = Math.Max(0, width - left.Width - right.Width);
        Canvas.SetLeft(left, start); Canvas.SetLeft(right, start + width - right.Width); Canvas.SetLeft(_room, start + left.Width); _room.Width = room; _room.Height = text.Height; Canvas.SetLeft(text, (room - text.Width) / 2);
        left.At(seconds); right.At(seconds); text.At(since);
    }
}
