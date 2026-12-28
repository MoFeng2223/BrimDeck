using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
                ? [first, new(Loc.T("鼠标移到上面，不会展开", "The pointer moves onto it; it stays collapsed"), rest) { View = view, Pointer = at, Seconds = 1.4 }, new(Loc.T("单击", "Click"), rest) { View = view, Pointer = at, Act = DemoAct.Click, Seconds = .6 }, opened]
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
            return [new DemoStep(Loc.T("收起时，鼠标在刘海左侧", "Collapsed, with the pointer at its left part"), rest) { Pointer = at, Seconds = 1.6 },
                new(follows ? Loc.T("展开后，面板在鼠标附近", "Expanded, the panel is near the pointer") : Loc.T("展开后，面板在正中间", "Expanded, the panel is in the middle"),
                    rest.Opened(UsualPanel, follows ? Math.Clamp(at.X, rest.Box.X + half, rest.Box.Right - half) : null)) { Pointer = at, Seconds = 1.8 }];
        });

    private Demo SegmentDemo(RowSpec row)
    {
        string also = Loc.T("鼠标停在未读通知、Agent、文件中转或计划上时，仍打开对应的页面。", " Unread notices, agents, the file transfer and the planner under the pointer still open their own page.");
        var view = BrimDeck.DemoView.Top(1.4);
        DemoOption Option(DefaultDeckPage? value, string name, string note, string opens, DemoFace page)
        {
            // The frames show as the pointer comes near, before it is on the row.
            bool frames = value == DefaultDeckPage.Hover; const double rests = 1; var size = DemoFace.Picture("i-parts").Size;
            var rest = DemoIsland.Rest(CompactStyle.Notch, new DemoFace("parts", size, () => new DemoFramed(frames ? rests + DemoPointer.Travel * .8 : null))); var near = rest.On(34, 23);
            return new(value, name, note, [new DemoStep(Loc.T("收起时", "Collapsed"), rest) { View = view, Pointer = new Point(700, 240), Seconds = rests },
                new(frames ? Loc.T("鼠标靠近歌名，框出音乐部分", "The pointer nears the title; the music parts are framed") : Loc.T("鼠标靠近歌名", "The pointer nears the title"), rest) { View = view, Pointer = near, Seconds = 1.6 },
                new(opens, rest.Opened(page)) { View = view, Pointer = rest.On(34, 8), Seconds = 1.8 }]);
        }
        var demo = new Demo([
            Option(DefaultDeckPage.Last, WordsOf(row, DefaultDeckPage.Last), Loc.T("打开上次停留的页面。", "The page viewed last opens.") + also, Loc.T("打开上次停留的“AI 用量”", "AI usage, viewed last, opens"), UsualPanel),
            Option(DefaultDeckPage.Hover, WordsOf(row, DefaultDeckPage.Hover), Loc.T("鼠标停在哪一段内容上，就打开对应的页面。停在时间上时，打开上次停留的页面。", "The page of whatever part is under the pointer opens; over the clock, the page viewed last."), Loc.T("打开对应的“音乐”", "Its page, Music, opens"), DemoFace.Picture("i-music")),
            Option(null, Loc.T("固定页面", "One page"), Loc.T("打开选定的页面，这里以“天气”为例。", "The chosen page opens, here Weather.") + also, Loc.T("打开选定的“天气”", "Weather, the chosen page, opens"), DemoFace.Picture("i-weather"))]);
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
            var view = wheel == MouseWheelAction.Volume ? BrimDeck.DemoView.Whole : BrimDeck.DemoView.Top(1.6); var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var panel = rest.Opened(UsualPanel); var at = new Point(462, 122);
            var first = new DemoStep(Loc.T("面板已展开", "The panel is open"), panel) { View = view, Pointer = at, Seconds = 1 };
            return wheel switch
            {
                MouseWheelAction.Pages => [first, new(Loc.T("向下滚动", "Scroll down"), panel) { View = view, Pointer = at, Act = DemoAct.WheelDown, Seconds = 1 }, new(Loc.T("切换到“音乐”", "Music comes next"), rest.Opened(DemoFace.Picture("i-music"))) { View = view, Pointer = at }],
                MouseWheelAction.Volume => [first, new(Loc.T("向上滚动", "Scroll up"), panel) { View = view, Pointer = at, Act = DemoAct.WheelUp, Volume = 42 }, new(Loc.T("音量增大，面板保持不变", "The volume goes up; the panel stays as it is"), panel) { View = view, Pointer = at, Act = DemoAct.WheelUp, Volume = 64 }],
                _ => [first, new(Loc.T("滚动滚轮，没有变化", "Turning the wheel changes nothing"), panel) { View = view, Pointer = at, Act = DemoAct.WheelDown }]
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
            bool moves = grip == GripDoubleClick.Move; var view = BrimDeck.DemoView.Top(moves ? 1.8 : 2.4); var aside = new Point(690, 150);
            // The handle stands just outside the end; the pointer is on it, below its middle.
            static Point End(DemoIsland island) => new(island.Box.Right + 7, 25);
            var rest = DemoIsland.Rest(CompactStyle.Notch, grip == GripDoubleClick.AutoWidth ? DemoFace.Picture("i-notch-music") : Usual); var held = rest with { Grip = DemoGrip.End };
            DemoStep At(string caption, DemoIsland island, Point pointer) => new(caption, island) { View = view, Pointer = pointer, Cursor = island.Grip == DemoGrip.End ? DemoCursor.SizeAcross : island.Moving ? DemoCursor.Move : DemoCursor.Arrow };
            var first = At(Loc.T("收起时", "Collapsed"), rest, aside);
            if (grip == GripDoubleClick.Off) return [first, At(Loc.T("鼠标移到一端，不出现把手", "At an end, no handle appears"), rest, End(rest)) with { Seconds = 1.6 }];
            var shows = At(Loc.T("鼠标移到一端，出现把手", "At an end, a handle appears"), held, End(rest)) with { Seconds = 1.2 };
            if (moves)
            {
                var moving = rest with { Moving = true }; var there = moving with { Box = Rect.Offset(rest.Box, 150, 0) }; var at = rest.On(30, 8); var to = at + new Vector(150, 0);
                return [first, shows, At(Loc.T("双击把手", "Double-click it"), held, End(rest)) with { Act = DemoAct.DoubleClick, Seconds = .7 }, At(Loc.T("进入移动状态，显示描边和移动图标", "It can be moved now, with an outline and the move icon"), moving, End(rest)) with { Seconds = 1.3 },
                    At(Loc.T("在刘海上按住左键", "Press the left button on the notch"), moving, at) with { Act = DemoAct.Press }, At(Loc.T("拖到新位置", "Drag it to its new place"), there, to) with { Drags = true }, At(Loc.T("松开，停在新位置", "Let go: it stays there"), there with { Moving = false }, to) with { Seconds = 1.2 }];
            }
            // With a width of its own the row spreads over it; fitting again, it is the usual one.
            var loose = rest with { Face = DemoFace.Picture("i-notch-loose") }; var fits = DemoIsland.Rest(CompactStyle.Notch, Usual);
            return [first with { Caption = Loc.T("收起时，正在播放音乐", "Collapsed, with music playing") }, shows, At(Loc.T("双击把手，固定为当前宽度", "Double-click it: the width is now fixed"), held, End(rest)) with { Act = DemoAct.DoubleClick, Seconds = 1.4 },
                At(Loc.T("停止播放后，内容减少，宽度不变", "The music stops, less is shown; the width stays"), loose with { Grip = DemoGrip.End }, End(rest)) with { Seconds = 1.6 },
                At(Loc.T("再次双击把手", "Double-click the handle again"), loose with { Grip = DemoGrip.End }, End(rest)) with { Act = DemoAct.DoubleClick, Seconds = .7 }, At(Loc.T("恢复自适应宽度，随内容变窄", "The width fits the content again"), fits, End(rest)) with { Seconds = 1.4 }];
        }) with { Tall = .64 };

    private Demo HandlesDemo(RowSpec row) => OnOff(row, Loc.T("鼠标靠近两侧或底部时出现把手，按住拖动可以调整大小。", "Handles appear near the sides and the bottom; drag one to change the size."), Loc.T("不会出现把手，可以在设置中调整尺寸；设置“调整大小”快捷键后，也可以用快捷键调整。", "No handles; the size can be changed in the settings, or with the resize shortcut once one is set."),
        on =>
        {
            var view = BrimDeck.DemoView.Top(1.5); var face = DemoSized.Face; var small = DemoIsland.Rest(CompactStyle.Notch, Usual).Opened(UsualPanel) with { Face = face };
            DemoIsland Of(double width, double height, DemoGrip grip, bool held = false) => small with { Box = new Rect((DemoStage.W - width) / 2, 0, width, height), Grip = grip, Sized = held };
            // On the handles.
            static Point Side(DemoIsland island) => ResizeGripLayer.RightHandle(new(island.Box.X, island.Box.Y, island.Box.Width, island.Box.Height), PanelHeader.ToolbarFor(island.Box.Height), island.Far); static Point Foot(DemoIsland island) => new(island.Box.X + island.Box.Width / 2, island.Box.Bottom - ResizeGripLayer.HandleInset);
            var first = new DemoStep(Loc.T("面板已展开", "The panel is open"), small) { View = view, Pointer = new Point(690, 96), Seconds = 1 };
            if (!on) return [first, new(Loc.T("鼠标靠近边缘，不出现把手", "Near an edge, no handle appears"), small) { View = view, Pointer = Side(small), Seconds = 1.6 }];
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
            var near = BrimDeck.DemoView.Top(1.5); var handle = ResizeGripLayer.TopHandle(new(open.Box.X, open.Box.Y, open.Box.Width, open.Box.Height));
            return new(null, name,
                capsule ? Loc.T("按住展开面板顶部的把手拖动，可以把胶囊移到屏幕上的任意位置。松开后，“布局”中的偏移随之改变。", "Press the handle at the top of the expanded panel and drag: the capsule moves anywhere on the screen. When you let go, its offsets under Layout change with it.")
                    : Loc.T($"按住展开面板顶部的把手拖动，可以把{name}移到屏幕的任意一边。松开后，“布局”中的“贴靠位置”和偏移随之改变。", $"Press the handle at the top of the expanded panel and drag: the {lower} moves to any edge of the screen. When you let go, Edge and the offset under Layout change with it."),
                [
                    new(Loc.T("面板已展开", "The panel is open"), open) { View = near, Pointer = new Point(700, 150), Seconds = 1 },
                    new(Loc.T("鼠标移到顶部中间，出现把手", "At the middle of the top, a handle appears"), held) { View = near, Pointer = handle, Cursor = DemoCursor.Move, Seconds = 1.2 },
                    new(Loc.T("按住把手", "Press the handle"), held) { View = near, Pointer = handle, Cursor = DemoCursor.Move, Act = DemoAct.Press },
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

    // The row with a title in it, whose parts of the music are framed once from has passed; never when it is null.
    private sealed class DemoFramed : Grid, IDemoLive
    {
        private readonly DemoPicture _plain = new("i-parts"), _framed = new("i-framed") { Opacity = 0 };
        private readonly double? _from;
        public DemoFramed(double? from) { _from = from; Children.Add(_plain); Children.Add(_framed); }
        // As long as the panel's own frames take (MainWindow.ShowHoverFrame).
        public void At(double seconds) { _framed.Opacity = _from is { } start ? Soft.Out.Ease(Math.Clamp((seconds - start) / .14, 0, 1)) : 0; _plain.Opacity = _framed.Opacity < 1 ? 1 : 0; }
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
