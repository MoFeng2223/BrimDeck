using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// Demonstrations of how BrimDeck gets along with other windows. How the panel opens (pointing or clicking) is the user's choice, so
// where that is not the point it opens by itself, without the pointer.
public sealed partial class SettingsWindow
{
    private static string AsUsual => Loc.T("这里以避让规则选择“保持原有样式”为例。", " Here the rules above leave BrimDeck as it is.");
    private static string StageUsual => Loc.T("平时", "As usual");
    // No shortcut is set in a new BrimDeck: the one shown is an example.
    private static string SetKeys => Loc.T("展开快捷键，例如|Ctrl+Alt+B", "Expand shortcut, such as|Ctrl+Alt+B");
    private static DemoWindow Page(Rect box) => new(DemoWindowKind.Browser, Loc.T("浏览器", "Browser"), box);

    // argument: the situation (maximized, fullscreen, overlap).
    private Demo AvoidDemo(string? argument, RowSpec row) => Compare(row, new[] { WindowBehavior.Normal, WindowBehavior.PassThrough, WindowBehavior.Line, WindowBehavior.Hide },
        rule => rule switch
        {
            WindowBehavior.Normal => Loc.T("一切照常，会挡住窗口的一部分。", "Everything stays as it is, over part of the window."),
            WindowBehavior.PassThrough => Loc.T("鼠标会穿过 BrimDeck，单击落到下方的窗口，只能用快捷键展开（需要先在“操作方式”中设置）。", "Clicks go through BrimDeck to the window beneath; only a shortcut opens it, once one is set under Controls."),
            WindowBehavior.Line => Loc.T("变成一条细线，仍可展开。", "It becomes a thin line, which still opens."),
            _ => Loc.T("完全消失，鼠标和展开快捷键都无效。通知仍会记入通知页，是否临时显示由通知设置决定。", "It disappears; neither the pointer nor the expand shortcut brings it up. Notices are still kept on the Notices page; whether one shows for a moment is set under Notices.")
        },
        rule =>
        {
            var usual = DemoIsland.Rest(CompactStyle.Notch, Usual); var line = DemoIsland.Rest(CompactStyle.Line, null); var close = BrimDeck.DemoView.Top(rule == WindowBehavior.Line ? 2 : 1.6);
            var shown = rule switch { WindowBehavior.Line => line, WindowBehavior.Hide => usual.Hidden, _ => usual };
            List<DemoStep> steps; DemoWindow before, during; Point at;
            switch (argument)
            {
                case "fullscreen":
                    before = new(DemoWindowKind.Video, Loc.T("浏览器", "Browser"), new Rect(170, 90, 700, 450)); during = before with { Box = DemoWindow.Screen }; at = DemoWindowView.FillButton(before);
                    steps = [new(StageUsual, usual) { Window = before, Pointer = Aside, Seconds = .7 }, new(Loc.T("单击视频的全屏按钮", "Click the video's full screen button"), usual) { Window = before, Pointer = at, Act = DemoAct.Click },
                        new(Loc.T("视频铺满整个屏幕", "The video fills the screen"), usual) { Window = during, Pointer = at }]; break;
                case "overlap":
                    // Held by the free part of its title bar, beside the tabs.
                    before = Page(new Rect(230, 120, 620, 390)); during = before.At(230, 0); at = new Point(684, 16);
                    steps = [new(StageUsual, usual) { Window = before, Pointer = Aside, Seconds = .7 }, new(Loc.T("按住窗口的标题栏", "Press the window's title bar"), usual) { Window = before, Pointer = at with { Y = 136 }, Act = DemoAct.Press },
                        new(Loc.T("拖到 BrimDeck 所在的位置", "Drag it to where BrimDeck is"), usual) { Window = during, Pointer = at, Drags = true }]; break;
                default:
                    before = Page(DemoWindow.Usual); during = before with { Box = DemoWindow.Max }; at = before.MaximizeButton;
                    steps = [new(StageUsual, usual) { Window = before, Pointer = Aside, Seconds = .7 }, new(Loc.T("单击窗口的最大化按钮", "Click the window's maximize button"), usual) { Window = before, Pointer = at, Act = DemoAct.Click },
                        new(Loc.T("窗口最大化", "The window is maximized"), usual) { Window = during, Pointer = at }]; break;
            }
            if (rule == WindowBehavior.Normal)
                return [.. steps, new(Loc.T("BrimDeck 保持不变，挡住窗口的一部分", "BrimDeck stays as it is, over part of the window"), usual) { Window = during, View = close, Seconds = 1.4 }, new(Loc.T("照常展开", "It opens as usual"), usual.Opened(UsualPanel)) { Window = during, View = close }];

            steps.Add(new(rule switch
            {
                WindowBehavior.Line => Loc.T("约 1 秒内变成指示条", "Within about a second it becomes the indicator"), WindowBehavior.Hide => Loc.T("约 1 秒内隐藏", "Within about a second it hides"),
                _ => Loc.T("约 1 秒内开启鼠标穿透，外观默认不变", "Within about a second it lets clicks through; by default it looks the same")
            }, shown) { Window = during, Pointer = at, View = close, Seconds = 1.4 });
            if (rule == WindowBehavior.Line) steps.Add(new(Loc.T("仍可展开", "It still opens"), line.Opened(UsualPanel)) { Window = during, View = close });
            else
            {
                var over = new DemoStep(rule == WindowBehavior.Hide ? Loc.T("鼠标移到原来的位置，也不会出现", "Pointing at its place does not bring it up") : Loc.T("鼠标移到上面，不会展开", "The pointer moves onto it; it stays collapsed"), shown) { Window = during, Pointer = usual.On(), View = close };
                steps.Add(over);
                if (rule == WindowBehavior.PassThrough)
                {
                    during = during with { Hit = true };
                    steps.AddRange([over with { Caption = argument == "fullscreen" ? Loc.T("单击落到下方的窗口，视频暂停", "A click goes to the window beneath: the video pauses") : Loc.T("单击落到下方的窗口，切换了标签页", "A click goes to the window beneath: it switches tabs"), Window = during, Act = DemoAct.Click, Seconds = 1.3 },
                        new(Loc.T("设置展开快捷键后，可以用快捷键展开", "Once an expand shortcut is set, it opens the panel"), usual.Opened(UsualPanel) with { ByKeys = true }) { Window = during, Pointer = usual.On(), Keys = SetKeys, View = close, Seconds = 1.7 }]);
                }
            }
            // The panel a shortcut opened stays open here, and what pass-through leaves as it was has nothing to come back to.
            if (rule == WindowBehavior.PassThrough) return steps;
            switch (argument)
            {
                case "fullscreen":
                    steps.AddRange([new(Loc.T("按 Esc 退出全屏", "Esc leaves full screen"), shown) { Window = during, Keys = "Esc", Seconds = .8 }, new(Loc.T("退出全屏后，BrimDeck 也恢复", "Out of full screen, BrimDeck comes back as it was"), usual) { Window = before }]); break;
                case "overlap":
                    steps.AddRange([new(Loc.T("按住窗口的标题栏", "Press the window's title bar"), shown) { Window = during, Pointer = at, Act = DemoAct.Press }, new(Loc.T("将窗口移开", "Move the window away"), shown) { Window = before, Pointer = at with { Y = 136 }, Drags = true },
                        new(Loc.T("窗口移开后，BrimDeck 也恢复", "With the window moved away, BrimDeck comes back as it was"), usual) { Window = before, Pointer = at with { Y = 136 } }]); break;
                default:
                    steps.AddRange([new(Loc.T("单击窗口的还原按钮", "Click the window's restore button"), shown) { Window = during, Pointer = during.MaximizeButton, Act = DemoAct.Click }, new(Loc.T("窗口还原后，BrimDeck 也恢复", "With the window restored, BrimDeck comes back as it was"), usual) { Window = before, Pointer = during.MaximizeButton }]); break;
            }
            return steps;
        });

    private Demo BehindDemo(RowSpec row) => OnOff(row, Loc.T("后方有最大化的窗口时，也按避让规则处理。", "A maximized window behind the one in use counts for the rules too."), Loc.T("只看正在使用的窗口，后方的窗口不影响。", "Only the window in use counts; those behind it do not."), on =>
    {
        var usual = DemoIsland.Rest(CompactStyle.Notch, Usual); var line = DemoIsland.Rest(CompactStyle.Line, null); var view = BrimDeck.DemoView.Top(1.3);
        var browser = Page(DemoWindow.Max); var folder = new DemoWindow(DemoWindowKind.Folder, Loc.T("项目资料", "Project"), new Rect(300, 150, 520, 290)) { Files = 6 };
        // The file explorer's button on the taskbar.
        var button = new Point(494, DemoStage.Desktop + DemoStage.Taskbar / 2);
        return [new(Loc.T("以最大化时“显示为指示条”为例：浏览器最大化，BrimDeck 显示为指示条", "With As indicator for a maximized window, for example: the browser is maximized, BrimDeck is the indicator"), line) { Window = browser, Pointer = Aside, Seconds = 1.8 },
            new(Loc.T("从任务栏打开另一个窗口", "Open another window from the taskbar"), line) { Window = browser, Pointer = button, Act = DemoAct.Click }, new(Loc.T("正在使用的是较小的窗口", "The window in use is now a smaller one"), line) { Window = browser, Second = folder, Pointer = button },
            new(on ? Loc.T("后方仍有最大化窗口，继续显示为指示条", "A maximized window is still behind it: BrimDeck stays the indicator") : Loc.T("正在使用的窗口没有最大化，恢复为刘海", "The window in use is not maximized: the notch comes back"), on ? line : usual) { Window = browser, Second = folder, Pointer = button, View = view, Seconds = 1.5 }];
    });

    private Demo TopmostDemo(RowSpec row) => OnOff(row, Loc.T("窗口移到同一位置时，BrimDeck 仍显示在上方。", "BrimDeck stays above a window moved to the same place.") + AsUsual, Loc.T("像普通窗口一样会被遮住，展开时才显示在最前面。", "Other windows cover it like any window; it comes to the front only as it opens.") + AsUsual, on =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var view = BrimDeck.DemoView.Top(1.3);
        var window = new DemoWindow(DemoWindowKind.Document, Loc.T("季度报告.docx", "Report.docx"), new Rect(180, 100, 620, 360)); var there = window.At(180, 0) with { Above = !on };
        List<DemoStep> steps = [new(StageUsual, rest) { Window = window, Pointer = Aside, View = view, Seconds = .8 }, new(Loc.T("按住窗口的标题栏", "Press the window's title bar"), rest) { Window = window, Pointer = window.TitleBar, Act = DemoAct.Press, View = view },
            new(on ? Loc.T("拖到同一位置，BrimDeck 仍在上方", "Drag it to the same place: BrimDeck stays above") : Loc.T("拖到同一位置，BrimDeck 被遮住", "Drag it to the same place: it covers BrimDeck"), rest) { Window = there, Pointer = there.TitleBar, Drags = true, View = view, Seconds = 1.8 }];
        if (!on) steps.Add(new(Loc.T("设置展开快捷键后，用快捷键展开，面板显示在最前面", "Once an expand shortcut is set, it brings the panel to the front"), rest.Opened(UsualPanel) with { ByKeys = true }) { Window = there with { Above = false }, Keys = SetKeys, View = view, Seconds = 1.7 });
        return steps;
    });

    // Another program that keeps itself on top: a small video window at the middle of the screen's top edge.
    private static DemoWindow OnTop => new(DemoWindowKind.Video, Loc.T("视频播放器", "Video player"), new Rect(425, 0, 270, 184)) { Above = true };

    private Demo ForceDemo(RowSpec row) => OnOff(row, Loc.T("被其他置顶软件盖住后，会重新显示在最上方。", "Covered by another always-on-top program, it comes back above it."), Loc.T("可能被其他置顶软件盖住。", "Another always-on-top program may cover it."), on =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var view = BrimDeck.DemoView.Top(1.6);
        List<DemoStep> steps = [new(StageUsual, rest) { View = view, Seconds = .9 }, new(Loc.T("另一个置顶软件出现，盖住 BrimDeck", "Another always-on-top program appears and covers BrimDeck"), rest) { Second = OnTop, View = view, Seconds = on ? 1.2 : 1.8 }];
        if (on) steps.Add(new(Loc.T("BrimDeck 重新显示在最上方", "BrimDeck comes back to the top"), rest) { Second = OnTop with { Above = false }, View = view, Seconds = 1.8 });
        return steps;
    });

    // The button on the picture of the settings window; beside its word. scripts/readme-media checks that it is there.
    private static readonly Point RaiseButton = new(776, 330);
    private Demo RaiseDemo()
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var view = new Rect(0, 0, 1008, 567);
        var settings = new DemoWindow(DemoWindowKind.Settings, Loc.T("BrimDeck 设置", "BrimDeck Settings"), new Rect(30, 62, 840, 500)); var at = settings.Box.TopLeft + (Vector)RaiseButton;
        return new([new(null, "", Loc.T("只生效一次。再次被遮住时需要重新点击；希望一直保持在最上方，请开启“强制置顶”。", "It works once. Covered again, it needs another click; to keep it on top, turn on Force on top."),
        [
            new(Loc.T("BrimDeck 被其他置顶软件遮住", "Another always-on-top program covers BrimDeck"), rest) { Window = settings, Second = OnTop, Pointer = new Point(560, 470), View = view, Seconds = 1.2 },
            new(Loc.T("在设置中单击“置顶”", "Click Raise in the settings"), rest) { Window = settings, Second = OnTop, Pointer = at, Act = DemoAct.Click, View = view },
            new(Loc.T("BrimDeck 回到最上方", "BrimDeck is on top again"), rest) { Window = settings with { Hit = true }, Second = OnTop with { Above = false }, Pointer = at, View = view, Seconds = 1.8 },
            new(Loc.T("其他软件重新置顶后，又会遮住 BrimDeck", "Once the other program puts itself on top again, it covers BrimDeck"), rest) { Window = settings, Second = OnTop, Pointer = at, View = view, Seconds = 1.8 }
        ])]) { Applies = false };
    }

    private Demo ThroughDemo(RowSpec row) => OnOff(row, Loc.T("鼠标会穿过 BrimDeck，用快捷键展开（需要先在“操作方式”中设置）。", "The pointer goes through BrimDeck; a shortcut opens it, once one is set under Controls.") + AsUsual, Loc.T("鼠标可以操作 BrimDeck，按“展开方式”的设置悬停或单击展开。", "BrimDeck takes the pointer and opens on hover or on a click, as Expand on is set.") + AsUsual, on =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var window = Page(DemoWindow.Max); var view = BrimDeck.DemoView.Top(1.6); var at = rest.On();
        var first = new DemoStep(Loc.T("BrimDeck 在窗口上方", "BrimDeck is above a window"), rest) { Window = window, Pointer = new Point(790, 230), View = view };
        if (!on) return [first, new(Loc.T("鼠标可以操作 BrimDeck", "BrimDeck takes the pointer"), rest) { Window = window, Pointer = at, View = view }, new(Loc.T("悬停或单击后展开，取决于“展开方式”", "It opens on hover or on a click, as Expand on is set"), rest.Opened(UsualPanel)) { Window = window, Pointer = at, View = view }];
        var through = window with { Hit = true };
        return [first, new(Loc.T("鼠标移到上面，不会展开", "The pointer moves onto it; it stays collapsed"), rest) { Window = window, Pointer = at, View = view }, new(Loc.T("单击落到下方的窗口，切换了标签页", "A click goes to the window beneath: it switches tabs"), rest) { Window = through, Pointer = at, Act = DemoAct.Click, View = view, Seconds = 1.3 },
            new(Loc.T("设置展开快捷键后，可以用快捷键展开", "Once an expand shortcut is set, it opens the panel"), rest.Opened(UsualPanel) with { ByKeys = true }) { Window = through, Pointer = at, Keys = SetKeys, View = view, Seconds = 1.7 }];
    });
}
