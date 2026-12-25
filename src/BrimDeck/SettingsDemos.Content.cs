using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// Demonstrations of what the island and the panel show: quota rings, readings, music and the file transfer.
public sealed partial class SettingsWindow
{
    // A look at the island's content at three times its size.
    private const double Zoom = 3;
    private DemoIsland Enlarged(string key, double width, params DemoFaces.Part[] parts)
        => new(CompactStyle.Notch, new Rect((DemoStage.W - width) / 2, 0, width, DemoIsland.Thickness * Zoom)) { Scale = Zoom, Face = Faces.Row(key, Zoom, false, parts) };

    private Demo RingDemo(RowSpec row) => Compare(row, new[] { QuotaRingStyle.Single, QuotaRingStyle.Nested, QuotaRingStyle.None },
        style => style switch
        {
            QuotaRingStyle.Single => Loc.T("一个应用一个环，默认显示已用最高的一项额度。", "One ring for each app, by default for the quota used most."),
            QuotaRingStyle.Nested => Loc.T("一个应用一组环，最多三个：外环为 5 小时，中环为每周，内环为单个模型的每周额度，没有这项额度时不显示。", "A set of up to three rings for each app: the outer for 5 hours, the middle for the week, the inner for one model's week, left out where there is no such quota."),
            _ => Loc.T("不画圆环，改为文字。", "No rings, words instead.")
        },
        style =>
        {
            DemoStep Step(string caption, double five, double week, double model)
            {
                (string, string)[] all = [(Loc.T("外环 · 5 小时", "Outer · 5 hours"), Used(five)), (Loc.T("中环 · 每周", "Middle · Weekly"), Used(week)), (Loc.T("内环 · 单个模型每周", "Inner · One model, weekly"), Used(model))];
                double most = Math.Max(five, week); string key = $"{five}-{week}";
                return new(caption, style switch
                {
                    QuotaRingStyle.None => Enlarged(key, 330, DemoFaces.Text("Claude"), DemoFaces.Text($"{Shown(most):0}%", null, FontWeights.SemiBold)),
                    QuotaRingStyle.Nested => Enlarged(key, 260, scale => DemoFaces.Rings(ProviderId.Claude, scale, Shown(five), Shown(week), Shown(model)), DemoFaces.Clock), _ => Enlarged(key, 260, scale => DemoFaces.Rings(ProviderId.Claude, scale, Shown(most)), DemoFaces.Clock)
                }) { Card = style == QuotaRingStyle.Nested ? all : [(five > week ? Loc.T("Claude · 5 小时", "Claude · 5 hours") : Loc.T("Claude · 每周", "Claude · Weekly"), Used(most))], Seconds = 1.8 };
            }
            return [Step(style == QuotaRingStyle.None ? Loc.T("放大显示 Claude 的额度", "Claude's quota, enlarged") : Loc.T("放大显示 Claude 的配额环", "Claude's quota ring, enlarged"), 34, 58, 20),
                Step(style == QuotaRingStyle.None ? Loc.T("使用一段时间后，数值变化", "After some use, the number changes") : S.QuotaRingRemaining ? Loc.T("使用一段时间后，环变短", "After some use, the ring is shorter") : Loc.T("使用一段时间后，环变长", "After some use, the ring is longer"), 62, 70, 28),
                Step(style == QuotaRingStyle.Nested ? Loc.T("5 小时额度重置后，外环重新开始", "Once the 5 hours reset, the outer ring starts over") : Loc.T("5 小时额度重置后，仍显示用得更多的每周额度", "Once the 5 hours reset, the weekly quota, used more, still shows"), 3, 70, 28)];
        });
    // A share as the panel shows it, used or left (QuotaRingRemaining).
    private double Shown(double used) => S.QuotaRingRemaining ? 100 - used : used;
    private string Used(double used) => S.QuotaRingRemaining ? Loc.T($"剩余 {100 - used:0}%", $"{100 - used:0}% left") : Loc.T($"已用 {used:0}%", $"{used:0}% used");

    private Demo RemainingDemo(RowSpec row) => Compare(row, new[] { false, true }, left => left ? Loc.T("环越短，剩下的越少。", "The shorter the ring, the less is left.") : Loc.T("环越长，用掉的越多。", "The longer the ring, the more is used."), left =>
    {
        DemoStep Step(string caption, double used)
        {
            double share = left ? 100 - used : used;
            return new(caption, Enlarged("left" + used, 260, scale => DemoFaces.Rings(ProviderId.Claude, scale, share), DemoFaces.Clock))
            { Card = [(Loc.T("Claude · 每周", "Claude · Weekly"), left ? Loc.T($"剩余 {share:0}%", $"{share:0}% left") : Loc.T($"已用 {share:0}%", $"{share:0}% used"))], Seconds = 1.5 };
        }
        return [Step(Loc.T("刚重置时", "Just reset"), 2), Step(Loc.T("用掉一半", "Half used"), 50), Step(Loc.T("快用完时", "Nearly used up"), 92)];
    });

    private Demo LevelDemo()
    {
        // With the numbers and colors as set.
        double warning = S.MonitorLimits.Warning(MonitorLimit.CpuTemperature), critical = S.MonitorLimits.Critical(MonitorLimit.CpuTemperature); var own = S.MonitorLimits.Get(MonitorLimit.CpuTemperature);
        DemoStep Step(string caption, double degrees, string? color) => new(caption, Enlarged("heat" + degrees, 300, DemoFaces.Text("CPU", PanelTheme.Hex("textSecondary")), DemoFaces.Text($"{degrees:0}°C", color, FontWeights.SemiBold))) { Seconds = 1.6 };
        return new([new(null, "", Loc.T("每一项都可以设置各自的预警值、告警值和颜色。这里以 CPU 温度为例。", "Every reading can have a warning number, a critical number and colors of its own. Here, the CPU temperature."),
            [Step(Loc.T("温度正常", "A normal temperature"), Math.Min(62, warning - 1), null), Step(Loc.T($"达到 {warning:0}°C，变为预警颜色", $"From {warning:0}°C, the warning color"), warning, own.WarningColor ?? MonitorThemeColors.Warning(S)), Step(Loc.T($"达到 {critical:0}°C，变为告警颜色", $"From {critical:0}°C, the critical color"), critical, own.CriticalColor ?? MonitorThemeColors.Critical(S))])]) { Applies = false };
    }

    private Demo EqualizerDemo(RowSpec row) => Compare(row, new[] { EqualizerMode.Flow, EqualizerMode.Spectrum }, mode => mode == EqualizerMode.Flow ? Loc.T("声音的起伏从左流到右。", "The rise and fall of the sound runs from left to right.") : Loc.T("每根条显示一段音高，左低右高。", "Each bar is a range of pitch, low at the left and high at the right."),
        mode => [new(mode == EqualizerMode.Flow ? Loc.T("起伏依次向右传递", "The rise and fall passes to the right") : Loc.T("各条分别跟随不同的音高", "Each bar follows its own pitch"),
            Enlarged("bars" + mode, 250, DemoFaces.Cover, DemoFaces.Bars(mode, S.EqualizerBars))) { Seconds = 5 }]);

    private Demo KaraokeDemo(RowSpec row) => OnOff(row, Loc.T("歌词没有逐字时间时，按估算的进度逐字亮起，可能与演唱不同步。", "Lyrics without word times light word by word at an estimated pace, which may differ from the singing."),
        Loc.T("歌词没有逐字时间时，整句一起亮起。带逐字时间的歌词不受影响，仍逐字亮起。", "Lyrics without word times light a whole line at once. Those with word times still light word by word."),
        on => [new(on ? Loc.T("歌词逐字亮起", "The line lights word by word") : Loc.T("整句一起亮起", "The whole line lights at once"), DemoIsland.Rest(CompactStyle.Notch, null).Opened(Faces.Lyrics(on), 480, 176)) { Seconds = on ? DemoSungLine.Begins + DemoSungLine.Lasts + .4 : 2 }]);

    private Demo TrackDemo(RowSpec row) => Compare(row, new[] { false, true }, part => part ? Loc.T("只在音乐所在的位置显示，其他内容不变。", "Only in the music's place; everything else stays.") : Loc.T("歌名占满整个岛，几秒后恢复。放不下时滚动显示。", "The title takes the whole island for a few seconds. One that does not fit scrolls."), part =>
    {
        var lyric = DemoFaces.Scrolling(Loc.T("寄往没有地址的明天", "Sent without an address")); var next = DemoFaces.Scrolling(Loc.T("灯塔把信读给风听", "A lighthouse reads on")); var title = DemoFaces.Scrolling($"{DemoFaces.NextSong} · {DemoFaces.Band}"); var ring = Faces.Quota(ProviderId.Claude, 34, 58);
        DemoIsland Row(string key, params DemoFaces.Part[] parts) => DemoIsland.Rest(CompactStyle.Notch, Faces.Row(key, parts), 300);
        var usual = Row("lyric", DemoFaces.Cover, lyric, ring, DemoFaces.Clock);
        return [new(Loc.T("正在播放音乐，显示歌词", "Music plays, with its lyrics"), usual) { Pointer = Aside, Seconds = 1.2 }, new(Loc.T("切换到下一首", "The next song starts"), part ? Row("title", DemoFaces.Cover, title, ring, DemoFaces.Clock) : Row("whole", title)) { Pointer = Aside, Seconds = 2.2 },
            new(Loc.T("几秒后恢复", "A few seconds later, as before"), Row("lyric-next", DemoFaces.Cover, next, ring, DemoFaces.Clock)) { Pointer = Aside }];
    });

    private Demo DragOutDemo(RowSpec row) => Compare(row, new[] { TransferDragOut.Copy, TransferDragOut.Move }, left => left == TransferDragOut.Copy ? Loc.T("左键拖出后，中转站与原位置的文件都保留。按住右键拖出则为移动。", "Dragged out with the left button, the file stays in the file transfer and where it came from. The right button moves it.") : Loc.T("左键拖出后，原文件移到新位置，并从中转站移除。按住右键拖出则为复制。", "Dragged out with the left button, the file itself moves and leaves the file transfer. The right button copies it."), left =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Faces.Usual); var panel = rest.Opened(Faces.Shelf(3), 320); int kept = left == TransferDragOut.Copy ? 3 : 2;
        var folder = new DemoWindow(DemoWindowKind.Folder, Loc.T("目标文件夹", "Target folder"), new Rect(410, 166, 236, 128)); var full = folder with { Files = 1 };
        var file = new Point(panel.Box.X + DemoFaces.FileAt.X, DemoFaces.FileAt.Y); var there = new Point(486, 226); string does = left == TransferDragOut.Copy ? Loc.T("复制", "Copy") : Loc.T("移动", "Move");
        return Opening(new DemoStep(Loc.T("中转站里有 3 个文件", "The file transfer holds 3 files"), panel) { Window = folder, Pointer = new Point(330, 128), Seconds = 1.1 }, new(Loc.T("在一个文件上按住左键", "Press the left button on a file"), panel) { Window = folder, Pointer = file, Act = DemoAct.Press },
            new(Loc.T("拖到文件夹", "Drag it to a folder"), panel) { Window = folder, Pointer = there, Drags = true, Carries = does }, new(Loc.T("松开，文件放入文件夹，面板收起", "Let go: the file is in the folder, and the panel closes"), rest) { Window = full, Pointer = there, Seconds = 1.3 },
            new(left == TransferDragOut.Copy ? Loc.T("再次展开，中转站仍有 3 个文件", "Opened again, it still holds 3 files") : Loc.T("再次展开，中转站剩下 2 个文件", "Opened again, it holds 2 files"), rest.Opened(Faces.Shelf(kept), 320)) { Window = full, Pointer = rest.On() });
    });
}
