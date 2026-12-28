using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// "外观": the collapsed style and where it stands (SettingsCollapsedSize), the panel's theme and the page that edits it (SettingsThemes,
// SettingsThemeEditor), the scale and the font, how see-through the panel is (SettingsTransparency) and the animations.
public sealed partial class SettingsWindow
{
    private PageSpec LookPage() => new()
    {
        Id = SettingsPage.Look, Title = Loc.T("外观", "Appearance"), Group = BasicsGroup,
        Icon = "M8 1C4 1 1 4 1 8 1 12 4 15 8 15 9.4 15 9.6 13.6 8.8 12.8 8 12 8.6 10.5 10 10.5H12C13.7 10.5 15 9.2 15 7.5 15 4 12 1 8 1ZM4.6 8V8.1M6 4.8V4.9M9.6 4.4V4.5M12 6.8V6.9",
        Words = ["主题", "颜色", "皮肤", "刘海", "胶囊", "指示条", "灵动岛", "收起外观", "面板主题", "theme", "colors", "skin", "notch", "capsule", "indicator", "collapsed view", "panel theme"],
        Keeps = Loc.T("自己制作的主题不会删除。", "The themes you made are kept."),
        // Theme files are followed while they can be seen.
        Entered = () => { WatchThemeFolder(true); _ = ReadThemes(); }, Left = () => WatchThemeFolder(false),
        Sections =
        [
            new() { Id = "style", Title = Loc.T("样式", "Style"), Words = ["收起外观", "收起样式", "collapsed style"], Rows = [StyleRow()] },
            new()
            {
                Id = "place", Title = Loc.T("布局", "Layout"), Words = ["尺寸与位置", "移动", "拖动", "把手", "任务栏", "贴边", "固定在任务栏", "宽度", "高度", "长度", "size and position", "drag", "handle", "taskbar", "width", "height"],
                Demo = "layout", Action = LayoutHead, Rows = LayoutRows()
            },
            new()
            {
                Id = "theme", Title = Loc.T("主题", "Theme"), Words = ["皮肤", "配色", "颜色", "面板主题", "skin", "colors", "panel theme"],
                Rows =
                [
                    ThemeRow(), .. DaylightRows(),
                    OpenRow("themeEdit", Loc.T("编辑当前主题", "Edit current theme"), () => new(SettingsPage.Look, Sub: "theme"),
                            () => PanelTheme.DraftOf(ShownTheme().Theme.Id) is { Count: var count } ? Unsaved(count) : Loc.T("编辑", "Edit"))
                        .Words([Loc.T("制作主题", "make a theme"), "自定义主题", "custom theme", "编辑颜色", "高级设置", "撤销全部修改", "可读性调整", "edit colors", "advanced", "readability", .. TokenGroupNames()])
                ]
            },
            new() { Id = "scale", Title = Loc.T("显示", "Display"), Rows = DisplayRows() },
            new()
            {
                Id = "opacity", Title = Loc.T("透明度", "Transparency"), Words = ["透明", "毛玻璃", "半透明", "see-through", "opacity"],
                Help = () => Loc.T("调整时，面板会立即按新的透明度显示。", "While you adjust it, the panel shows the new transparency at once."),
                Rows = TransparencyRows()
            },
            new()
            {
                Id = "motion", Title = Loc.T("动画", "Animation"), Words = ["动效", "motion"],
                Rows =
                [
                    SwitchRow("animations", Loc.T("启用动画", "Animations"), s => s.Animations, (s, v) => s.Animations = v).Words("动效", "关闭动画")
                        .Help(Loc.T("控制面板展开收起、页面切换、悬停与按压反馈等全部动画。关闭，或 Windows 使用高对比度时，界面不再有动画。",
                            "Switches all animation on or off: the panel expanding and collapsing, page changes, hover and press feedback. With it off, or when Windows uses high contrast, nothing animates.")),
                    // The length covers the panel's changes of shape; page switches, hover and press feedback keep their own pace.
                    ScaleRow("animTime", Loc.T("动画时长", "Animation duration"), s => s.AnimationDuration, (s, v) => s.AnimationDuration = (int)v, 100, 1000, 20, Loc.T("毫秒", "ms"))
                        .Refresh(DeckRefresh.None).Need(s => s.Animations, "animations").Words("动画速度", "speed")
                        .Help(Loc.T("展开、收起以及收起时外形变化的时长。", "How long expanding, collapsing and changes of the collapsed shape take."))
                ]
            }
        ],
        Subs = [ThemeSub()]
    };

    // ---- Style ----
    private RowSpec StyleRow() => new RowSpec("style", Loc.T("收起样式", "Collapsed style"))
    {
        Value = Bind(s => s.Style, (s, style) => s.Style = style), OptionText = now => StyleName((CompactStyle)now!), OptionWords = [.. Enum.GetValues<CompactStyle>().Select(StyleName)],
        Control = row => DesktopCards(null, expanded: false, Enum.GetValues<CompactStyle>(), StyleName, style => "style-" + style.ToString().ToLowerInvariant(),
            () => S.Style, style => { SetRow(row, style); LayOut(null); })
    }.Stacked().Words("灵动岛", "刘海", "胶囊", "指示条", "样式", "收起样式", "collapsed style");

    // ---- Display ----
    private List<RowSpec> DisplayRows()
    {
        // This window is drawn again in the font only where it follows it; the font's own rows stay in the app's fonts either way.
        string standard = Loc.T("默认", "Default");
        string FontName(object? now) => now is string { Length: > 0 } name ? name : standard;
        var font = new RowSpec("uiFont", Loc.T("界面字体", "Interface font"))
        {
            Value = Bind(s => s.UiFont, (s, name) => s.UiFont = name), OptionText = FontName,
            Control = row =>
            {
                // The installed families are listed when the list opens for the first time, and not before.
                List<string>? installed = null;
                async Task List() => installed ??= await Task.Run(Fonts.Installed);
                (string, string)[] Families()
                {
                    var names = installed!.Select(name => (name, name)).ToList();
                    if (S.UiFont.Length > 0 && !installed!.Contains(S.UiFont, StringComparer.OrdinalIgnoreCase)) names.Insert(0, (S.UiFont, S.UiFont));
                    return [("", standard), .. names];
                }
                var (list, show) = SearchedList<string>(row.Title, Loc.T("搜索字体", "Search fonts"), Families, name => SetRow(row, name), FontName, List);
                return new(list, () => show(ValueOf(row)));
            }
        };
        return
        [
            ListRow("panelScale", Loc.T("面板缩放", "Panel scale"), [.. PanelScales.Choices.Select(percent => (percent, percent + "%"))], s => PanelScales.Fit(s.PanelScale), (s, v) => s.PanelScale = v)
                .Words("缩放", "大小", "太小", "看不清", "scale", "zoom", "size")
                // The row of the layout that sizes the style in use alone, by the name it has there; both names lead to their rows.
                .LinkedHelp(() =>
                {
                    bool line = S.Style == CompactStyle.Line, across = Across(S.Style);
                    string size = line ? Loc.T("粗细", "Thickness") : across ? Loc.T("内容大小", "Content size") : Loc.T("高度", "Height");
                    string row = line ? "lThick" : S.Style == CompactStyle.Capsule ? "cHeight" : "nHeight";
                    return Loc.T($"按比例缩放收起和展开后的整个面板。只调整收起时的大小，使用“[{size}|{row}]”；只调整展开后的大小，拖动面板两侧或底部的把手（需要开启“[拖动展开的面板调整大小|panelHandles]”）。",
                        $"Scales the whole panel, collapsed and expanded. To change only the collapsed size, use [{size}|{row}]; to change only the expanded size, drag the handles at the panel's sides and bottom (with [Resize the expanded panel by dragging|panelHandles] turned on).");
                }),
            font.PlainFonts().Words("换字体", "字体预览", "font preview").After(() => { if (S.SettingsFollowsFont) RebuildTheme(); })
                .Note(Loc.T("用于收起和展开时的面板。", "For the panel, collapsed and expanded."))
                .Help(Loc.T("立即生效。图标、等宽的脚本编辑器和时间样式的自带字体不受影响；电脑中没有所选字体时使用默认字体。",
                    "Applies at once. Icons, the monospaced script editor and the clock styles that come with a font of their own are not affected; a font missing from this PC falls back to the default."))
                .Body(FontPreview, () => PanelTheme.Generation),
            SwitchRow("fontInSettings", Loc.T("设置窗口也使用此字体", "Use it in this window too"), s => s.SettingsFollowsFont, (s, v) => s.SettingsFollowsFont = v).Under().PlainFonts()
                .Words("字体应用到设置窗口", "字体", "apply font to settings window").After(RebuildTheme),
            SwitchRow("pixelShift", Loc.T("像素位移", "Pixel shift"), s => s.PixelShift, (s, v) => s.PixelShift = v).Refresh(DeckRefresh.None).Words("OLED", "烧屏", "防烧屏", "残影", "屏幕保护", "OLED 防烧屏", "burn-in")
                .Help(Loc.T("收起的面板每 2 分钟移动 1 个像素，降低 OLED 屏幕烧屏的风险。所有配置共用这个开关。",
                    "Moves the collapsed panel by 1 pixel every 2 minutes to lower the risk of OLED burn-in. Every profile shares this switch."))
        ];
    }

    // The chosen font on the collapsed row and on one application of the usage page, in the present theme: the panel's own parts at
    // their own size, with the texts' sizes, weights and distances of the row (CompactMusicLayout, ClockFace) and of the page
    // (MainWindow.Layout, QuotaBlock).
    private FrameworkElement FontPreview()
    {
        FontFamily family = Fonts.Sample(S.UiFont), figures = Fonts.Sample(S.UiFont, UiFontRole.Display); var look = PanelTheme.Main;
        var compact = CompactMusicLayout.Calculate(CompactMusicLayout.TextSlot, true, 0, true); double gap = CompactMusicLayout.Gap(1);
        // The row's parts where the row puts them (CollapsedRowParts): the cover, the song as the title draws it, and the row's own
        // clock in its plain style, which is set in the panel's font. That is the chosen one by now: it is made the app's before the
        // theme's generation changes (App.UseFont), which this preview is made again for.
        var row = new CollapsedRowParts(compact.RowHeight, gap);
        row.Children.Add(MusicVisuals.Cover(DemoPictures.Read("previews.cover"), compact.CoverSize, compact.CoverRadius, look: look, compact: true));
        string song = Loc.T("晚风邮局 · 纸灯乐队", "Evening Post · Paper Lanterns"); var title = new CompactWords(song, compact.TextFont, look.Hex("textPrimary"), FontWeights.Normal, family) { Height = compact.RowHeight };
        var time = new ClockFace(ClockStyle.Minimal, true, false, [look.ColorOf("clock")], new DateTime(2000, 1, 1, 15, 4, 0), look: look);
        row.Children.Add(title); row.Children.Add(time);
        // In a wide font the row can be longer than a narrow window has room for: the title gives way, as on the island.
        void Fit(double width) { title.Text = song; title.TrimRun(0, width - 8 - 2 * CollapsedLimits.NotchInset - compact.CoverSize - 2 * gap - time.ReservedWidth); }

        var layout = MainWindow.Layout.For(MainWindow.Tier.Default);
        var page = new Grid { Width = 192, Margin = new Thickness(20, 8, 20, layout.Bottom) };
        foreach (double height in new[] { layout.Head, layout.LabelRow, layout.RowGap, layout.NumberRow, layout.RowGap, layout.Track }) page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
        void Put(FrameworkElement part, int at, HorizontalAlignment side = HorizontalAlignment.Left) { part.HorizontalAlignment = side; Grid.SetRow(part, at); page.Children.Add(part); }
        Put(UI.Centered("Claude", layout.Name, look.Hex("textPrimary"), FontWeights.SemiBold, family), 0);
        Put(UI.Fixed(Loc.T("5 小时", "5 hours"), layout.Label, layout.LabelRow, look.Hex("textSecondary"), font: family), 1);
        var used = new BrowserLabel { FontFamily = figures, LineHeight = layout.NumberRow, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Height = layout.NumberRow, VerticalAlignment = VerticalAlignment.Center };
        used.Inlines.Add(new System.Windows.Documents.Run("34%") { FontSize = layout.Number, FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(look.Hex("textPrimary")) });
        used.Inlines.Add(new System.Windows.Documents.Run(Loc.T(" 已用", " used")) { FontSize = 11, FontFamily = family, Foreground = UI.Brush(look.Hex("textTertiary")) }); Put(used, 3);
        var resets = UI.Line(Loc.T("2 时 13 分后", "in 2h 13m"), layout.Reset, look.Hex("textTertiary")); resets.FontFamily = family; resets.VerticalAlignment = VerticalAlignment.Bottom; resets.Margin = new Thickness(6, 0, 0, 1);
        Put(resets, 3, HorizontalAlignment.Right);
        Put(new QuotaBar("font-preview", .34, look.DefaultAppColor(ProviderId.Claude), false, .56, layout.Track / 2), 5, HorizontalAlignment.Stretch);
        // The open panel lies straight against the screen's edge; only its lower corners are round.
        var panel = new IslandBorder
        {
            MaterialOpacity = 1, Background = UI.Brush(look.Hex("surface")), CornerRadius = new CornerRadius(0, 0, PanelHeader.PanelRadius, PanelHeader.PanelRadius), Child = page
        };

        var both = new Grid { Margin = new Thickness(0, 10, 0, 4) }; both.ColumnDefinitions.Add(new()); both.ColumnDefinitions.Add(new() { Width = new GridLength(12) }); both.ColumnDefinitions.Add(new());
        foreach (var (column, island, caption) in new[] { (0, CollapsedRowPreview.Surface(false, row), Loc.T("收起时", "Collapsed")), (2, new ThemedIsland(panel) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top }, Loc.T("展开时", "Expanded")) })
        {
            var wall = new Border { Height = 124, CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = island, Background = DesktopPreview.Desktop() };
            if (column == 0) wall.SizeChanged += (_, e) => Fit(e.NewSize.Width);
            var name = TextLine(caption, 12, TextSecondary); name.HorizontalAlignment = HorizontalAlignment.Center; name.Margin = new Thickness(0, 7, 0, 0);
            var figure = new StackPanel { IsHitTestVisible = false }; figure.Children.Add(wall); figure.Children.Add(name); Grid.SetColumn(figure, column); both.Children.Add(figure);
        }
        return both;
    }
}
