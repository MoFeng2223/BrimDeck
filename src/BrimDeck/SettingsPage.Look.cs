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
                Id = "place", Title = Loc.T("布局", "Layout"), Words = ["尺寸与位置", "移动", "任务栏", "贴边", "固定在任务栏", "宽度", "高度", "长度", "size and position", "taskbar", "width", "height"],
                Help = () => Loc.T("调整时，BrimDeck 保持收起并立即变化；单击其他位置后恢复。", "While you adjust it, BrimDeck stays collapsed and changes at once; click anywhere else to let it go."),
                Action = LayoutHead, Rows = LayoutRows()
            },
            new()
            {
                Id = "theme", Title = Loc.T("主题", "Theme"), Words = ["皮肤", "配色", "颜色", "面板主题", "skin", "colors", "panel theme"],
                Rows =
                [
                    ThemeRow(), .. DaylightRows(),
                    OpenRow("themeEdit", Loc.T("自定义主题", "Custom theme"), () => new(SettingsPage.Look, Sub: "theme"),
                            () => PanelTheme.DraftOf(ShownTheme().Theme.Id) is { Count: var count } ? Unsaved(count) : Loc.T("编辑", "Edit"))
                        .Words([Loc.T("制作主题", "make a theme"), "编辑颜色", "高级设置", "撤销全部修改", "可读性调整", "edit colors", "advanced", "readability", .. TokenGroupNames()])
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
    private RowSpec StyleRow() => new RowSpec("style", Loc.T("平时显示为", "Normally shown as"))
    {
        Value = Bind(s => s.Style, (s, style) => s.Style = style), OptionText = now => StyleName((CompactStyle)now!), OptionWords = [.. Enum.GetValues<CompactStyle>().Select(StyleName)],
        Control = row =>
        {
            var grid = new CardGrid(); var cards = new List<(CompactStyle Style, OptionCard Card, Viewbox Picture)>(); object? shown = null;
            foreach (var style in Enum.GetValues<CompactStyle>())
            {
                // As large as the picture that comes into it.
                var picture = new Viewbox { Child = new Border { Width = CompactStylePreview.Width, Height = CompactStylePreview.Height } };
                var card = Card("CompactStyle", StyleName(style), picture, () => { SetRow(row, style); LayOut(null); });
                cards.Add((style, card, picture)); grid.Children.Add(card.Element);
            }
            return new(grid, () =>
            {
                foreach (var (style, card, _) in cards) card.Mark(S.Style == style);
                // The pictures show the clock where the style shows it.
                var clocks = (S.ShowsClock(CompactStyle.Notch), S.ShowsClock(CompactStyle.Capsule));
                if (Equals(shown, clocks)) return;
                shown = clocks; foreach (var (style, _, picture) in cards) Later(picture, () => CompactStylePreview.Create(style, _palette.Dark, S.ShowsClock(style)));
            });
        }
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
                .Words("缩放", "大小", "太小", "看不清", "scale", "zoom", "size"),
            font.PlainFonts().Words("换字体", "字体预览", "font preview").After(() => { if (S.SettingsFollowsFont) RebuildTheme(); })
                .Note(Loc.T("用于收起和展开时的面板。", "For the panel, collapsed and expanded."))
                .Help(Loc.T("立即生效。图标、等宽的脚本编辑器和时间样式的自带字体不受影响；电脑中没有所选字体时使用默认字体。",
                    "Applies at once. Icons, the monospaced script editor and the clock styles that come with a font of their own are not affected; a font missing from this PC falls back to the default."))
                .Body(FontPreview, () => PanelTheme.Generation),
            SwitchRow("fontInSettings", Loc.T("设置窗口也使用此字体", "Use it in this window too"), s => s.SettingsFollowsFont, (s, v) => s.SettingsFollowsFont = v).Under().PlainFonts()
                .Words("字体应用到设置窗口", "字体", "apply font to settings window").After(RebuildTheme),
            SwitchRow("pixelShift", Loc.T("像素位移", "Pixel shift"), s => s.PixelShift, (s, v) => s.PixelShift = v).Refresh(DeckRefresh.None).Words("OLED", "烧屏", "防烧屏", "残影", "屏幕保护", "OLED 防烧屏", "burn-in")
                .Help(Loc.T("收起的面板每 2 分钟移动 1 个像素，降低 OLED 屏幕烧屏的风险。设置的位置不变，所有配置共用这个开关。",
                    "Moves the collapsed panel by 1 pixel every 2 minutes to lower the risk of OLED burn-in. The place you set does not change, and every profile shares this switch."))
        ];
    }

    // The chosen font on the collapsed row and on a page of the panel, in the present theme.
    private FrameworkElement FontPreview()
    {
        var family = Fonts.Sample(S.UiFont); var palette = PanelTheme.Current;
        string Hex(string key) => palette[key].ToString();
        IslandBorder Panel(double height, double corner, UIElement child)
        {
            var island = new IslandBorder { MaterialOpacity = 1, Background = UI.Brush(Hex("surface")), Height = height, ShoulderRadius = 6, CornerRadius = new CornerRadius(0, 0, corner, corner), Child = child, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
            PanelTheme.Dress(island, palette); return island;
        }
        TextBlock Words(string text, double size, string key, FontWeight? weight = null) { var words = TextLine(text, size, Hex(key), weight); words.FontFamily = family; return words; }

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), Background = new LinearGradientBrush(new GradientStopCollection { new((Color)ColorConverter.ConvertFromString("#2F2A5A"), 0), new((Color)ColorConverter.ConvertFromString("#8A5377"), .45), new((Color)ColorConverter.ConvertFromString("#F0A56B"), .62), new((Color)ColorConverter.ConvertFromString("#263A66"), .66) }, 90) });
        foreach (var (text, key, weight) in new[] { (Loc.T("晴天 · 周杰伦", "Sunny Day · Jay Chou"), "textPrimary", FontWeights.Normal), ("21°", "textPrimary", FontWeights.Normal), ("15:04", "clock", FontWeights.SemiBold) })
            row.Children.Add(new CompactWords(text, 12.5, Hex(key), weight, family) { Margin = new Thickness(10, 0, 0, 0), Height = 20 });

        var page = new Grid { Width = 190, Margin = new Thickness(18, 9, 18, 13) };
        for (int i = 0; i < 4; i++) page.RowDefinitions.Add(new RowDefinition { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        void Put(FrameworkElement part, int at) { Grid.SetRow(part, at); page.Children.Add(part); }
        Put(Words("Claude", 13, "textPrimary", FontWeights.SemiBold), 0);
        var window = Words(Loc.T("5 小时", "5 hours"), 11, "textSecondary"); window.Margin = new Thickness(0, 2, 0, 0); Put(window, 1);
        var used = Words("34%", 17, "textPrimary", FontWeights.SemiBold); used.Inlines.Add(new System.Windows.Documents.Run(Loc.T(" 已用", " used")) { FontSize = 11, FontWeight = FontWeights.Normal, Foreground = UI.Brush(Hex("textSecondary")) }); used.VerticalAlignment = VerticalAlignment.Center; Put(used, 2);
        var resets = Words(Loc.T("2 时 13 分后重置", "Resets in 2 h 13 min"), 11, "textSecondary"); resets.HorizontalAlignment = HorizontalAlignment.Right; resets.VerticalAlignment = VerticalAlignment.Center; resets.Margin = new Thickness(0, 4, 0, 0); Put(resets, 2);
        var bar = new Grid { Height = 3 }; bar.Children.Add(new Border { CornerRadius = new CornerRadius(1.5), Background = UI.Brush(Hex("track")) });
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(1.5), Width = 190 * .34, HorizontalAlignment = HorizontalAlignment.Left, Background = UI.Brush(palette.AppColor(ProviderId.Claude).ToString()) }); Put(bar, 3);

        var both = new Grid { Margin = new Thickness(0, 10, 0, 4) }; both.ColumnDefinitions.Add(new()); both.ColumnDefinitions.Add(new() { Width = new GridLength(12) }); both.ColumnDefinitions.Add(new());
        foreach (var (column, island, caption) in new[] { (0, Panel(32, 10, row), Loc.T("收起时", "Collapsed")), (2, Panel(98, 13, page), Loc.T("展开时", "Expanded")) })
        {
            var wall = new Border { Height = 112, CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = island, Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#7890A5"), (Color)ColorConverter.ConvertFromString("#A9B9C6"), 30) };
            var name = TextLine(caption, 12, TextSecondary); name.HorizontalAlignment = HorizontalAlignment.Center; name.Margin = new Thickness(0, 7, 0, 0);
            var figure = new StackPanel { IsHitTestVisible = false }; figure.Children.Add(wall); figure.Children.Add(name); Grid.SetColumn(figure, column); both.Children.Add(figure);
        }
        return both;
    }
}
