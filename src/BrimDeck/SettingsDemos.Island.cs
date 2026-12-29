using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using BrimDeck.Core;

namespace BrimDeck;

// Demonstrations of the island itself: where it is, how it opens, its grips and what it shows. Whether the panel opens on hovering or on a
// click is the user's choice, so only the demonstration of that choice shows it; the others go from the island at rest to the panel.
public sealed partial class SettingsWindow
{
    // The rows of the line's edge and of the notch's share it.
    private static bool OfLine(RowSpec row) => row.Id.StartsWith('l');

    // At the bottom, where the taskbar usually is.
    // The row keeps no value while the edge's usual anchor holds, so the choice in use is asked of the settings.
    private Demo AnchorDemo(RowSpec row)
    {
        var style = OfLine(row) ? CompactStyle.Line : CompactStyle.Notch;
        var demo = Compare(row, new[] { EdgeAnchor.Screen, EdgeAnchor.Taskbar },
            anchor => anchor == EdgeAnchor.Screen ? Loc.T("贴在屏幕最边缘，会盖住一部分任务栏。", "At the very edge of the screen, over part of the taskbar.") : Loc.T("贴在任务栏的内侧，不遮挡任务栏。", "Against the taskbar's inner side, covering none of it."),
            anchor =>
            {
                var rest = DemoIsland.Rest(style, Usual, ScreenEdge.Bottom, overTaskbar: anchor == EdgeAnchor.Screen);
                return [new(Loc.T("收起时", "Collapsed"), rest) { View = DemoView.Foot, Seconds = 1.4 }, new(Loc.T("展开后", "Open"), rest.Opened(DemoFace.Picture("usage-off"))) { View = DemoView.Foot }];
            });
        return demo with { Options = [.. demo.Options.Select(option => option with { Now = () => Equals(option.Value, DeckSettings.Anchor(style, S.CompactEdge(style), style == CompactStyle.Line ? S.LineAnchor : S.NotchAnchor)) })] };
    }

    private Demo CapsuleTopDemo() => new([.. new[] { 5d, 48d }.Select(top =>
    {
        bool floats = top > CollapsedHover.BridgeMaxGap; var rest = DemoIsland.Rest(CompactStyle.Capsule, UsualCapsule, top: top); var view = BrimDeck.DemoView.Top(1.6);
        return new DemoOption(top, $"{top:0} DIP", floats ? Loc.T("距顶部超过 10 DIP：展开后的面板悬浮在胶囊所在的位置，四角都是圆角。", "More than 10 DIP from the top: the panel floats where the capsule is, with all four corners rounded.") : Loc.T("距顶部不超过 10 DIP：展开后的面板贴在屏幕顶端，顶部两角为直角。", "Within 10 DIP of the top: the panel hangs from the top of the screen, with square top corners."),
            [new DemoStep(Loc.T($"胶囊距屏幕顶部 {top:0} DIP", $"The capsule is {top:0} DIP from the top"), rest) { View = view, Seconds = 1.4 },
                new(floats ? Loc.T("展开后，面板悬浮在原处", "Expanded, the panel floats in its place") : Loc.T("展开后，面板贴在屏幕顶端", "Expanded, the panel hangs from the top of the screen"), rest.Opened(floats ? DemoFace.Picture("usage-off") : UsualPanel)) { View = view }]);
    })]);

    private Demo LineOpensDemo(RowSpec row) => Compare(row, new[] { IndicatorOpens.Panel, IndicatorOpens.Capsule, IndicatorOpens.Notch },
        opens => opens switch
        {
            IndicatorOpens.Panel => Loc.T("从指示条直接打开面板。", "The indicator opens the panel."),
            IndicatorOpens.Capsule => Loc.T("按“展开方式”展开时先变成胶囊，再单击胶囊打开面板。", "Opened as Expand on is set, it turns into the capsule first; a click on that opens the panel."),
            _ => Loc.T("按“展开方式”展开时先变成刘海，再单击刘海打开面板。", "Opened as Expand on is set, it turns into the notch first; a click on that opens the panel.")
        },
        opens =>
        {
            var view = BrimDeck.DemoView.Top(1.6); var line = DemoIsland.Rest(CompactStyle.Line, null); var first = new DemoStep(Loc.T("收起时是指示条", "Collapsed, it is the indicator"), line) { View = view, Seconds = 1.2 };
            if (opens == IndicatorOpens.Panel) return [first, new(Loc.T("直接打开面板", "The panel opens"), line.Opened(UsualPanel)) { View = view }];
            bool capsule = opens == IndicatorOpens.Capsule; var island = capsule ? DemoIsland.Rest(CompactStyle.Capsule, UsualCapsule) : DemoIsland.Rest(CompactStyle.Notch, Usual); var at = island.On(60, 5);
            return [first, new(capsule ? Loc.T("变成胶囊", "It turns into the capsule") : Loc.T("变成刘海", "It turns into the notch"), island) { View = view, Seconds = 1.2 },
                new(capsule ? Loc.T("单击胶囊", "Click the capsule") : Loc.T("单击刘海", "Click the notch"), island) { View = view, Pointer = at, Act = DemoAct.Click },
                new(Loc.T("打开面板", "The panel opens"), island.Opened(UsualPanel)) { View = view, Pointer = at }];
        });

    private Demo WayDemo(RowSpec row) => Compare(row, new[] { false, true },
        click => click ? Loc.T("鼠标经过不会展开，单击后才展开，可以避免误触。", "Passing over it does nothing; it opens on a click, so not by accident.") : Loc.T("鼠标移到岛上就展开。", "It opens as the pointer moves onto it."),
        click =>
        {
            var view = BrimDeck.DemoView.Top(1.6); var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var at = rest.On(60, 5); var aside = new Point(720, 230);
            var first = new DemoStep(Loc.T("收起时", "Collapsed"), rest) { View = view, Pointer = aside };
            var opened = new DemoStep(Loc.T("展开", "It opens"), rest.Opened(UsualPanel)) { View = view, Pointer = at };
            return click
                ? [first, new(Loc.T("鼠标移到上面，不会展开", "The pointer moves onto it; it stays collapsed"), rest) { View = view, Pointer = at, Seconds = 1 }, new(Loc.T("单击", "Click"), rest) { View = view, Pointer = at, Act = DemoAct.Click, Seconds = .4 }, opened]
                : [first, new(Loc.T("鼠标移到上面", "The pointer moves onto it"), rest) { View = view, Pointer = at, Seconds = .6 }, opened];
        });

    // The two differ only where the notch is wider than every page, so it shows nearly all it can (MainWindow.LayoutExpansion). The pointer
    // rests where it opened the panel from; how it did is the user's choice.
    private Demo PlaceDemo(RowSpec row) => Compare(row, new[] { false, true },
        follows => (follows ? Loc.T("面板在鼠标附近展开，但不会超出刘海或胶囊的两端。", "The panel opens near the pointer, within the ends of the notch or capsule.") : Loc.T("面板从刘海或胶囊的正中间展开。", "The panel opens from the middle of the notch or capsule."))
            + Loc.T("只有刘海或胶囊比面板更宽时，两种方式才有区别。", " These differ only when the notch or capsule is wider than the panel."),
        follows =>
        {
            var rest = DemoIsland.Rest(CompactStyle.Notch, DemoFace.Picture("i-wide")); var at = new Point(338, 21); double half = UsualPanel.Size.Width / 2;
            return [new DemoStep(Loc.T("收起时", "Collapsed"), rest) { Pointer = new Point(520, 230) },
                new(Loc.T("鼠标移到刘海左侧", "The pointer moves onto the left part of the notch"), rest) { Pointer = at, Seconds = .6 },
                new(follows ? Loc.T("展开后，面板在鼠标附近", "Expanded, the panel is near the pointer") : Loc.T("展开后，面板在正中间", "Expanded, the panel is in the middle"),
                    rest.Opened(UsualPanel, follows ? Math.Clamp(at.X, rest.Box.X + half, rest.Box.Right - half) : null)) { Pointer = at, Seconds = 1.8 }];
        });

    // Every choice opens the panel twice, since only the second time tells them apart: what was viewed in between counts for the page
    // viewed last and not for a fixed one, and the part under the pointer decides anew each time.
    private Demo SegmentDemo(RowSpec row)
    {
        string also = Loc.T("鼠标停在未读通知、Agent、文件中转或计划上时，仍打开对应的页面。", " Unread notices, agents, the file transfer and the planner under the pointer still open their own page.");
        var view = BrimDeck.DemoView.Top(1.4); var aside = new Point(860, 290); var entry = DemoPictures.Of("i-parts"); var size = new Size(entry.W, entry.H); var music = DemoFace.Picture("i-music");
        DemoStep At(string caption, DemoIsland island, Point pointer, double seconds, (string, string?)? headline = null) => new(caption, island) { View = view, Pointer = pointer, Seconds = seconds, Headline = headline };
        (string, string?) First(string? under = null) => (Loc.T("第一次展开：AI 用量", "First time: AI usage"), under);
        // The pointer leaves, and the panel closes behind it.
        DemoStep[] Closes(DemoIsland open, DemoIsland rest, (string, string?)? headline) => [At(Loc.T("鼠标离开面板", "The pointer leaves the panel"), open, aside, .65, headline), At(Loc.T("面板收起", "The panel closes"), rest, aside, 1, (Loc.T("收起面板", "The panel closes"), null))];

        // The same is done for both: the panel opens on the usage page and closes on the music page. last: it opens there again.
        List<DemoStep> Switched(bool last)
        {
            var rest = DemoIsland.Rest(CompactStyle.Notch, DemoFace.Picture("i-parts")); var on = rest.On(34, 8); var usage = rest.Opened(UsualPanel); var other = rest.Opened(music);
            // The music's button in the header of the usage page.
            var button = usage.Box.TopLeft + new Vector(60.5, 18);
            (string, string?)? set = last ? null : (Loc.T("固定页面：AI 用量", "One page: AI usage"), null), turned = (Loc.T("切换到“音乐”", "Changed to Music"), null);
            return [At(last ? Loc.T("收起时", "Collapsed") : Loc.T("已将“AI 用量”设为固定页面", "AI usage is set as the page"), rest, aside, last ? 1 : 1.5, set), At(Loc.T("鼠标移到上面", "The pointer moves onto it"), rest, on, .6, set),
                At(last ? Loc.T("第一次展开，显示“AI 用量”", "It opens for the first time, on AI usage") : Loc.T("第一次展开，显示固定的“AI 用量”", "It opens for the first time, on AI usage as set"), usage, on, 1.6, First()),
                At(Loc.T("单击“音乐”，切换页面", "Click Music to change the page"), usage, button, .8, First()) with { Act = DemoAct.Click }, At(Loc.T("已切换到“音乐”", "Music is shown"), other, button, 1.3, turned),
                .. Closes(other, rest, turned), At(Loc.T("鼠标再次移到上面", "The pointer moves onto it again"), rest, on, .6),
                last ? At(Loc.T("第二次展开，显示上次停留的“音乐”", "The second time it opens on Music, viewed last"), other, on, 2.4, (Loc.T("第二次展开：音乐", "Second time: Music"), Loc.T("上次停留的页面", "The page viewed last")))
                    : At(Loc.T("第二次展开，仍显示固定的“AI 用量”", "The second time it opens on AI usage again, as set"), usage, on, 2.4, (Loc.T("第二次展开：AI 用量", "Second time: AI usage"), Loc.T("仍是固定的页面", "Still the page that is set")))];
        }

        // The pointer goes along below the row, and the frames follow it; then it moves up and the panel opens on the part it is on.
        List<DemoStep> Followed()
        {
            // The frames go with the pointer from when the row was last collapsed, so each time has a face of its own.
            List<DemoFramed.Mark> first = [], second = [];
            DemoIsland Row(string key, List<DemoFramed.Mark> marks) => DemoIsland.Rest(CompactStyle.Notch, new DemoFace(key, size, () => new DemoFramed(marks)));
            DemoIsland rest = Row("parts", first), again = Row("parts-again", second), usage = rest.Opened(UsualPanel); double left = rest.Box.X + (rest.Box.Width - size.Width) / 2;
            Point Below(string page) { var part = entry.Parts!.Where(one => one.Page == page).MaxBy(one => one.To - one.From)!; return new(left + (part.From + part.To) / 2, rest.On(0, 23).Y); }
            Point Onto(string page) => Below(page) with { Y = rest.On(0, 8).Y };
            var opened = First(Loc.T("鼠标停在用量圆环上", "The pointer is on the usage rings")); var closes = Closes(usage, again, opened);
            DemoStep[] once = [At(Loc.T("收起时", "Collapsed"), rest, aside, .8), At(Loc.T("鼠标靠近天气，框出天气部分", "The pointer nears the weather, and it is framed"), rest, Below("Weather"), 1.1),
                At(Loc.T("鼠标移到歌名附近，框出音乐部分", "It moves near the title, and the music parts are framed"), rest, Below("Music"), 1.1), At(Loc.T("鼠标移到用量圆环附近，框出用量部分", "It moves near the usage rings, and they are framed"), rest, Below("Usage"), 1.1), At(Loc.T("鼠标移到用量圆环上", "It moves onto the usage rings"), rest, Onto("Usage"), .6)];
            DemoStep[] twice = [closes[1], At(Loc.T("鼠标靠近歌名，框出音乐部分", "The pointer nears the title; the music parts are framed"), again, Below("Music"), 1.1), At(Loc.T("鼠标移到歌名上", "It moves onto the title"), again, Onto("Music"), .6)];
            first.AddRange(DemoFramed.Follow(once, aside, rest.Box, left, entry.Parts!)); second.AddRange(DemoFramed.Follow(twice, aside, again.Box, left, entry.Parts!));
            return [.. once, At(Loc.T("打开对应的“AI 用量”", "Its page, AI usage, opens"), usage, Onto("Usage"), 1.6, opened), closes[0], .. twice,
                At(Loc.T("打开对应的“音乐”", "Its page, Music, opens"), again.Opened(music), Onto("Music"), 2.4, (Loc.T("第二次展开：音乐", "Second time: Music"), Loc.T("鼠标停在歌名上", "The pointer is on the title")))];
        }

        var demo = new Demo([
            new(DefaultDeckPage.Last, WordsOf(row, DefaultDeckPage.Last), Loc.T("打开上次停留的页面。", "The page viewed last opens.") + also, Switched(true)),
            new(DefaultDeckPage.Hover, WordsOf(row, DefaultDeckPage.Hover), Loc.T("鼠标停在哪一段内容上，就打开对应的页面。停在时间上时，打开上次停留的页面。", "The page of whatever part is under the pointer opens; over the clock, the page viewed last."), Followed()),
            new(null, Loc.T("固定页面", "One page"), Loc.T("打开选定的页面，这里以“AI 用量”为例。", "The chosen page opens, here AI usage.") + also, Switched(false))]);
        return demo with { Start = S.DefaultPage is DefaultDeckPage.Last or DefaultDeckPage.Hover ? 0 : 2 };
    }

    private Demo WheelDemo(RowSpec row) => Compare(row, new[] { MouseWheelAction.None, MouseWheelAction.Pages, MouseWheelAction.Volume },
        wheel => wheel switch
        {
            MouseWheelAction.Pages => Loc.T("向下滚动打开下一个页面，向上滚动返回上一个页面。", "Scrolling down opens the next page, scrolling up the previous one."),
            MouseWheelAction.Volume => Loc.T("向上滚动增大音量，向下滚动减小音量。", "Scrolling up turns the volume up, scrolling down turns it down."), _ => Loc.T("滚动滚轮时不切换页面，也不调整音量。", "Turning the wheel neither changes the page nor the volume.")
        },
        wheel =>
        {
            // The volume shows over the taskbar, so all of the screen is needed for it.
            var view = wheel == MouseWheelAction.Volume ? BrimDeck.DemoView.Whole : BrimDeck.DemoView.Top(1.6); var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var panel = rest.Opened(UsualPanel);
            // On the free part of the header: over a list of a page the wheel scrolls that list.
            var at = new Point(612, 16);
            // One notch of the wheel a step, some down and then as many up again; the large words stay while the wheel turns one way.
            DemoStep Turned(string caption, string headline, DemoIsland island, bool down, double seconds = 1.1) => new(caption, island) { View = view, Pointer = at, Act = down ? DemoAct.WheelDown : DemoAct.WheelUp, Headline = (headline, null), Seconds = seconds };
            var first = new DemoStep(Loc.T("面板已展开", "The panel is open"), panel) { View = view, Pointer = at, Seconds = .8 };
            switch (wheel)
            {
                case MouseWheelAction.Pages:
                    string next = Loc.T("向下滚动：下一个页面", "Scroll down: the next page"), back = Loc.T("向上滚动：上一个页面", "Scroll up: the previous page");
                    (string Name, DemoFace Page)[] pages = [(Loc.T("AI 用量", "AI usage"), UsualPanel), (Loc.T("音乐", "Music"), DemoFace.Picture("i-music")), (Loc.T("系统监控", "System monitor"), DemoFace.Picture("i-monitor")), (Loc.T("中转站", "Shelf"), DemoFace.Picture("shelf-3"))];
                    // The last page's film marks a file from 1.3 seconds on (DemoFiles); the wheel has gone on by then.
                    return [first, .. pages.Skip(1).Select(one => Turned(Loc.T($"向下滚动，切换到“{one.Name}”", $"Scroll down: {one.Name} comes next"), next, rest.Opened(one.Page), true)),
                        .. pages.SkipLast(1).Reverse().Select(one => Turned(Loc.T($"向上滚动，返回“{one.Name}”", $"Scroll up: back to {one.Name}"), back, rest.Opened(one.Page) with { Back = true }, false))];
                case MouseWheelAction.Volume:
                    // A notch presses the volume key once, which is two percent (MainWindow.WheelVolume).
                    return [first, .. new[] { 42, 44, 46, 48 }.Select(volume => Turned(Loc.T("向上滚动，增大音量", "Scroll up: the volume goes up"), Loc.T("向上滚动：增大音量", "Scroll up: louder"), panel, false, .75) with { Volume = volume }),
                        .. new[] { 46, 44, 42, 40 }.Select(volume => Turned(Loc.T("向下滚动，减小音量", "Scroll down: the volume goes down"), Loc.T("向下滚动：减小音量", "Scroll down: quieter"), panel, true, .75) with { Volume = volume })];
                default:
                    return [first, .. Enumerable.Repeat(Turned(Loc.T("向下滚动，没有变化", "Scrolling down changes nothing"), Loc.T("向下滚动：没有变化", "Scroll down: nothing changes"), panel, true, .75), 3),
                        .. Enumerable.Repeat(Turned(Loc.T("向上滚动，没有变化", "Scrolling up changes nothing"), Loc.T("向上滚动：没有变化", "Scroll up: nothing changes"), panel, false, .75), 3)];
            }
        });

    // Moving goes around the desktop: along the top, to the right side, onto the taskbar and to the left side. Letting go ends move mode
    // (MainWindow.FinishMove), so each place takes a double click of its own; from the second on it is told in short.
    private Demo GripDemo(RowSpec row) => Compare(row, new[] { GripDoubleClick.AutoWidth, GripDoubleClick.Move, GripDoubleClick.Off },
        grip => grip switch
        {
            GripDoubleClick.AutoWidth => Loc.T("双击后，在自适应宽度与固定宽度之间切换。指示条恢复为默认长度。", "A double-click switches between a width that fits the content and a fixed one. The indicator goes back to its usual length."),
            GripDoubleClick.Move => Loc.T("双击后进入移动状态，按住并拖到新位置，松开即可。刘海和指示条可以放在屏幕四边或任务栏上。", "A double-click starts moving it: drag it to its new place and let go. The notch and the indicator go to any edge or onto the taskbar."),
            _ => Loc.T("两端不出现把手，也不能拖动两端调整宽度。", "No handles at the ends, and the ends cannot be dragged to change the width.")
        },
        grip =>
        {
            bool moves = grip == GripDoubleClick.Move; var view = moves ? BrimDeck.DemoView.Whole : BrimDeck.DemoView.Top(2.4); var aside = new Point(690, 150);
            // The handle stands just outside the end; the pointer is on it, away from its middle.
            static Point End(DemoIsland island) => island.Off(island.Length / 2 + 5, island.Depth * .78);
            // Where the whole desktop shows, the notch is set to a height of 40, so that it looks about as large as the usual one on a real screen.
            const double high = 40; var across = DemoFace.Picture("i-notch-high");
            var rest = moves ? DemoIsland.Rest(CompactStyle.Notch, across, high: high) : DemoIsland.Rest(CompactStyle.Notch, grip == GripDoubleClick.AutoWidth ? DemoFace.Picture("i-notch-music") : Usual); var held = rest with { Grip = DemoGrip.End };
            DemoStep At(string caption, DemoIsland island, Point pointer, (string, string?)? headline = null) => new(caption, island) { View = view, Pointer = pointer, Headline = headline, Cursor = island.Grip == DemoGrip.End ? island.Across ? DemoCursor.SizeDown : DemoCursor.SizeAcross : island.Moving ? DemoCursor.Move : DemoCursor.Arrow };
            var first = At(Loc.T("收起时", "Collapsed"), rest, aside); (string, string?) twice = (Loc.T("双击把手", "Double-click the handle"), null);
            if (grip == GripDoubleClick.Off) return [first, At(Loc.T("鼠标移到一端，不出现把手", "At an end, no handle appears"), rest, End(rest), (Loc.T("不显示把手", "No handle"), null)) with { Seconds = 1.6 }];
            var shows = At(Loc.T("鼠标移到一端，出现把手", "At an end, a handle appears"), held, End(rest), twice) with { Seconds = 1.2 };
            if (moves)
            {
                // While it is dragged it shows the move icon alone. The pointer holds it at its middle and beside it, so that it covers nothing.
                var moving = rest with { Moving = true }; var top = rest.Along(150); var at = rest.On(30, 8); (string, string?) drags = (Loc.T("按住并拖动", "Press and drag"), null);
                var side = DemoFace.Picture("i-side-high"); string stands = Loc.T("内容竖排显示", "Its content stands in a column");
                List<DemoStep> steps = [first, shows, At(Loc.T("双击把手", "Double-click it"), held, End(rest), twice) with { Act = DemoAct.DoubleClick, Leads = true, Seconds = .7 }, At(Loc.T("进入移动状态，显示描边和移动图标", "Ready to move, with an outline and the move icon"), moving, End(rest), drags) with { Seconds = 1.3 },
                    At(Loc.T("在刘海上按住左键", "Press the left button on the notch"), moving, at, drags) with { Act = DemoAct.Press }, At(Loc.T("沿屏幕顶部拖动", "Drag it along the top"), top with { Moving = true, Face = null }, at + new Vector(150, 0), drags) with { Drags = true },
                    At(Loc.T("松开，停在新位置", "Let go: it stays there"), top, at + new Vector(150, 0), (Loc.T("屏幕顶部", "Top of the screen"), null)) with { Seconds = 1.1 }];
                void Next(DemoIsland to, string drag, string dropped, (string, string?) place, double away)
                {
                    var last = steps[^1]; var here = last.Island; var pointer = to.Off(0, away);
                    steps.Add(At(Loc.T("再次双击把手，进入移动状态", "Double-click the handle again to move it"), here with { Grip = DemoGrip.End }, End(here), last.Headline) with { Act = DemoAct.DoubleClick, Leads = true, Seconds = 1.5 });
                    steps.Add(At(drag, to with { Moving = true, Face = null }, pointer) with { Drags = true, DragEnds = 1.15 }); steps.Add(At(dropped, to, pointer, place) with { Seconds = 1.3 });
                }
                Next(DemoIsland.Rest(CompactStyle.Notch, side, ScreenEdge.Right, high: high).Along(-40), Loc.T("按住并拖到屏幕右侧", "Press and drag it to the right side"), Loc.T("松开，停在屏幕右侧", "Let go: it stays at the right side"), (Loc.T("屏幕右侧", "Right side"), stands), 92);
                // Where the taskbar is free. Over the taskbar, the pointer puts it on the taskbar rather than above it.
                Next(DemoIsland.Rest(CompactStyle.Notch, across, ScreenEdge.Bottom, overTaskbar: true, high: high).Along(-360), Loc.T("按住并拖到任务栏上", "Press and drag it onto the taskbar"), Loc.T("松开，停在任务栏上", "Let go: it stays on the taskbar"), (Loc.T("任务栏上", "On the taskbar"), null), 46);
                Next(DemoIsland.Rest(CompactStyle.Notch, side, ScreenEdge.Left, high: high).Along(40), Loc.T("按住并拖到屏幕左侧", "Press and drag it to the left side"), Loc.T("松开，停在屏幕左侧", "Let go: it stays at the left side"), (Loc.T("屏幕左侧", "Left side"), stands), 92);
                return steps;
            }
            // With a width of its own the row spreads over it; fitting again, it is the usual one.
            var loose = rest with { Face = DemoFace.Picture("i-notch-loose"), Grip = DemoGrip.End }; var fits = DemoIsland.Rest(CompactStyle.Notch, Usual); (string, string?) stays = (Loc.T("宽度已固定", "Fixed width"), Loc.T("内容减少，宽度不变", "Less content, the same width"));
            return [first with { Caption = Loc.T("收起时，正在播放音乐", "Collapsed, with music playing") }, shows, At(Loc.T("双击把手，固定为当前宽度", "Double-click it: the width is now fixed"), held, End(rest), twice) with { Act = DemoAct.DoubleClick, Seconds = 1.4 },
                At(Loc.T("停止播放后，内容减少，宽度不变", "The music stops, less is shown; the width stays"), loose, End(rest), stays) with { Seconds = 1.6 },
                At(Loc.T("再次双击把手", "Double-click the handle again"), loose, End(rest), stays) with { Act = DemoAct.DoubleClick, Leads = true, Seconds = .7 }, At(Loc.T("恢复自适应宽度，随内容变窄", "The width fits the content again"), fits, End(rest), (Loc.T("恢复自适应宽度", "Auto width again"), Loc.T("宽度随内容变化", "The width follows the content"))) with { Seconds = 1.4 }];
        });

    private Demo HandlesDemo(RowSpec row) => OnOff(row, Loc.T("鼠标靠近两侧或底部时出现把手，按住拖动可以调整大小。", "Handles appear near the sides and the bottom; drag one to change the size."), Loc.T("不会出现把手，可以在设置中调整尺寸；设置“调整大小”快捷键后，也可以用快捷键调整。", "No handles; the size can be changed in the settings, or with the resize shortcut once one is set."),
        on =>
        {
            var view = BrimDeck.DemoView.Top(1.5); var face = DemoSized.Face; var small = DemoIsland.Rest(CompactStyle.Notch, Usual).Opened(UsualPanel) with { Face = face };
            DemoIsland Of(double width, double height, DemoGrip grip, bool held = false) => small with { Box = new Rect((DemoStage.W - width) / 2, 0, width, height), Grip = grip, Sized = held };
            // On the handles.
            static Point Side(DemoIsland island) => ResizeGripLayer.RightHandle(new(island.Box.X, island.Box.Y, island.Box.Width, island.Box.Height), PanelHeader.ToolbarFor(island.Box.Height), island.Far); static Point Foot(DemoIsland island) => new(island.Box.X + island.Box.Width / 2, island.Box.Bottom - ResizeGripLayer.HandleInset);
            var first = new DemoStep(Loc.T("面板已展开", "The panel is open"), small) { View = view, Pointer = new Point(690, 96), Seconds = 1 };
            if (!on) return [first, new(Loc.T("鼠标靠近右边缘，不出现把手", "Near the right edge, no handle appears"), small) { View = view, Pointer = Side(small), Seconds = 1.4 },
                new(Loc.T("鼠标靠近下边缘，不出现把手", "Near the bottom edge, no handle appears"), small) { View = view, Pointer = Foot(small), Seconds = 1.4 }];
            DemoStep Across(string caption, DemoIsland island) => new(caption, island) { View = view, Pointer = Side(island), Cursor = DemoCursor.SizeAcross }; DemoStep Down(string caption, DemoIsland island) => new(caption, island) { View = view, Pointer = Foot(island), Cursor = DemoCursor.SizeDown };
            return [first, Across(Loc.T("鼠标靠近边缘，出现把手", "Near an edge, the handles appear"), Of(520, 200, DemoGrip.Right)) with { Seconds = 1.3 },
                Across(Loc.T("按住右侧的把手", "Press the handle on the right"), Of(520, 200, DemoGrip.Right, true)) with { Act = DemoAct.Press }, Across(Loc.T("向右拖动，面板向两侧同时变宽", "Drag it right: the panel widens to both sides"), Of(640, 200, DemoGrip.Right, true)) with { Drags = true, Seconds = 1.3 },
                Down(Loc.T("松开后，按住底部的把手", "Let go, then press the handle at the bottom"), Of(640, 200, DemoGrip.Bottom, true)) with { Act = DemoAct.Press, Seconds = 1 }, Down(Loc.T("向下拖动，面板变高", "Drag it down: the panel gets taller"), Of(640, 260, DemoGrip.Bottom, true)) with { Drags = true, Seconds = 1.5 }];
        });

    // The layout section's own: the handle above the open panel's clock moves the collapsed surface (MainWindow.Move.cs), which changes
    // the edge and the offsets the section sets. The notch and the indicator go to the edge nearest the pointer, here the taskbar's;
    // the capsule goes anywhere. What the rows then say stands beside it, in the rows' own words.
    private Demo LayoutDemo()
    {
        var styles = Enum.GetValues<CompactStyle>(); var work = new DipRect(0, 0, DemoStage.W, DemoStage.Desktop); var need = new RowNeed(s => s.PanelHandles, "panelHandles");
        static DemoIsland By(DemoIsland island, double x, double y) => island with { Box = Rect.Offset(island.Box, x, y) };
        (string, string) Line(string row, object value) => (_rows[row].Title, WordsOf(_rows[row], value));
        DemoOption Option(CompactStyle style)
        {
            bool capsule = style == CompactStyle.Capsule; string name = StyleName(style), lower = name.ToLowerInvariant(), key = style == CompactStyle.Line ? "l" : "n";
            var rest = DemoIsland.Rest(style, capsule ? UsualCapsule : Usual); var open = rest.Opened(UsualPanel); var held = open with { Grip = DemoGrip.Top };
            var there = capsule ? By(rest, 240, 355) : By(DemoIsland.Rest(style, Usual, ScreenEdge.Bottom), 200, 0);
            // The capsule is held by its middle. The others follow the pointer along their edge only: it stands clear of them and of the move icon.
            Point lifted = capsule ? rest.On() : rest.On(0, 34), dropped = capsule ? there.On() : there.On(0, -34);
            // The words of the rows for the place it was dropped at, worked out as a drop saves it (MainWindow.FinishMove).
            List<(string, string)> card;
            if (capsule) { var (across, top) = CollapsedMove.CapsulePlace(there.Box.X, there.Box.Y, there.Box.Width, work); card = [Line("cTop", top), Line("cOffset", across)]; }
            else
            {
                var (from, to) = CollapsedMove.AlongRange(style, there.Edge, there.OverTaskbar, DemoStage.W, DemoStage.H, work); card = [Line(key + "Edge", there.Edge), Line(key + "Offset", CollapsedMove.Offset(there.On().X, from, to))];
                if (CollapsedMove.AnchorAt(there.Edge, dropped.X, dropped.Y, DemoStage.W, DemoStage.H, work) is { } anchor) card.Insert(1, Line(key + "Anchor", anchor));
            }
            var handle = ResizeGripLayer.TopHandle(new(open.Box.X, open.Box.Y, open.Box.Width, open.Box.Height));
            return new(null, name,
                capsule ? Loc.T("按住展开面板顶部的把手拖动，可以把胶囊移到屏幕上的任意位置。松开后，“布局”中的偏移随之改变。", "Press the handle at the top of the expanded panel and drag: the capsule moves anywhere on the screen. When you let go, its offsets under Layout change with it.")
                    : Loc.T($"按住展开面板顶部的把手拖动，可以把{name}移到屏幕的任意一边。松开后，“布局”中的“贴靠位置”和偏移随之改变。", $"Press the handle at the top of the expanded panel and drag: the {lower} moves to any edge of the screen. When you let go, Edge and the offset under Layout change with it."),
                [
                    new(Loc.T("面板已展开", "The panel is open"), open) { Pointer = new Point(700, 150), Seconds = 1 },
                    new(Loc.T("鼠标移到顶部中间，出现把手", "At the middle of the top, a handle appears"), held) { Pointer = handle, Cursor = DemoCursor.Move, Seconds = 1.2 },
                    new(Loc.T("按住把手", "Press the handle"), held) { Pointer = handle, Cursor = DemoCursor.Move, Act = DemoAct.Press },
                    // The surface is lifted by its middle once the panel has closed.
                    new(Loc.T("开始拖动，面板收起", "Start dragging: the panel closes"), rest) { Pointer = lifted, Cursor = DemoCursor.Move, Act = DemoAct.Press, Seconds = 1 },
                    new(capsule ? Loc.T("拖到任意位置，胶囊跟随鼠标", "Drag it anywhere: the capsule follows the pointer") : Loc.T($"拖到屏幕底部，{name}移到底部", $"Drag it toward the bottom: the {lower} moves to that edge"),
                        // While it is dragged it shows the move icon alone, not what it holds.
                        there with { Moving = true, Face = null }) { Pointer = dropped, Cursor = DemoCursor.Move, Drags = true, Seconds = 1.6 },
                    new(Loc.T("松开，停在新位置", "Let go: it stays there"), there) { Pointer = dropped, Card = card, Seconds = 2.4 }
                ]) { Need = need };
        }
        return new([.. styles.Select(Option)]) { Title = Loc.T("拖动把手移动位置", "Move by dragging the handle"), Start = Array.IndexOf(styles, LaidOut), Applies = false };
    }

    // argument: the style whose width it is (CompactStyle).
    private Demo AutoWidthDemo(string? argument, RowSpec row) => OnOff(row, Loc.T("内容变多时变宽，变少时变窄。", "It widens as more is shown and narrows as less is."), Loc.T("保持设定的宽度，不随内容变化。", "It keeps the width set for it, whatever it shows."),
        on =>
        {
            // Off, it has the width the music needs, which it then keeps without it.
            bool capsule = argument == nameof(CompactStyle.Capsule); string name = capsule ? "i-capsule" : "i-notch"; var view = BrimDeck.DemoView.Top(2.4);
            var few = DemoIsland.Rest(capsule ? CompactStyle.Capsule : CompactStyle.Notch, on ? capsule ? UsualCapsule : Usual : DemoFace.Picture(name + "-loose")); var more = few.Showing(DemoFace.Picture(name + "-music"));
            return [new(Loc.T("显示配额环、天气和时间", "It shows the quota rings, the weather and the clock"), few) { View = view, Seconds = 1.2 },
                new(on ? Loc.T("开始播放音乐，内容增加，自动变宽", "Music starts: there is more to show, and it widens") : Loc.T("开始播放音乐，内容增加，宽度不变", "Music starts: there is more to show; the width stays"), more) { View = view, Seconds = 1.8 },
                new(on ? Loc.T("停止播放，自动变窄", "The music stops, and it narrows") : Loc.T("停止播放，宽度不变", "The music stops; the width stays"), few) { View = view, Seconds = 1.2 }];
        }) with { Tall = .5 };

    // The row with a title in it, and the frames that follow the pointer along it (Follow).
    private sealed class DemoFramed : Grid, IDemoLive
    {
        // From this moment on the frames mark this page's parts; none where the pointer is not near or on the clock.
        public sealed record Mark(double At, IReadOnlyList<Rect> Frames);
        private readonly DemoPicture _row = new("i-parts");
        private readonly DemoFrames _frames;
        public DemoFramed(IReadOnlyList<Mark> marks) { _frames = new(marks); Children.Add(_row); Children.Add(_frames); }
        public void At(double seconds) => _frames.At(seconds);

        // What the frames mark while the pointer goes the way of these steps, as MainWindow.TrackHoverFrame has it: whether it is near the
        // island counts, and otherwise only its place along the row, whose parts meet halfway across each gap.
        public static List<Mark> Follow(IReadOnlyList<DemoStep> steps, Point from, Rect box, double left, IReadOnlyList<DemoPictures.Part> parts)
        {
            var marks = new List<Mark>(); string? marked = null; double began = 0; var near = Rect.Inflate(box, MinApproach, MinApproach);
            foreach (var step in steps)
            {
                var to = step.Pointer!.Value;
                for (double t = 0; t < step.Length; t += 1 / 120d)
                {
                    var at = from + (to - from) * Soft.InOut.Ease(Math.Clamp(t / DemoPointer.Travel, 0, 1));
                    string? page = near.Contains(at) ? parts[CollapsedHover.PartAt([.. parts.Select(part => (part.From, part.To))], at.X - left)].Page : null;
                    if (page == marked) continue;
                    marked = page; marks.Add(new(began + t, page is null ? [] : [.. parts.Where(part => part.Page == page).Select(part => new Rect(part.X, part.Y, part.W, part.H))]));
                }
                from = to; began += step.Length;
            }
            return marks;
        }
        // The shadow's reach in the default themes (MainWindow.HoverApproachOnStage).
        private const double MinApproach = 18;
    }

    // The frames of MainWindow.ShowHoverFrame in the default theme: together they fade in and out, and glide to the next part.
    private sealed class DemoFrames : FrameworkElement
    {
        private const double Fade = .14, Glide = .16;
        private static readonly Brush Fill = UI.Brush(Color.FromArgb(0x1C, 255, 255, 255)), Edge = UI.Brush(Color.FromArgb(0x4A, 255, 255, 255));
        private static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut }, In = new CubicEase { EasingMode = EasingMode.EaseIn };
        private readonly IReadOnlyList<DemoFramed.Mark> _marks;
        private double _t = -1;
        public DemoFrames(IReadOnlyList<DemoFramed.Mark> marks) { _marks = marks; IsHitTestVisible = false; }
        public void At(double seconds) { if (_t == seconds) return; _t = seconds; InvalidateVisual(); }

        protected override void OnRender(DrawingContext drawing)
        {
            var (frames, shown) = Now(_t); if (shown <= 0) return;
            drawing.PushOpacity(shown);
            foreach (var frame in frames)
            {
                drawing.DrawRoundedRectangle(Fill, null, frame, 5, 5);
                var ring = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(frame, 5, 5), new RectangleGeometry(Rect.Inflate(frame, -1, -1), 4, 4)); drawing.DrawGeometry(Edge, null, ring);
            }
            drawing.Pop();
        }

        // Every mark goes on from where the one before it had come to, so that any moment can be shown on its own.
        private (IReadOnlyList<Rect> Frames, double Shown) Now(double t)
        {
            IReadOnlyList<Rect> from = [], to = []; double shown = 0, began = 0; bool visible = false;
            (IReadOnlyList<Rect>, double) Reached(double at)
            {
                double way = Out.Ease(Math.Clamp((at - began) / Glide, 0, 1)), turn = Math.Clamp((at - began) / Fade, 0, 1);
                return ([.. to.Select((frame, i) => i < from.Count ? Between(from[i], frame, way) : frame)], visible ? DemoStage.Mix(shown, 1, Out.Ease(turn)) : DemoStage.Mix(shown, 0, In.Ease(turn)));
            }
            foreach (var mark in _marks)
            {
                if (mark.At > t) break;
                var (frames, reached) = Reached(mark.At); bool glides = visible && mark.Frames.Count > 0;
                (from, shown, began, visible) = (glides ? frames : [], reached, mark.At, mark.Frames.Count > 0);
                // Fading out they stay where they are; shown again they appear at their parts.
                to = visible ? mark.Frames : frames;
            }
            return Reached(t);
        }
        private static Rect Between(Rect a, Rect b, double way) => new(DemoStage.Mix(a.X, b.X, way), DemoStage.Mix(a.Y, b.Y, way), DemoStage.Mix(a.Width, b.Width, way), DemoStage.Mix(a.Height, b.Height, way));
    }

    // The usage page as it lays itself out while it is dragged from 520 by 200 to 640 and then to 260 high: a picture every ten DIPs
    // (DemoFaces.Island.cs), each stretched by the few that are missing.
    private sealed class DemoSized : FrameworkElement, IDemoFitted
    {
        private readonly DemoPictures.Film _film = DemoPictures.Of("i-sizes").Films![0];
        private readonly BitmapSource _sheet = DemoPictures.Read("i-sizes");
        private Size _box;
        public static DemoFace Face { get { var entry = DemoPictures.Of("i-sizes"); return new("sizes", new Size(entry.W, entry.H), () => new DemoSized()); } }
        public DemoSized() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        public void Fit(Size box) { if (box == _box) return; _box = box; InvalidateVisual(); }
        protected override void OnRender(DrawingContext drawing)
        {
            if (_box.Width <= 0) return;
            int wider = (int)Math.Round((_box.Width - 520) / 10), taller = (int)Math.Round((_box.Height - 200) / 10), index = Math.Clamp(taller > 0 ? 12 + taller : wider, 0, _film.Frames - 1);
            double width = 520 + 10 * Math.Min(index, 12), height = 200 + 10 * Math.Max(0, index - 12); int w = _sheet.PixelWidth / _film.Columns, h = _sheet.PixelHeight / ((_film.Frames + _film.Columns - 1) / _film.Columns); double scale = w / _film.W;
            var frame = new CroppedBitmap(_sheet, new Int32Rect((int)(index % _film.Columns * w + (_film.W - width) / 2 * scale), index / _film.Columns * h, (int)(width * scale), (int)(height * scale)));
            drawing.DrawImage(frame, new Rect((Width - _box.Width) / 2, 0, _box.Width, _box.Height));
        }
    }
}
