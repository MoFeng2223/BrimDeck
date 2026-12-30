using BrimDeck.Core;

namespace BrimDeck;

// "窗口行为": how BrimDeck gets out of the way of other windows, whether it stays above them, mouse pass-through and recording.
public sealed partial class SettingsWindow
{
    private PageSpec WindowPage()
    {
        (WindowBehavior, string)[] rules = [.. new[] { WindowBehavior.Normal, WindowBehavior.PassThrough, WindowBehavior.Line, WindowBehavior.Hide }.Select(rule => (rule, BehaviorName(rule)))];
        // A rule edited while its situation is on screen takes effect at once: each panel whose answer for it changed applies it.
        void Applied(Action write) { var before = _app.RuleAnswers(); write(); _app.RulesChanged(before); }
        RowSpec Rule(string id, string title, Func<DeckSettings, WindowBehavior> get, Action<DeckSettings, WindowBehavior> set)
            => ChoiceRow(id, title, rules, get, set).Refresh(DeckRefresh.None).Around(Applied);
        // Whether mouse pass-through can come about: by its switch, by a window rule, one app's own or a rule that switches profiles.
        bool Passes(DeckSettings s) => s.ClickThrough || s.Maximized == WindowBehavior.PassThrough || s.Borderless == WindowBehavior.PassThrough || s.Occupied == WindowBehavior.PassThrough
            || s.FullscreenRules.Any(rule => rule.Maximized == WindowBehavior.PassThrough || rule.Borderless == WindowBehavior.PassThrough || rule.Occupied == WindowBehavior.PassThrough) || s.ProfileRules.Any(rule => rule.Enabled && rule.ClickThrough);
        return new()
        {
            Id = SettingsPage.Window, Title = Loc.T("窗口行为", "Window behavior"), Group = BasicsGroup,
            Icon = "M1.5 5H10.5V14H1.5ZM5.5 5V2H14.5V11H10.5",
            Words = ["全屏", "兼容性", "游戏", "遮挡", "full screen", "compatibility", "games"],
            Sections =
            [
                new()
                {
                    Id = "rules", Title = Loc.T("避让规则", "Making room"), Words = ["全屏", "最大化", "游戏", "挡住", "full screen", "maximized"],
                    Rows =
                    [
                        Rule("rule-maximized", Loc.T("前台窗口最大化时", "Front window maximized"), s => s.Maximized, (s, v) => s.Maximized = v).Demo("avoid", "maximized").Words("最大化", "挡住标题栏"),
                        Rule("rule-borderless", Loc.T("前台窗口无边框全屏时", "Front window in borderless full screen"), s => s.Borderless, (s, v) => s.Borderless = v).Demo("avoid", "fullscreen").Words("看视频", "浏览器全屏", "F11", "游戏", "独占全屏", "games", "exclusive")
                            .Help(Loc.T("例如浏览器按 F11、视频全屏播放，以及大多数新游戏的“无边框窗口”模式。", "Such as a browser after F11, a video in full screen, and the borderless mode of most recent games.")),
                        Rule("rule-overlap", Loc.T("前台窗口与 BrimDeck 重叠时", "Front window overlaps BrimDeck"), s => s.Occupied, (s, v) => s.Occupied = v).Demo("avoid", "overlap").Words("挡住", "遮挡")
                            .Help(Loc.T("BrimDeck 收起时，有窗口移到它所在的位置就生效，移开后恢复。最大化和全屏窗口按上面的规则处理。",
                                "Applies when a window is moved onto the collapsed BrimDeck, and ends when it is moved away. Maximized and full-screen windows follow the rules above.")),
                        SwitchRow("rule-behind", Loc.T("同时检测后方窗口", "Also check windows behind"), s => s.BackgroundWindows, (s, v) => s.BackgroundWindows = v).Refresh(DeckRefresh.None).Demo("behind")
                            .Help(Loc.T("开启：后方窗口最大化、无边框全屏或与 BrimDeck 重叠时，也按上面的规则处理。\n关闭：只检测前台窗口，后方窗口不影响 BrimDeck。",
                                "On: a window behind that is maximized, in borderless full screen or over BrimDeck also follows the rules above.\nOff: only the window in front is checked; those behind it do not affect BrimDeck.")),
                        // Goes by the pointer alone, so it stands apart from the rules for windows and from the switch for the windows behind.
                        ChoiceRow("rule-pointer", Loc.T("鼠标移到收起的 BrimDeck 上时", "Pointer on collapsed BrimDeck"),
                            [(WindowBehavior.Normal, BehaviorName(WindowBehavior.Normal)), (WindowBehavior.Line, BehaviorName(WindowBehavior.Line))], s => s.PointerOver, (s, v) => s.PointerOver = v).OnNewCard()
                            .Refresh(DeckRefresh.None).Need(s => s.Style != CompactStyle.Line, "style", Loc.T("“[收起样式]”已经是指示条", "[Collapsed style] is the indicator already")).Demo("pointer").Words("挡住标签页", "点不到", "避开鼠标", "browser tabs", "悬停")
                            .LinkedHelp(Loc.T("选择“显示为指示条”后，鼠标移到收起的 BrimDeck 上时，它会变成指示条，便于点击下方的内容；鼠标移开后恢复。\n展开指示条时，按“[指示条展开为|lineOpens]”的选择显示面板、胶囊或刘海。",
                                "As indicator, the collapsed BrimDeck turns into the indicator when the pointer reaches it, so you can click what is beneath; it comes back once the pointer leaves.\nThe indicator then opens the panel, the capsule or the notch, as set in “[Indicator opens|lineOpens]”.")),
                        // Applies to what the rules above leave on screen (MainWindow.Idle.cs).
                        ChoiceRow("rule-idle", Loc.T("BrimDeck 闲置时", "While BrimDeck is not in use"), [.. Enum.GetValues<IdleBehavior>().Select(idle => (idle, BehaviorName(idle)))], s => s.Idle, (s, v) => s.Idle = v).OnNewCard()
                            .Refresh(DeckRefresh.PanelOnly).Demo("idle").Words("空闲", "不用时", "自动隐藏", "自动变透明", "半透明", "淡出", "auto hide", "idle", "fade", "transparent")
                            .Message(() => S.Idle == IdleBehavior.Line && S.Style == CompactStyle.Line ? new(Loc.T("收起样式已经是指示条，这个选择没有效果。", "The collapsed style is the indicator already, so this changes nothing.")) : null)
                            .Help(Loc.T("收起后一段时间没有使用，BrimDeck 按这里的选择变化。\n用快捷键展开过面板、收到通知，或鼠标移到它所在的位置后，恢复原来的样式，并重新计时。\n窗口变化使上面的规则改变显示样式时，立即按新样式显示，并重新计时。",
                                "What the collapsed BrimDeck does after a while without use.\nOpening the panel by a shortcut, a notice, or moving the pointer to its place brings its usual look back, and the time starts anew.\nWhen a window makes the rules above call for another style, that style shows at once, and the time starts anew.")),
                        IdleTimeRow("idle-after", Loc.T("闲置多久后生效", "Takes effect after"), s => s.IdleAfter, (s, v) => s.IdleAfter = v).Refresh(DeckRefresh.PanelOnly).Under().ShowIf(s => s.Idle != IdleBehavior.Normal).Words("多久", "时间", "秒", "分钟", "delay"),
                        ScaleRow("idle-transparency", Loc.T("闲置时的透明度", "Transparency meanwhile"), s => s.IdleTransparency, (s, v) => s.IdleTransparency = (int)v, DeckSettings.MinIdleTransparency, DeckSettings.MaxIdleTransparency, 5, "%")
                            .Refresh(DeckRefresh.PanelOnly).Under().ShowIf(s => s.Idle == IdleBehavior.Fade).Words("半透明", "看清下方", "see-through")
                    ]
                },
                new()
                {
                    Id = "apps", Title = Loc.T("单独设置应用", "Single apps"), Words = ["例外", "应用程序规则", "白名单", "app rules", "exceptions"],
                    Help = () => Loc.T("为某个应用单独指定 BrimDeck 怎样避让，优先于上面的规则。", "How BrimDeck makes room for one app, before the rules above."),
                    Rows = [AppRulesRow()]
                },
                new()
                {
                    Id = "top", Title = Loc.T("置顶", "Staying on top"), Words = ["最前面", "被遮住", "层级"],
                    Rows =
                    [
                        SwitchRow("on-top", Loc.T("显示在其他窗口上方", "Keep above other windows"), s => s.AlwaysOnTop, (s, v) => s.AlwaysOnTop = v).Demo("topmost").Words("置顶")
                            .Help(Loc.T("关闭后，面板像普通窗口一样会被其他窗口遮挡，展开时显示在最前面。避让规则仍然生效。",
                                "When off, other windows can cover the panel like any window, and it comes to the front when it expands. The rules above still apply.")),
                        SwitchRow("force-top", Loc.T("强制置顶", "Force on top"), s => s.ForceTopmost, (s, v) => s.ForceTopmost = v).Refresh(DeckRefresh.None).Under().Need(s => s.AlwaysOnTop, "on-top").Demo("force")
                            .Help(Loc.T("BrimDeck 被其他置顶软件（例如 MyDockFinder）遮住时，仍显示在最上方。\n普通窗口不会遮住 BrimDeck，不需要开启这一项。", "Keeps BrimDeck on top when another always-on-top program, such as MyDockFinder, covers it.\nOrdinary windows do not cover BrimDeck and do not need this.")),
                        ButtonRow("raise", Loc.T("立即置顶一次", "Raise once"), new RowButton(Loc.T("置顶", "Raise"), () => { foreach (var deck in _app.Decks.ToList()) Native.WindowsHost.RaiseOnce(deck, S.AlwaysOnTop); Toast(Loc.T("已置顶一次", "Raised once")); })).Under().Demo("raise").Words("单次置顶")
                            .Help(Loc.T("每次点击只置顶一次。\n如果 BrimDeck 再次被其他窗口遮挡，需要重新点击“置顶”。", "Each click raises BrimDeck once.\nIf another window covers it again, click Raise again."))
                    ]
                },
                new()
                {
                    Id = "through", Title = Loc.T("鼠标穿透", "Mouse pass-through"), Words = ["玩游戏", "点不到"],
                    Rows =
                    [
                        // The user's choice stays when a rule that turned it on stops holding.
                        SwitchRow("click-through", Loc.T("鼠标穿透模式", "Mouse pass-through"), s => s.ClickThrough, (s, v) => { s.ClickThrough = v; s.ClickThroughByRule = false; }).Refresh(DeckRefresh.ClickThrough).Demo("through").Words("玩游戏", "误触")
                            .LinkedHelp(Loc.T("开启后，收起的 BrimDeck 不再响应鼠标：移到上面不会展开面板，点击的是它下方的窗口。需要展开面板时，请使用快捷键。\n“[配置方案|profiles]”中的所有配置共用这个开关。",
                                "When on, the collapsed BrimDeck ignores the mouse: pointing at it does not expand the panel, and clicks go to the window beneath. Use a shortcut to expand the panel.\nAll profiles in “[Profiles|profiles]” share this switch."))
                            .Message(() => Passes(S) && S.ExpandHotkey.Length == 0 && S.PinExpandHotkey.Length == 0
                                ? new(Loc.T("还没有设置展开面板的快捷键，鼠标穿透时无法展开面板。", "No shortcut opens the panel yet, so it cannot be opened while clicks pass through."), MessageKind.Caution, (Loc.T("设置快捷键", "Set a shortcut"), () => Go(new(SettingsPage.Controls, "show")))) : null),
                        // These can be set at any time and wait for pass-through, which also comes from one app's rule or a held shortcut.
                        ScaleRow("through-transparency", Loc.T("穿透时的透明度", "Transparency meanwhile"), s => s.ClickThroughTransparency, (s, v) => s.ClickThroughTransparency = (int)v, 0, DeckSettings.MaxClickThroughTransparency, 5, "%").Refresh(DeckRefresh.PanelOnly).Under().Words("半透明", "看清下方")
                            .Help(Loc.T("鼠标穿透生效时，整个 BrimDeck 按这个数值变得更透明，便于看清下方的窗口；结束后恢复。由避让规则开启的穿透也使用这个数值。0% 表示不变。",
                                "While clicks pass through, all of BrimDeck is this much more see-through, so the window beneath can be seen; it goes back afterwards. Pass-through from a rule above uses it too. 0% changes nothing.")),
                        SwitchRow("through-panel", Loc.T("展开后的面板可以点击", "Expanded panel takes clicks"), s => s.ClickThroughPanel, (s, v) => s.ClickThroughPanel = v).Refresh(DeckRefresh.ClickThrough).Under()
                            .Help(Loc.T("开启后，用快捷键展开的面板可以正常点击，鼠标进入再离开后收起。关闭时，面板不接收鼠标，直到再按展开快捷键才收起。",
                                "When on, a panel opened by a shortcut takes clicks as usual and collapses once the pointer has entered and left it. When off, it takes no mouse input and stays open until the shortcut collapses it.")),
                        SwitchRow("through-keyboard", Loc.T("展开后的面板接收键盘", "Expanded panel takes the keyboard"), s => s.ClickThroughKeyboard, (s, v) => s.ClickThroughKeyboard = v).Refresh(DeckRefresh.ClickThrough).Under()
                            .Help(Loc.T("开启后，用快捷键展开的面板可以用 Tab、方向键、空格、回车操作，按 Esc 收起。",
                                "When on, a panel opened by a shortcut takes Tab, the arrow keys, Space and Enter, and Esc collapses it.")),
                        OpenRow("through-expand-key", Loc.T("展开面板的快捷键", "Shortcut that expands the panel"), () => new(SettingsPage.Controls, Row: HotkeyRowId(HotkeyKind.Expand)), () => S.ExpandHotkey.Length > 0 ? HotkeyDisplay(S.ExpandHotkey) : Loc.T("未设置", "Not set")).Under(),
                        OpenRow("through-key", Loc.T("切换鼠标穿透的快捷键", "Shortcut that switches pass-through"), () => new(SettingsPage.Controls, Row: HotkeyRowId(HotkeyKind.ClickThrough)), () => S.ClickThroughHotkey.Length > 0 ? HotkeyDisplay(S.ClickThroughHotkey) : Loc.T("未设置", "Not set")).Under()
                    ]
                },
                new()
                {
                    Id = "capture", Title = Loc.T("录制", "Recording"), Words = ["OBS", "直播", "录屏", "Alt+Tab"],
                    Rows =
                    [
                        SwitchRow("window-capture", Loc.T("允许录制软件单独捕获面板", "Let recording apps capture the panel"), s => s.WindowCapture, (s, v) => s.WindowCapture = v).Refresh(DeckRefresh.PanelOnly).Words("OBS", "直播", "录屏", "截图", "Alt+Tab", "窗口采集", "允许录制软件捕获窗口")
                            .Help(Loc.T("开启后，OBS 等录制软件可以用“窗口采集”单独捕获面板。", "When on, OBS and other recording apps can capture the panel on its own with window capture."))
                            .Note(Loc.T("开启后，Alt + Tab 的窗口列表中也会出现 BrimDeck。", "When on, BrimDeck also appears in the Alt + Tab list."))
                    ]
                }
            ]
        };
    }
    // The shortcut or the tray menu turned pass-through on or off.
    internal void ClickThroughChanged() => SettingsChanged();
}
