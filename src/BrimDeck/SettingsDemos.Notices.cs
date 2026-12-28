using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// Demonstrations of the notices on the island, with the looks they have by default.
public sealed partial class SettingsWindow
{
    private static readonly NoticeLevelStyles UsualLooks = new DeckSettings().NoticeStyles;
    private static Color? LightOf(NoticeLevel level) => level != NoticeLevel.Plain && UsualLooks.For(level).Light ? IslandNotice.DefaultLight : null;

    // The island as a notice arrives. Only the rebound takes a width that fits the words; the others keep the island's own.
    private static DemoIsland Arriving(DemoIsland rest, string face, NoticeLevel level, NoticeShapeMotion? motion = null)
    {
        var moves = motion ?? UsualLooks.For(level).EffectiveMotion; bool springs = moves == NoticeShapeMotion.Rebound; var shown = DemoNoticeFace.Of(face);
        return (springs ? rest.Widened(shown.Size.Width) : rest) with { Face = shown, Notice = moves, Light = LightOf(level), Liquid = moves == NoticeShapeMotion.Liquid, Springs = springs };
    }
    private static DemoIsland Settled(DemoIsland island) => island with { Light = null, Liquid = false, Springs = false, Forms = false };
    private static DemoIsland Again(DemoIsland island) => island with { Springs = false, Replays = true, Pulse = island.Springs };
    // Until a notice that stays plays again, from the moment it comes.
    private static double UntilAgain(DemoIsland island) => AttentionCoordinator.PersistentReplay.TotalSeconds + (island.Springs ? 0 : DemoNoticeMotion.Leaves);
    // As long as a notice shows by default; English words that scroll get the time to pass once.
    private static double Shown(DemoIsland island) => !island.Springs && Loc.IsEnglish ? 5 : NoticeStyle.DefaultSeconds;
    // All of it at the same distance, close to the middle of the screen's top edge.
    private static List<DemoStep> Near(double times, IEnumerable<DemoStep> steps) => [.. steps.Select(step => step with { View = BrimDeck.DemoView.Top(times) })];

    private static string AsBefore(bool stays) => stays ? Loc.T("处理后恢复原样", "Once dealt with, as before") : Loc.T("恢复原样", "As before");
    private static string AtRest => Loc.T("收起时", "Collapsed");

    private Demo LevelsDemo()
    {
        DemoOption Option(NoticeLevel level, string face, string name, string note, string comes)
        {
            var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var arrives = Arriving(rest, face, level); bool stays = level == NoticeLevel.Persistent;
            List<DemoStep> steps = [new(AtRest, rest) { Seconds = .8 }, new(comes, arrives) { Seconds = stays ? UntilAgain(arrives) : level == NoticeLevel.Glow ? Shown(arrives) : NoticeStyle.DefaultSeconds }];
            if (stays) steps.Add(new(Loc.T("约每 3 秒重复一次效果", "It plays again about every 3 seconds"), Again(arrives)) { Seconds = 2.4 });
            return new(null, name, note, Near(2.6, [.. steps, new(AsBefore(stays), rest)]));
        }
        return new([
            Option(NoticeLevel.Plain, "notice-copied", Loc.T("轻提示", "Subtle"), Loc.T("默认只显示几秒文字，没有光。用于剪贴板、配额和设备电量。", "By default words for a few seconds, without light. For the clipboard, quotas and device batteries."), Loc.T("复制文字后，显示几秒", "Text is copied: shown for a few seconds")),
            Option(NoticeLevel.Glow, "notice-message", Loc.T("闪动", "Flash"), Loc.T("默认显示几秒并闪亮两次，放不下的文字会滚动。用于新消息等普通通知。", "By default shown for a few seconds with two flashes; words that do not fit scroll. For messages and other ordinary notices."), Loc.T("收到新消息，显示几秒", "A message comes in: shown for a few seconds")),
            Option(NoticeLevel.Persistent, "notice-call", Loc.T("常驻", "Stay"), Loc.T("一直显示，直到你处理或超过最长停留时间。用于来电、闹钟和日程提醒；Agent 审批可以在 Agent 页改为常驻。", "Stays until you deal with it or its longest time is over. For calls, alarms and events; approvals of agents can be made to stay on the Agents page."), Loc.T("收到来电，一直显示", "A call comes in: it stays"))
        ]) { Title = Loc.T("三种提示方式", "The three kinds of notice"), Start = 1, Tall = .5, Applies = false };
    }

    // The rows of the two kinds share it; the one of the kind that stays shows a call.
    private Demo MotionDemo(RowSpec row)
    {
        bool stays = row.Id.StartsWith("st", StringComparison.Ordinal); var level = stays ? NoticeLevel.Persistent : NoticeLevel.Glow;
        return Compare(row, new[] { NoticeShapeMotion.None, NoticeShapeMotion.Liquid, NoticeShapeMotion.Rebound },
            motion => motion switch
            {
                NoticeShapeMotion.Liquid => Loc.T("岛的大小不变，边缘像液体一样起伏，从两端传到中间后恢复平静。放不下的文字会滚动。", "The island keeps its size; its edge ripples like a liquid from both ends to the middle and comes to rest. Words that do not fit scroll."),
                NoticeShapeMotion.Rebound => Loc.T("按文字长度改变宽度，略微超过后弹回。", "Its width changes to fit the words, goes a little past them and springs back."),
                _ => Loc.T("岛的大小和形状不变，只切换显示的内容，放不下的文字会滚动。闪光由“辉光”控制。", "The island keeps its size and shape; only what it shows changes, and words that do not fit scroll. The flashes come from Glow.")
            },
            motion =>
            {
                var rest = DemoIsland.Rest(CompactStyle.Capsule, UsualCapsule); var arrives = Arriving(rest, (stays ? "notice-call" : "notice-message") + (motion == NoticeShapeMotion.Rebound ? "-wide" : "-capsule"), level, motion);
                List<DemoStep> steps = [new(AtRest, rest) { Seconds = .8 }, new(stays ? Loc.T("收到来电", "A call comes in") : Loc.T("收到通知", "A notice comes in"), arrives) { Seconds = stays ? UntilAgain(arrives) : Shown(arrives) }];
                if (stays) steps.Add(new(Loc.T("约每 3 秒重复一次", "It plays again about every 3 seconds"), Again(arrives)) { Seconds = 2.4 });
                return Near(2.6, [.. steps, new(AsBefore(stays), rest)]);
            }) with { Tall = .5 };
    }

    // With the pointer: what it does on a notice is what the setting changes. The row can be used only while the panel expands on hover.
    private Demo NoticeHoverDemo(RowSpec row) => OnOff(row, Loc.T("通知出现时，鼠标移上去不展开面板，可以直接单击“打开”。", "During a notice, pointing at it leaves the panel closed, and Open can be clicked on the island."),
        Loc.T("通知出现时，鼠标移上去照常展开面板。此项只在“展开方式”为“悬停展开”时有效。", "During a notice, pointing at it opens the panel as usual. This applies only while Expand on is set to Hover."), on =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var arrives = Arriving(rest, on ? "notice-open" : "notice-message", NoticeLevel.Glow); var calm = Settled(arrives);
        // On: the button's middle, a little low so that its word stays in sight.
        var away = new Point(rest.Box.X + 330, 210); var at = on ? new Point(rest.Box.Right - 36, 22) : rest.On(26, 9);
        List<DemoStep> steps = [new(AtRest, rest) { Pointer = away, Seconds = .8 }, new(Loc.T("收到一条通知", "A notice comes in"), arrives) { Pointer = away, Seconds = 1.3 }];
        if (on) return Near(1.6, [.. steps, new(Loc.T("鼠标移到“打开”上，面板不展开", "The pointer moves to Open; the panel stays closed"), calm) { Pointer = at, Cursor = DemoCursor.Hand, Seconds = 1.3 },
            new(Loc.T("单击“打开”", "Click Open"), calm) { Pointer = at, Cursor = DemoCursor.Hand, Act = DemoAct.Click, Seconds = .6 }, new(Loc.T("打开聊天", "The chat opens"), rest) { Pointer = new(812, 170), Window = new(DemoWindowKind.Chat, Loc.T("聊天", "Chat"), new Rect(340, 64, 440, 300)), Seconds = 1.5 }]);
        return Near(1.6, [.. steps, new(Loc.T("鼠标移到通知上", "The pointer moves onto the notice"), calm) { Pointer = at, Cursor = DemoCursor.Hand, Seconds = 1.65 }, new(Loc.T("照常展开面板", "The panel opens as usual"), rest.Opened(DemoFace.Picture("notices"))) { Pointer = at }]);
    });

    private Demo NoticeOpensDemo(RowSpec row) => OnOff(row, Loc.T("展开后是通知页，并显示这条通知。", "The panel opens on the Notices page, with this notice."), Loc.T("按“每次打开时显示”的选择打开页面，这条通知留在通知页中。", "The page chosen in Page shown on opening opens; the notice is kept on the Notices page."), on =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var arrives = Arriving(rest, "notice-message", NoticeLevel.Glow);
        return Near(1.6, [new(AtRest, rest) { Seconds = .8 }, new(Loc.T("收到一条通知", "A notice comes in"), arrives) { Seconds = 2.4 },
            new(on ? Loc.T("展开后是通知页，显示这条通知", "The panel opens on the Notices page, with this notice") : Loc.T("展开后是所选的页面，这里以“AI 用量”为例", "The panel opens on the chosen page, here AI usage"), rest.Opened(on ? DemoFace.Picture("notices") : UsualPanel)) { Seconds = 2 }]);
    });

    private Demo PopupDemo(RowSpec row) => OnOff(row, Loc.T("临时变成刘海或胶囊显示内容，结束后恢复。", "It becomes the notch or the capsule for a while to show the notice, then goes back."), Loc.T("只在指示条上闪亮，不显示文字；隐藏时没有提示。", "Only the indicator lights up, without words; while hidden, nothing shows."), on =>
    {
        var line = DemoIsland.Rest(CompactStyle.Line, null); var arrives = Arriving(DemoIsland.Rest(CompactStyle.Notch, Usual), "notice-message", NoticeLevel.Glow) with { Forms = true };
        DemoStep[] steps = [new(Loc.T("以前台窗口无边框全屏时“显示为指示条”为例", "With As indicator for a window in front in borderless full screen"), line) { Seconds = 1.2 },
            on ? new(Loc.T("收到通知，临时变成刘海或胶囊，这里以刘海为例", "A notice comes in: it becomes the notch or the capsule for now, here the notch"), arrives) { Seconds = Shown(arrives) }
                : new(Loc.T("收到通知，指示条闪亮", "A notice comes in: the indicator lights up"), line with { Light = LightOf(NoticeLevel.Glow) }) { Seconds = 2.2 },
            new(Loc.T("通知结束后恢复", "The notice ends; the indicator is back"), line)];
        return Near(1.6, steps.Select(step => step with { Window = new(DemoWindowKind.Video, "", DemoWindow.Screen) }));
    });
}
