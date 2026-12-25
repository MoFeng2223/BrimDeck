using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// Demonstrations of the notices on the island, with the looks chosen for each kind.
public sealed partial class SettingsWindow
{
    private const double NoticeWidth = 200;
    private DemoIsland NoticeRest(CompactStyle style = CompactStyle.Notch, double away = double.NaN) => DemoIsland.Rest(style, Faces.Usual, NoticeWidth, ScreenEdge.Top, away);

    // The light of a kind's notices; null without one.
    private Color? LightOf(NoticeLevel level)
    {
        var style = S.NoticeStyles.For(level);
        if (level == NoticeLevel.Plain || !style.Light) return null;
        return style.Color switch { "" => IslandNotice.DefaultLight, NoticeStyle.AppColor => WeChatGreen, var chosen => (Color)ColorConverter.ConvertFromString(chosen) };
    }
    private static readonly Color WeChatGreen = Color.FromRgb(0x3D, 0xC2, 0x66);

    // The island as a notice arrives. Only the rebound takes a width that fits the words; the others keep the island's own.
    private static DemoIsland Arriving(DemoIsland rest, DemoFace face, NoticeShapeMotion motion, Color? light, double fits)
    {
        bool springs = motion == NoticeShapeMotion.Rebound; var island = springs ? rest.Widened(Math.Max(fits, rest.Box.Width)) : rest;
        return island with { Face = face, Light = light, Liquid = motion == NoticeShapeMotion.Liquid, Springs = springs };
    }
    private static DemoIsland Settled(DemoIsland island) => island with { Light = null, Liquid = false, Pulse = false, Forms = false };
    // It plays again where it stays: the light and the ripples, or with the rebound its ends springing once more.
    private static DemoIsland Again(DemoIsland island) => island with { Pulse = island.Springs, Springs = false };
    private static double MessageWidth => Loc.IsEnglish ? 356 : 268;
    private static double CallWidth => Loc.IsEnglish ? 214 : 212;
    // Words that do not fit are given time to scroll by.
    private static double Reads(NoticeShapeMotion motion) => motion == NoticeShapeMotion.Rebound ? 2 : Loc.IsEnglish ? 5 : 3.2;

    private Demo LevelsDemo()
    {
        DemoOption Option(NoticeLevel level, string name, string note)
        {
            var rest = NoticeRest(); var motion = S.NoticeStyles.For(level).EffectiveMotion; bool stays = level == NoticeLevel.Persistent;
            var arrives = level switch
            {
                NoticeLevel.Plain => Arriving(rest, Faces.Row("copied", DemoFaces.Scrolling(Loc.T("已复制：会议纪要", "Copied: Minutes"))), motion, null, 200),
                NoticeLevel.Persistent => Arriving(rest, Faces.Call, motion, LightOf(level), CallWidth), _ => Arriving(rest, Faces.Message("message"), motion, LightOf(level), MessageWidth)
            };
            List<DemoStep> steps = [new(StageUsual, rest) { Pointer = Aside }, new(level switch { NoticeLevel.Plain => Loc.T("复制文字后，显示几秒", "Text is copied: shown for a few seconds"), NoticeLevel.Persistent => Loc.T("收到来电，一直显示", "A call comes in: it stays"), _ => Loc.T("收到新消息，显示几秒", "A message comes in: shown for a few seconds") }, arrives)
                { Pointer = Aside, Seconds = level == NoticeLevel.Glow ? Reads(motion) : 2 }];
            if (stays) steps.Add(new(Loc.T("约每 3 秒重复一次效果", "It plays again about every 3 seconds"), Again(arrives)) { Pointer = Aside, Seconds = 2 });
            steps.Add(new(stays ? Loc.T("处理后恢复原样", "Once dealt with, as before") : Loc.T("恢复原样", "As before"), rest) { Pointer = Aside });
            return new(null, name, note, steps);
        }
        return new([
            Option(NoticeLevel.Plain, Loc.T("轻提示", "Subtle"), Loc.T("只显示几秒文字，没有光。用于剪贴板、配额和设备电量。", "Words for a few seconds, without light. For the clipboard, quotas and device batteries.")),
            Option(NoticeLevel.Glow, Loc.T("闪动", "Flash"), Loc.T("显示几秒并闪亮两次。用于新消息等普通通知。", "Shown for a few seconds with two flashes. For messages and other ordinary notices.")),
            Option(NoticeLevel.Persistent, Loc.T("常驻", "Stay"), Loc.T("一直显示，直到你处理或超过最长停留时间。用于来电、闹钟和日程提醒；Agent 审批可以在 Agent 页改为常驻。", "Stays until you deal with it or its longest time is over. For calls, alarms and events; approvals of agents can be made to stay on the Agents page."))
        ]) { Title = Loc.T("三种提示方式", "The three kinds of notice"), Start = 1, Applies = false };
    }

    // The rows of the three kinds share it; the one of the kind that stays shows a call.
    private Demo MotionDemo(RowSpec row)
    {
        bool stays = row.Id.StartsWith("st", StringComparison.Ordinal); var light = LightOf(stays ? NoticeLevel.Persistent : NoticeLevel.Glow);
        return Compare(row, new[] { NoticeShapeMotion.None, NoticeShapeMotion.Liquid, NoticeShapeMotion.Rebound },
            motion => motion switch
            {
                NoticeShapeMotion.Liquid => Loc.T("岛的大小不变，边缘像液体一样起伏，从两端传到中间后恢复平静。", "The island keeps its size; its edge ripples like a liquid from both ends to the middle and comes to rest."),
                NoticeShapeMotion.Rebound => Loc.T("按文字长度变宽，略微超过后弹回。", "It widens to fit the words, a little past them, and springs back."), _ => Loc.T("岛的大小不变，只切换显示的内容。", "The island keeps its size; only what it shows changes.")
            },
            motion =>
            {
                var rest = NoticeRest(CompactStyle.Capsule, 16); var arrives = stays ? Arriving(rest, Faces.Call, motion, light, CallWidth) : Arriving(rest, Faces.Message("message"), motion, light, MessageWidth);
                List<DemoStep> steps = [new(StageUsual, rest), new(stays ? Loc.T("收到来电", "A call comes in") : Loc.T("收到通知", "A notice comes in"), arrives) { Seconds = stays ? 2 : Reads(motion) }];
                if (stays && (motion != NoticeShapeMotion.None || light is not null)) steps.Add(new(Loc.T("约每 3 秒重复一次", "It plays again about every 3 seconds"), Again(arrives)) { Seconds = 2 });
                return [.. steps, new(stays ? Loc.T("处理后恢复原样", "Once dealt with, as before") : Loc.T("恢复原样", "As before"), rest)];
            });
    }

    // What opens where no notice decides the page, as "page shown on opening" says: its name and the page, AI usage standing in for
    // the pages that have no picture here.
    private (string Words, DemoFace Page) UsualPageFace()
    {
        string name = _rows.TryGetValue("defaultPage", out var row) ? WordsOf(row, S.DefaultPage) : "";
        return S.DefaultPage switch
        {
            DefaultDeckPage.Last or DefaultDeckPage.Hover => (Loc.T("打开上次停留的“AI 用量”", "AI usage, viewed last, opens"), Faces.Usage()), DefaultDeckPage.Usage => (Loc.T($"打开选定的“{name}”", $"{name}, the chosen page, opens"), Faces.Usage()),
            DefaultDeckPage.Music => (Loc.T($"打开选定的“{name}”", $"{name}, the chosen page, opens"), Faces.Music), DefaultDeckPage.Weather => (Loc.T($"打开选定的“{name}”", $"{name}, the chosen page, opens"), Faces.Forecast),
            DefaultDeckPage.Notices => (Loc.T($"打开选定的“{name}”", $"{name}, the chosen page, opens"), Faces.Notices), _ => (Loc.T("打开选定的页面，这里以“AI 用量”为例", "The chosen page opens, here AI usage"), Faces.Usage())
        };
    }
    private NoticeShapeMotion FlashMotion => S.NoticeStyles.For(NoticeLevel.Glow).EffectiveMotion;

    private Demo NoticeHoverDemo(RowSpec row) => OnOff(row, Loc.T("通知出现时不展开面板，可以直接单击“打开”。", "During a notice the panel stays closed, and Open can be clicked on the island."), S.ClickToExpand ? Loc.T("通知出现时，单击它照常展开面板。", "During a notice, a click opens the panel as usual.") : Loc.T("通知出现时，鼠标移上去照常展开面板。", "During a notice, pointing at it opens the panel as usual."), on =>
    {
        var rest = NoticeRest(); var arrives = Arriving(rest, Faces.Message(on ? "message-open" : "message", on), FlashMotion, LightOf(NoticeLevel.Glow), on ? MessageWidth + 20 : MessageWidth); var calm = Settled(arrives) with { Springs = false };
        var at = on ? new Point(calm.Box.Right - 22, 19) : calm.On();
        List<DemoStep> steps = [new(StageUsual, rest) { Pointer = Aside }, new(Loc.T("收到一条通知", "A notice comes in"), arrives) { Pointer = Aside, Seconds = 1.6 }, new(on ? Loc.T("鼠标移到“打开”上，面板不展开", "The pointer moves to Open; the panel stays closed") : Loc.T("鼠标移到通知上", "The pointer moves onto the notice"), calm) { Pointer = at }];
        if (on) return [.. steps, new(Loc.T("单击“打开”", "Click Open"), calm) { Pointer = at, Act = DemoAct.Click }, new(Loc.T("打开微信", "WeChat opens"), rest) { Pointer = at, Window = new(DemoWindowKind.Chat, Loc.T("微信", "WeChat"), new Rect(150, 74, 380, 206)) }];
        bool notices = S.NoticeOpensPage && DeckPages.Shown(S, DeckPage.Notices); var (words, page) = UsualPageFace();
        return Opening([.. steps, new(notices ? Loc.T("展开通知页", "The Notices page opens") : words, rest.Opened(notices ? Faces.Notices : page)) { Pointer = at }]);
    });

    private Demo NoticeOpensDemo(RowSpec row) => OnOff(row, Loc.T("展开后是通知页，并显示这条通知。", "The panel opens on the Notices page, with this notice."), Loc.T("按“每次打开时显示”的选择打开页面，这条通知留在通知页中。", "The page chosen in Page shown on opening opens; the notice is kept on the Notices page."), on =>
    {
        var rest = NoticeRest(); var arrives = Arriving(rest, Faces.Message("message"), FlashMotion, LightOf(NoticeLevel.Glow), MessageWidth); var calm = Settled(arrives) with { Springs = false }; var at = calm.On(); var (words, page) = UsualPageFace();
        return Opening(new DemoStep(StageUsual, rest) { Pointer = Aside }, new(Loc.T("收到一条通知", "A notice comes in"), arrives) { Pointer = Aside, Seconds = 1.6 }, new(Loc.T("鼠标移到通知上", "The pointer moves onto the notice"), calm) { Pointer = at },
            new(on ? Loc.T("打开通知页，显示这条通知", "The Notices page opens, with this notice") : words, rest.Opened(on ? Faces.Notices : page)) { Pointer = at });
    });

    private Demo PopupDemo(RowSpec row) => OnOff(row, Loc.T("临时变成刘海或胶囊显示内容，结束后恢复。", "It becomes the notch or the capsule for a while to show the notice, then goes back."), Loc.T("只在指示条上闪亮，不显示文字；隐藏时没有提示。", "Only the indicator lights up, without words; while hidden, nothing shows."), on =>
    {
        var line = DemoIsland.Rest(CompactStyle.Line, null); var window = new DemoWindow(DemoWindowKind.Video, "", DemoWindow.Screen);
        // What the indicator turns into, as NoticeBreakthrough.Style chooses it.
        var style = S.IndicatorNoticeStyle switch { NoticePopupStyle.Capsule => CompactStyle.Capsule, NoticePopupStyle.Notch => CompactStyle.Notch, _ => S.Style == CompactStyle.Capsule || S.Style == CompactStyle.Line && (S.LineOpens == IndicatorOpens.Capsule || S.LineOpens == IndicatorOpens.Panel && S.ShapeStyle == CompactStyle.Capsule) ? CompactStyle.Capsule : CompactStyle.Notch };
        var arrives = Arriving(NoticeRest(style), Faces.Message("message"), FlashMotion, LightOf(NoticeLevel.Glow), MessageWidth) with { Forms = true };
        return [new(Loc.T("全屏观看视频时，BrimDeck 是指示条", "During a video in full screen, BrimDeck is the indicator"), line) { Window = window, Pointer = Aside, Seconds = 1.2 },
            on ? new(Loc.T($"收到通知，临时变成{StyleWord(style)}", $"A notice comes in: it becomes the {StyleWord(style)} for now"), arrives) { Window = window, Pointer = Aside, Seconds = Reads(FlashMotion) }
                : new(Loc.T("收到通知，指示条闪亮", "A notice comes in: the indicator lights up"), line with { Light = LightOf(NoticeLevel.Glow) ?? IslandNotice.DefaultLight }) { Window = window, Pointer = Aside, Seconds = 2 },
            new(Loc.T("通知结束后恢复", "The notice is over: as before"), line) { Window = window, Pointer = Aside }];
    });
}
