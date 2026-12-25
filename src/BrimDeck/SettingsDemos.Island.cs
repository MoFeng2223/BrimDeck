using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// Demonstrations of the island itself: where it is, how it opens, its grips and what it shows.
public sealed partial class SettingsWindow
{
    private Demo LineOpensDemo(RowSpec row) => Compare(row, new[] { IndicatorOpens.Panel, IndicatorOpens.Capsule, IndicatorOpens.Notch },
        opens => opens switch
        {
            IndicatorOpens.Panel => S.ClickToExpand ? Loc.T("单击指示条，直接打开面板。", "A click on the indicator opens the panel.") : Loc.T("鼠标移到指示条上，直接打开面板。", "Pointing at the indicator opens the panel."),
            IndicatorOpens.Capsule => Loc.T("先变成胶囊，单击胶囊后打开面板。", "It turns into the capsule first; a click on the capsule opens the panel."),
            _ => Loc.T("先变成刘海，单击刘海后打开面板。", "It turns into the notch first; a click on the notch opens the panel.")
        },
        opens =>
        {
            var line = DemoIsland.Rest(CompactStyle.Line, null); var style = opens == IndicatorOpens.Capsule ? CompactStyle.Capsule : CompactStyle.Notch;
            var island = DemoIsland.Rest(style, Faces.Usual); var at = line.On(dy: 3); string word = StyleWord(style);
            List<DemoStep> steps = [new(Loc.T("收起时是指示条", "Collapsed, it is the indicator"), line) { Pointer = Aside }, new(Loc.T("鼠标移到指示条上", "The pointer moves onto the indicator"), line) { Pointer = at }];
            if (opens == IndicatorOpens.Panel) return Opening([.. steps, new(Loc.T("打开面板", "The panel opens"), line.Opened(Faces.Usage())) { Pointer = at }]);
            if (S.ClickToExpand) steps.Add(new(Loc.T("单击指示条", "Click the indicator"), line) { Pointer = at, Act = DemoAct.Click });
            return [.. steps, new(Loc.T($"变成{word}", $"It turns into the {word}"), island) { Pointer = island.On() }, new(Loc.T($"单击{word}", $"Click the {word}"), island) { Pointer = island.On(), Act = DemoAct.Click },
                new(Loc.T("打开面板", "The panel opens"), island.Opened(Faces.Usage())) { Pointer = island.On() }];
        });

    // The rows of the line's edge and of the notch's share it.
    private static bool OfLine(RowSpec row) => row.Id.StartsWith('l');

    private Demo EdgeDemo(RowSpec row) => Compare(row, new[] { ScreenEdge.Top, ScreenEdge.Bottom, ScreenEdge.Left, ScreenEdge.Right },
        edge => edge switch
        {
            ScreenEdge.Top => Loc.T("面板向下展开。", "The panel opens downwards."), ScreenEdge.Bottom => Loc.T("面板向上展开。", "The panel opens upwards."),
            _ => (edge == ScreenEdge.Left ? Loc.T("面板向右展开，收起时", "The panel opens to the right. Collapsed, ") : Loc.T("面板向左展开，收起时", "The panel opens to the left. Collapsed, "))
                + (OfLine(row) ? Loc.T("指示条沿屏幕侧边竖直放置。", "the indicator stands along the side of the screen.") : Loc.T("内容竖直排列。", "the content is stacked from top to bottom."))
        },
        edge =>
        {
            bool line = OfLine(row), side = edge is ScreenEdge.Left or ScreenEdge.Right; string at = WordsOf(row, edge);
            var rest = DemoIsland.Rest(line ? CompactStyle.Line : CompactStyle.Notch, side ? Faces.Column() : Faces.Usual, side && !line ? 128 : 0, edge, (edge == ScreenEdge.Bottom ? DemoStage.Taskbar : 0) + (line ? 5 : 0));
            if (side && !line) rest = rest with { Box = edge == ScreenEdge.Left ? new(0, rest.Box.Y, 32, rest.Box.Height) : new(DemoStage.W - 32, rest.Box.Y, 32, rest.Box.Height) };
            var panel = side ? rest.Opened(Faces.Usage(2), 340) : rest.Opened(Faces.Usage());
            return Opening(new DemoStep(Loc.T($"贴靠在屏幕{at}", $"At the {at.ToLowerInvariant()} of the screen"), rest) { Pointer = Aside with { X = 440 } }, new(Loc.T("鼠标移到上面", "The pointer moves onto it"), rest) { Pointer = rest.On() },
                new(Loc.T("向屏幕内展开", "It opens into the screen"), panel) { Pointer = rest.On() });
        });

    // The row keeps no value while the edge's usual anchor holds, so the choice in use is asked of the settings.
    private Demo AnchorDemo(RowSpec row)
    {
        var style = OfLine(row) ? CompactStyle.Line : CompactStyle.Notch;
        var demo = Compare(row, new[] { EdgeAnchor.Screen, EdgeAnchor.Taskbar },
            anchor => anchor == EdgeAnchor.Screen ? Loc.T("贴在屏幕最边缘，会盖住一部分任务栏。", "At the very edge of the screen, over part of the taskbar.") : Loc.T("贴在任务栏的内侧，不遮挡任务栏。", "Against the taskbar's inner side, covering none of it."),
            anchor =>
            {
                var rest = DemoIsland.Rest(style, Faces.Usual, 0, ScreenEdge.Bottom, (anchor == EdgeAnchor.Taskbar ? DemoStage.Taskbar : 0) + (style == CompactStyle.Line ? 5 : 0));
                return Opening(new DemoStep(anchor == EdgeAnchor.Taskbar ? Loc.T("以贴靠底部为例：停在任务栏上方", "At the bottom, for example: it stays above the taskbar") : Loc.T("以贴靠底部为例：停在屏幕最底部，盖住任务栏", "At the bottom, for example: it covers the taskbar"), rest) { Pointer = Aside with { Y = 180 }, Seconds = 1.5 },
                    new(Loc.T("鼠标移到上面", "The pointer moves onto it"), rest) { Pointer = rest.On() }, new(Loc.T("向上展开", "It opens upwards"), rest.Opened(Faces.Usage())) { Pointer = rest.On() });
            });
        return demo with { Options = [.. demo.Options.Select(option => option with { Now = () => Equals(option.Value, DeckSettings.Anchor(style, S.CompactEdge(style), style == CompactStyle.Line ? S.LineAnchor : S.NotchAnchor)) })] };
    }

    private Demo CapsuleTopDemo() => new([.. new[] { 5d, 48d }.Select(top =>
    {
        bool floats = top > CollapsedHover.BridgeMaxGap; var rest = DemoIsland.Rest(CompactStyle.Capsule, Faces.Usual, 0, ScreenEdge.Top, top);
        return new DemoOption(top, $"{top:0} DIP", floats ? Loc.T("距顶部超过 10 DIP：展开后的面板悬浮在原处。", "More than 10 DIP from the top: the panel floats where the capsule is.") : Loc.T("距顶部不超过 10 DIP：展开后的面板贴在屏幕顶端。", "Within 10 DIP of the top: the panel hangs from the top of the screen."),
            Opening(new DemoStep(Loc.T($"胶囊距屏幕顶部 {top:0} DIP", $"The capsule is {top:0} DIP from the top"), rest) { Pointer = Aside }, new(Loc.T("鼠标移到上面", "The pointer moves onto it"), rest) { Pointer = rest.On() },
                new(floats ? Loc.T("面板悬浮在原处", "The panel floats in its place") : Loc.T("面板贴在屏幕顶端", "The panel hangs from the top of the screen"), rest.Opened(Faces.Usage())) { Pointer = rest.On() }));
    })]);

    private Demo WayDemo(RowSpec row) => Compare(row, new[] { false, true },
        click => click ? Loc.T("鼠标经过不会展开，单击后才展开，可以避免误触。", "Passing over it does nothing; it opens on a click, so not by accident.") : Loc.T("鼠标移到岛上就展开。", "It opens as the pointer moves onto it."),
        click =>
        {
            var rest = DemoIsland.Rest(CompactStyle.Notch, Faces.Usual); var at = rest.On();
            List<DemoStep> steps = [new(Loc.T("收起时", "Collapsed"), rest) { Pointer = Aside }, new(click ? Loc.T("鼠标移到上面，不会展开", "The pointer moves onto it; it stays collapsed") : Loc.T("鼠标移到上面", "The pointer moves onto it"), rest) { Pointer = at }];
            if (click) steps.Add(new(Loc.T("单击", "Click"), rest) { Pointer = at, Act = DemoAct.Click });
            return [.. steps, new(Loc.T("展开", "It opens"), rest.Opened(Faces.Usage())) { Pointer = at }];
        });

    private Demo PlaceDemo(RowSpec row) => Compare(row, new[] { false, true },
        follows => follows ? Loc.T("面板在鼠标附近展开，但不会超出刘海或胶囊的两端。", "The panel opens near the pointer, within the ends of the notch or capsule.") : Loc.T("面板始终从刘海或胶囊的正中间展开。", "The panel always opens from the middle of the notch or capsule."),
        follows =>
        {
            const double wide = 580, panel = 300;
            var rest = DemoIsland.Rest(CompactStyle.Notch, Faces.Row("wide", 1, true, Faces.Quota(ProviderId.Claude, 34, 58), DemoFaces.Clock), wide);
            var at = new Point(170, 14); double middle = follows ? Math.Max(rest.Box.X + panel / 2, at.X) : DemoStage.W / 2;
            return Opening(new DemoStep(Loc.T("收起时", "Collapsed"), rest) { Pointer = new Point(170, 214) }, new(Loc.T("鼠标移到刘海左侧", "The pointer moves to its left part"), rest) { Pointer = at },
                new(follows ? Loc.T("面板在鼠标附近展开", "The panel opens near the pointer") : Loc.T("面板在正中间展开", "The panel opens in the middle"), rest.Opened(Faces.Usage(2), panel, x: middle)) { Pointer = at });
        });

    private Demo SegmentDemo(RowSpec row)
    {
        string also = Loc.T("鼠标停在未读通知、Agent、文件中转或计划上时，仍打开对应的页面。", " Unread notices, agents, the file transfer and the planner under the pointer still open their own page.");
        DemoOption Option(DefaultDeckPage? value, string name, string note, string opens, DemoFace page)
        {
            var rest = DemoIsland.Rest(CompactStyle.Notch, Faces.Row("parts", 1, true, Faces.Quota(ProviderId.Claude, 34, 58), DemoFaces.Text($"{DemoFaces.Song} · {DemoFaces.Band}"), DemoFaces.Weather), 340); var at = rest.On();
            return new(value, name, note, Opening(new DemoStep(Loc.T("收起时", "Collapsed"), rest) { Pointer = Aside }, new(value == DefaultDeckPage.Hover ? Loc.T("鼠标移到歌名上，框出这一段", "The pointer moves to the title, which is framed") : Loc.T("鼠标移到歌名上", "The pointer moves to the title"), rest with { Frames = value == DefaultDeckPage.Hover }) { Pointer = at },
                new(opens, rest.Opened(page)) { Pointer = at }));
        }
        var demo = new Demo([
            Option(DefaultDeckPage.Last, WordsOf(row, DefaultDeckPage.Last), Loc.T("打开上次停留的页面。", "The page viewed last opens.") + also, Loc.T("打开上次停留的“AI 用量”", "AI usage, viewed last, opens"), Faces.Usage()),
            Option(DefaultDeckPage.Hover, WordsOf(row, DefaultDeckPage.Hover), Loc.T("鼠标停在哪一段内容上，就打开对应的页面。停在时间上时，打开上次停留的页面。", "The page of whatever part is under the pointer opens; over the clock, the page viewed last."), Loc.T("打开对应的“音乐”", "Its page, Music, opens"), Faces.Music),
            Option(null, Loc.T("固定页面", "One page"), Loc.T("打开选定的页面，这里以“天气”为例。", "The chosen page opens, here Weather.") + also, Loc.T("打开选定的“天气”", "Weather, the chosen page, opens"), Faces.Forecast)]);
        return demo with { Start = S.DefaultPage is DefaultDeckPage.Last or DefaultDeckPage.Hover ? 0 : 2 };
    }

    private Demo WheelDemo(RowSpec row) => Compare(row, new[] { MouseWheelAction.None, MouseWheelAction.Pages, MouseWheelAction.Volume },
        wheel => wheel switch
        {
            MouseWheelAction.Pages => Loc.T("向下滚动打开下一个页面，向上滚动返回上一个页面。", "Scrolling down opens the next page, scrolling up the previous one."),
            MouseWheelAction.Volume => Loc.T("向上滚动增大音量，向下滚动减小音量。", "Scrolling up turns the volume up, scrolling down turns it down."), _ => Loc.T("滚动滚轮时没有反应。", "Turning the wheel does nothing.")
        },
        wheel =>
        {
            var rest = DemoIsland.Rest(CompactStyle.Notch, Faces.Usual); var panel = rest.Opened(wheel == MouseWheelAction.Volume ? Faces.Music : Faces.Usage()); var at = new Point(372, 88);
            var first = new DemoStep(Loc.T("面板已展开", "The panel is open"), panel) { Pointer = at, Seconds = 1 };
            return wheel switch
            {
                MouseWheelAction.Pages => [first, new(Loc.T("向下滚动", "Scroll down"), panel) { Pointer = at, Act = DemoAct.WheelDown }, new(Loc.T("切换到“音乐”", "Music comes next"), rest.Opened(Faces.Music)) { Pointer = at }],
                MouseWheelAction.Volume => [first, new(Loc.T("向上滚动", "Scroll up"), panel) { Pointer = at, Act = DemoAct.WheelUp, Volume = 42 }, new(Loc.T("音量增大，面板保持不变", "The volume goes up; the panel stays as it is"), panel) { Pointer = at, Act = DemoAct.WheelUp, Volume = 64 }],
                _ => [first, new(Loc.T("滚动滚轮，没有变化", "Turning the wheel changes nothing"), panel) { Pointer = at, Act = DemoAct.WheelDown }]
            };
        });

    private Demo GripDemo(RowSpec row) => Compare(row, new[] { GripDoubleClick.AutoWidth, GripDoubleClick.Move, GripDoubleClick.Off },
        grip => grip switch
        {
            GripDoubleClick.AutoWidth => Loc.T("双击后，在自适应宽度与固定宽度之间切换。指示条恢复为默认长度。", "A double-click switches between a width that fits the content and a fixed one. The indicator goes back to its usual length."),
            GripDoubleClick.Move => Loc.T("双击后进入移动状态，按住并拖到新位置，松开即可。", "A double-click starts moving it: drag it to its new place and let go."),
            _ => Loc.T("两端不出现把手，也不能拖动两端调整宽度。", "No handles at the ends, and the ends cannot be dragged to change the width.")
        },
        grip =>
        {
            var rest = DemoIsland.Rest(CompactStyle.Notch, Faces.Usual); Point End(DemoIsland island) => new(island.Box.Right + 8, 20);
            List<DemoStep> steps = [new(Loc.T("收起时", "Collapsed"), rest) { Pointer = Aside }];
            var held = rest with { Grip = DemoGrip.End };
            steps.Add(grip == GripDoubleClick.Off ? new(Loc.T("鼠标移到一端，不出现把手", "At an end, no handle appears"), rest) { Pointer = End(rest) } : new(Loc.T("鼠标移到一端，出现把手", "At an end, a handle appears"), held) { Pointer = End(rest) });
            if (grip == GripDoubleClick.AutoWidth)
            {
                var clock = Faces.Row("clock", DemoFaces.Clock); var kept = rest with { Face = clock }; var fits = kept.Widened(84);
                steps.AddRange([new(Loc.T("双击把手，固定为当前宽度", "Double-click it: the width is now fixed"), held) { Pointer = End(rest), Act = DemoAct.DoubleClick, Seconds = 1.4 }, new(Loc.T("显示的内容减少，宽度不变", "Less is shown; the width stays"), kept) { Pointer = End(rest), Seconds = 1.4 },
                    new(Loc.T("再次双击把手", "Double-click the handle again"), kept with { Grip = DemoGrip.End }) { Pointer = End(rest), Act = DemoAct.DoubleClick }, new(Loc.T("恢复自适应宽度，随内容变窄", "The width fits the content again"), fits) { Pointer = End(rest) }]);
            }
            if (grip == GripDoubleClick.Move)
            {
                var moving = rest with { Moving = true }; var there = moving with { Box = Rect.Offset(rest.Box, 180, 0) }; var at = rest.On(); var to = at + new Vector(180, 0);
                steps.AddRange([new(Loc.T("双击把手", "Double-click it"), held) { Pointer = End(rest), Act = DemoAct.DoubleClick }, new(Loc.T("进入移动状态，显示描边和移动图标", "It can be moved now, with an outline and the move icon"), moving) { Pointer = End(rest) },
                    new(Loc.T("在上面按住左键", "Press the left button on it"), moving) { Pointer = at, Act = DemoAct.Press }, new(Loc.T("拖到新位置", "Drag it to its new place"), there) { Pointer = to, Drags = true }, new(Loc.T("松开，停在新位置", "Let go: it stays there"), there with { Moving = false }) { Pointer = to }]);
            }
            return steps;
        });

    private Demo HandlesDemo(RowSpec row) => OnOff(row, Loc.T("鼠标靠近两侧或底部时出现把手，按住拖动可以调整大小。", "Handles appear near the sides and the bottom; drag one to change the size."), Loc.T("不会出现把手，可以在设置中或用快捷键调整尺寸。", "No handles; the size can be changed in the settings or with a shortcut."),
        on =>
        {
            var rest = DemoIsland.Rest(CompactStyle.Notch, Faces.Usual); var panel = rest.Opened(Faces.Usage(), 400); var wide = rest.Opened(Faces.Usage(), 500); var high = rest.Opened(Faces.Usage(), 500, 196);
            Point Side(DemoIsland island) => new(island.Box.Right - 6, 86); Point Foot(DemoIsland island) => new(island.Box.X + island.Box.Width / 2 + 8, island.Box.Bottom - 7);
            List<DemoStep> steps = [new(Loc.T("面板已展开", "The panel is open"), panel) { Pointer = new Point(340, 74), Seconds = 1 }];
            if (!on) return [.. steps, new(Loc.T("鼠标靠近边缘，不出现把手", "Near an edge, no handle appears"), panel) { Pointer = Side(panel) }];
            return [.. steps, new(Loc.T("鼠标靠近边缘，出现把手", "Near an edge, the handles appear"), panel with { Grip = DemoGrip.Right }) { Pointer = Side(panel), Seconds = 1.2 },
                new(Loc.T("按住右侧的把手", "Press the handle on the right"), panel with { Grip = DemoGrip.Right }) { Pointer = Side(panel), Act = DemoAct.Press }, new(Loc.T("向右拖动，左右两侧同时变宽", "Drag it right: both sides widen"), wide with { Grip = DemoGrip.Right }) { Pointer = Side(wide), Drags = true },
                new(Loc.T("松开后，按住底部的把手", "Let go, then press the handle at the bottom"), wide with { Grip = DemoGrip.Bottom }) { Pointer = Foot(wide), Act = DemoAct.Press, Seconds = 1 }, new(Loc.T("向下拖动，面板变高", "Drag it down: the panel gets taller"), high with { Grip = DemoGrip.Bottom }) { Pointer = Foot(high), Drags = true, Seconds = 1.4 }];
        });

    // argument: the style whose width it is (CompactStyle).
    private Demo AutoWidthDemo(string? argument, RowSpec row) => OnOff(row, Loc.T("内容变多时变宽，变少时变窄。", "It widens as more is shown and narrows as less is."), Loc.T("保持设定的宽度，不随内容变化。", "It keeps the width set for it, whatever it shows."),
        on =>
        {
            var style = argument == nameof(CompactStyle.Capsule) ? CompactStyle.Capsule : CompactStyle.Notch;
            var few = Faces.Row("few", Faces.Quota(ProviderId.Claude, 34, 58), DemoFaces.Clock); var more = Faces.Row("more", DemoFaces.Cover, DemoFaces.Text(DemoFaces.Song), Faces.Quota(ProviderId.Claude, 34, 58), DemoFaces.Clock);
            var small = DemoIsland.Rest(style, few, on ? 106 : 230); var large = DemoIsland.Rest(style, more, on ? Loc.IsEnglish ? 224 : 196 : 230);
            return [new(Loc.T("显示配额环和时间", "It shows a quota ring and the clock"), small) { Pointer = Aside }, new(on ? Loc.T("开始播放音乐，内容增加，自动变宽", "Music starts: there is more to show, and it widens") : Loc.T("开始播放音乐，内容增加，宽度不变", "Music starts: there is more to show; the width stays"), large) { Pointer = Aside, Seconds = 1.6 },
                new(on ? Loc.T("停止播放，自动变窄", "The music stops, and it narrows") : Loc.T("停止播放，宽度不变", "The music stops; the width stays"), small) { Pointer = Aside }];
        });

    private Demo FitDemo(RowSpec row)
    {
        bool lyric = row.Id == "mFitLyrics"; string word = lyric ? Loc.T("歌词", "lyric") : Loc.T("歌名", "title");
        string brief = lyric ? Loc.T("晚安", "Good night") : DemoFaces.Song, full = lyric ? Loc.T("海浪替我盖上蓝色的邮戳，寄往没有地址的明天", "And the waves stamped it blue for me, sent to a tomorrow without an address") : Loc.T("晚风邮局（海边小镇露天音乐会现场版）", "Evening Post (live at the seaside town concert)");
        return OnOff(row, Loc.T($"{word}较长时，岛随之变宽。", $"The island widens for a long {word}."), Loc.T($"宽度固定，放不下的{word}滚动显示。", $"The width is fixed, and a {word} that does not fit scrolls."), on =>
        {
            DemoIsland Row(string key, string text, double width) => DemoIsland.Rest(CompactStyle.Notch, Faces.Row(key, DemoFaces.Cover, DemoFaces.Scrolling(text)), on ? width : 190);
            return [new(Loc.T($"{word}较短", $"A short {word}"), Row("brief", brief, Loc.IsEnglish ? 150 : 116)) { Pointer = Aside }, new(on ? Loc.T($"{word}较长，岛变宽", $"A long {word}: the island widens") : Loc.T($"{word}较长，文字滚动", $"A long {word}: the words scroll"), Row("full", full, Loc.IsEnglish ? lyric ? 560 : 360 : 330)) { Pointer = Aside, Seconds = on ? 1.6 : lyric && Loc.IsEnglish ? 8 : 4.6 }];
        });
    }
}
