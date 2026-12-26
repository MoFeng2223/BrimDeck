using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;

namespace BrimDeck;

// Where the notch, the capsule and the indicator stand and how large they are. Each style is laid out on its own: the choice in the
// section's title says which one, and leaves the style in use alone. The panel at the top of the screen is the preview: while a value
// is adjusted it stays collapsed in the style being laid out, even where window rules would show the indicator.
public sealed partial class SettingsWindow
{
    // The style being laid out; null follows the one in use.
    private CompactStyle? _laidOut;
    private CompactStyle LaidOut => _laidOut ?? S.Style;
    private void LayOut(CompactStyle? style) { _laidOut = style == S.Style ? null : style; RefreshRows(); }

    // The notch or the line on a side edge runs down the screen: its width is a length there and its offset vertical.
    private bool Across(CompactStyle style) => style != CompactStyle.Capsule && S.CompactEdge(style) is ScreenEdge.Left or ScreenEdge.Right;

    // In the section's title: which style is laid out, that another one is in use, and the way back to its default size and place.
    private static readonly Dictionary<CompactStyle, string[]> SizeRows = new()
    {
        [CompactStyle.Notch] = ["nAuto", "nWidth", "nHeight", "nOffset"], [CompactStyle.Capsule] = ["cAuto", "cWidth", "cHeight", "cOffset", "cTop"], [CompactStyle.Line] = ["lLength", "lThick", "lTop", "lOffset"]
    };
    private FrameworkElement LayoutHead()
    {
        string Restores() => Loc.T($"恢复{StyleName(LaidOut)}的默认尺寸和偏移", $"Restore the {StyleName(LaidOut).ToLowerInvariant()}'s default size and offset");
        var reset = KeepPreview(GlyphButton("M 2,1.8 V 5.8 H 6 M 2.4,5.6 A 5.6,5.6 0 1 1 2,8.6", 15, 15, "", () =>
        {
            Restore([.. SizeRows[LaidOut].Select(id => _rows[id])], Loc.T($"已恢复{StyleName(LaidOut)}的默认尺寸和偏移", $"Default size and offset of the {StyleName(LaidOut).ToLowerInvariant()} restored"));
            ShowPreview(false, LaidOut);
        }));
        reset.Style = (Style)FindResource("SettingsRestoreButton"); reset.Width = 26; reset.Height = 26; reset.VerticalAlignment = VerticalAlignment.Center;
        var used = TextLine("", 12.5, TextSecondary); used.VerticalAlignment = VerticalAlignment.Center; used.Margin = new Thickness(8, 0, 12, 0);
        string title = Loc.T("正在设置的样式", "Style being laid out");
        var (styles, show) = Segments(title, [.. Enum.GetValues<CompactStyle>().Select(style => (style, StyleName(style)))], style => LayOut(style));
        var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(reset); line.Children.Add(used); line.Children.Add(styles);
        _live.Add(() =>
        {
            show(LaidOut);
            used.Text = LaidOut == S.Style ? "" : Loc.T("当前使用", "In use: ") + StyleName(S.Style);
            reset.Visibility = SizeRows[LaidOut].Any(id => IsChanged(_rows[id])) ? Visibility.Visible : Visibility.Hidden;
            reset.ToolTip = Restores(); AutomationProperties.SetName(reset, Restores());
        });
        return line;
    }

    private List<RowSpec> LayoutRows()
    {
        string[] sizes = ["尺寸与位置", "恢复默认尺寸", "size and position"];
        string Wide(CompactStyle style) => Across(style) ? Loc.T("长度", "Length") : Loc.T("宽度", "Width");
        string Along(CompactStyle style) => Across(style) ? Loc.T("垂直偏移", "Vertical offset") : Loc.T("水平偏移", "Horizontal offset");
        const double far = CollapsedLimits.OffsetLimit;

        (double, double) Offsets(CompactStyle style) { var limits = Limits(style); return (-Whole(style == CompactStyle.Capsule ? -limits.OffsetMin : limits.OffsetMax), Whole(limits.OffsetMax)); }
        (double, double) Widths(CompactStyle style) { var limits = Limits(style); return (Math.Ceiling(limits.WidthMin), Math.Floor(limits.WidthMax)); }
        (double, double) Tops() { var limits = Limits(CompactStyle.Capsule); return (-Whole(-limits.TopMin), Whole(limits.TopMax)); }

        RowSpec Edge(CompactStyle style, string id) => Of(style, ChoiceRow(id, Loc.T("贴靠位置", "Edge"),
            [(ScreenEdge.Top, Loc.T("顶部", "Top")), (ScreenEdge.Bottom, Loc.T("底部", "Bottom")), (ScreenEdge.Left, Loc.T("左侧", "Left")), (ScreenEdge.Right, Loc.T("右侧", "Right"))],
            s => s.CompactEdge(style), (s, edge) => { if (style == CompactStyle.Line) s.LineEdge = edge; else s.NotchEdge = edge; })).Demo("edge").Words("侧边", "任务栏", "dock");

        RowSpec Offset(CompactStyle style, string id, Func<DeckSettings, double> get, Action<DeckSettings, double> set) => Size(style, id, Loc.T("水平偏移", "Horizontal offset"), get, set, -far, far, 1, () => Offsets(style), () => Along(style))
            .Help(style == CompactStyle.Capsule ? Loc.T("从屏幕的正中间算起，正数向右。", "Counted from the middle of the screen; a positive number is to the right.") : Loc.T("从所在一侧的正中间算起，正数向右或向下。", "Counted from the middle of the edge; a positive number is to the right, or down."))
            .Message(() => Across(style) ? AtEnd(get(S), Offsets(style), Loc.T("已到达屏幕上边缘，不能再向上移动。", "At the top edge of the screen; it cannot move further up."), Loc.T("已到达屏幕下边缘，不能再向下移动。", "At the bottom edge of the screen; it cannot move further down."))
                : AtEnd(get(S), Offsets(style), Loc.T("已到达屏幕左边缘，不能再向左移动。", "At the left edge of the screen; it cannot move further left."), Loc.T("已到达屏幕右边缘，不能再向右移动。", "At the right edge of the screen; it cannot move further right.")));

        // The width is the content's while it is automatic; the row shows it then.
        RowSpec[] Shape(CompactStyle style, string key, Func<DeckSettings, double> width, Action<DeckSettings, double> setWidth, double least, Func<DeckSettings, double> height, Action<DeckSettings, double> setHeight, double low, double high)
        {
            var tall = Size(style, key + "Height", Loc.T("高度", "Height"), height, setHeight, low, high, 1, null, () => Across(style) ? Loc.T("内容大小", "Content size") : Loc.T("高度", "Height"));
            if (style == CompactStyle.Notch) tall.Help(Loc.T("贴靠左侧或右侧时，这一项决定内容的大小；刘海的宽度随内容自动调整。", "At the left or right edge this sets the size of the content; the notch's width follows the content.")).Words("内容大小", "content size");
            return
            [
                AutoWidth(style, key + "Auto"),
                Size(style, key + "Width", Loc.T("宽度", "Width"), width, setWidth, least, CollapsedLimits.NotchWidthMax, 1, () => Widths(style), () => Wide(style), () => ShownWidth(style)).Need(s => !s.CompactAutoWidth(style), key + "Auto").Words("长度", "length"),
                tall
            ];
        }

        var notch = CompactStyle.Notch; var capsule = CompactStyle.Capsule; var line = CompactStyle.Line;
        List<RowSpec> rows =
        [
            Edge(notch, "nEdge"), Anchor(notch, "nAnchor").DefaultText(Loc.T("顶部为屏幕边缘，其他位置为任务栏边缘", "Screen edge at the top, taskbar edge elsewhere")),
            Offset(notch, "nOffset", s => s.NotchOffsetX, (s, v) => s.NotchOffsetX = v),
            Of(notch, StatusRow("nTop", Loc.T("垂直偏移", "Vertical offset"), () => Loc.T("刘海始终贴边", "The notch stays at the edge"))).Named(() => Across(notch) ? Loc.T("水平偏移", "Horizontal offset") : Loc.T("垂直偏移", "Vertical offset"))
                .Note(Loc.T("只有胶囊可以离开屏幕边缘。", "Only the capsule can leave the edge of the screen.")).Words("垂直位置", "vertical position"),
            Size(capsule, "cTop", Loc.T("垂直偏移", "Vertical offset"), s => s.CapsuleTop, (s, v) => s.CapsuleTop = v, 0, far, 1, Tops).Demo("capsuleTop").Words("贴顶", "任务栏", "taskbar")
                .Help(Loc.T("胶囊距屏幕顶部的距离。不超过 10 DIP 时，展开后的面板会贴在屏幕顶端。", "Distance between the capsule and the top of the screen. At 10 DIP or less, the expanded panel snaps to the top of the screen."))
                .Message(() => AtEnd(S.CapsuleTop, Tops(), Loc.T("已到达屏幕上边缘，不能再向上移动。", "At the top edge of the screen; it cannot move further up."), Loc.T("已到达屏幕下边缘，不能再向下移动。", "At the bottom edge of the screen; it cannot move further down."))),
            Offset(capsule, "cOffset", s => s.CapsuleOffsetX, (s, v) => s.CapsuleOffsetX = v),
            Edge(line, "lEdge"), Anchor(line, "lAnchor").DefaultText(Loc.T("任务栏边缘", "Taskbar edge")),
            Size(line, "lTop", Loc.T("离边距离", "Distance from edge"), s => s.LineTop, (s, v) => s.LineTop = v, CollapsedLimits.LineTopMin, CollapsedLimits.LineTopMax, 1,
                () => (CollapsedLimits.LineTopMin, Math.Min(CollapsedLimits.LineTopMax, Whole(Limits(line).TopMax)))),
            Offset(line, "lOffset", s => s.LineOffsetX, (s, v) => s.LineOffsetX = v),
            .. Shape(notch, "n", s => s.NotchWidth, (s, v) => s.NotchWidth = v, CollapsedLimits.NotchWidthMin, s => s.NotchHeight, (s, v) => s.NotchHeight = v, CollapsedLimits.NotchHeightMin, CollapsedLimits.NotchHeightMax),
            .. Shape(capsule, "c", s => s.CapsuleWidth, (s, v) => s.CapsuleWidth = v, CollapsedLimits.CapsuleWidthMin, s => s.CapsuleHeight, (s, v) => s.CapsuleHeight = v, CollapsedLimits.CapsuleHeightMin, CollapsedLimits.CapsuleHeightMax),
            Size(line, "lLength", Loc.T("长度", "Length"), s => s.LineLength, (s, v) => s.LineLength = v, CollapsedLimits.LineLengthMin, CollapsedLimits.LineLengthMax, 1, () => Widths(line)),
            Size(line, "lThick", Loc.T("粗细", "Thickness"), s => s.LineThickness, (s, v) => s.LineThickness = CollapsedGeometry.RoundLineThickness(v), CollapsedLimits.LineThicknessMin, CollapsedLimits.LineThicknessMax, CollapsedLimits.LineThicknessStep)
        ];
        foreach (var row in rows) row.Words(sizes);
        rows.Add(Of(line, SwitchRow("lineProgress", Loc.T("在指示条上显示播放进度", "Show playback progress on the indicator"), s => s.MusicIndicatorProgress, (s, v) => s.MusicIndicatorProgress = v)).Words("显示播放进度", "show playback progress")
            .Need(s => Features.IsOn(s, SettingsPage.Music), InBar(CompactPart.Music), Loc.T("音乐和律动条都已关闭，不检测播放器", "The music and the equalizer are off, so players are not detected")));
        rows.Add(Of(line, ChoiceRow("lineOpens", Loc.T("指示条展开为", "Indicator opens"), [(IndicatorOpens.Panel, Loc.T("面板", "Panel")), (IndicatorOpens.Capsule, StyleName(capsule)), (IndicatorOpens.Notch, StyleName(notch))], s => s.LineOpens, (s, v) => s.LineOpens = v))
            .Demo("lineOpens").Words("展开为")
            .Help(Loc.T("选择胶囊或刘海时，指示条先变成胶囊或刘海，点击后再打开面板。由避让规则变成的指示条也使用这项设置。",
                "With Capsule or Notch, the indicator first turns into it, and a click on that opens the panel. An indicator that a window rule brought follows this too.")));
        return rows;
    }

    // A row of one style: shown while that style is laid out, which a link or a search to it brings about.
    private RowSpec Of(CompactStyle style, RowSpec row) => row.Kind(StyleName(style)).ShowIf(_ => LaidOut == style).RevealBy(() => LayOut(style));

    // Whether the notch or the line covers a taskbar on its edge or hangs from its inner edge. Without a taskbar there the two are the same.
    private RowSpec Anchor(CompactStyle style, string id)
    {
        EdgeAnchor? Chosen(DeckSettings s) => style == CompactStyle.Line ? s.LineAnchor : s.NotchAnchor;
        void Choose(DeckSettings s, EdgeAnchor? anchor) { if (style == CompactStyle.Line) s.LineAnchor = anchor; else s.NotchAnchor = anchor; }
        string title = Loc.T("贴靠对象", "Hang from");
        // The control shows what holds on this edge; the row's own value is empty until something else than that is chosen, so the
        // default goes on following the edge.
        var choice = ChoiceRow(id, title, [(EdgeAnchor.Screen, Loc.T("屏幕边缘", "Screen edge")), (EdgeAnchor.Taskbar, Loc.T("任务栏边缘", "Taskbar edge"))],
            s => DeckSettings.Anchor(style, s.CompactEdge(style), Chosen(s)), (s, anchor) => Choose(s, anchor)).After(() => ShowPreview(false, style));
        return Of(style, new RowSpec(id, title)
        {
            Value = Bind<EdgeAnchor?>(s => Chosen(s) is { } anchor && anchor != DeckSettings.Anchor(style, s.CompactEdge(style), null) ? anchor : null, Choose),
            OptionText = choice.OptionText, OptionWords = choice.OptionWords, Control = _ => choice.Control!(choice)
        }).Need(s => _app.PreviewDeck.TaskbarOn(s.CompactEdge(style)), reason: Loc.T("所选的一侧没有任务栏，两种方式的位置相同", "There is no taskbar on that edge, so both are the same place")).Demo("anchor").Words("贴在", "taskbar");
    }

    // Off, the surface keeps the width it has at that moment. Restoring the switch, or taking that back, leaves the saved width alone.
    private RowSpec AutoWidth(CompactStyle style, string id)
    {
        string title = Loc.T("自适应宽度", "Fit width to content");
        var turned = SwitchRow(id, title, s => s.CompactAutoWidth(style), (s, on) => { if (!on) s.SetCompactWidth(style, ShownWidth(style)); s.SetCompactAutoWidth(style, on); }).After(() => ShowPreview(false, style));
        return Of(style, new RowSpec(id, title) { IsSwitch = true, Value = Bind(s => s.CompactAutoWidth(style), (s, on) => s.SetCompactAutoWidth(style, on)), Control = _ => turned.Control!(turned) })
            .Named(() => Across(style) ? Loc.T("自适应长度", "Fit length to content") : title).Demo("autoWidth", style.ToString()).ChooseBy(on => SetRow(turned, on)).Words("自适应长度", "auto width")
            .Help(Loc.T("宽度随显示的内容变化。关闭后保持当前的宽度，可以自己调整。", "The width follows what is shown. Off, it stays as it is now and you can set it."));
    }

    // A size or an offset. The knob stands where the panel actually is within what this display allows; the saved value changes only
    // when the user moves it. shown: what stands for the saved value (the automatic width).
    private RowSpec Size(CompactStyle style, string id, string title, Func<DeckSettings, double> get, Action<DeckSettings, double> set, double min, double max, double step,
        Func<(double Min, double Max)>? limits = null, Func<string>? name = null, Func<double>? shown = null)
    {
        var row = Of(style, new RowSpec(id, title)
        {
            Value = Bind(get, set), OptionText = now => $"{now:0.##} DIP",
            Control = row =>
            {
                double Now()
                {
                    var (low, high) = limits?.Invoke() ?? (min, max);
                    return Math.Clamp(Math.Round((shown?.Invoke() ?? get(S)) / step) * step, low, Math.Max(low, high));
                }
                var made = ScaleControl(title, min, max, step, "DIP", Now, now => { SetRow(row, Math.Round(now / step) * step); ShowPreview(false, style); }, limits);
                KeepPreview(made.Element);
                var slider = ((Panel)made.Element).Children.OfType<Slider>().Single();
                return made with { Update = () => { made.Update(); if (name is not null) AutomationProperties.SetName(slider, name()); } };
            }
        });
        return name is null ? row : row.Named(name);
    }

    // At one end of its range the value says why it goes no further; not where there is no room to move at all.
    private static RowMessage? AtEnd(double value, (double Min, double Max) range, string least, string most)
        => range.Max <= range.Min ? null : value <= range.Min ? new(least) : value >= range.Max ? new(most) : null;

    // Limits come from the main panel's display (MainWindow.CurrentCollapsedRanges). Offsets and tops are taken in whole DIPs so zero
    // stays on the slider's steps and the knob never shows a place the panel cannot reach. The capsule can move over a taskbar on any
    // side: measured from the work area its limits go below zero over a top taskbar and differ left and right with a side taskbar.
    private static double Whole(double limit) => double.IsFinite(limit) ? Math.Max(0, Math.Floor(limit)) : 0;
    private (double OffsetMin, double OffsetMax, double TopMin, double TopMax, double WidthMin, double WidthMax) Limits(CompactStyle style) => style switch
    {
        // The thickness is passed as the height, so a thicker line leaves less room below the top.
        CompactStyle.Line => _app.PreviewDeck.CurrentCollapsedRanges(style, S.LineLength, S.LineThickness),
        _ => _app.PreviewDeck.CurrentCollapsedRanges(style, ShownWidth(style), style == CompactStyle.Capsule ? S.CapsuleHeight : S.NotchHeight)
    };

    // The width the panel shows for the style: with auto width the content's, otherwise the saved one.
    private double ShownWidth(CompactStyle style)
    {
        var shape = _app.PreviewDeck.Collapsed;
        // The surface is drawn at the scale (PanelScales); the setting is the width before it.
        return S.CompactAutoWidth(style) && shape.Style == style ? shape.Surface.Width / _app.PreviewDeck.Scale : style == CompactStyle.Capsule ? S.CapsuleWidth : S.NotchWidth;
    }

    // The panel changed the collapsed size or place from outside this window: a drag, a double click on a handle, or content that
    // changed the automatic width.
    internal void CollapsedChanged() { if (IsLoaded && _at is { Page: SettingsPage.Look, Sub: null }) SettingsChanged(); }
    // The style shortcut changed the collapsed style; its layout follows it.
    internal void CompactStyleChanged() { if (!IsLoaded) return; _laidOut = null; SettingsChanged(); }

    // Holds the panel open, or collapsed in one style, while something about its look is changed here; a press elsewhere lets it go
    // (DismissPreviewOutsideControl).
    private (bool Expanded, CompactStyle? Style) _previewShown;
    private void ShowPreview(bool expanded, CompactStyle? style = null)
    {
        if (_preview && _previewShown == (expanded, style)) return;
        _preview = true; _previewShown = (expanded, style);
        _app.PreviewDeck.Preview(true, expanded, style);
    }
}
