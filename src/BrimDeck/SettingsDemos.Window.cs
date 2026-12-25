using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// Demonstrations of how BrimDeck gets along with other windows.
public sealed partial class SettingsWindow
{
    // What stands in place of the island while a rule or pass-through lets clicks through.
    private DemoIsland LetsThrough(DemoIsland island) => island with { Opacity = 1 - Math.Clamp(S.ClickThroughTransparency, 0, 100) / 100d };
    private bool ThroughFades => S.ClickThroughTransparency > 0;
    private static string AsUsual => Loc.T("这里以避让规则选择“保持原有样式”为例。", " Here the rules above leave BrimDeck as it is.");
    private static string StageUsual => Loc.T("平时", "As usual");

    // argument: the situation (maximized, fullscreen, overlap).
    private Demo AvoidDemo(string? argument, RowSpec row) => Compare(row, new[] { WindowBehavior.Normal, WindowBehavior.PassThrough, WindowBehavior.Line, WindowBehavior.Hide },
        rule => rule switch
        {
            WindowBehavior.Normal => Loc.T("一切照常，会挡住窗口的一部分。", "Everything stays as it is, over part of the window."),
            WindowBehavior.PassThrough => Loc.T("鼠标会穿过 BrimDeck，单击落到下方的窗口，只能用快捷键展开。", "Clicks go through BrimDeck to the window beneath; only a shortcut opens it."),
            WindowBehavior.Line => S.ClickToExpand ? Loc.T("变成一条细线，单击仍可展开。", "It becomes a thin line; a click still opens it.") : Loc.T("变成一条细线，鼠标移上去仍可展开。", "It becomes a thin line; pointing at it still opens it."),
            _ => Loc.T("完全消失，鼠标和展开快捷键都无效。通知仍会记入通知页。", "It disappears; neither the pointer nor the expand shortcut brings it up. Notices are still kept on the Notices page.")
        },
        rule =>
        {
            var usual = DemoIsland.Rest(S.Style, Faces.Usual); var line = DemoIsland.Rest(CompactStyle.Line, null);
            var shown = rule switch { WindowBehavior.Line => line, WindowBehavior.Hide => usual.Hidden, WindowBehavior.PassThrough => LetsThrough(usual), _ => usual };
            var opens = rule == WindowBehavior.Line ? line : usual;
            List<DemoStep> steps; DemoWindow before, during; string back;
            switch (argument)
            {
                case "fullscreen":
                    before = new(DemoWindowKind.Video, Loc.T("浏览器", "Browser"), DemoWindow.Usual); during = before with { Box = DemoWindow.Screen };
                    steps = [new(StageUsual, usual) { Window = before, Pointer = Aside }, new(Loc.T("按 F11，浏览器进入全屏", "F11: the browser fills the screen"), usual) { Window = during, Pointer = Aside, Keys = "F11", Seconds = 1.2 }];
                    back = Loc.T("退出全屏后，BrimDeck 也恢复", "Out of full screen, BrimDeck comes back as it was"); break;
                case "overlap":
                    before = Document.At(180, 96); during = before.At(180, 0);
                    steps = [new(StageUsual, usual) { Window = before, Pointer = Aside }, new(Loc.T("按住窗口的标题栏", "Press the window's title bar"), usual) { Window = before, Pointer = before.TitleBar, Act = DemoAct.Press },
                        new(Loc.T("拖到 BrimDeck 所在的位置", "Drag it to where BrimDeck is"), usual) { Window = during, Pointer = during.TitleBar, Drags = true }];
                    back = Loc.T("窗口移开后，BrimDeck 也恢复", "With the window moved away, BrimDeck comes back as it was"); break;
                default:
                    before = Document; during = before with { Box = DemoWindow.Max };
                    steps = [new(StageUsual, usual) { Window = before, Pointer = Aside }, new(Loc.T("单击窗口的最大化按钮", "Click the window's maximize button"), usual) { Window = before, Pointer = before.MaximizeButton, Act = DemoAct.Click },
                        new(Loc.T("窗口最大化", "The window is maximized"), usual) { Window = during, Pointer = before.MaximizeButton }];
                    back = Loc.T("窗口还原后，BrimDeck 也恢复", "With the window restored, BrimDeck comes back as it was"); break;
            }
            var at = steps[^1].Pointer!.Value; var on = opens.On(dy: opens.Style == CompactStyle.Line ? 3 : 0);
            if (rule != WindowBehavior.Normal) steps.Add(new(rule switch
            {
                WindowBehavior.Line => Loc.T("约 1 秒内变成指示条", "Within about a second it becomes the indicator"), WindowBehavior.Hide => Loc.T("约 1 秒内隐藏", "Within about a second it hides"),
                _ => ThroughFades ? Loc.T("约 1 秒内开启鼠标穿透，并变得透明", "Within about a second it lets clicks through and turns see-through") : Loc.T("约 1 秒内开启鼠标穿透", "Within about a second it lets clicks through")
            }, shown) { Window = during, Pointer = at });
            var over = new DemoStep(rule switch
            {
                WindowBehavior.Line => Loc.T("鼠标移到指示条上", "The pointer moves onto the indicator"), WindowBehavior.Hide => Loc.T("鼠标移到原来的位置，也不会出现", "Pointing at its place does not bring it up"),
                WindowBehavior.PassThrough => Loc.T("鼠标移到上面，不会展开", "The pointer moves onto it; it stays collapsed"), _ => Loc.T("鼠标移到上面", "The pointer moves onto it")
            }, shown) { Window = during, Pointer = on };
            steps.Add(over);
            if (rule == WindowBehavior.PassThrough) steps.AddRange([over with { Caption = Loc.T("单击落到下方的窗口", "A click goes to the window beneath"), Window = during with { Hit = true }, Act = DemoAct.Click },
                new(Loc.T("按下展开快捷键才会展开", "Only the expand shortcut opens it"), usual.Opened(Faces.Usage())) { Window = during, Pointer = on, Keys = OpenKeys }]);
            if (rule is WindowBehavior.Normal or WindowBehavior.Line) steps.Add(new(Loc.T("照常展开", "It opens as usual"), opens.Opened(Faces.Usage())) { Window = during, Pointer = on });
            steps.Add(new(back, usual) { Window = before, Pointer = Aside });
            return Opening([.. steps]);
        });

    private Demo BehindDemo(RowSpec row) => OnOff(row, Loc.T("后方有最大化的窗口时，也按避让规则处理。", "A maximized window behind the one in use counts for the rules too."), Loc.T("只看正在使用的窗口，后方的窗口不影响。", "Only the window in use counts; those behind it do not."), on =>
    {
        var usual = DemoIsland.Rest(CompactStyle.Notch, Faces.Usual); var line = DemoIsland.Rest(CompactStyle.Line, null); var at = new Point(400, 200);
        var browser = new DemoWindow(DemoWindowKind.Document, Loc.T("浏览器", "Browser"), DemoWindow.Max); var small = new DemoWindow(DemoWindowKind.Document, Loc.T("正在使用的窗口", "The window in use"), new Rect(210, 100, 280, 170));
        return [new(Loc.T("浏览器最大化，按规则显示为指示条", "The browser is maximized; by the rules, BrimDeck is the indicator"), line) { Window = browser, Pointer = Aside, Seconds = 1.5 }, new(Loc.T("打开一个小窗口", "A small window opens"), line) { Window = browser, Second = small, Pointer = at },
            new(on ? Loc.T("后方仍有最大化窗口，继续显示为指示条", "A maximized window is still behind it: BrimDeck stays the indicator") : Loc.T("正在使用的窗口没有最大化，恢复为刘海", "The window in use is not maximized: the notch comes back"), on ? line : usual) { Window = browser, Second = small, Pointer = at }];
    });

    private Demo TopmostDemo(RowSpec row) => OnOff(row, Loc.T("窗口移到同一位置时，BrimDeck 仍显示在上方。", "BrimDeck stays above a window moved to the same place.") + AsUsual, Loc.T("像普通窗口一样会被遮住，展开时才显示在最前面。", "Other windows cover it like any window; it comes to the front only as it opens.") + AsUsual, on =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Faces.Usual); var window = Document.At(180, 96); var there = window.At(180, 0) with { Above = !on };
        List<DemoStep> steps = [new(StageUsual, rest) { Window = window, Pointer = Aside }, new(Loc.T("按住窗口的标题栏", "Press the window's title bar"), rest) { Window = window, Pointer = window.TitleBar, Act = DemoAct.Press },
            new(on ? Loc.T("拖到同一位置，BrimDeck 仍在上方", "Drag it to the same place: BrimDeck stays above") : Loc.T("拖到同一位置，BrimDeck 被遮住", "Drag it to the same place: it covers BrimDeck"), rest) { Window = there, Pointer = there.TitleBar, Drags = true, Seconds = 1.5 }];
        if (!on) steps.Add(new(Loc.T("按下展开快捷键，面板显示在最前面", "With the expand shortcut, the panel comes to the front"), rest.Opened(Faces.Usage())) { Window = there with { Above = false }, Pointer = there.TitleBar, Keys = OpenKeys });
        return steps;
    });

    private static DemoWindow OnTop(string title) => new(DemoWindowKind.Document, title, new Rect(200, 0, 280, 96)) { Above = true };

    private Demo ForceDemo(RowSpec row) => OnOff(row, Loc.T("被其他置顶软件盖住后，会重新显示在最上方。", "Covered by another always-on-top program, it comes back above it."), Loc.T("可能被其他置顶软件盖住。", "Another always-on-top program may cover it."), on =>
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Faces.Usual); var top = OnTop(Loc.T("其他置顶软件", "Always-on-top app"));
        return [new(StageUsual, rest) { Window = Document, Pointer = Aside }, new(Loc.T("另一个置顶软件出现", "Another always-on-top program appears"), rest) { Window = Document, Second = top, Pointer = Aside },
            new(on ? Loc.T("BrimDeck 重新显示在最上方", "BrimDeck comes back to the top") : Loc.T("BrimDeck 被盖住", "BrimDeck stays covered"), rest) { Window = Document, Second = top with { Above = !on }, Pointer = Aside }];
    });

    private Demo RaiseDemo()
    {
        var rest = DemoIsland.Rest(CompactStyle.Notch, Faces.Usual); var top = OnTop(Loc.T("其他置顶软件", "Always-on-top app"));
        var settings = new DemoWindow(DemoWindowKind.Settings, Loc.T("BrimDeck 设置", "BrimDeck Settings"), new Rect(150, 150, 380, 92)); var at = new Point(settings.Box.Right - 40, settings.Box.Y + DemoWindow.Bar + 36);
        return new([new(null, "", Loc.T("只生效一次。再次被遮住时需要重新点击；希望一直保持在最上方，请开启“强制置顶”。", "It works once. Covered again, it needs another click; to keep it on top, turn on Force on top."),
        [
            new(Loc.T("BrimDeck 被其他置顶软件遮住", "Another always-on-top program covers BrimDeck"), rest) { Window = settings, Second = top, Pointer = Aside, Seconds = 1.2 },
            new(Loc.T("在设置中单击“置顶”", "Click Raise in the settings"), rest) { Window = settings, Second = top, Pointer = at, Act = DemoAct.Click },
            new(Loc.T("BrimDeck 回到最上方", "BrimDeck is on top again"), rest) { Window = settings, Second = top with { Above = false }, Pointer = at, Seconds = 1.5 },
            new(Loc.T("其他软件重新置顶后，又会遮住 BrimDeck", "Once the other program puts itself on top again, it covers BrimDeck"), rest) { Window = settings, Second = top, Pointer = at, Seconds = 1.5 }
        ])]) { Applies = false };
    }

    private Demo ThroughDemo(RowSpec row) => OnOff(row, Loc.T("鼠标会穿过 BrimDeck，用快捷键展开。", "The pointer goes through BrimDeck; a shortcut opens it.") + AsUsual, (S.ClickToExpand ? Loc.T("单击后会展开。", "A click opens it.") : Loc.T("鼠标移到上面会展开。", "Pointing at it opens it.")) + AsUsual, on =>
    {
        var usual = DemoIsland.Rest(CompactStyle.Notch, Faces.Usual); var rest = on ? LetsThrough(usual) : usual; var window = Document with { Box = DemoWindow.Max }; var at = rest.On();
        var first = new DemoStep(Loc.T("BrimDeck 在窗口上方", "BrimDeck is above a window"), rest) { Window = window, Pointer = Aside };
        if (!on) return Opening(first, new(Loc.T("鼠标移到上面", "The pointer moves onto it"), rest) { Window = window, Pointer = at }, new(Loc.T("展开面板", "The panel opens"), rest.Opened(Faces.Usage())) { Window = window, Pointer = at });
        return [first, new(Loc.T("鼠标移到上面，不会展开", "The pointer moves onto it; it stays collapsed"), rest) { Window = window, Pointer = at }, new(Loc.T("单击落到下方的窗口", "A click goes to the window beneath"), rest) { Window = window with { Hit = true }, Pointer = at, Act = DemoAct.Click },
            new(Loc.T("按下展开快捷键，面板展开", "The expand shortcut opens the panel"), usual.Opened(Faces.Usage())) { Window = window, Pointer = at, Keys = OpenKeys }];
    });
}
