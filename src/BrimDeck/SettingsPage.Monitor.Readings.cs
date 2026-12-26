using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// "收起时" on the monitor's page: the readings of the collapsed notch or capsule as a list, each with a handle to move it, a menu of
// what it shows, a switch for its figure and one for itself, and over them the two ready-made sets.
public sealed partial class SettingsWindow
{
    private List<RowSpec> MonitorCompactRows()
    {
        string presets = Loc.T("快速选择", "Quick choice");
        return
        [
            // One sets which readings show and which carry their figure, never the order or the colors. The one the list matches exactly is
            // chosen, else none.
            NeedsBar(CustomRow("mxPreset", presets, () =>
                {
                    var (segments, show) = Segments(presets, [(CompactMonitorMode.Full, Loc.T("完整", "Full")), (CompactMonitorMode.Brief, Loc.T("简洁", "Brief"))],
                        mode => Change(s => CompactMonitor.Apply(s.CompactReadings, mode)));
                    return (segments, () => show(CompactMonitor.Preset(S.CompactReadings)));
                }), CompactPart.Monitor)
                .Help(Loc.T("完整：显示全部读数和全部数值，帧率需要授权。\n简洁：只显示 CPU、内存和 GPU 的圆环，不带数值。\n两者都不改变 GPU 引擎、累计流量、盘符、顺序和颜色。",
                    "Full: every reading with every figure; the frame rate needs permission.\nBrief: only the CPU, memory and GPU rings, without figures.\nNeither changes the GPU engines, the traffic totals, the drive letters, the order or the colors."))
                .Words("快捷预设", "预设", "presets"),
            NeedsBar(new RowSpec("mxOrder", Loc.T("显示的读数", "Readings shown"))
            {
                Value = Bind<List<CompactReading>>(s => [.. s.CompactReadings.Select(PlainReading)], (s, readings) => s.CompactReadings = [.. readings.Select(reading => reading.Copy())])
            }, CompactPart.Monitor).Body(ReadingList, follows: true).DefaultText(Loc.T("初始的内容与顺序", "The first choice and order")).Now(() => Loc.T("已修改内容或顺序", "Changed"))
                .Message(() => ReadingShown(CompactMonitorItems.Frames) && FrameMessage() is { } frames ? frames : !OneReading ? null
                    : new(Loc.T("至少保留一项。全部不显示时，请关闭系统监控的“收起时”。", "At least one stays. To show none, turn off System monitor for Collapsed."), MessageKind.Plain, (Loc.T("前往", "Go there"), () => Go(new(SettingsPage.Features, Row: InBar(CompactPart.Monitor))))))
                .Words([.. CompactMonitor.Order.Select(ReadingName), "排序", "网速", "占用", "温度", "硬盘", "显示数值", "盘符", "监控项", "显存", "order", "figures", "drive letters", "VRAM"]),
        ];
    }

    // A reading with what it chose left out where that is the default, which it then says as an unchanged one does.
    private static CompactReading PlainReading(CompactReading reading)
    {
        var plain = reading.Copy(); var standard = new CompactReading { Item = reading.Item };
        if (reading.Item == CompactMonitorItems.Frames ? CompactFrames.Shows(reading, CompactFrames.Icon) : CompactFigures.Of(reading).SequenceEqual(CompactFigures.Of(standard))) plain.Figures = null;
        if (reading.Item == CompactMonitorItems.Engines ? CompactEngines.Of(reading).SequenceEqual(CompactEngines.Default) : CompactSources.Of(reading).SequenceEqual(CompactSources.Default)) plain.Sources = null;
        return plain;
    }

    // ---- The list ----
    private const double ReadingRowHeight = 46;
    private static Grid ReadingColumns()
    {
        var grid = new Grid { Background = Brushes.Transparent };
        // The handle, the name, its menu, the switch of its figure, its own switch, whose right edge is the card's other controls'.
        foreach (var width in new[] { new GridLength(26), new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(72), new GridLength(44) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }
    private StackPanel ReadingList()
    {
        var rows = new StackPanel(); var refresh = new List<Action>();
        foreach (var reading in S.CompactReadings) rows.Children.Add(ReadingRow(reading.Item, rows, refresh));
        UpdateDividers(rows);
        var headings = ReadingColumns(); headings.Height = 26;
        foreach (var (text, column) in new[] { (Loc.T("显示数值", "Value"), 3), (Loc.T("显示", "Show"), 4) })
        {
            var heading = TextLine(text, 12, TextSecondary); heading.HorizontalAlignment = HorizontalAlignment.Center; heading.VerticalAlignment = VerticalAlignment.Center;
            // Over the switch, which stands at the column's right.
            if (column == 4) heading.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(heading, column); headings.Children.Add(heading);
        }
        var list = new StackPanel(); list.Children.Add(headings); list.Children.Add(rows);
        _live.Add(() =>
        {
            foreach (var update in refresh) update();
            // Restored or changed elsewhere, the rows take the new order; while one is dragged they are left alone.
            if (_appDrag is not null) return;
            var order = S.CompactReadings.Select(reading => reading.Item).ToList();
            if (rows.Children.OfType<Border>().Select(row => (CompactMonitorItems)row.Tag).SequenceEqual(order)) return;
            var byItem = rows.Children.OfType<Border>().ToDictionary(row => (CompactMonitorItems)row.Tag); rows.Children.Clear();
            foreach (var item in order) rows.Children.Add(byItem[item]);
            UpdateDividers(rows);
        });
        return list;
    }

    private static string ReadingName(CompactMonitorItems item) => item switch
    {
        CompactMonitorItems.Columns => Loc.T("核心柱", "Core columns"), CompactMonitorItems.Memory => Loc.T("内存", "Memory"), CompactMonitorItems.Gpu => "GPU",
        CompactMonitorItems.Engines => Loc.T("GPU 引擎", "GPU engines"),
        CompactMonitorItems.Download => Loc.T("下载", "Download"), CompactMonitorItems.Upload => Loc.T("上传", "Upload"),
        CompactMonitorItems.DownloadTotal => Loc.T("累计下载", "Downloaded"), CompactMonitorItems.UploadTotal => Loc.T("累计上传", "Uploaded"),
        CompactMonitorItems.Storage => Loc.T("硬盘", "Drives"), CompactMonitorItems.Power => Loc.T("整机功耗", "System power"),
        CompactMonitorItems.Charge => Loc.T("本机电池", "This PC's battery"), CompactMonitorItems.Frames => Loc.T("帧率", "Frame rate"),
        CompactMonitorItems.Battery => Loc.T("设备电量", "Device batteries"), _ => "CPU"
    };
    // What the strip shows: with none chosen in settings saved before one had to stay, the CPU.
    private bool ReadingShown(CompactMonitorItems item) => (CompactMonitor.Shown(S.CompactReadings) & item) != 0;
    private bool OneReading => System.Numerics.BitOperations.IsPow2((int)CompactMonitor.Shown(S.CompactReadings));
    private static CompactReading Reading(DeckSettings settings, CompactMonitorItems item) => settings.CompactReadings.First(reading => reading.Item == item);

    private static string? ReadingHelp(CompactMonitorItems item) => item switch
    {
        CompactMonitorItems.Columns => Loc.T("每个核心一根柱子，没有数值。", "One column for each core, without a figure."),
        CompactMonitorItems.Engines => Loc.T("每个方框表示一个引擎，框线表示它的占用，没有数值。", "Each box is one engine, its outline showing the usage; it has no figure."),
        CompactMonitorItems.Power => Loc.T("整机功耗，单位 W；是否为估算见悬停提示。读不到功耗的电脑上不显示。", "System power in W; the tooltip says whether it is an estimate. Hidden on PCs with no reading."),
        CompactMonitorItems.Charge => Loc.T("本机电池电量，以电池图形显示。没有电池的电脑上不显示。", "This PC's battery charge, shown as a battery icon. Hidden on PCs without a battery."),
        CompactMonitorItems.Battery => Loc.T("在“设置 › 设备电量”中选择显示哪些设备、是否显示数字和顺序。", "Choose which devices show, with or without figures, and their order under Settings › Devices."),
        CompactMonitorItems.Frames => Loc.T("前台程序每秒绘制的帧数；前台程序不在绘制时，显示最近一个在绘制的程序。首次开启时需要授权，未授权时不显示。",
            "The frames the program in front draws each second; while it draws nothing, the last program that did. Needs permission the first time; hidden until then."),
        CompactMonitorItems.DownloadTotal or CompactMonitorItems.UploadTotal => Loc.T("统计时长在“来源”中设置。", "Set the period under Sources."),
        _ => null
    };

    // One reading: its handle, its name, what it shows (CPU, GPU, the engines, the drives and the frame rate each have a menu), whether
    // its figure shows, where that can be chosen, and whether it shows at all.
    private Border ReadingRow(CompactMonitorItems item, StackPanel rows, List<Action> refresh)
    {
        string name = ReadingName(item); var row = ReadingColumns();
        void Edit(Action<CompactReading> edit) => Change(s => edit(Reading(s, item)));
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        var label = TextLine(name, 13); label.VerticalAlignment = VerticalAlignment.Center;
        FrameworkElement named = ReadingHelp(item) is { } help ? new HelpHeading(label, HelpIcon(name, () => help, 14)) { InkCentred = true, HorizontalAlignment = HorizontalAlignment.Left } : label;
        named.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(named, 1); row.Children.Add(named);
        FrameworkElement? menu = CompactFigures.Has(item) || item == CompactMonitorItems.Engines ? FiguresMenu(item, refresh, edit => Change(edit)) : item == CompactMonitorItems.Frames ? FramesPartsMenu(refresh) : null;
        if (menu is not null) { menu.VerticalAlignment = VerticalAlignment.Center; menu.Margin = new Thickness(10, 0, 0, 0); Grid.SetColumn(menu, 2); row.Children.Add(menu); }
        CheckBox Switch(string words, int column, Func<CompactReading, bool> get, Action<bool> set)
        {
            var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = column == 4 ? HorizontalAlignment.Right : HorizontalAlignment.Center };
            AutomationProperties.SetName(toggle, words); bool filling = false;
            toggle.Checked += (_, _) => { if (!filling) set(true); }; toggle.Unchecked += (_, _) => { if (!filling) set(false); };
            refresh.Add(() => { filling = true; toggle.IsChecked = get(Reading(S, item)); filling = false; });
            Grid.SetColumn(toggle, column); row.Children.Add(toggle);
            return toggle;
        }
        // The rings and the drives can go without their figure (the drives' boxes then stand alone); the others have none, or always show it.
        if (CompactMonitor.HasValueChoice(item) || item == CompactMonitorItems.Storage)
        {
            var figure = Switch(Loc.T("显示数值 ", "Show figure ") + name, 3, reading => reading.ShowValue, on => Edit(reading => reading.ShowValue = on));
            refresh.Add(() => figure.IsEnabled = ReadingShown(item));
        }
        else
        {
            var none = TextLine("—", 12.5, TextTertiary); none.HorizontalAlignment = HorizontalAlignment.Center; none.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(none, 3); row.Children.Add(none);
        }
        // Only a frame rate the user turns on asks for permission.
        var shown = Switch(Loc.T("显示 ", "Show ") + name, 4, _ => ReadingShown(item), on =>
        {
            // The one shown because none was chosen is chosen now, so it does not leave as another comes.
            Change(s => { if (CompactMonitor.Visible(s.CompactReadings) == CompactMonitorItems.None) Reading(s, CompactMonitorItems.Cpu).Visible = true; Reading(s, item).Visible = on; });
            if (on && item == CompactMonitorItems.Frames) AskFrameAccess();
        });
        // The last one stays: the strip is switched off as a whole.
        ToolTipService.SetShowOnDisabled(shown, true);
        refresh.Add(() => { shown.IsEnabled = !(OneReading && ReadingShown(item)); shown.ToolTip = shown.IsEnabled ? null : Loc.T("至少保留一项。", "At least one stays."); });
        // Dropped in a new place, the strip takes the new order at once.
        AttachDrag(handle, name, () => rows, ReadingRowHeight, list => Change(s => s.CompactReadings = SettingsSorting.Reorder(s.CompactReadings, reading => reading.Item, list)));
        return new Border { Child = row, Height = ReadingRowHeight, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = item, RenderTransform = new TranslateTransform() };
    }

    // The menu of what CPU, GPU or the drives show after their glyph (CompactFigures.Offered): the share in use, the temperature or
    // both, at least one, and whether they show one above the other (the default) or side by side. The drives choose first what their
    // boxes trace (DriveGauge), then their rates, that share as a figure and their temperature, and which lettered volumes, at least
    // one, all or only the one whose box traces the most (CompactReading.OnlyHighest); with their figure
    // switch off the figures and their arrangement are dimmed, and the boxes and the letters stay to choose. A chosen letter not found now (a drive taken
    // out) is listed as not connected. The drives come from the sampler's last reading, or, when it has none, are read once as the
    // menu opens. The engines choose only which kinds show, at least one, all or only the busiest: those the adapter shown has, or, before
    // it is read, the usual ones. The menu is as wide as its button, but for the engines' longer English names.
    private DropDownButton FiguresMenu(CompactMonitorItems item, List<Action> refresh, Action<Action<DeckSettings>> edit)
    {
        bool drives = item == CompactMonitorItems.Storage, engines = item == CompactMonitorItems.Engines;
        string name = ReadingName(item), role = engines ? Loc.T("收起时显示的引擎", "Engines shown when collapsed") : Loc.T($"{name}显示的数值", $"Figures shown for {name}");
        const double Wide = 150;
        var summary = TextLine("", 12.5, TextPrimary); summary.VerticalAlignment = VerticalAlignment.Center; summary.TextTrimming = TextTrimming.CharacterEllipsis;
        var select = PickButton(role, summary, Wide); ToolTipService.SetShowOnDisabled(select, true);

        // The drives' share is named after what their boxes trace.
        static string GaugeName(DriveGauge gauge) => gauge == DriveGauge.Activity ? Loc.T("利用率", "Active time") : Loc.T("占用", "Usage");
        static string HighestName(DriveGauge gauge) => gauge == DriveGauge.Activity ? Loc.T("利用率最高", "Most active") : Loc.T("占用最高", "Fullest");
        string FigureName(string figure) => figure switch
        {
            CompactFigures.Usage or CompactFigures.Space => Loc.T("占用", "Usage"), CompactFigures.Activity => Loc.T("利用率", "Active time"), CompactFigures.Vram => Loc.T("显存", "VRAM"),
            CompactFigures.Speed => Loc.T("读写速度", "Read/write"),
            _ => Loc.T("温度", "Temperature")
        };
        refresh.Add(() =>
        {
            var reading = Reading(S, item);
            if (engines)
            {
                summary.Text = (reading.OnlyHighest ? Loc.T("占用最高", "Busiest") + " · " : "") + string.Join(" ", CompactEngines.Of(reading).Select(GpuEngines.Short));
                select.ToolTip = role + Loc.T("：", ": ") + (reading.OnlyHighest ? Loc.T("占用最高的一个，", "the busiest of ") : "") + string.Join(Loc.T("、", ", "), CompactEngines.Of(reading).Select(GpuEngines.Label));
                select.IsEnabled = ReadingShown(item);
                return;
            }
            var figures = string.Join(Loc.T("、", ", "), CompactFigures.Of(reading).Select(FigureName));
            summary.Text = drives ? (reading.OnlyHighest ? HighestName(reading.Gauge ?? DriveGauge.Space) : string.Join(" ", CompactSources.Of(reading))) + " · " + figures : figures;
            // A ring set to show no figure shows none of these either.
            select.IsEnabled = ReadingShown(item) && (drives || reading.ShowValue);
            select.ToolTip = select.IsEnabled ? role + Loc.T("：", ": ") + summary.Text : ReadingShown(item) ? Loc.T("先打开“显示数值”。", "Switch Value on first.") : null;
        });

        IReadOnlyList<StorageDrive>? listed = _app.Monitor?.Latest?.Storage is { Count: > 0 } latest ? latest : null;
        List<(string Letter, string Label)> Letters()
        {
            var chosen = CompactSources.Of(Reading(S, item));
            var options = new List<(string, string)>();
            foreach (var volume in (listed ?? []).SelectMany(drive => drive.Volumes))
                options.Add((volume.Letter.ToUpperInvariant(), volume.Label.Length > 0 ? volume.Letter + " " + volume.Label : volume.Letter));
            foreach (var letter in chosen.Where(letter => options.All(option => option.Item1 != letter)))
                options.Add((letter, listed is null ? letter : letter + Loc.T("（未连接）", " (not connected)")));
            return [.. options.OrderBy(option => CompactSources.Rank(option.Item1))];
        }

        var menu = new Popup { PlacementTarget = select, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        var items = new StackPanel();
        var list = new ScrollViewer
        {
            Style = (Style)FindResource("SettingsScrollViewer"), Content = items, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var surface = new Border
        {
            Child = list, Width = engines && Loc.IsEnglish ? 184 : Wide, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(4)
        };
        menu.Child = surface;
        // One line: a check when chosen, then the label. The last one chosen of its group stays; blocked: why it cannot be chosen now.
        void Entry(string label, bool on, bool last, string? help, Action toggle, string? blocked = null)
        {
            var line = new DockPanel();
            line.Children.Add(new BrowserLabel
            {
                Text = on ? "" : "", FontFamily = Fonts.Icon, FontSize = 12, Width = 20,
                Foreground = UI.Brush(TextPrimary), VerticalAlignment = VerticalAlignment.Center
            });
            var text = TextLine(label, 12.5, TextPrimary); text.VerticalAlignment = VerticalAlignment.Center; text.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(text);
            var entry = ActionButton("", () => { }); entry.Content = line;
            entry.HorizontalContentAlignment = HorizontalAlignment.Stretch; entry.Padding = new Thickness(7, 3, 7, 3);
            entry.IsEnabled = !last && blocked is null;
            entry.ToolTip = last ? Loc.T("至少保留一项。", "At least one stays.") : blocked ?? help;
            ToolTipService.SetShowOnDisabled(entry, true);
            AutomationProperties.SetName(entry, label); AutomationProperties.SetHelpText(entry, on ? Loc.T("已选", "Chosen") : Loc.T("未选", "Not chosen"));
            entry.Click += (_, _) => { toggle(); using (OwnFonts()) Fill(); };
            items.Children.Add(entry);
        }
        void Header(string text)
        {
            if (items.Children.Count > 0) items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(4, 3, 4, 2) });
            var header = TextLine(text, 10.5, TextTertiary); header.Margin = new Thickness(8, 2, 8, 1); items.Children.Add(header);
        }
        void FillEngines(CompactReading reading)
        {
            // What the adapter shown has; a chosen kind it does not have stays chosen for one that does. Before its first reading and
            // while it sleeps it lists none: the usual ones then, and those chosen.
            IReadOnlyList<string> kinds = _app.Monitor?.Latest?.Gpu.OrDefault is { Engines.Count: > 0 } adapter ? [.. adapter.Engines.Select(engine => engine.Kind)]
                : CompactEngines.Normalize(GpuEngines.Usual.Concat(CompactEngines.Of(reading)))!;
            var chosen = CompactEngines.Shown(reading, kinds);
            Header(Loc.T("引擎", "Engines"));
            Entry(Loc.T("只显示最高的一个", "Only the highest"), reading.OnlyHighest, false,
                Loc.T("在下面选中的引擎中只显示占用最高的一个，随读数切换。", "Shows only the busiest of the engines chosen below; it changes with the readings."),
                () => edit(s => Reading(s, item).OnlyHighest = !Reading(s, item).OnlyHighest),
                chosen.Length < 2 && !reading.OnlyHighest ? Loc.T("选择两个以上引擎后可用。", "Available with two engines or more chosen.") : null);
            foreach (var kind in kinds)
            {
                bool on = chosen.Contains(kind, StringComparer.OrdinalIgnoreCase);
                string tag = GpuEngines.Short(kind), label = GpuEngines.Label(kind);
                Entry(tag == label ? tag : tag + " " + label, on, on && chosen.Length == 1, null, () =>
                {
                    var next = CompactEngines.Of(Reading(S, item)).ToList();
                    if (next.RemoveAll(other => other.Equals(kind, StringComparison.OrdinalIgnoreCase)) == 0) next.Add(kind);
                    edit(s => Reading(s, item).Sources = CompactEngines.Normalize(next));
                });
            }
        }
        void Fill()
        {
            items.Children.Clear();
            var reading = Reading(S, item);
            if (engines) { FillEngines(reading); return; }
            var figures = CompactFigures.Of(reading);
            // The drives: what the boxes trace, then the figures, which wait for "显示数值".
            string? valuesOff = drives && !reading.ShowValue ? Loc.T("先打开“显示数值”。", "Switch Value on first.") : null;
            if (drives)
            {
                Header(Loc.T("方框", "Boxes"));
                var gauge = reading.Gauge ?? DriveGauge.Space;
                foreach (var (choice, help) in new[]
                {
                    (DriveGauge.Space, Loc.T("框线按“容量显示”的设置显示已用或剩余空间的比例。", "The outline shows the share of space used or free, as set under Capacity.")),
                    (DriveGauge.Activity, Loc.T("框线表示硬盘忙于读写的时间比例，与任务管理器的“活动时间”相同。", "The outline shows the share of time the drive is busy, as Task Manager's active time."))
                })
                    Entry(GaugeName(choice), gauge == choice, false, help, () => edit(s => Reading(s, item).Gauge = choice));
            }
            Header(Loc.T("数值", "Figures"));
            foreach (var figure in CompactFigures.Offered(item))
            {
                bool on = figures.Contains(figure);
                string? help = figure switch
                {
                    CompactFigures.Temperature when drives => Loc.T("固态硬盘的温度，同一块硬盘上的几个盘符只显示一次；机械硬盘不显示。",
                        "A solid-state drive's temperature, shown once for the letters on one drive; not shown for hard disks."),
                    CompactFigures.Temperature => Loc.T("显示在占用下方；读不到温度的电脑上不显示。", "Shown under the usage; not shown on a PC whose temperature cannot be read."),
                    CompactFigures.Vram => Loc.T("专用显存已用的比例，与其他数值排在同一行；读不到显存的显卡上不显示。", "The share of dedicated video memory in use, on the same line as the other figures; not shown for a GPU whose memory cannot be read."),
                    CompactFigures.Speed => Loc.T("硬盘每秒读取和写入的数据量，分两行时读取在上、写入在下。同一块硬盘上的几个盘符只显示一次。",
                        "The data the drive reads and writes each second; in two lines, reads above writes. Shown once for the letters on one drive."),
                    CompactFigures.Space => Loc.T("每个盘符已用空间的比例，按“容量显示”的设置显示已用或剩余。与方框表示的内容无关。",
                        "Each letter's share of space, used or free as set under Capacity, whatever the boxes show."),
                    CompactFigures.Activity => Loc.T("硬盘忙于读写的时间比例，与任务管理器的“活动时间”相同。同一块硬盘上的几个盘符只显示一次。与方框表示的内容无关。",
                        "The share of time the drive is busy, as Task Manager's active time. Shown once for the letters on one drive, whatever the boxes show."),
                    _ => null
                };
                Entry(FigureName(figure), on, on && figures.Count == 1, help, () =>
                {
                    var next = CompactFigures.Of(Reading(S, item)).ToList();
                    if (!next.Remove(figure)) next.Add(figure);
                    edit(s => Reading(s, item).Figures = CompactFigures.Normalize(item, next));
                }, valuesOff);
            }
            Header(Loc.T("排列", "Layout"));
            string? single = figures.Contains(CompactFigures.Vram) ? Loc.T("选择显存时，数值始终排在同一行。", "With VRAM chosen, the figures always sit on one line.")
                : CompactFigures.Values(figures) < 2 ? drives ? Loc.T("选择读写速度，或同时选择两项以上数值时可用。", "Available with read/write, or with two figures or more.")
                    : Loc.T("同时选择占用和温度时可用。", "Available when both usage and temperature are chosen.") : null;
            foreach (var inLine in new[] { false, true })
            {
                // The arrangement that holds is ticked: with VRAM chosen the figures sit on one line whatever was saved (the saved choice
                // comes back when VRAM is unchosen).
                bool on = (reading.FiguresInLine || figures.Contains(CompactFigures.Vram)) == inLine;
                Entry(inLine ? Loc.T("同一行", "One line") : Loc.T("分两行", "Two lines"), on, false, null,
                    () => edit(s => Reading(s, item).FiguresInLine = inLine), valuesOff ?? single);
            }
            if (!drives) return;
            Header(Loc.T("盘符", "Letters"));
            var chosen = CompactSources.Of(reading);
            // One letter alone, picked from those ticked below as the boxes trace.
            Entry(Loc.T("只显示最高的一个", "Only the highest"), reading.OnlyHighest, false,
                reading.Gauge == DriveGauge.Activity
                    ? Loc.T("在下面选中的盘符中只显示利用率最高的一个，随读数切换。", "Shows only the most active of the letters chosen below; it changes with the readings.")
                    : Loc.T("在下面选中的盘符中只显示已用空间比例最高的一个。", "Shows only the letter with the highest share of space in use among those chosen below."),
                () => edit(s => Reading(s, item).OnlyHighest = !Reading(s, item).OnlyHighest),
                chosen.Count < 2 && !reading.OnlyHighest ? Loc.T("选择两个以上盘符后可用。", "Available with two letters or more chosen.") : null);
            foreach (var (letter, label) in Letters())
            {
                bool on = chosen.Contains(letter);
                Entry(label, on, on && chosen.Count == 1, null, () =>
                {
                    var next = CompactSources.Of(Reading(S, item)).ToList();
                    if (!next.Remove(letter)) next.Add(letter);
                    edit(s => Reading(s, item).Sources = CompactSources.Normalize(item, next));
                });
            }
            if (listed is null)
            {
                var note = TextLine(Loc.T("正在读取硬盘…", "Reading the drives…"), 11.5, TextTertiary); note.Margin = new Thickness(8, 4, 8, 4);
                items.Children.Add(note);
            }
        }
        // The menu is filled before it opens: filled as it opened, it grew while dropping into place (Soft.Enter), and WPF placed
        // it again with the drop's offset, six DIPs below its button.
        bool reading = false;
        void ReadDrives()
        {
            // Nothing read the drives yet: they are read once here, off the UI thread, while the page is open. Not with the readings
            // switched off, when the menu cannot be opened.
            if (!drives || listed is not null || reading || !S.NotchMonitor) return;
            reading = true;
            var reader = new Native.StorageReader();
            reader.Start(false);
            reader.Pending.ContinueWith(_ => Dispatcher.BeginInvoke(() => { listed = reader.Listed; if (menu.IsOpen) Fill(); }));
        }
        ReadDrives();
        // The menu sits right against its button rather than the app list's four DIPs below it.
        select.Click += (_, _) =>
        {
            if (menu.IsOpen) return;
            ReadDrives();
            using (OwnFonts()) Fill();
            FitMenuToScreen(select, menu, surface);
            menu.VerticalOffset = 0;
        };
        menu.Opened += (_, _) => select.CloseMenu = () => menu.IsOpen = false; menu.Closed += (_, _) => select.CloseMenu = null;
        TogglePopup(select, menu);
        return select;
    }

    // Whether the collapsed frame rate shows the icon of the program it counts (CompactFrames): the icon (the default), or the screen glyph.
    private FrameworkElement FramesPartsMenu(List<Action> refresh)
    {
        var (list, show) = DropDown(Loc.T("帧率前的程序图标", "Program icon before the frame rate"), () => new (bool, string)[] { (true, Loc.T("显示程序图标", "Program icon")), (false, Loc.T("不显示图标", "No program icon")) },
            icon => Change(s => Reading(s, CompactMonitorItems.Frames).Figures = icon ? null : []));
        list.ToolTip = Loc.T("在帧率前显示所统计程序的图标；不显示时用显示器图标。程序名称在展开页显示。",
            "Shows the icon of the program counted before the frame rate; without it, a screen. The program's name shows on the expanded page.");
        refresh.Add(() => { var reading = Reading(S, CompactMonitorItems.Frames); show(CompactFrames.Of(reading).Contains(CompactFrames.Icon)); list.IsEnabled = ReadingShown(CompactMonitorItems.Frames); list.Opacity = list.IsEnabled ? 1 : .42; });
        return list;
    }

    // ---- Reading the frame rate needs permission (FramePermission) ----
    private bool _grantingFrames;
    private string? _framesGrantFailure;
    // Under a list that shows the frame rate while this user may not read frame events: that it needs permission, with a link that gives
    // it, or, once given, that it works from the next sign-in. Nothing once allowed.
    private RowMessage? FrameMessage()
    {
        if (_grantingFrames) return new(Loc.T("正在授权…", "Allowing…"));
        if (_frameAccess is not { } access || access == Native.FrameAccess.Allowed) return null;
        if (access != Native.FrameAccess.Missing) return new(Loc.T("帧率已授权，重新登录 Windows 后显示。", "The frame rate is allowed; it shows after you sign in to Windows again."), MessageKind.Good);
        return _framesGrantFailure is { } failure ? new(Loc.T("授权失败：", "Could not allow: ") + failure, MessageKind.Bad, (Loc.T("重新授权", "Try again"), AskFrameAccess))
            : new(Loc.T("读取帧率需要授权。", "Reading the frame rate needs permission."), MessageKind.Caution, (Loc.T("授权", "Allow"), AskFrameAccess));
    }
    // Every way to the permission comes through here, where what it changes is said first. A frame rate switched on without permission
    // asks for it at once; declined, the switch stays on and its line offers it again.
    private void AskFrameAccess() => _ = AskFrameAccessAsync();
    private async Task AskFrameAccessAsync()
    {
        _frameAccess = await Task.Run(Native.FramePermission.Current);
        if (IsLoaded && !_grantingFrames && _frameAccess == Native.FrameAccess.Missing
            && Confirm(Loc.T("授权读取帧率", "Allow reading frame rates"),
                Loc.T("读取帧率需要把当前用户加入 Windows 的“Performance Log Users”组。授权时 Windows 会请求管理员确认，重新登录 Windows 后生效。",
                    "Reading frame rates needs the user in Windows' Performance Log Users group. Windows asks an administrator to confirm, and it works from the next sign-in."),
                Loc.T("授权", "Allow"), danger: false))
            _ = GrantFrameAccessAsync();
        RefreshRows();
    }
    private async Task GrantFrameAccessAsync()
    {
        if (_grantingFrames) return;
        _grantingFrames = true; _framesGrantFailure = null; RefreshRows();
        try { await Task.Run(Native.FramePermission.GrantAsync); }
        catch (OperationCanceledException) { _framesGrantFailure = Loc.T("管理员确认超时", "The administrator prompt timed out"); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { _framesGrantFailure = ex.Message; }
        finally { _frameAccess = await Task.Run(Native.FramePermission.Current); _grantingFrames = false; RefreshRows(); }
    }
}
