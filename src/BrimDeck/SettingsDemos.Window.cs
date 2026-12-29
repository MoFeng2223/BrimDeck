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
            _ => Loc.T("完全消失，鼠标移上去也不会出现，只能用快捷键展开（需要先在“操作方式”中设置）。通知仍会记入通知页，是否临时显示由通知设置决定。", "It disappears, and pointing at its place does not bring it up; only a shortcut opens it, once one is set under Controls. Notices are still kept on the Notices page; whether one shows for a moment is set under Notices.")
        },
        rule =>
        {
            var usual = DemoIsland.Rest(CompactStyle.Notch, Usual); var line = DemoIsland.Rest(CompactStyle.Line, null);
            var shown = rule switch { WindowBehavior.Line => line, WindowBehavior.Hide => usual.Hidden, _ => usual };
            // What came of it stays for about two seconds once the change is over, and so does the panel once it is open.
            double stays = rule == WindowBehavior.PassThrough ? 2 : 2.6; const double opened = 2.5;
            // A dragged window reaches and leaves the middle of the screen only, so the desktop's edges are left out.
            List<DemoStep> Shown(List<DemoStep> all) => argument == "overlap" ? Near(1.2, all) : all;
            // What BrimDeck does as the window changes, in the same step and from the same moment.
            string does = rule switch
            {
                WindowBehavior.Normal => Loc.T("BrimDeck 保持不变，挡住窗口的一部分", "BrimDeck stays as it is, over part of it"), WindowBehavior.Line => Loc.T("BrimDeck 同时变成指示条", "BrimDeck becomes the indicator"),
                WindowBehavior.Hide => Loc.T("BrimDeck 同时隐藏", "BrimDeck hides"), _ => Loc.T("BrimDeck 同时开启鼠标穿透，外观默认不变", "BrimDeck lets clicks through; by default it looks the same")
            };
            List<DemoStep> steps; DemoWindow before, during; Point at;
            switch (argument)
            {
                case "fullscreen":
                    before = new(DemoWindowKind.Video, Loc.T("浏览器", "Browser"), new Rect(170, 90, 700, 450)); during = before with { Box = DemoWindow.Screen }; at = DemoWindowView.FillButton(before);
                    steps = [new(StageUsual, usual) { Window = before, Pointer = Aside, Seconds = .7 }, new(Loc.T("单击视频的全屏按钮", "Click the video's full screen button"), usual) { Window = before, Pointer = at, Act = DemoAct.Click },
                        new(Loc.T($"视频进入全屏，{does}", $"The video fills the screen, and {does}"), shown) { Window = during, Pointer = at, Seconds = stays }]; break;
                case "overlap":
                    // Held by the free part of its title bar, beside the tabs.
                    before = Page(new Rect(230, 120, 620, 390)); during = before.At(230, 0); at = new Point(684, 16);
                    steps = [new(StageUsual, usual) { Window = before, Pointer = Aside, Seconds = .7 }, new(Loc.T("按住窗口的标题栏", "Press the window's title bar"), usual) { Window = before, Pointer = at with { Y = 136 }, Act = DemoAct.Press },
                        new(Loc.T($"窗口拖到 BrimDeck 所在的位置，{does}", $"The window overlaps, and {does}"), shown) { Window = during, Pointer = at, Drags = true, Seconds = stays + .5 }]; break;
                default:
                    before = Page(DemoWindow.Usual); during = before with { Box = DemoWindow.Max }; at = before.MaximizeButton;
                    steps = [new(StageUsual, usual) { Window = before, Pointer = Aside, Seconds = .7 }, new(Loc.T("单击窗口的最大化按钮", "Click the window's maximize button"), usual) { Window = before, Pointer = at, Act = DemoAct.Click },
                        new(Loc.T($"窗口最大化，{does}", $"The window is maximized, and {does}"), shown) { Window = during, Pointer = at, Seconds = stays }]; break;
            }
            if (rule == WindowBehavior.Normal) return Shown([.. steps, new(Loc.T("照常展开", "It opens as usual"), usual.Opened(UsualPanel)) { Window = during, Seconds = opened }]);

            if (rule == WindowBehavior.Line) steps.Add(new(Loc.T("仍可展开", "It still opens"), line.Opened(UsualPanel)) { Window = during, Seconds = opened });
            else
            {
                var over = new DemoStep(rule == WindowBehavior.Hide ? Loc.T("鼠标移到原来的位置，也不会出现", "Pointing at its place does not bring it up") : Loc.T("鼠标移到上面，不会展开", "The pointer moves onto it; it stays collapsed"), shown) { Window = during, Pointer = usual.On(), Seconds = 1.8 };
                steps.Add(over);
                if (rule == WindowBehavior.PassThrough)
                {
                    during = during with { Hit = true };
                    steps.AddRange([over with { Caption = argument == "fullscreen" ? Loc.T("单击落到下方的窗口，视频暂停", "A click goes to the window beneath: the video pauses") : Loc.T("单击落到下方的窗口，切换了标签页", "A click goes to the window beneath: it switches tabs"), Window = during, Act = DemoAct.Click, Leads = false },
                        new(Loc.T("设置展开快捷键后，可以用快捷键展开", "Once an expand shortcut is set, it opens the panel"), usual.Opened(UsualPanel) with { ByKeys = true }) { Window = during, Pointer = Aside, Keys = SetKeys, Seconds = opened }]);
                }
            }
            // The panel a shortcut opened stays open here, and what pass-through leaves as it was has nothing to come back to.
            if (rule == WindowBehavior.PassThrough) return Shown(steps);
            switch (argument)
            {
                case "fullscreen":
                    if (rule == WindowBehavior.Line) steps.Add(new(Loc.T("收起后仍为指示条", "Collapsed, it is the indicator again"), line) { Window = during, Seconds = 1.2 });
                    steps.Add(new(Loc.T("按 Esc 退出全屏，BrimDeck 同时恢复", "Esc leaves full screen, and BrimDeck comes back as it was"), usual) { Window = before, Pointer = rule == WindowBehavior.Hide ? Aside : null, Keys = "Esc", Seconds = 2.3 }); break;
                case "overlap":
                    steps.AddRange([new(Loc.T("按住窗口的标题栏", "Press the window's title bar"), shown) { Window = during, Pointer = at, Act = DemoAct.Press },
                        new(Loc.T("窗口移开，BrimDeck 同时恢复", "The window is moved away, and BrimDeck comes back as it was"), usual) { Window = before, Pointer = at with { Y = 136 }, Drags = true, Seconds = 1.5 }]); break;
                default:
                    steps.AddRange([new(Loc.T("单击窗口的还原按钮", "Click the window's restore button"), shown) { Window = during, Pointer = during.MaximizeButton, Act = DemoAct.Click }, new(Loc.T("窗口还原，BrimDeck 同时恢复", "The window is restored, and BrimDeck comes back as it was"), usual) { Window = before, Pointer = during.MaximizeButton, Seconds = 1.5 }]); break;
            }
            return Shown(steps);
        });

    private Demo BehindDemo(RowSpec row) => OnOff(row, Loc.T("后方窗口最大化时，也按避让规则处理。", "A maximized window behind the one in front follows the rules too."), Loc.T("只检测前台窗口，后方窗口不影响 BrimDeck。", "Only the window in front is checked; those behind it do not affect BrimDeck."), on =>
    {
        var usual = DemoIsland.Rest(CompactStyle.Notch, Usual); var line = DemoIsland.Rest(CompactStyle.Line, null);
        var browser = Page(DemoWindow.Max); var folder = new DemoWindow(DemoWindowKind.Folder, Loc.T("项目资料", "Project"), new Rect(300, 150, 520, 290)) { Files = 6 };
        // The file explorer's button on the taskbar.
        var button = new Point(494, DemoStage.Desktop + DemoStage.Taskbar / 2);
        return [new(Loc.T("以前台窗口最大化时“显示为指示条”为例：浏览器最大化，BrimDeck 显示为指示条", "As indicator, for example: the browser is maximized, and BrimDeck is the indicator"), line) { Window = browser, Pointer = Aside, Seconds = 1.8 },
            new(Loc.T("从任务栏打开另一个窗口", "Open another window from the taskbar"), line) { Window = browser, Pointer = button, Act = DemoAct.Click },
            new(on ? Loc.T("较小的窗口成为前台窗口，后方窗口仍为最大化，BrimDeck 保持为指示条", "A smaller window is in front of the maximized one, and BrimDeck stays the indicator")
                : Loc.T("较小的窗口成为前台窗口，BrimDeck 同时恢复为刘海", "A smaller window is now in front, and BrimDeck becomes the notch again"), on ? line : usual) { Window = browser, Second = folder, Pointer = button, Seconds = 2.6 }];
    });

    private Demo TopmostDemo(RowSpec row) => OnOff(row, Loc.T("窗口与 BrimDeck 重叠时，BrimDeck 仍显示在上方。", "BrimDeck stays above a window that overlaps it.") + AsUsual, Loc.T("窗口与 BrimDeck 重叠时，BrimDeck 重叠的部分被遮住，展开时才显示在最前面。", "A window that overlaps BrimDeck covers that part of it; BrimDeck comes to the front only as it opens.") + AsUsual, on =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var view = BrimDeck.DemoView.Top(1.3);
        // It comes halfway up the notch, whose lower half is then over its title bar, or under it. The notch lies between the title and the
        // buttons, and the pointer holds the bar between the notch and the buttons.
        var window = new DemoWindow(DemoWindowKind.Document, Loc.T("季度报告.docx", "Report.docx"), new Rect(180, 110, 620, 360)); var there = window.At(230, rest.Box.Y + rest.Box.Height / 2) with { Above = !on };
        static Point Held(DemoWindow one) => new(one.Box.X + 450, one.Box.Y + DemoWindow.Bar / 2);
        List<DemoStep> steps = [new(StageUsual, rest) { Window = window, Pointer = Aside, View = view, Seconds = .8 }, new(Loc.T("按住窗口的标题栏", "Press the window's title bar"), rest) { Window = window, Pointer = Held(window), Act = DemoAct.Press, View = view },
            new(on ? Loc.T("窗口与 BrimDeck 重叠，BrimDeck 仍在上方", "The window overlaps BrimDeck, and BrimDeck stays above") : Loc.T("窗口与 BrimDeck 重叠，BrimDeck 重叠的部分被遮住", "The window overlaps BrimDeck and covers that part of it"), rest) { Window = there, Pointer = Held(there), Drags = true, View = view, Seconds = 2.8 }];
        if (!on) steps.Add(new(Loc.T("设置展开快捷键后，用快捷键展开，面板显示在最前面", "Once an expand shortcut is set, it brings the panel to the front"), rest.Opened(UsualPanel) with { ByKeys = true }) { Window = there with { Above = false }, Pointer = Aside, Keys = SetKeys, View = view, Seconds = 2.3 });
        return steps;
    });

    // Another program that keeps itself on top: a small video window at the top of the screen, over the right part of
    // the notch, so that both are seen and which is in front.
    private static DemoWindow OnTop => new(DemoWindowKind.Video, Loc.T("视频播放器", "Video player"), new Rect(530, 0, 270, 184)) { Above = true, Pinned = true };

    private Demo ForceDemo(RowSpec row) => OnOff(row, Loc.T("其他置顶软件出现在同一位置时，BrimDeck 始终显示在最上方。", "BrimDeck always stays on top of another always-on-top program in the same place."), Loc.T("可能被其他置顶软件盖住。", "Another always-on-top program may cover it."), on =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var view = BrimDeck.DemoView.Top(1.6);
        return [new(StageUsual, rest) { View = view, Seconds = .9 },
            new(on ? Loc.T("另一个置顶软件出现，BrimDeck 仍在最上方", "Another always-on-top program appears; BrimDeck stays on top") : Loc.T("另一个置顶软件出现，盖住 BrimDeck", "Another always-on-top program appears and covers BrimDeck"), rest) { Second = OnTop with { Above = !on }, View = view, Seconds = 2.3 }];
    });

    // The button on the picture of the settings window; beside its word. scripts/readme-media checks that it is there.
    private static readonly Point RaiseButton = new(776, 330);
    private Demo RaiseDemo()
    {
        // Its pin is on only while it is in front, so that clicking the pin is what brings it back.
        var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var view = new Rect(0, 0, 1008, 567); var behind = OnTop with { Above = false, Pinned = false };
        var settings = new DemoWindow(DemoWindowKind.Settings, Loc.T("BrimDeck 设置", "BrimDeck Settings"), new Rect(30, 62, 840, 500)); var at = settings.Box.TopLeft + (Vector)RaiseButton; var pin = OnTop.PinButton + new Vector(6, 5);
        return new([new(null, "", Loc.T("每次点击只置顶一次。BrimDeck 再次被遮挡时，需要重新点击“置顶”；希望一直保持在最上方，请开启“强制置顶”。", "Each click raises BrimDeck once. If it is covered again, click Raise again; to keep it on top, turn on Force on top."),
        [
            new(Loc.T("视频播放器已置顶，遮住 BrimDeck", "The video player is pinned on top and covers BrimDeck"), rest) { Window = settings, Second = OnTop, Pointer = new Point(560, 470), View = view, Seconds = 1.6 },
            new(Loc.T("在设置中单击“置顶”", "Click Raise in the settings"), rest) { Window = settings, Second = OnTop, Pointer = at, Act = DemoAct.Click, View = view },
            new(Loc.T("BrimDeck 回到最上方", "BrimDeck is on top again"), rest) { Window = settings with { Hit = true }, Second = behind, Pointer = at, View = view, Seconds = 2.5 },
            new(Loc.T("在视频播放器中单击图钉", "Click the pin in the video player"), rest) { Window = settings, Second = behind, Pointer = pin, Act = DemoAct.Click, Tip = Loc.T("置顶", "Always on top"), View = view, Seconds = 1.6 },
            new(Loc.T("视频播放器重新置顶，又遮住 BrimDeck", "The video player is pinned on top again and covers BrimDeck"), rest) { Window = settings, Second = OnTop, Pointer = pin, View = view, Seconds = 2.5 }
        ])]) { Applies = false };
    }

    private Demo ThroughDemo(RowSpec row) => OnOff(row, Loc.T("鼠标会穿过 BrimDeck，用快捷键展开（需要先在“操作方式”中设置）。", "The pointer goes through BrimDeck; a shortcut opens it, once one is set under Controls.") + AsUsual, Loc.T("鼠标可以操作 BrimDeck，按“展开方式”的设置悬停或单击展开。", "BrimDeck takes the pointer and opens on hover or on a click, as Expand on is set.") + AsUsual, on =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Usual); var window = Page(DemoWindow.Max); var view = BrimDeck.DemoView.Top(1.6); var at = rest.On();
        var first = new DemoStep(Loc.T("BrimDeck 在窗口上方", "BrimDeck is above a window"), rest) { Window = window, Pointer = new Point(790, 230), View = view };
        if (!on) return [first, new(Loc.T("鼠标可以操作 BrimDeck", "BrimDeck takes the pointer"), rest) { Window = window, Pointer = at, View = view }, new(Loc.T("悬停或单击后展开，取决于“展开方式”", "It opens on hover or on a click, as Expand on is set"), rest.Opened(UsualPanel)) { Window = window, Pointer = at, View = view }];
        var through = window with { Hit = true };
        return [first, new(Loc.T("鼠标移到上面，不会展开", "The pointer moves onto it; it stays collapsed"), rest) { Window = window, Pointer = at, View = view, Seconds = 1.1 }, new(Loc.T("单击落到下方的窗口，切换了标签页", "A click goes to the window beneath: it switches tabs"), rest) { Window = through, Pointer = at, Act = DemoAct.Click, Leads = false, View = view, Seconds = 1.8 },
            new(Loc.T("设置展开快捷键后，可以用快捷键展开", "Once an expand shortcut is set, it opens the panel"), rest.Opened(UsualPanel) with { ByKeys = true }) { Window = through, Pointer = first.Pointer, Keys = SetKeys, View = view, Seconds = 2.3 }];
    });
}
