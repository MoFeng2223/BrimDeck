using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// "功能开关": what BrimDeck shows, a line for each feature with its switch for the collapsed island and the one for the expanded
// panel, and the order of the parts and of the pages.
public sealed partial class SettingsWindow
{
    private static string CollapsedWord => Loc.T("收起时", "Collapsed");
    private static string ExpandedWord => Loc.T("展开时", "Expanded");

    private PageSpec FeaturesPage()
    {
        var switches = Features.All.SelectMany(feature => new[] { PartSwitch(feature), PageSwitch(feature) }).OfType<RowSpec>().ToList();
        return new()
        {
            Id = SettingsPage.Features, Title = Loc.T("功能开关", "Features"),
            Words = ["开启", "关闭", "隐藏", "显示", "收起外观", "展开外观", "收起时", "展开时", "标签页", "turn on", "turn off", "hide", "show"],
            Sections =
            [
                new()
                {
                    Id = "list", Title = Loc.T("功能", "Features"), Words = ["关闭功能", "开启功能"], Rows = switches, Table = FeatureTable,
                    Help = () => Loc.T("收起时：刘海或胶囊上是否显示。两者共用这一个开关，关闭后都不显示。\n展开时：展开后的面板中是否有这个页面。\n两个都关闭，这个功能就停止工作。",
                        "Collapsed: whether it shows on the notch or the capsule. The two share this switch.\nExpanded: whether the open panel has a page for it.\nWith both off, the feature stops working.")
                },
                new()
                {
                    Id = "order", Title = Loc.T("排列顺序", "Order"), Words = ["排序", "顺序", "两个孔", "sort"], Top = OrderPreview,
                    Help = () => Loc.T("按住一项左右拖动，也可以选中后按左右方向键。只列出已开启的功能。刘海和胶囊使用相同的顺序。音乐封面始终在最左侧，这里只移动歌名或歌词。",
                        "Drag an item left or right, or select it and press the left and right arrow keys. Only what is switched on is listed. The notch and the capsule share one order. The cover always stays at the left; Music moves only the title or the lyric."),
                    Rows =
                    [
                        OrderRow("in.order", CollapsedWord, s => s.NotchOrder, (s, order) => { s.NotchOrder = [.. order]; s.CapsuleOrder = [.. order]; }, Features.ShowsCollapsed, PartName).Words("显示内容 · 刘海", "显示内容 · 胶囊", "显示顺序"),
                        OrderRow("pageOrder", ExpandedWord, s => s.PageOrder, (s, order) => s.PageOrder = [.. order], DeckPages.Shown, page => FeatureName(Features.All.First(feature => feature.Page == page).Part)).Words("显示的页面", "标签页", "pages")
                    ]
                }
            ]
        };
    }

    // ---- The switches ----
    private RowSpec PartSwitch(Features.Feature feature)
    {
        string name = FeatureName(feature.Part);
        var row = SwitchRow(InBar(feature.Part), Loc.T(name + "：收起时显示", name + " while collapsed"), feature.InPart, feature.SetPart)
            .Words("刘海", "胶囊", "收起外观", PartName(feature.Part), "关闭" + name, "开启" + name, "隐藏" + name, "notch", "capsule");
        if (feature.Part == CompactPart.Transfer)
            row.Need(s => s.ClipboardPage, InPanel(DeckPage.Clipboard), Loc.T("需要先开启中转站的“展开时”", "Turn on Shelf for Expanded first"))
                .Need(s => s.ShelfShown != ShelfShown.Clipboard, "shelfShown", Loc.T("当前只显示剪贴板", "Only the clipboard is shown now"));
        if (feature.Part == CompactPart.Agenda) row.Need(s => s.AgendaPage, InPanel(DeckPage.Agenda), Loc.T("需要先开启计划的“展开时”", "Turn on Planner for Expanded first"));
        return row;
    }
    private RowSpec? PageSwitch(Features.Feature feature)
    {
        if (feature is not { Page: { } page, InPanel: { } get, SetPanel: { } set }) return null;
        string name = FeatureName(feature.Part);
        return SwitchRow(InPanel(page), Loc.T(name + "：展开时显示", name + " page in the panel"), get, set)
            .Words("展开外观", "页面", "标签页", "显示" + name, "关闭" + name, "开启" + name, "隐藏" + name, page == DeckPage.Clipboard ? "剪贴板与文件中转" : "", "page", "tab");
    }
    // A part of the collapsed island by what it shows there.
    private static string PartName(CompactPart part) => part switch
    {
        CompactPart.Rings => Loc.T("配额环", "Quota rings"), CompactPart.Music => Loc.T("正在播放的音乐", "Music now playing"), CompactPart.Transfer => Loc.T("文件中转", "File transfer"), _ => FeatureName(part)
    };
    // What the collapsed switch shows, where the name does not say it, and what stops with both switches off.
    private static string? FeatureHelp(CompactPart part) => part switch
    {
        CompactPart.Rings => Loc.T("收起时用圆环表示各应用的额度，也就是“配额环”。\n两个开关都关闭后，停止读取额度和用量，也不再提醒。",
            "Collapsed, a ring shows each application's quota.\nWith both switches off, quotas and usage are not read and no longer remind you."),
        CompactPart.Music => Loc.T("收起时显示封面，以及在“音乐”页中选择的歌名或歌词。\n两个开关和“律动条”都关闭后，不再检测播放器，也不显示歌词。",
            "Collapsed, it shows the cover and the title or lyric chosen on the Music page.\nWith both switches and the equalizer off, players are not detected and no lyrics show."),
        CompactPart.Monitor => Loc.T("两个开关都关闭后，停止读取系统数据。", "With both switches off, system readings stop."),
        CompactPart.Transfer => Loc.T("收起时显示文件中转里的文件数量，没有文件时不显示。\n两个开关都关闭后，停止记录剪贴板，也不能把文件拖到岛上。",
            "Collapsed, it shows how many files are held, and nothing while there are none.\nWith both switches off, the clipboard is not recorded and files cannot be dropped on the island."),
        CompactPart.Devices => Loc.T("两个开关都关闭后，不再向任何设备读取电量。", "With both switches off, no device is asked for its battery."),
        CompactPart.Weather => Loc.T("两个开关都关闭后，停止定位和读取天气，也不再发送预警。", "With both switches off, the location and the weather are not read and no warnings are sent."),
        CompactPart.Notices => Loc.T("收起时显示未读数量和应用图标。关闭“收起时”后，收到通知仍会提示。\n两个开关都关闭后，应用消息、邮件、Agent、日程、天气和设备提醒都不再出现。",
            "Collapsed, it shows the unread count and the apps' icons; with that off, new notices still pop up.\nWith both switches off, messages, mail, agents, events, weather and device reminders no longer appear."),
        CompactPart.Agenda => Loc.T("两个开关都关闭后，不再发出日程提醒，已有的日程、待办和便签不会删除。", "With both switches off, events no longer remind you. Your events, to-dos and notes are kept."),
        _ => null
    };

    // The notices' collapsed switch is on but counts for nothing: the indicator opens the panel (DeckSettings.NoticesOn).
    private static bool NoticesIdle(DeckSettings s) => s.NotchNotices && !s.NoticesOn;
    private static string NoticesIdleReason => Loc.T("指示条直接展开为面板时，“收起时”不起作用。需要开启“展开时”才能收到通知。", "Collapsed has no effect while the indicator opens the panel. Turn on Expanded to get notices.");

    private const double SwitchColumn = 110, SwitchTail = 126;
    private FrameworkElement FeatureTable()
    {
        Grid Line()
        {
            var line = new Grid();
            foreach (var width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(SwitchColumn), new GridLength(SwitchColumn), new GridLength(SwitchTail) }) line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            return line;
        }
        var table = new StackPanel();
        var head = Line(); head.Height = 34; head.Margin = new Thickness(RowSide, 0, RowSide, 0);
        foreach (var (words, column) in new[] { (CollapsedWord, 1), (ExpandedWord, 2) })
        { var title = TextLine(words, 12, TextSecondary); title.HorizontalAlignment = HorizontalAlignment.Center; title.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(title, column); head.Children.Add(title); }
        table.Children.Add(new Border { Child = head, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, 1) });
        foreach (var feature in Features.All)
        {
            var line = Line(); line.MinHeight = 43; line.Margin = new Thickness(RowSide, 0, RowSide, 0);
            var page = _pages[feature.Settings]; string name = FeatureName(feature.Part); bool below = feature.Part == CompactPart.Equalizer, last = feature == Features.All[^1];
            // ---- The name, and why the collapsed switch cannot be used
            var label = TextLine(name, 14); label.VerticalAlignment = VerticalAlignment.Center;
            var title = new StackPanel { Orientation = Orientation.Horizontal };
            FrameworkElement icon = below ? new FrameworkElement { Width = 16 } : Stroke(page.Icon, 16, 16, TextSecondary); icon.Margin = new Thickness(0, 0, 10, 0); title.Children.Add(icon);
            title.Children.Add(FeatureHelp(feature.Part) is { } help ? new HelpHeading(label, HelpIcon(name, () => help, 15)) { InkCentred = true, VerticalAlignment = VerticalAlignment.Center } : label);
            var reason = TextLine("", 12, TextSecondary); reason.TextWrapping = TextWrapping.Wrap; reason.Margin = new Thickness(26, 1, 8, 5);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; names.Children.Add(title); names.Children.Add(reason); line.Children.Add(names);
            // ---- The switches
            var rows = new List<RowSpec>(); var updates = new List<Action>();
            void Switch(string id, int column)
            {
                var row = _rows[id]; rows.Add(row);
                // One that cannot be used shows as off, whatever is chosen for when it can.
                var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0) }; AutomationProperties.SetName(toggle, row.Title); AutomationProperties.SetAutomationId(toggle, id);
                bool filling = false; toggle.Checked += (_, _) => { if (!filling) SetRow(row, true); }; toggle.Unchecked += (_, _) => { if (!filling) SetRow(row, false); };
                toggle.HorizontalAlignment = HorizontalAlignment.Center; toggle.VerticalAlignment = VerticalAlignment.Center; ToolTipService.SetShowOnDisabled(toggle, true); Grid.SetColumn(toggle, column); line.Children.Add(toggle);
                updates.Add(() =>
                {
                    var blocked = Blocked(row); filling = true; toggle.IsChecked = blocked is null && ValueOf(row) is true; filling = false; toggle.IsEnabled = blocked is null; toggle.Opacity = blocked is null ? 1 : .42; toggle.ToolTip = blocked is null ? null : ReasonOf(blocked);
                });
            }
            Switch(InBar(feature.Part), 1);
            if (feature.Page is { } inPanel) Switch(InPanel(inPanel), 2);
            // ---- Restoring both at once, and the way to the feature's own page
            var changed = () => rows.Where(IsChanged).ToList();
            string Said() => string.Join(Loc.T("，", ", "), changed().Select(row => (row == rows[0] ? CollapsedWord : ExpandedWord) + Loc.T("：", ": ") + DefaultWords(row)));
            var restore = GlyphButton("M 2,1.8 V 5.8 H 6 M 2.4,5.6 A 5.6,5.6 0 1 1 2,8.6", 15, 15, "", () => Restore(changed(), Loc.T($"已恢复“{name}”", $"{name} restored")));
            restore.Style = (Style)FindResource("SettingsRestoreButton"); restore.Width = 26; restore.Height = 26; restore.VerticalAlignment = VerticalAlignment.Center; restore.Margin = new Thickness(0, 0, 8, 0);
            restore.ToolTipOpening += (_, _) => restore.ToolTip = Loc.T("恢复默认：", "Restore default: ") + Said(); AutomationProperties.SetName(restore, Loc.T("恢复默认：", "Restore default: ") + name);
            var more = TextLink(Loc.T("详细设置", "Details"), () => Go(new(page.Id, below ? "eq" : null)), 13); more.Foreground = UI.Brush(TextSecondary); AutomationProperties.SetName(more, Loc.T(name + "的详细设置", name + " details"));
            var tail = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; tail.Children.Add(restore); tail.Children.Add(more); Grid.SetColumn(tail, 3); line.Children.Add(tail);
            var frame = new Border { Child = line, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1), CornerRadius = last ? new CornerRadius(0, 0, 7, 7) : default, Background = Brushes.Transparent };
            AutomationProperties.SetAutomationId(frame, "row-" + InBar(feature.Part));
            foreach (var row in rows) _drawn[row.Id] = new(row, frame, null, null, null);
            string shown = "";
            _live.Add(() =>
            {
                foreach (var update in updates) update();
                bool any = changed().Count > 0; restore.Visibility = any ? Visibility.Visible : Visibility.Hidden; if (any) restore.ToolTip = Loc.T("恢复默认：", "Restore default: ") + Said();
                var blocked = Blocked(rows[0]); bool idle = feature.Part == CompactPart.Notices && NoticesIdle(S);
                string why = idle ? NoticesIdleReason
                    : blocked is null ? "" : CollapsedWord + Loc.T("：", ": ") + (blocked.Row == InPanel(feature.Page ?? default) ? Loc.T("需要先开启“展开时”", "turn on Expanded first") : ReasonOf(blocked));
                reason.Visibility = why.Length > 0 ? Visibility.Visible : Visibility.Collapsed; title.Margin = new Thickness(0, why.Length > 0 ? 6 : 0, 0, 0);
                if (why == shown) return;
                shown = why; reason.Text = why;
                if (blocked?.Row is { } id && id != InPanel(feature.Page ?? default) && _rows.TryGetValue(id, out var target))
                { reason.Inlines.Add(new System.Windows.Documents.Run("  ")); reason.Inlines.Add(InlineLink(Loc.T("前往", "Go there"), () => Go(new(target.Page, Row: id)))); }
            });
            table.Children.Add(frame);
        }
        return table;
    }

    // ---- The order ----
    private FrameworkElement OrderPreview()
    {
        var island = new Border { Margin = new Thickness(12, 0, 12, 0) };
        var note = TextLine("", 12, TextSecondary); note.HorizontalAlignment = HorizontalAlignment.Center; note.VerticalAlignment = VerticalAlignment.Bottom; note.Margin = new Thickness(12, 0, 12, 10);
        var host = new Grid(); host.Children.Add(island); host.Children.Add(note);
        DeckSettings? drawn = null; int look = -1;
        _live.Add(() =>
        {
            if (ReferenceEquals(drawn, S) && look == PanelTheme.Main.Generation) return;
            drawn = S; look = PanelTheme.Main.Generation;
            string empty = Loc.T("没有显示任何内容", "Nothing is shown");
            island.Child = CollapsedRowPreview.Create(S, VisualTreeHelper.GetDpi(this).DpiScaleX, empty);
            AutomationProperties.SetName(island, Loc.T("收起时的预览：", "Collapsed preview: ") + (CollapsedRowPreview.Parts(S) is { Count: > 0 } parts ? string.Join(Loc.T("、", ", "), parts.Select(PartName)) : empty));
            note.Text = S.Style == CompactStyle.Line ? Loc.T("指示条不显示这些内容，这里以刘海为例", "The indicator shows none of these; a notch stands in for it here")
                : S.Style == CompactStyle.Notch && S.NotchEdge is ScreenEdge.Left or ScreenEdge.Right ? Loc.T("贴靠左侧或右侧时，从上到下排列", "At the left or right edge, they stand from top to bottom") : "";
        });
        return PreviewFrame(host, 72);
    }

    // The items switched on, in their order, each dragged to another place or moved by the arrow keys. Those switched off keep their
    // places among the others for when they are on again.
    private RowSpec OrderRow<T>(string id, string title, Func<DeckSettings, List<T>> get, Action<DeckSettings, List<T>> set, Func<DeckSettings, T, bool> shown, Func<T, string> name) where T : struct
    {
        var row = new RowSpec(id, title) { Value = Bind(get, set) }.Words("排序", "顺序", "order").FoundAs(Loc.T(title + "的排列顺序", "Order while " + title.ToLowerInvariant())).DefaultText(Loc.T("初始顺序", "Initial order")).Now(() => Loc.T("自定义顺序", "Own order"));
        return row.Body(follows: true, build: () =>
        {
            var list = new WrapPanel { Margin = new Thickness(0, 4, -8, -2) }; var chips = new Dictionary<T, SortItem>();
            var none = TextLine(Loc.T("没有开启任何功能", "Nothing is switched on"), 12, TextSecondary); none.Margin = new Thickness(0, 4, 0, 6);
            var sorting = new SettingsSorting(list, wraps: true, changed =>
            {
                if (changed) SetRow(row, SettingsSorting.Reorder(get(S), item => item, list)); else RefreshRows();
            }) { Lifted = (item, up) => { var chip = (SortItem)item; chip.SetResourceReference(Border.BorderBrushProperty, up || chip.IsMouseOver ? "SettingsInputBorder" : "SettingsBorder"); } };
            SortItem Chip(T item)
            {
                var words = new BrowserLabel { Text = name(item), FontSize = 13, TextWrapping = TextWrapping.NoWrap }; words.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextPrimary"); words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(7, 0, 0, 0);
                var inside = new StackPanel { Orientation = Orientation.Horizontal }; inside.Children.Add(Grip(TextTertiary)); inside.Children.Add(words);
                var chip = new SortItem
                {
                    Child = inside, Tag = item, Height = 32, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Background = UI.Brush(_palette.Input),
                    Padding = new Thickness(9, 0, 12, 0), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.SizeAll, Focusable = true, FocusVisualStyle = (Style)FindResource("SettingsFocus")
                };
                chip.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
                chip.MouseEnter += (_, _) => chip.SetResourceReference(Border.BorderBrushProperty, "SettingsInputBorder"); chip.MouseLeave += (_, _) => { if (!sorting.Dragging) chip.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder"); };
                AutomationProperties.SetAutomationId(chip, id + "." + item);
                sorting.Attach(chip, chip, chip, alt: false);
                return chip;
            }
            _live.Add(() =>
            {
                if (sorting.Dragging) return;
                var on = get(S).Where(item => shown(S, item)).ToList();
                foreach (var item in on) if (!chips.ContainsKey(item)) chips[item] = Chip(item);
                if (!list.Children.OfType<SortItem>().Select(chip => (T)chip.Tag).SequenceEqual(on)) sorting.Arrange([.. on.Select(item => chips[item])]);
                for (int i = 0; i < on.Count; i++) AutomationProperties.SetName(chips[on[i]], Loc.T($"{name(on[i])}，第 {i + 1} 项，共 {on.Count} 项，按左右方向键移动", $"{name(on[i])}, {i + 1} of {on.Count}, press the left and right arrow keys to move"));
                none.Visibility = on.Count == 0 ? Visibility.Visible : Visibility.Collapsed; list.Visibility = on.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            });
            var both = new Grid(); both.Children.Add(list); both.Children.Add(none);
            return both;
        });
    }
}
