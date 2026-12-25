using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using BrimDeck.Core;

namespace BrimDeck;

// The rows of the pages as they were before the settings were arranged anew, until each has moved to its page (SettingsPage.*.cs).
public sealed partial class SettingsWindow
{
    private void Compact()
    {
        SectionTitle(Loc.T("快捷操作", "Shortcuts"));
        Group(GripDoubleClickRow());
        SectionTitle(Loc.T("收起样式", "Collapsed style"));
        // The grid clips at its own bounds, so each card keeps 3 DIP or more of its cell free on every side of the
        // keyboard focus ring: 6 DIP left and right (the grid overhangs the page by the same amount) and 3 DIP above.
        var styles=new UniformGrid { Columns=3,Margin=new Thickness(-6,0,-6,24) };
        _styleCards.Clear();
        foreach(var style in Enum.GetValues<CompactStyle>())
        {
            var button=new RadioButton { Style=(Style)FindResource("SettingsChoice"),Content=CompactStylePreview.Create(style,_palette.Dark,S.ShowsClock(style)),Margin=new Thickness(6,3,6,0),Tag=StyleName(style),GroupName="CompactStyle",IsChecked=S.Style==style };
            button.Checked+=(_,_)=>{ var previous=S.Style; if(previous!=style) Change(s=>s.Style=style); ShowStyleOptions(style,previous); }; AutomationProperties.SetName(button,StyleName(style)); styles.Children.Add(button);
            _styleCards[style]=button;
        }
        _styleOptions=new Grid();
        Target.Children.Add(styles); Target.Children.Add(_styleOptions); ShowStyleOptions(S.Style,null);
    }
    // One row per expanded page: its switch at the right, and its sizes under the row while the row is open, set in
    // from the row's title. A row opens and closes only by its own arrow or a click on it, whether or not its page is shown.
    private readonly HashSet<DeckPage> _openSizes = [];
    private void Expanded()
    {
        // The last viewed page and the part under the pointer are always offered, followed by each page that is shown. A choice
        // whose page is switched off reads as the last viewed page, which is what the panel does then, and returns when the page
        // is shown again.
        // Switching a page on or off refills the list in place, so the page is not rebuilt and the switch keeps its animation.
        var start = new ComboBox { Width = 150, Style = (Style)FindResource("SettingsCombo") };
        AutomationProperties.SetName(start, Loc.T("每次打开时显示", "Page shown on opening")); PopupMotion.Attach(start);
        List<(DefaultDeckPage Value, string Label)> starts = [];
        bool filling = false;
        void FillStarts()
        {
            starts = [(DefaultDeckPage.Last, Loc.T("上次停留的页面", "Last viewed page")), (DefaultDeckPage.Hover, Loc.T("鼠标所在的区段", "Part under pointer"))];
            foreach (var page in DeckPages.Visible(S))
                starts.Add(page switch
                {
                    DeckPage.Music => (DefaultDeckPage.Music, Loc.T("音乐", "Music")),
                    DeckPage.Monitor => (DefaultDeckPage.Monitor, Loc.T("系统监控", "System monitor")),
                    DeckPage.Clipboard => (DefaultDeckPage.Clipboard, Loc.T("剪贴板与文件中转", "Clipboard and file transfer")),
                    DeckPage.Weather => (DefaultDeckPage.Weather, Loc.T("天气", "Weather")),
                    DeckPage.Devices => (DefaultDeckPage.Devices, Loc.T("设备电量", "Device batteries")),
                    DeckPage.Notices => (DefaultDeckPage.Notices, Loc.T("通知", "Notices")),
                    DeckPage.Agenda => (DefaultDeckPage.Agenda, Loc.T("计划", "Planner")),
                    _ => (DefaultDeckPage.Usage, Loc.T("AI 用量", "AI usage"))
                });
            filling = true;
            start.ItemsSource = starts.Select(option => option.Label).ToList();
            start.SelectedIndex = Math.Max(0, starts.FindIndex(option => option.Value == S.DefaultPage));
            filling = false;
        }
        FillStarts();
        start.SelectionChanged += (_, _) => { if (!filling && start.SelectedIndex >= 0) Change(s => s.DefaultPage = starts[start.SelectedIndex].Value); };
        SectionTitle(Loc.T("显示的页面", "Pages shown"), help: () => Loc.T("除了在下面设置宽度与高度，也可以把鼠标移到展开面板的左右两边、底边或底角，直接拖动调整大小。",
            "Besides setting the width and height below, you can point at the expanded panel's sides, bottom edge or bottom corners and drag them to resize it."));
        // The rows are in the order of the page switch; dragging one by its handle moves its page there at once.
        var pages = new StackPanel();
        _pageRows.Clear();
        foreach (var page in S.PageOrder)
            pages.Children.Add(page switch
            {
                DeckPage.Notices => SizeRow(Loc.T("显示通知", "Show notices"), Loc.T("通知", "notices"), page, S.NoticesPage, value => { Change(s => s.NoticesPage = value); FillStarts(); }, NoticeSizeControls, pages, FillStarts),
                DeckPage.Music => SizeRow(Loc.T("显示音乐", "Show music"), Loc.T("音乐", "music"), page, S.MusicPage, value => { Change(s => s.MusicPage = value); FillStarts(); }, MusicSizeControls, pages, FillStarts),
                DeckPage.Monitor => SizeRow(Loc.T("显示系统监控", "Show system monitor"), Loc.T("系统监控", "system monitor"), page, S.MonitorPage, value => { Change(s => s.MonitorPage = value); FillStarts(); }, MonitorSizeControls, pages, FillStarts),
                DeckPage.Clipboard => SizeRow(Loc.T("显示剪贴板与文件中转", "Show clipboard and file transfer"), Loc.T("剪贴板与文件中转", "clipboard and file transfer"), page, S.ClipboardPage, value => { Change(s => s.ClipboardPage = value); FillStarts(); }, ShelfSizeControls, pages, FillStarts),
                DeckPage.Weather => SizeRow(Loc.T("显示天气", "Show weather"), Loc.T("天气", "weather"), page, S.WeatherPage, value => { Change(s => s.WeatherPage = value); FillStarts(); }, WeatherSizeControls, pages, FillStarts),
                DeckPage.Devices => SizeRow(Loc.T("显示设备电量", "Show device batteries"), Loc.T("设备电量", "device batteries"), page, S.DevicesPage, value => { Change(s => s.DevicesPage = value); FillStarts(); }, DeviceSizeControls, pages, FillStarts),
                DeckPage.Agenda => SizeRow(Loc.T("显示计划", "Show planner"), Loc.T("计划", "planner"), page, S.AgendaPage, value => { Change(s => s.AgendaPage = value); FillStarts(); }, AgendaSizeControls, pages, FillStarts),
                _ => SizeRow(Loc.T("显示 AI 用量", "Show AI usage"), Loc.T("AI 用量", "AI usage"), page, S.UsagePage, value => { Change(s => s.UsagePage = value); FillStarts(); }, UsageSizes, pages, FillStarts)
            });
        UpdateDividers(pages);
        Group(pages);
        // Settings that apply across the expanded pages rather than to one of them.
        SectionTitle(Loc.T("通用", "General"));
        Group(Row(Loc.T("每次打开时显示", "Page shown on opening"), start,
                help: () => Loc.T("选“鼠标所在的区段”时，鼠标靠近收起的面板会框出所在区段，展开后显示对应页面，例如标题对应音乐、读数对应系统监控；停在时钟上显示上次停留的页面。",
                    "With “Part under pointer”, a frame marks the part of the collapsed panel the pointer is near, and the panel opens on its page, such as music for the title or the system monitor for the readings; the clock opens the last viewed page.")),
            Toggle(Loc.T("右键点击打开设置", "Right-click opens settings"), S.RightClickSettings, value => Change(s => s.RightClickSettings = value, DeckRefresh.None),
                help: Loc.T("面板展开时，在面板内任意位置单击右键即可打开设置。", "When the panel is expanded, right-click anywhere inside it to open settings.")),
            Toggle(Loc.T("面板把手", "Panel handles"), S.PanelHandles, value => Change(s => s.PanelHandles = value, DeckRefresh.None),
                help: Loc.T("鼠标靠近展开面板的两侧或底部时会出现把手，拖动可以调整面板大小；拖动顶部中间的把手可以移动面板。关闭后不显示把手，也不能拖动。",
                    "Handles appear when the pointer nears the sides or bottom of the expanded panel; drag them to resize it. Drag the handle at the top center to move the panel. When off, no handles show and dragging does nothing.")),
            MouseWheelRow(),
            ExpandPlaceRow());
    }
    private const double PageRowHeight = 44;
    private readonly List<(Border Row, StackPanel Sizes, Button Arrow)> _pageRows = [];
    // A page's row: the handle, then the switch with its sizes underneath. A closed row is one line high, as the drag needs.
    private Border SizeRow(string title, string name, DeckPage page, bool shown, Action<bool> show, Action buildSizes, StackPanel rows, Action reordered)
    {
        bool open = _openSizes.Contains(page);
        var sizes = new StackPanel { Margin = new Thickness(20, 4, 0, 8) };
        void EnsureSizes()
        {
            if (sizes.Children.Count == 0)
                using (OwnFonts()) CollectInto(sizes, buildSizes);
        }
        if (open) EnsureSizes();
        Button arrow = null!;
        Border item = null!;
        void Flip()
        {
            bool now = sizes.Visibility != Visibility.Visible;
            if (now) { EnsureSizes(); _openSizes.Add(page); } else _openSizes.Remove(page);
            sizes.Visibility = now ? Visibility.Visible : Visibility.Collapsed; PointArrow(arrow, now);
            item.Height = now ? double.NaN : PageRowHeight;
        }
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = shown, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title);
        toggle.Checked += (_, _) => show(true);
        toggle.Unchecked += (_, _) => show(false);
        arrow = ChevronButton(Loc.T("展开" + (name.Length > 0 && name[0] < 128 ? " " : "") + name + "尺寸", "Show " + name + " sizes"), () => Flip());
        arrow.Margin = new Thickness(12, 0, 0, 0);
        PointArrow(arrow, open);
        var controls = new StackPanel { Orientation = Orientation.Horizontal }; controls.Children.Add(toggle); controls.Children.Add(arrow);
        var header = Row(title, controls); header.Background = Brushes.Transparent;
        // Clicking anywhere else on the row opens or closes it, as the application rows do.
        header.MouseLeftButtonDown += (_, e) => { Flip(); e.Handled = true; };
        sizes.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        var body = new StackPanel(); body.Children.Add(header); body.Children.Add(sizes); Grid.SetColumn(body, 1);
        var handle = new GripHandle { Width = 22, Height = PageRowHeight, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
            HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) }); row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(handle); row.Children.Add(body);
        item = new Border { Child = row, Height = open ? double.NaN : PageRowHeight, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = page, RenderTransform = new TranslateTransform() };
        _pageRows.Add((item, sizes, arrow));
        // The sizes close when a drag begins, so every row is one line high while they move.
        AttachDrag(handle, title, () => rows, PageRowHeight, list =>
        {
            var order = list.Children.OfType<Border>().Where(b => b.Tag is DeckPage).Select(b => (DeckPage)b.Tag).ToArray();
            Change(s => s.PageOrder = [.. order]);
            reordered();
        }, ClosePageSizes);
        return item;
    }
    private void ClosePageSizes()
    {
        _openSizes.Clear();
        foreach (var (row, sizes, arrow) in _pageRows) { sizes.Visibility = Visibility.Collapsed; PointArrow(arrow, false); row.Height = PageRowHeight; }
    }
    private void QuickSizeRow(UniformGrid sizes)
    {
        Target.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(0, 20, 0, 0) });
        Target.Children.Add(QuickRow(Loc.T("快捷尺寸", "Quick sizes"), sizes));
    }
    // A row of quick choices, as "快捷尺寸": labels inside an open row are set lighter than the row's own title.
    private Grid QuickRow(string title, UniformGrid choices)
    {
        var row = Row(title, SegmentBorder(choices));
        if (row.Children[0] is StackPanel { Children: [TextBlock label, ..] }) label.FontWeight = FontWeights.Normal;
        return row;
    }
    private void UsageSizes()
    {
        var dimensions=new Grid { Margin=new Thickness(0,8,0,0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width=Dimension(Loc.T("宽度", "Width"),S.Width,S.MinimumWidth,1200,value=>Resize(s=>{s.Width=value;s.QuickSize=null;}), out var showWidth); width.Margin=new Thickness(0,0,20,0); dimensions.Children.Add(width);
        var height=Dimension(Loc.T("高度", "Height"),S.Height,140,400,value=>Resize(s=>{s.Height=value;s.QuickSize=null;}), out var showHeight); height.Margin=new Thickness(20,0,0,0); Grid.SetColumn(height,1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
        // Quick sizes are computed from the enabled application count so each lands on one of the panel's typography tiers;
        // the segment that matches the current width and height is shown as selected.
        var sizes = KeepPreview(new UniformGrid { Columns = 3, Width = 292 });
        foreach (var size in Enum.GetValues<PanelSize>())
        {
            var (presetWidth, presetHeight) = S.PresetSize(size);
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = PanelSizes.Name(size), GroupName = "PanelSize",
                IsChecked = (S.QuickSize ?? S.CurrentPreset) == size };
            AutomationProperties.SetName(choice, Loc.T("快捷尺寸 ", "Quick size ") + PanelSizes.Name(size));
            // The chosen size is written once; removing or adding applications later leaves it untouched.
            choice.Checked += (_, _) => { Resize(s => { s.Width = presetWidth; s.Height = presetHeight; s.QuickSize = size; }); showWidth(S.Width); showHeight(S.Height); };
            sizes.Children.Add(choice);
        }
        QuickSizeRow(sizes);
    }

    // A page that is not shown cannot be previewed, so its sizes are only saved.
    private void Resize(Action<DeckSettings> edit, DeckPage page = DeckPage.Usage)
    { bool shown = DeckPages.Shown(S, page); Change(edit); if (!shown) return; _preview = true; _app.PreviewDeck.Preview(true); _app.PreviewDeck.SelectPage(page, remember: false); }

    private void Interaction()
    {
        SectionTitle(Loc.T("悬停与动画", "Hover and animation"));
        // motion-review F20: the length covers the panel's changes of shape: expanding and collapsing, and the collapsed surface's
        // width, style and edge, the swell on start and the shrink on exit. Page switches, hover and press feedback keep their own pace.
        var duration = SliderRow(Loc.T("动画时长", "Animation duration"), S.AnimationDuration, 100, 1000, 20, Loc.T("毫秒", "ms"), value => Change(s => s.AnimationDuration = (int)value, DeckRefresh.None),
            Loc.T("展开、收起以及收起时外形变化的时长。",
                "How long expanding, collapsing and changes of the collapsed shape take."));
        var openDelay = SliderRow(Loc.T("展开延迟", "Expand delay"), S.OpenDelay, 0, 2000, 50, Loc.T("毫秒", "ms"), value => Change(s => s.OpenDelay = (int)value, DeckRefresh.None),
            Loc.T("鼠标悬停在 BrimDeck 的收起面板或指示条上多久后，开始展开。0 毫秒表示立即开始展开。",
                "How long the pointer rests on BrimDeck's collapsed panel or indicator before it starts to expand. 0 ms expands immediately."));
        static void Enable(Grid row, bool enabled)
        {
            foreach (var control in row.Children.OfType<FrameworkElement>().Where(control => Grid.GetColumn(control) > 0)) control.IsEnabled = enabled;
            // The whole row reads as off (SW-12): the title and the number box fade as the slider does (its own 0.35).
            foreach (var part in row.Children.OfType<FrameworkElement>().Where(control => control is not Slider)) part.Opacity = enabled ? 1 : .4;
        }
        Enable(duration, S.Animations);
        Enable(openDelay, !S.ClickToExpand);
        Group(ExpandWayRow(click => Enable(openDelay, !click)), openDelay,
            SliderRow(Loc.T("收起延迟", "Collapse delay"), S.CloseDelay, 0, 2000, 50, Loc.T("毫秒", "ms"), value => Change(s => s.CloseDelay = (int)value, DeckRefresh.None),
                Loc.T("鼠标离开 BrimDeck 的展开面板范围多久后，开始收起。0 毫秒表示立即开始收起。",
                    "How long after the pointer leaves BrimDeck's expanded panel it starts to collapse. 0 ms collapses immediately.")),
            Toggle(Loc.T("启用动画", "Animations"), S.Animations, value => { Change(s => s.Animations = value); Enable(duration, value); }, help:
                Loc.T("控制面板展开收起、页面切换、悬停与按压反馈等全部动画。关闭，或 Windows 使用高对比度时，界面不再有动画。",
                    "Switches all animation on or off: the panel expanding and collapsing, page changes, hover and press feedback. With it off, or when Windows uses high contrast, nothing animates.")), duration);
    }

    private void WindowRules()
    {
        SectionTitle(Loc.T("窗口行为", "Window behavior"));
        // The window rules apply whether or not the panel is kept above other windows; Force on top only concerns a panel above
        // them, so it leaves with the switch.
        var rules = new StackPanel();
        foreach (var row in new[]
        {
            BehaviorRow(Loc.T("有窗口最大化时", "When a window is maximized"), S.Maximized, value => RuleChanged(s => s.Maximized = value)),
            BehaviorRow(Loc.T("有应用处于无边框全屏时", "When an app is in borderless full screen"), S.Borderless, value => RuleChanged(s => s.Borderless = value)),
            BehaviorRow(Loc.T("有应用处于独占全屏时", "When an app is in exclusive full screen"), S.Exclusive, value => RuleChanged(s => s.Exclusive = value)),
            BehaviorRow(Loc.T("有窗口与 BrimDeck 重叠时", "When a window overlaps BrimDeck"), S.Occupied, value => RuleChanged(s => s.Occupied = value),
                Loc.T("BrimDeck 收起时，有窗口移到它所在的位置就生效，移开后恢复。最大化和全屏窗口按上面的规则处理。",
                    "Applies when a window is moved onto the collapsed BrimDeck, and ends when it is moved away. Maximized and full-screen windows follow the rules above.")),
            Toggle(Loc.T("同时检测后方窗口", "Also check windows behind"), S.BackgroundWindows, value => Change(s => s.BackgroundWindows = value, DeckRefresh.None),
                help: Loc.T("开启后，正在使用的窗口后方有窗口最大化、无边框全屏或与收起的 BrimDeck 重叠时，也按上面对应的规则处理。关闭后只检测正在使用的窗口。",
                    "When on, a window behind the window you are using that is maximized, in borderless full screen or overlapping the collapsed BrimDeck also follows the matching rule above. When off, only the window you are using is checked.")),
            ExceptionsRow(),
            Toggle(Loc.T("像素位移", "Pixel shift"), S.PixelShift, value => Change(s => s.PixelShift = value, DeckRefresh.None),
                help: Loc.T("收起的面板每 2 分钟移动 1 个像素，降低 OLED 烧屏风险。",
                    "Moves the collapsed panel by 1 pixel every 2 minutes to lower the risk of OLED burn-in."))
        })
        {
            rules.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            rules.Children.Add(row);
        }
        var keep = new StackPanel { Visibility = S.AlwaysOnTop ? Visibility.Visible : Visibility.Collapsed };
        var onTop = Toggle(Loc.T("显示在其他窗口上方", "Keep above other windows"), S.AlwaysOnTop, value =>
        {
            if (S.AlwaysOnTop != value) Change(s => s.AlwaysOnTop = value);
            keep.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }, help: Loc.T("关闭后，面板像普通窗口一样会被其他窗口遮挡，展开时显示在最前面，显示桌面时仍然可见。下面的规则仍然生效：选择“保持原有样式”时面板被遮挡，选择“显示为指示条”时指示条显示在该窗口上方。",
            "When off, other windows can cover the panel like any window. It comes to the front when it expands and stays visible when you show the desktop. The rules below still apply: with Keep style the panel is covered, with As indicator the indicator shows above that window."));
        var behavior = new StackPanel();
        behavior.Children.Add(onTop); behavior.Children.Add(rules);
        Group(behavior);
        SectionTitle(Loc.T("兼容性", "Compatibility"));
        var raise = ActionButton(Loc.T("立即置顶", "Raise now"), () =>
        {
            foreach (var deck in _app.Decks.ToList()) Native.WindowsHost.RaiseOnce(deck, S.AlwaysOnTop);
        });
        raise.BorderBrush = UI.Brush(_palette.Border);
        raise.Background = UI.Brush(_palette.Input);
        keep.Children.Add(Toggle(Loc.T("强制置顶", "Force on top"), S.ForceTopmost, value => Change(s => s.ForceTopmost = value, DeckRefresh.None), help:
            Loc.T("开启后，面板被其他置顶窗口遮住时仍显示在最上方，可以正常操作。其他应用的菜单除外。",
                "When on, the panel stays above other always-on-top windows and works as usual. Menus from other apps are excepted.")));
        keep.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
        var topRows = new StackPanel();
        topRows.Children.Add(keep);
        topRows.Children.Add(Row(Loc.T("单次置顶", "Raise once"), raise, help: () => Loc.T("每次点击仅置顶一次。若面板再次被其他窗口遮挡，需要重新点击。",
            "Each click raises the panel once. If another window covers it again, click again.")));
        Group(topRows,
            ClickThroughRows(),
            Toggle(Loc.T("允许录制软件捕获窗口", "Allow window capture"), S.WindowCapture, value => Change(s => s.WindowCapture = value, DeckRefresh.PanelOnly), help:
                Loc.T("开启后，OBS 等录制软件可以用“窗口采集”单独捕获面板，同时面板会出现在 Alt + Tab 的窗口列表中。",
                    "When on, OBS and other recording apps can capture the panel on its own with window capture. The panel also appears in the Alt+Tab list.")));
    }

    private FrameworkElement MouseWheelRow()
    {
        var title = Loc.T("鼠标滚轮", "Mouse wheel");
        var options = new UniformGrid { Columns = 3, Width = 324 };
        foreach (var (action, label) in new[] { (MouseWheelAction.None, Loc.T("不做任何事", "Nothing")),
            (MouseWheelAction.Pages, Loc.T("切换页面", "Switch pages")), (MouseWheelAction.Volume, Loc.T("调整音量", "Volume")) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "MouseWheel", IsChecked = S.MouseWheel == action };
            AutomationProperties.SetName(option, title + " · " + label); option.Checked += (_, _) => Change(s => s.MouseWheel = action); options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options), help: () => Loc.T("仅在展开的面板区域内滚动时生效；歌词、明细等会滚动的区域不受影响。",
            "Works only when the wheel is rolled over the expanded panel; areas that scroll, such as the lyrics and the details, are not affected."));
    }

    // Hover or click opens the collapsed panel (DeckSettings.ClickToExpand); chosen tells the expand delay's row whether it applies.
    private FrameworkElement ExpandWayRow(Action<bool> chosen)
    {
        var title = Loc.T("展开方式", "Expand on");
        var options = new UniformGrid { Columns = 2, Width = 216 };
        foreach (var (click, label) in new[] { (false, Loc.T("悬停展开", "Hover")), (true, Loc.T("点击展开", "Click")) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "ExpandWay", IsChecked = S.ClickToExpand == click };
            AutomationProperties.SetName(option, title + " · " + label);
            option.Checked += (_, _) => { Change(s => s.ClickToExpand = click); chosen(click); };
            options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options));
    }

    private FrameworkElement ExpandPlaceRow()
    {
        var title = Loc.T("展开位置", "Expand at");
        var options = new UniformGrid { Columns = 2, Width = 216 };
        foreach (var (atPointer, label) in new[] { (false, Loc.T("正中间", "Middle")), (true, Loc.T("跟随鼠标", "Pointer")) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "ExpandPlace", IsChecked = S.ExpandAtPointer == atPointer };
            AutomationProperties.SetName(option, title + " · " + label); option.Checked += (_, _) => Change(s => s.ExpandAtPointer = atPointer); options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options), help: () => Loc.T("刘海或胶囊比展开面板更宽时，悬停展开的面板所在的位置。",
            "Where the panel opens when hovered, if the notch or capsule is wider than the expanded panel."));
    }

    private FrameworkElement BehaviorRow(string title, WindowBehavior selected, Action<WindowBehavior> changed, string? help = null)
    {
        // Pass-through keeps the style too, so it stands next to that choice. At the window's least width the longest Chinese title
        // ("有窗口与 BrimDeck 重叠时" with its mark) still fits beside the four; "Pass-through" needs a little more to stay on one line.
        var options = new UniformGrid { Columns = 4, Width = Loc.IsEnglish ? 408 : 376 };
        foreach (var behavior in new[] { WindowBehavior.Normal, WindowBehavior.PassThrough, WindowBehavior.Line, WindowBehavior.Hide })
        {
            var option = new RadioButton { Content = BehaviorName(behavior), Style = (Style)FindResource("SettingsSegment"), GroupName = "Behavior" + title, IsChecked = selected == behavior };
            AutomationProperties.SetName(option, title + " · " + BehaviorName(behavior)); option.Checked += (_, _) => changed(behavior); options.Children.Add(option);
        }
        return help is null ? Row(title, SegmentBorder(options)) : Row(title, SegmentBorder(options), help: () => help);
    }
}
