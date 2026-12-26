using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// "操作方式": how the panel expands, what the mouse does on it, and the global shortcuts (SettingsHotkeys.cs).
public sealed partial class SettingsWindow
{
    private PageSpec ControlsPage()
    {
        // Every page that is shown can be the first; one chosen and hidden since is still named, as the choice returns with it.
        static DefaultDeckPage Opens(DeckPage page) => Enum.Parse<DefaultDeckPage>(page.ToString());
        static string PageName(DeckPage page) => FeatureName(Features.All.First(feature => feature.Page == page).Part);
        DeckPage? Hidden() => DeckPages.Opening(S.DefaultPage) is { } page && !DeckPages.Shown(S, page) ? page : null;
        (DefaultDeckPage, string)[] Starts() =>
        [
            (DefaultDeckPage.Last, Loc.T("上次停留的页面", "Last viewed page")), (DefaultDeckPage.Hover, Loc.T("鼠标所在的区段", "Part under pointer")),
            .. DeckPages.Visible(S).Select(page => (Opens(page), PageName(page))),
            .. Hidden() is { } hidden ? new[] { (Opens(hidden), PageName(hidden)) } : []
        ];
        DeckPage? PageAt(int place) => DeckPages.Visible(S).Cast<DeckPage?>().ElementAtOrDefault(place);
        RowSpec PageRow(int place) => HotkeyRow(HotkeyKind.Page1 + place, Loc.T("切换页面", "switch pages"), $"展开/收起第 {place + 1} 个页面").Body(() =>
        {
            var words = TextLine(PageAt(place) is { } page ? Loc.T($"现在是“{PageName(page)}”", $"Now {PageName(page)}") : Loc.T($"现在没有第 {place + 1} 个页面", $"There is no page {place + 1} now"), 12, TextSecondary);
            words.Margin = new Thickness(0, 0, 0, 3); return words;
        }, () => PageAt(place));
        return new()
        {
            Id = SettingsPage.Controls, Title = Loc.T("操作方式", "Controls"), Group = BasicsGroup,
            Icon = "M1 3H15V13H1ZM4 6V6.1M7 6V6.1M10 6V6.1M13 6V6.1M4 10H12",
            Words = ["快捷键", "鼠标", "热键", "手势", "快捷操作", "悬停", "shortcuts", "hotkeys", "mouse", "gestures"],
            Entered = () => WatchAppHotkeys(true), Left = () => { _stopHotkeyRecording?.Invoke(); WatchAppHotkeys(false); },
            Sections =
            [
                new()
                {
                    Id = "open", Title = Loc.T("展开", "Expanding"), Words = ["弹出", "延迟", "悬停", "delay", "hover"],
                    Rows =
                    [
                        ChoiceRow("clickExpand", Loc.T("展开方式", "Expand on"), [(false, Loc.T("悬停展开", "Hover")), (true, Loc.T("点击展开", "Click"))], s => s.ClickToExpand, (s, v) => s.ClickToExpand = v)
                            .Demo("way").Words("误触", "点击弹出", "鼠标经过"),
                        ScaleRow("openDelay", Loc.T("展开延迟", "Expand delay"), s => s.OpenDelay, (s, v) => s.OpenDelay = (int)v, 0, 2000, 50, Loc.T("毫秒", "ms")).Refresh(DeckRefresh.None)
                            .Need(s => !s.ClickToExpand, "clickExpand", Loc.T("点击展开没有延迟", "Expanding on a click has no delay"))
                            .Help(Loc.T("鼠标停在收起的面板或指示条上多久后展开。0 毫秒表示立即展开。", "How long the pointer rests on the collapsed panel or indicator before it expands. 0 ms expands at once.")),
                        ScaleRow("closeDelay", Loc.T("收起延迟", "Collapse delay"), s => s.CloseDelay, (s, v) => s.CloseDelay = (int)v, 0, 2000, 50, Loc.T("毫秒", "ms")).Refresh(DeckRefresh.None)
                            .Help(Loc.T("鼠标离开展开的面板多久后收起。0 毫秒表示立即收起。", "How long after the pointer leaves the expanded panel it collapses. 0 ms collapses at once.")),
                        ChoiceRow("atPointer", Loc.T("展开位置", "Expand at"), [(false, Loc.T("正中间", "Middle")), (true, Loc.T("跟随鼠标", "Pointer"))], s => s.ExpandAtPointer, (s, v) => s.ExpandAtPointer = v)
                            .Demo("place").Words("在哪里展开")
                            .Note(Loc.T("只有刘海或胶囊比面板更宽时，两种方式才有区别。", "These differ only when the notch or capsule is wider than the panel.")),
                        ListRow("defaultPage", Loc.T("每次打开时显示", "Page shown on opening"), Starts, Bind(s => s.DefaultPage, (s, v) => s.DefaultPage = v))
                            .Demo("segment").Words("默认页面", "首页", "剪贴板与文件中转", "default page", "first page")
                            .Help(Loc.T("选择“鼠标所在的区段”时，鼠标靠近收起的面板会框出所在区段，展开后显示对应的页面，例如歌名对应音乐。停在时间上时显示上次停留的页面。",
                                "With Part under pointer, a frame marks the part of the collapsed panel the pointer is near, and the panel opens on its page, such as music for the title. The clock opens the last viewed page."))
                            .Message(() => Hidden() is { } hidden ? new(Loc.T($"“{PageName(hidden)}”的“展开时”已关闭，目前打开上次停留的页面。", $"{PageName(hidden)} is off for Expanded, so the last viewed page opens for now."), MessageKind.Caution, (Loc.T("前往“功能开关”", "Go to Features"), () => Go(new(SettingsPage.Features, Row: InPanel(hidden)))))
                                : S.NoticeOpensPage && S.NoticesEnabled && DeckPages.Shown(S, DeckPage.Notices) ? new(Loc.T("岛上正在显示通知时，打开通知页。", "While a notice shows on the island, the Notices page opens."), Actions: (Loc.T("更改", "Change"), () => Go(new(SettingsPage.Notices, "bar", Row: "nOpens")))) : null)
                    ]
                },
                new()
                {
                    Id = "mouse", Title = Loc.T("鼠标", "Mouse"), Words = ["滚轮", "右键", "双击", "wheel", "right-click", "double-click"],
                    Rows =
                    [
                        ChoiceRow("wheel", Loc.T("在展开的面板上滚动滚轮", "Mouse wheel on the panel"), [(MouseWheelAction.None, Loc.T("不做任何事", "Nothing")), (MouseWheelAction.Pages, Loc.T("切换页面", "Switch pages")), (MouseWheelAction.Volume, Loc.T("调整音量", "Volume"))], s => s.MouseWheel, (s, v) => s.MouseWheel = v)
                            .Demo("wheel").Words("鼠标滚轮", "音量")
                            .Help(Loc.T("歌词、明细等会滚动的区域不受影响，在计划页的月历上滚动时切换月份。", "Areas that scroll, such as the lyrics and the details, are not affected, and on the planner's calendar the wheel changes the month.")),
                        SwitchRow("rightClick", Loc.T("右键点击面板打开设置", "Right-click the panel for settings"), s => s.RightClickSettings, (s, v) => s.RightClickSettings = v).Refresh(DeckRefresh.None).Words("右键点击打开设置"),
                        ChoiceRow("grip", Loc.T("双击收起时的调整把手", "Double-click a collapsed resize handle"), [(GripDoubleClick.AutoWidth, Loc.T("切换自适应宽度", "Toggle auto width")), (GripDoubleClick.Move, Loc.T("移动位置", "Move")), (GripDoubleClick.Off, Loc.T("不显示把手", "Hide handles"))], s => s.GripDoubleClick, (s, v) => s.GripDoubleClick = v)
                            .Demo("grip").Words("双击调整把手", "拖动", "移动位置", "固定位置", "把手", "handles")
                            .Help(Loc.T("鼠标移到刘海、胶囊或指示条的两端时，旁边会出现调整把手。\n选择“不显示把手”后，也不能拖动两端调整宽度。", "Pointing at either end of the notch, capsule or indicator shows a resize handle beside it.\nWith Hide handles, the ends cannot be dragged to change the width either.")),
                        SwitchRow("panelHandles", Loc.T("拖动展开的面板调整大小", "Resize the expanded panel by dragging"), s => s.PanelHandles, (s, v) => s.PanelHandles = v).Refresh(DeckRefresh.None)
                            .Demo("handles").Words("面板把手", "把手", "固定大小", "panel handles")
                            .Help(Loc.T("鼠标靠近展开面板的两侧或底部时会出现把手，拖动可以调整大小；拖动顶部中间的把手可以移动面板。", "Handles appear when the pointer nears the sides or bottom of the expanded panel; drag them to resize it. Drag the handle at the top center to move the panel.")),
                        OpenRow("toGestures", Loc.T("音乐页的手势", "Gestures on the music page"), () => new(SettingsPage.Music, "gestures"), () => Loc.T("在“音乐”中设置", "Set in Music")).NotSearched()
                    ]
                },
                new()
                {
                    Id = "show", Title = Loc.T("快捷键：面板", "Shortcuts: panel"),
                    Rows =
                    [
                        HotkeyRow(HotkeyKind.Expand, "展开/收起面板"), HotkeyRow(HotkeyKind.PinExpand, "展开并固定/收起面板"), HotkeyRow(HotkeyKind.Hide, "临时隐藏", "隐藏/显示刘海、胶囊或指示条"),
                        HotkeyRow(HotkeyKind.CycleStyle, "切换刘海、胶囊或指示条"), HotkeyRow(HotkeyKind.LineStyle, "切换指示条与刘海或胶囊"),
                        HotkeyRow(HotkeyKind.Move, "移动刘海、胶囊或指示条", "方向键"), HotkeyRow(HotkeyKind.Resize, "调整面板大小", "方向键")
                    ]
                },
                new()
                {
                    Id = "pageKeys", Title = Loc.T("快捷键：页面", "Shortcuts: pages"), Words = ["切换页面"],
                    Rows =
                    [
                        HotkeyRow(HotkeyKind.NextPage), HotkeyRow(HotkeyKind.PreviousPage),
                        HotkeyRow(HotkeyKind.Notices).Need(s => s.NoticesEnabled || !NoticesIdle(s), InPanel(DeckPage.Notices), NoticesIdleReason).Need(s => s.NoticesEnabled, InPanel(DeckPage.Notices), Loc.T("“通知”的“收起时”和“展开时”都已关闭", "Notices are off for both Collapsed and Expanded")),
                        OpenRow("pageHk", Loc.T("直接打开某个页面", "Open a certain page"), () => new(SettingsPage.Controls, "pageKeys", "pages"), () =>
                        {
                            int set = Enumerable.Range(0, 10).Count(place => S.Hotkey(HotkeyKind.Page1 + place).Length > 0);
                            return set > 0 ? Loc.T($"已设置 {set} 个", $"{set} set") : Loc.T("未设置", "Not set");
                        })
                    ]
                },
                new()
                {
                    Id = "other", Title = Loc.T("快捷键：其他", "Shortcuts: other"),
                    Rows = [HotkeyRow(HotkeyKind.ClickThrough, "开启/关闭鼠标穿透"), HotkeyRow(HotkeyKind.HoldClickThrough, "临时鼠标穿透"), HotkeyRow(HotkeyKind.OpenSettings, "打开/关闭设置"), HotkeyRow(HotkeyKind.Refresh, "立即同步用量"), HotkeyRow(HotkeyKind.NextProfile), HotkeyRow(HotkeyKind.ReleaseMemory, "释放内存")]
                }
            ],
            // Counted in the order of the page switch; a page that is not shown has no place, so its shortcut does nothing.
            Subs = [new() { Id = "pages", Title = Loc.T("直接打开某个页面", "Open a certain page"), Section = "pageKeys", Sections = [new() { Rows = [.. Enumerable.Range(0, 10).Select(PageRow)] }] }]
        };
    }
}
