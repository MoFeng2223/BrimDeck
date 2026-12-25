using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    // keepPreview marks the segments alone as preview controls, so a press on the rest of the row still ends the preview.
    // onCard: the row sits on an inset card (SegmentBorder).
    private FrameworkElement MusicChoice<T>(string title, T selected, (T Value, string Label)[] options, Action<T> change, bool enabled = true, bool keepPreview = false, string? help = null, double width = 292, string? group = null, bool onCard = false) where T : notnull
    {
        var strip = new UniformGrid { Columns = options.Length, Width = width, IsEnabled = enabled };
        if (keepPreview) KeepPreview(strip);
        foreach (var option in options)
        {
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = option.Label, GroupName = group ?? title, IsChecked = EqualityComparer<T>.Default.Equals(option.Value, selected) };
            AutomationProperties.SetName(choice, title + " " + option.Label); choice.Checked += (_, _) => change(option.Value); strip.Children.Add(choice);
        }
        // Only the options are turned off: the row's info mark still shows its description on hover.
        var segments = SegmentBorder(strip, onCard); segments.IsEnabled = enabled;
        return Row(title, segments, help: help is null ? null : () => help);
    }
    // The options under the style cards belong to the chosen style. Choosing another card slides the current options
    // out and the chosen style's options in, moving the way the chosen card lies from the previous one.
    private Grid? _styleOptions;
    private void ShowStyleOptions(CompactStyle style, CompactStyle? previous)
    {
        if (_styleOptions is not { } host) return;
        var incoming = Collect(() => { StyleOptions(style); CollapsedSizeOptions(style); });
        SwapOptions(host, incoming, previous is { } from && from != style ? (style > from ? 1 : -1) : 0);
    }
    // Shows `incoming` in a host in place of what it shows: at once (direction 0, nothing shown yet, or without animations), or
    // with the old options leaving to one side as the new come in from the other (1: the new from the right; -1: from the left).
    // The options of a choice among cards (the collapsed style, the clipboard page's arrangement) are shown this way.
    private static void SwapOptions(Grid host, FrameworkElement incoming, int direction)
    {
        var outgoing = host.Children.OfType<FrameworkElement>().LastOrDefault();
        double width = host.ActualWidth;
        if (outgoing is null || direction == 0 || width <= 0 || !Soft.Enabled)
        { host.Children.Clear(); host.Children.Add(incoming); return; }
        // A panel still leaving from an earlier choice is dropped; the one arriving becomes the one leaving.
        foreach (var leaving in host.Children.OfType<FrameworkElement>().Where(child => child != outgoing).ToList()) host.Children.Remove(leaving);
        host.ClipToBounds = true; outgoing.IsHitTestVisible = false; host.Children.Add(incoming);
        var leave = outgoing.RenderTransform as TranslateTransform ?? new TranslateTransform(); outgoing.RenderTransform = leave;
        var enter = new TranslateTransform(direction * width, 0); incoming.RenderTransform = enter;
        DoubleAnimation Slide(double to) => new(to, TimeSpan.FromMilliseconds(300)) { EasingFunction = Soft.Out };
        var leaveMotion = Slide(-direction * width); leaveMotion.Completed += (_, _) => host.Children.Remove(outgoing);
        var enterMotion = Slide(0); enterMotion.Completed += (_, _) => { if (host.Children.Count == 1) host.ClipToBounds = false; };
        leave.BeginAnimation(TranslateTransform.XProperty, leaveMotion); enter.BeginAnimation(TranslateTransform.XProperty, enterMotion);
    }
    // What hovering or clicking the indicator opens (DeckSettings.LineOpens): the panel, or first the capsule or the notch in its place.
    private FrameworkElement LineOpensRow()
    {
        var title = Loc.T("展开为", "Opens");
        var options = new UniformGrid { Columns = 3, Width = 324 };
        foreach (var (opens, label) in new[] { (IndicatorOpens.Panel, Loc.T("面板", "Panel")), (IndicatorOpens.Capsule, StyleName(CompactStyle.Capsule)), (IndicatorOpens.Notch, StyleName(CompactStyle.Notch)) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "LineOpens", IsChecked = S.LineOpens == opens };
            AutomationProperties.SetName(option, title + " · " + label); option.Checked += (_, _) => Change(s => s.LineOpens = opens); options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options), help: () => Loc.T(
            "指示条先变成胶囊或刘海，点击后再打开面板。显示的内容在对应样式中设置。",
            "The indicator first turns into the capsule or the notch; click it to open the panel. Set what it shows under that style."));
    }
    private void StyleOptions(CompactStyle style)
    {
        SectionTitle(Loc.T("显示内容 · ", "Content · ") + StyleName(style));
        if (style == CompactStyle.Line)
        {
            Group(Toggle(Loc.T("显示播放进度", "Show playback progress"), S.MusicIndicatorProgress, v => Change(s => s.MusicIndicatorProgress = v)));
            SectionTitle(Loc.T("展开 · ", "Opening · ") + StyleName(style));
            Group(LineOpensRow());
            return;
        }
        // The rows are in the order the collapsed row shows the parts, left to right; only the cover keeps its place at the left.
        var rows = new StackPanel();
        _partOptions.Clear();
        foreach (var part in S.CompactOrder(style))
            rows.Children.Add(part switch { CompactPart.Clock => ClockRow(style, rows), _ => PartRow(style, part, rows) });
        UpdateDividers(rows);
        Group(rows);
    }

    private const double PartRowHeight = 44, PartHandleWidth = 40;
    // The parts whose options are open (the clock, the quota rings), kept while the page is rebuilt or the collapsed style changes.
    private readonly HashSet<CompactPart> _openParts = [];
    private readonly List<(Border Row, Border Options, Button Arrow)> _partOptions = [];
    // One draggable row of the collapsed content: the handle, the name and the switch.
    private Border PartRow(CompactStyle style, CompactPart part, StackPanel rows)
    {
        bool notch = style == CompactStyle.Notch;
        var (title, shown, help) = part switch
        {
            CompactPart.Rings => (Loc.T("配额环", "Quota rings"), S.ShowsSummary(style), null),
            CompactPart.Equalizer => (Loc.T("律动条", "Equalizer"), S.ShowsEqualizer(style), null),
            CompactPart.Music => (Loc.T("正在播放的音乐", "Music now playing"), S.ShowsMusic(style),
                Loc.T("拖动只改变歌名或歌词的位置。封面始终在最左侧。", "Dragging moves only the title or lyric. The cover stays at the left.")),
            CompactPart.Transfer => (Loc.T("文件中转", "File transfer"), style == CompactStyle.Notch ? S.NotchTransfer : S.CapsuleTransfer,
                Loc.T("显示文件中转里的文件数量，没有文件时不显示。单击直接展开到剪贴板与文件中转页。", "Shows how many files the file transfer holds, and nothing while it is empty. Clicking it opens the clipboard and file transfer page.")),
            CompactPart.Weather => (Loc.T("天气", "Weather"), S.ShowsWeather(style), null),
            CompactPart.Devices => (Loc.T("设备电量", "Device batteries"), S.ShowsDevices(style), null),
            CompactPart.Notices => (Loc.T("通知", "Notices"), style == CompactStyle.Notch ? S.NotchNotices : S.CapsuleNotices,
                Loc.T("开启后接收并提示通知，与“展开外观”中的“显示通知”任一开启即可；两者都关闭时不接收通知。显示的内容在“通知 › 通用 › 收起外观”中设置。",
                    "On, notices are received and shown; either this or \"Show notices\" under Expanded view turns them on, and with both off none are received. What this shows is set under Notices › General › Collapsed view.")),
            CompactPart.Agenda => (Loc.T("计划", "Planner"), style == CompactStyle.Notch ? S.NotchAgenda : S.CapsuleAgenda, null),
            _ => (Loc.T("系统监控", "System monitor"), S.ShowsMonitor(style), null)
        };
        void Show(bool on) => Change(s =>
        {
            switch (part)
            {
                case CompactPart.Rings: if (notch) s.NotchSummary = on; else s.CapsuleSummary = on; break;
                case CompactPart.Music: if (notch) s.NotchMusic = on; else s.CapsuleMusic = on; break;
                case CompactPart.Equalizer: if (notch) s.NotchEqualizer = on; else s.CapsuleEqualizer = on; break;
                case CompactPart.Transfer: if (notch) s.NotchTransfer = on; else s.CapsuleTransfer = on; break;
                case CompactPart.Weather: if (notch) s.NotchWeather = on; else s.CapsuleWeather = on; break;
                case CompactPart.Devices: if (notch) s.NotchDevices = on; else s.CapsuleDevices = on; break;
                case CompactPart.Notices: if (notch) s.NotchNotices = on; else s.CapsuleNotices = on; break;
                case CompactPart.Agenda: if (notch) s.NotchAgenda = on; else s.CapsuleAgenda = on; break;
                default: if (notch) s.NotchMonitor = on; else s.CapsuleMonitor = on; break;
            }
        });
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        var label = SettingLabel(title, help is null ? null : () => help); Grid.SetColumn(label, 1); row.Children.Add(label);
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = shown, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title); toggle.Checked += (_, _) => Show(true); toggle.Unchecked += (_, _) => Show(false);
        Grid.SetColumn(toggle, 2); row.Children.Add(toggle);
        AttachPartDrag(handle, title, style, rows);
        return new Border { Child = row, Height = PartRowHeight, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = part, RenderTransform = new TranslateTransform() };
    }
    // Dropped in a new place, the collapsed row takes the new order at once. The open options close when a drag begins, so every
    // row is one line high while they move.
    private void AttachPartDrag(Border handle, string name, CompactStyle style, StackPanel rows) => AttachDrag(handle, name, () => rows, PartRowHeight, list =>
    {
        var order = list.Children.OfType<Border>().Where(b => b.Tag is CompactPart).Select(b => (CompactPart)b.Tag).ToArray();
        Change(s => s.SetCompactOrder(style, order));
    }, ClosePartOptions);
    private void ClosePartOptions()
    {
        _openParts.Clear();
        foreach (var (row, options, arrow) in _partOptions) { options.Visibility = Visibility.Collapsed; PointArrow(arrow, false); row.Height = PartRowHeight; }
    }
    // A part with options under it: the handle, the title with its arrow, and the switch, which only turns the part on or off.
    // The title and its arrow open and close the options; the options are dimmed while the part is off. Without padding they lie
    // under the title, a little indented, as the page rows' sizes do; with it, on a card across the row.
    private Border OptionsPartRow(CompactStyle style, CompactPart part, StackPanel rows, string title, string arrowName, bool shown, Action<bool> turn, Func<FrameworkElement> content, Thickness? padding = null)
    {
        var options = padding is { } card ? new Border { Background = UI.Brush(Inset), CornerRadius = new CornerRadius(10), Padding = card, Margin = new Thickness(0, 0, 0, 12) }
            : new Border { Margin = new Thickness(20, 0, 0, 8) };
        void Enable(bool on) { options.IsEnabled = on; options.Opacity = on ? 1 : .45; }
        Enable(shown);
        Button arrow = null!;
        Border item = null!;
        void Show(bool open)
        {
            if (open && options.Child is null)
                using (OwnFonts()) options.Child = content();
            if (open) _openParts.Add(part); else _openParts.Remove(part);
            options.Visibility = open ? Visibility.Visible : Visibility.Collapsed; PointArrow(arrow, open);
            item.Height = open ? double.NaN : PartRowHeight;
        }
        arrow = ChevronButton(arrowName, () => Show(!_openParts.Contains(part)));
        arrow.Margin = new Thickness(2, 0, 0, 0);
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(SettingLabel(title)); heading.Children.Add(arrow);
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = shown, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title);
        toggle.Checked += (_, _) => { turn(true); Enable(true); }; toggle.Unchecked += (_, _) => { turn(false); Enable(false); };
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(PartRowHeight) }); row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        Grid.SetColumn(heading, 1); row.Children.Add(heading);
        Grid.SetColumn(toggle, 2); row.Children.Add(toggle);
        Grid.SetRow(options, 1); if (padding is null) Grid.SetColumn(options, 1); Grid.SetColumnSpan(options, padding is null ? 2 : 3); row.Children.Add(options);
        // The handle, the switch and the arrow take their own clicks; a click anywhere else on the title line opens or closes the
        // options, as the size rows do.
        row.MouseLeftButtonDown += (_, e) => { if (e.GetPosition(row).Y >= PartRowHeight) return; Show(!_openParts.Contains(part)); e.Handled = true; };
        AttachPartDrag(handle, title, style, rows);
        item = new Border { Child = row, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = part, RenderTransform = new TranslateTransform() };
        _partOptions.Add((item, options, arrow));
        Show(_openParts.Contains(part));
        return item;
    }
    // The quota rings' look, on the quota page beside the applications: one ring or nested rings, whether the arcs show what is used
    // or what is left, and whether each application's letter (its display name's) is written inside its ring. They are shared by the
    // notch, the capsule and the side column; each application's quotas are set with the application (RingDetails), and the rings are
    // switched on or off with the collapsed content (PartRow). A new style builds the application rows again, so their ring lines follow it.
    private void QuotaRingSection()
    {
        SectionTitle(Loc.T("配额显示", "Quota display"));
        // Without rings the letter inside them is not offered, and the words and each
        // application's quota lines are named for the row instead of the rings. Leaving the rings with no words chosen writes
        // the name and the figure, so the row is not left empty.
        var letters = Toggle(Loc.T("环内显示首字母", "Letter in the rings"), S.QuotaRingLetters, v => Change(s => s.QuotaRingLetters = v),
            help: Loc.T("在配额环中间显示应用名称的首字母，名称以下方“显示名称”一栏为准。", "Shows the first letter of the app's name inside its quota ring, taken from the Display name column below."));
        var detail = new Border { Child = QuotaDetailRow() };
        void SetStyle(QuotaRingStyle style)
        {
            Change(s =>
            {
                s.QuotaRingStyle = style;
                if (style == QuotaRingStyle.None && !s.QuotaRingNames && !s.QuotaRingLabels && !s.QuotaRingFigures && !s.QuotaRingResets) s.QuotaRingNames = s.QuotaRingFigures = true;
            });
            letters.Visibility = S.ShowsQuotaRings ? Visibility.Visible : Visibility.Collapsed;
            using (OwnFonts())
            {
                detail.Child = QuotaDetailRow();
                foreach (var entry in S.Apps) RefreshAppRow(entry.InstanceId);
            }
        }
        GroupShown(MusicChoice(Loc.T("环的样式", "Ring style"), S.QuotaRingStyle, [(QuotaRingStyle.Single, Loc.T("单环", "Single")), (QuotaRingStyle.Nested, Loc.T("多环", "Nested")), (QuotaRingStyle.None, Loc.T("不显示环", "None"))],
                SetStyle,
                help: Loc.T("单环：每个应用一个环，默认显示已用比例最高的一项额度。\n多环：每个应用最多三个环，分别显示不同的额度。\n不显示环：只写出下方所选的文字。\n各环显示哪项额度，在下方展开该应用后设置。",
                    "Single: one ring per app, showing its most used quota by default.\nNested: up to three rings per app, each showing a different quota.\nNone: only the words chosen below are written.\nWhich quota each ring shows is set by expanding the app below."), width: 300),
            MusicChoice(Loc.T("显示已用或剩余", "Used or left"), S.QuotaRingRemaining, [(false, Loc.T("已用额度", "Used")), (true, Loc.T("剩余额度", "Left"))],
                v => Change(s => s.QuotaRingRemaining = v), help: Loc.T("已用额度：显示已用的比例，用得越多，配额环和进度条越长。\n剩余额度：显示剩余的比例，用得越多，配额环和进度条越短。\n配额环、展开面板的进度条和百分比、积分等计数的已用或剩余数量、配额提醒都按这里显示；余额、扣费等金额不受影响。",
                    "Used: shows the share used; the more is used, the longer the rings and bars.\nLeft: shows the share left; the more is used, the shorter the rings and bars.\nThe quota rings, the panel's bars and percentages, the credit counts, and the quota notices all follow it; amounts such as balances and spending stay as they are."), width: 200),
            letters, detail);
        letters.Visibility = S.ShowsQuotaRings ? Visibility.Visible : Visibility.Collapsed;
    }
    // What is written beside each collapsed ring, as chips that are on or off; none leaves the rings alone. Which quotas are
    // written is each application's own choice (RingDetails). Turning the first chip on or the last off shows or hides that
    // choice in the application rows, so they are built again. Without rings the words are all the row shows: the last chip
    // on stays on.
    private Grid QuotaDetailRow()
    {
        var chips = new StackPanel { Orientation = Orientation.Horizontal };
        string title = S.ShowsQuotaRings ? Loc.T("环旁文字", "Beside the rings") : Loc.T("显示文字", "Words shown");
        void Add(string name, bool value, Action<DeckSettings, bool> save)
        {
            var chip = new ToggleButton { Style = (Style)FindResource("SettingsPickChip"), Content = new BrowserLabel { Text = name, VerticalAlignment = VerticalAlignment.Center },
                IsChecked = value, Margin = new Thickness(chips.Children.Count == 0 ? 0 : 8, 0, 0, 0) };
            AutomationProperties.SetName(chip, title + Loc.T("：", ": ") + name);
            void Set(bool on)
            {
                if (!on && !S.ShowsQuotaRings && chips.Children.OfType<ToggleButton>().All(other => other.IsChecked != true)) { chip.IsChecked = true; return; }
                bool before = S.ShowsQuotaDetails;
                Change(s => save(s, on));
                if (before != S.ShowsQuotaDetails) foreach (var entry in S.Apps) RefreshAppRow(entry.InstanceId);
            }
            chip.Checked += (_, _) => Set(true); chip.Unchecked += (_, _) => Set(false);
            chips.Children.Add(chip);
        }
        Add(Loc.T("名称", "Name"), S.QuotaRingNames, (s, on) => s.QuotaRingNames = on);
        Add(Loc.T("额度说明", "Quota label"), S.QuotaRingLabels, (s, on) => s.QuotaRingLabels = on);
        Add(Loc.T("数值", "Figure"), S.QuotaRingFigures, (s, on) => s.QuotaRingFigures = on);
        Add(Loc.T("重置时间", "Reset time"), S.QuotaRingResets, (s, on) => s.QuotaRingResets = on);
        return Row(title, chips);
    }
    // The clock's swatches but the gradient: the theme's color (theme), the presets, a custom color and the cover's. Used for the
    // equalizer and for the music page's current lyric; save gets the chosen color and the custom one.
    private StackPanel ColorSwatches(string group, string label, ClockColor selected, string custom, Brush theme, Action<ClockColor, string> save)
    {
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        ClockColor[] order = [ClockColor.White, ClockColor.Amber, ClockColor.Cyan, ClockColor.Pink, ClockColor.Lime, ClockColor.Custom, ClockColor.Cover];
        foreach (var color in order)
        {
            string name = ColorName(color);
            var swatch = new RadioButton { Style = (Style)FindResource("SettingsClockSwatch"), GroupName = group, IsChecked = selected == color,
                Background = SwatchFill(color), ToolTip = name, Margin = new Thickness(swatches.Children.Count == 0 ? 0 : 6, 0, 0, 0) };
            AutomationProperties.SetName(swatch, label + name);
            swatch.Checked += (_, _) => save(color, custom);
            if (color == ClockColor.Cover) swatch.Content = MusicVisuals.Icon("music", 13, UI.Brush(SwatchInk(SampleCover)));
            if (color == ClockColor.Custom)
            {
                // Choosing this swatch also opens the picker; each later click opens it again.
                swatch.Content = Pencil(ClockFace.Parse(custom));
                AttachClockPicker(swatch, () => custom, ClockColors.DefaultCustom, value =>
                {
                    custom = value; save(ClockColor.Custom, value);
                    swatch.Background = SwatchFill(ClockColor.Custom); swatch.Content = Pencil(ClockFace.Parse(value));
                });
            }
            swatches.Children.Add(swatch);
        }
        return swatches;
        Brush SwatchFill(ClockColor color) => color switch
        {
            ClockColor.Custom => ClockFace.Fill([ClockFace.Parse(custom)]),
            ClockColor.Cover => ClockFace.Fill([SampleCover]),
            ClockColor.White => theme,
            _ => ClockFace.Fill([PanelTheme.Readable(ClockFace.Preset(color))])
        };
    }
    // A line of small text between a player's title and its settings; last: the player has no settings, so the line ends the
    // section with a group's spacing.
    private void PlayerNote(string text, bool last = false)
    {
        var note = TextLine(text, 11, TextTertiary);
        note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 0, 0, last ? 28 : 8); Target.Children.Add(note);
    }
    private void MusicSizeControls()
    {
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.T("宽度", "Width"), S.MusicWidth, 440, 1200, value => Resize(s => s.MusicWidth = value, DeckPage.Music), out var showWidth); width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.T("高度", "Height"), S.MusicHeight, 140, 400, value => Resize(s => s.MusicHeight = value, DeckPage.Music), out var showHeight); height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
        var sizes = KeepPreview(new UniformGrid { Columns = 3, Width = 292 });
        foreach (var size in Enum.GetValues<PanelSize>())
        {
            var (w, h) = MusicSizes.For(size);
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = PanelSizes.Name(size), GroupName = "MusicSize", IsChecked = (S.MusicWidth, S.MusicHeight) == (w, h) };
            AutomationProperties.SetName(choice, Loc.T("音乐快捷尺寸 ", "Music quick size ") + PanelSizes.Name(size)); choice.Checked += (_, _) => { Resize(s => { s.MusicWidth = w; s.MusicHeight = h; }, DeckPage.Music); showWidth(S.MusicWidth); showHeight(S.MusicHeight); }; sizes.Children.Add(choice);
        }
        QuickSizeRow(sizes);
    }
}
