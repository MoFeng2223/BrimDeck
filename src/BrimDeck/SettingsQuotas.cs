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

// The applications of the AI usage: each one's quota source, statistics source, name and colors.
public sealed partial class SettingsWindow
{
    // Each row independently chooses its quota source, statistics source and dashboard name.
    private void Pages()
    {
        SectionTitle(Loc.T("提示", "Notifications"));
        // A rise sends a notice (QuotaNotices).
        Group(Toggle(Loc.T("预警和告警提示", "Warning and critical notices"), S.QuotaAlerts, v => Change(s => s.QuotaAlerts = v, DeckRefresh.None), help:
                Loc.T($"某个应用的已用比例升到预警（{AppPresets.WarningPercent:0}%）或告警（{AppPresets.CriticalPercent:0}%）时，以通知形式在岛上显示名称、比例和重置时间，并记入通知页。比例按“配额显示”中的设置显示已用或剩余。通知未开启时不提示。",
                    $"When an app's used share rises to the warning ({AppPresets.WarningPercent:0}%) or critical ({AppPresets.CriticalPercent:0}%) level, a notice shows its name, share and reset time on the island and is kept on the notices page. The share is used or left as set under Quota display. Nothing shows while notices are off.")));
        SectionTitle(Loc.T("数据来源", "Data sources"));
        Group(Toggle(Loc.T("同步 WSL 中的用量统计", "Include usage from WSL"), S.IncludeWsl, v => Change(s => s.IncludeWsl = v), help:
            Loc.T("开启后，会读取已安装的 WSL 子系统中 Claude Code 和 Codex CLI 的会话记录，并计入 Token 用量与费用统计。读取时会唤醒尚未运行的 WSL 子系统，默认关闭。",
                "When on, the Claude Code and Codex CLI session records inside installed WSL distributions are read and counted in token usage and cost. Reading wakes a distribution that is not running, so this is off by default.")));
        QuotaRingSection();
        SectionTitle(Loc.T("应用", "Apps"));
        _appRows = new StackPanel();
        foreach (var entry in S.Apps) _appRows.Children.Add(AppRow(entry));
        UpdateDividers(); UpdateShowLimit();
        var list = new StackPanel();
        var headings = AppColumns(); headings.Height = 34;
        AddHeadings(headings, new[]
        {
            (Loc.T("配额来源", "Quota source"), 1, Loc.T("决定本列额度、余额、进度条和重置时间的数据来源。", "Where this column's quota, balance, progress bar and reset time come from.")),
            (Loc.T("统计应用", "Usage app"), 2, Loc.T("决定本列 Token 用量、费用统计及模型明细来自哪个应用。", "The app whose token usage, cost and model details this column shows.")),
            (Loc.T("显示名称", "Display name"), 3, Loc.T("显示在看板上的名称。默认使用配额来源名称。", "The name shown on the panel. By default, the quota source's name.")),
            (Loc.T("主题", "Theme"), 4, Loc.T("本列进度条和配额环的颜色。配额环始终使用这个颜色。", "The color of this column's progress bars and quota ring. The quota ring always uses this color.")),
            (Loc.T("预警", "Warning"), 5, Loc.T("已用达到 70%（即剩余 30%）时，进度条和数字改用这个颜色。", "At 70% used (30% left), progress bars and numbers change to this color.")),
            (Loc.T("告警", "Critical"), 6, Loc.T("已用达到 90%（即剩余 10%）时，进度条和数字改用这个颜色。", "At 90% used (10% left), progress bars and numbers change to this color.")),
            (Loc.T("显示", "Show"), 7, Loc.T($"最多同时显示 {AppPresets.MaximumShownApps} 个应用。关闭的应用保留其设置。", $"Up to {AppPresets.MaximumShownApps} apps are shown at once. Apps switched off keep their settings."))
        });
        list.Children.Add(headings);
        list.Children.Add(new Border { Child = _appRows, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 1, 0, 1) });
        var add = ActionButton("", () =>
        {
            // Past the display limit a new app is added switched off.
            Change(s => s.Apps.Add(new AppEntry { QuotaSource = ProviderId.Codex, UsageSource = ProviderId.Codex, Enabled = !s.ShownAppsFull }));
            ShowPage(3);
        });
        var addContent = new StackPanel { Orientation = Orientation.Horizontal };
        addContent.Children.Add(Stroke("M 5,0 L 5,10 M 0,5 L 10,5", 10, 10, TextSecondary));
        var addLabel = TextLine(Loc.T("添加应用", "Add app"), 12.5, TextSecondary); addLabel.Margin = new Thickness(8, 0, 0, 0); addLabel.VerticalAlignment = VerticalAlignment.Center; addContent.Children.Add(addLabel);
        add.Content = addContent; add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new Thickness(10, 6, 0, 6); add.Padding = new Thickness(10, 6, 12, 6);
        add.ToolTip = Loc.T($"同一配额来源或统计应用可以重复选择。在 BrimDeck 中登录的账号可以逐行设置。已显示 {AppPresets.MaximumShownApps} 个应用时，新添加的应用默认不显示。",
            $"You can use the same quota source or usage app more than once. Each row can sign in to a different account in BrimDeck. With {AppPresets.MaximumShownApps} apps shown, a new app is added switched off.");
        AutomationProperties.SetName(add, Loc.T("添加应用", "Add app"));
        list.Children.Add(add);
        Target.Children.Add(list);
    }

    // Column headings, each with its help mark when it has a note, as the app list has them.
    private void AddHeadings(Grid headings, IEnumerable<(string Title, int Column, string Help)> columns)
    {
        foreach (var (title, column, help) in columns)
        {
            var label = TextLine(title, 11, TextSecondary);
            FrameworkElement heading = label;
            if (help.Length > 0)
            {
                // The mark sits close to its own label so that, in the narrow color columns, each label and mark read as one pair.
                // The 24 DIP pointer box of SmallHelp keeps its negative margin, so the mark sits 2.5 DIP after the label.
                var info = SmallHelp(title, () => help); info.Margin = new Thickness(2.5 - 6, -6, -6, -6);
                heading = new HelpHeading(label, info);
            }
            heading.VerticalAlignment = VerticalAlignment.Center; heading.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(heading, column); headings.Children.Add(heading);
        }
    }

    // The color columns fit their headings and help marks: "Warning" and "Critical" need more room than "预警" and "告警".
    private static GridLength SwatchColumn => new(Loc.IsEnglish ? 60 : 50);

    private static Grid AppColumns()
    {
        var grid = new Grid { Background = Brushes.Transparent };
        var swatch = SwatchColumn;
        foreach (var width in new[] { new GridLength(40), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star),
            new GridLength(1.12, GridUnitType.Star), swatch, swatch, swatch, new GridLength(50), new GridLength(32) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private Border AppRow(AppEntry entry)
    {
        var row = AppColumns();
        row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(68) });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
            HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        string name = entry.Name;
        var quota = SourceSelector(entry, true); Grid.SetColumn(quota, 1); row.Children.Add(quota);
        var usage = SourceSelector(entry, false); Grid.SetColumn(usage, 2); row.Children.Add(usage);
        var nameField = AppNameField(entry);
        Grid.SetColumn(nameField, 3); row.Children.Add(nameField);

        // An unchosen color shows the panel theme's default for this column, which is what the panel draws.
        var theme = ColorSwatch(name, Loc.T("主题", "theme"), entry.ThemeColor.Length > 0 ? entry.ThemeColor : PanelTheme.AppDefault(entry.QuotaSource), entry.ThemeColor.Length == 0, value => Change(s => s.Entry(entry.InstanceId)!.ThemeColor = value), owner: entry.InstanceId);
        var warning = ColorSwatch(name, Loc.T("预警", "warning"), entry.WarningColor.Length > 0 ? entry.WarningColor : PanelTheme.WarningDefault, entry.WarningColor.Length == 0, value => Change(s => s.Entry(entry.InstanceId)!.WarningColor = value), AppPresets.WarningPercent, entry.InstanceId);
        var critical = ColorSwatch(name, Loc.T("告警", "critical"), entry.CriticalColor.Length > 0 ? entry.CriticalColor : PanelTheme.CriticalDefault, entry.CriticalColor.Length == 0, value => Change(s => s.Entry(entry.InstanceId)!.CriticalColor = value), AppPresets.CriticalPercent, entry.InstanceId);
        Grid.SetColumn(theme, 4); row.Children.Add(theme); Grid.SetColumn(warning, 5); row.Children.Add(warning); Grid.SetColumn(critical, 6); row.Children.Add(critical);
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = entry.Enabled, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, Loc.T("显示 ", "Show ") + name); AutomationProperties.SetAutomationId(toggle, "enabled-" + entry.InstanceId.ToString("N"));
        toggle.Tag = ShowToggleTag; ToolTipService.SetShowOnDisabled(toggle, true);
        toggle.Checked += (_, _) => { Change(s => s.Entry(entry.InstanceId)!.Enabled = true); UpdateShowLimit(); };
        toggle.Unchecked += (_, _) => { Change(s => s.Entry(entry.InstanceId)!.Enabled = false); UpdateShowLimit(); };
        Grid.SetColumn(toggle, 7); row.Children.Add(toggle);
        AttachDrag(handle, name);
        // Removing drops the app's colors and sources with it, so it asks first (SW-09).
        var remove = ActionButton("", () =>
        {
            if (!Confirm(Loc.T("移除应用", "Remove app"), Loc.T($"将从看板移除“{name}”，连同它的颜色和来源设置。", $"This removes {name} from the panel, with its colors and sources."), Loc.T("移除", "Remove"))) return;
            Change(s => s.Apps.RemoveAll(app => app.InstanceId == entry.InstanceId));
            ShowPage(3);
        });
        var cross = Stroke("M 0,0 L 8,8 M 8,0 L 0,8", 8, 8, TextSecondary);
        cross.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        remove.Style = (Style)FindResource("SettingsGlyphButton"); remove.Content = cross; remove.Width = 24; remove.Height = 26; remove.Padding = new Thickness(0);
        AutomationProperties.SetName(remove, Loc.T("移除 ", "Remove ") + name); AutomationProperties.SetAutomationId(remove, "remove-" + entry.InstanceId.ToString("N"));
        // At the column's right edge, at least 12 DIP from the switch beside it.
        remove.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(remove, 8); row.Children.Add(remove);
        var border = new Border { Child = row, Height = AppRowHeight, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0), Tag = entry,
            RenderTransform = new TranslateTransform() };
        AttachSourceDetails(entry, row, border);
        return border;
    }

    private Button SourceSelector(AppEntry entry, bool quota)
    {
        string role = quota ? Loc.T("配额来源", "Quota source") : Loc.T("统计应用", "Usage app");
        ProviderId selected = quota ? entry.QuotaSource : entry.UsageSource;
        string Label(ProviderId id) => quota ? AppPresets.Name(id) : ProviderCatalog.UsageName(id);
        var select = new DropDownButton { Style = (Style)FindResource("SettingsButton"), Value = () => Label(selected) };
        var selectContent = new DockPanel();
        var chevron = Chevron(); chevron.Foreground = UI.Brush(TextSecondary); chevron.Margin = new Thickness(8, ChevronDrop.Top, 0, ChevronDrop.Bottom); DockPanel.SetDock(chevron, Dock.Right); selectContent.Children.Add(chevron);
        var selectLabel = TextLine(Label(selected), 12.5, TextPrimary, FontWeights.SemiBold);
        selectLabel.VerticalAlignment = VerticalAlignment.Center; selectLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        selectContent.Children.Add(selectLabel);
        select.Content = selectContent; select.Height = 34;
        select.ToolTip = quota ? ProviderCatalog.QuotaTip(selected) : ProviderCatalog.UsageTip(selected);
        select.HorizontalContentAlignment = HorizontalAlignment.Stretch; select.VerticalAlignment = VerticalAlignment.Center;
        select.Padding = new Thickness(9, 0, 9, 0); select.Margin = new Thickness(6, 0, 6, 0);
        select.Background = UI.Brush(_palette.Input); select.BorderBrush = UI.Brush(_palette.InputBorder);
        AutomationProperties.SetName(select, role + " " + entry.Name);
        AutomationProperties.SetAutomationId(select, (quota ? "quota-" : "usage-") + entry.InstanceId.ToString("N"));
        Action? open = null;
        select.Click += (_, _) =>
        {
            if (select.CloseMenu is { } close) { close(); return; }
            using (OwnFonts()) open ??= BuildSourceMenu(select, entry, quota, selected, Label);
            open();
        };
        return select;
    }

    // The lists have dozens of buttons each. Only the selector itself is needed until the list opens.
    private Action BuildSourceMenu(DropDownButton select, AppEntry entry, bool quota, ProviderId selected, Func<ProviderId, string> label)
    {
        var sources = quota ? ProviderCatalog.Sources : ProviderCatalog.UsageSources;
        var search = new SourceSearch(sources, label);
        var items = new StackPanel();
        var options = new Dictionary<ProviderId, Button>();
        Button? current = null;
        string? group = null;
        foreach (var id in sources)
        {
            if (quota && ProviderCatalog.Group(id) != group)
            {
                group = ProviderCatalog.Group(id);
                if (items.Children.Count > 0) items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(4, 5, 4, 3) });
                var header = TextLine(group, 10.5, TextTertiary); header.Margin = new Thickness(10, 4, 10, 3); items.Children.Add(header);
            }
            var item = MenuEntry(label(id), "", true, id == selected);
            options.Add(id, item);
            // Each option carries the same note as the selector shows once it is chosen.
            item.ToolTip = quota ? ProviderCatalog.QuotaTip(id) : ProviderCatalog.UsageTip(id);
            if (id == selected) current = item;
            item.Click += (_, _) =>
            {
                select.CloseMenu?.Invoke();
                PopupMotion.AfterClose(Choose);
            };
            void Choose()
            {
                if (id != selected) Change(s =>
                {
                    var current = s.Entry(entry.InstanceId)!;
                    if (quota)
                    {
                        current.LoginRevision = ProviderCatalog.HasLogin(id) ? Guid.NewGuid() : Guid.Empty;
                        current.CopilotAccountId = "";
                        current.QuotaSource = id; current.Site = ""; current.Script = id == ProviderId.Custom ? ProviderScripts.Example : ""; current.SecretRevision = Guid.Empty;
                    }
                    else current.UsageSource = id;
                });
                if (quota && (!ProviderCatalog.IsBuiltIn(id) || id == ProviderId.Copilot)) { CollapseSourceRows(); _expandedSource = entry.InstanceId; }
                // Choosing Qoder for the statistics opens the row on its token switch while that is off.
                if (!quota && id is ProviderId.Qoder or ProviderId.QoderCn && QoderUsage.UserSwitch(QoderUsage.For(id)) != true) { CollapseSourceRows(); _expandedSource = entry.InstanceId; }
                RefreshAppRow(entry.InstanceId);
            }
            AutomationProperties.SetName(item, Loc.T("选择 ", "Select ") + label(id)); items.Children.Add(item);
        }
        // Rank across quota groups while searching.
        return SearchMenu(select, quota ? Loc.T("搜索配额来源", "Search quota sources") : Loc.T("搜索统计应用", "Search usage apps"), 224, items, current,
            text => search.Find(text).Select(id => options[id]));
    }

    // Replaces one application row in place, so the rest of the page neither rebuilds nor flickers.
    private void RefreshAppRow(Guid id)
    {
        var old = _appRows?.Children.OfType<Border>().FirstOrDefault(b => b.Tag is AppEntry e && e.InstanceId == id);
        if (_appRows is null || old is null || S.Entry(id) is not { } entry) { ShowPage(3); return; }
        int index = _appRows.Children.IndexOf(old);
        _sourceRows.Remove(id);
        _appRows.Children.RemoveAt(index); _appRows.Children.Insert(index, AppRow(entry));
        UpdateDividers(); UpdateShowLimit();
    }

    private const string ShowToggleTag = "show";
    // With the most apps shown, the switches of the others are disabled until one is switched off.
    private void UpdateShowLimit()
    {
        if (_appRows is null) return;
        bool full = S.ShownAppsFull;
        foreach (var toggle in _appRows.Children.OfType<Border>().Select(border => border.Child).OfType<Grid>()
            .SelectMany(row => row.Children.OfType<CheckBox>()).Where(box => ShowToggleTag.Equals(box.Tag)))
        {
            bool blocked = full && toggle.IsChecked != true;
            toggle.IsEnabled = !blocked;
            toggle.ToolTip = blocked ? Loc.T($"最多同时显示 {AppPresets.MaximumShownApps} 个应用，请先关闭一个", $"Up to {AppPresets.MaximumShownApps} apps can be shown. Switch one off first.") : null;
        }
    }

    private void UpdateDividers() { if (_appRows is not null) UpdateDividers(_appRows); }
}
