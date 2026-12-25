using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// System monitor: what the collapsed row shows (SettingsPage.Monitor.Readings), what the expanded page shows and how it is laid out
// (.Order, .Grid, drawn by .Faces), where the figures come from, the temperatures and the enhanced sensors (.Sensors), the readings'
// colors, and the numbers they change color at.
public sealed partial class SettingsWindow
{
    private PageSpec MonitorPage() => new()
    {
        Id = SettingsPage.Monitor, Title = Loc.T("系统监控", "System monitor"), Group = FeaturesGroup,
        Icon = "M1 9H4L6 4 9 13 11 7 12 9H15",
        Words = ["CPU", "内存", "温度", "网速", "显卡", "帧率", "功耗", "memory", "temperature", "network", "GPU", "frame rate", "power"],
        Feature = SettingsPage.Monitor,
        Keeps = Loc.T("恢复默认不会卸载 PawnIO 或停用传感器服务。", "PawnIO stays installed and the sensor service stays on."),
        Entered = MonitorEntered, Left = MonitorLeft,
        Sections =
        [
            new() { Id = "compact", Title = Loc.T("收起时", "Collapsed"), Words = ["网速", "CPU", "内存", "network"], Rows = MonitorCompactRows() },
            new() { Id = "expanded", Title = Loc.T("展开时", "Expanded"), Rows = MonitorExpandedRows() },
            new() { Id = "source", Title = Loc.T("来源", "Sources"), Words = ["显卡", "流量", "占用率不对", "通用", "general"], Rows = MonitorSourceRows() },
            new() { Id = "temp", Title = Loc.T("温度", "Temperatures"), Words = ["温度", "PawnIO", "功耗", "增强传感器", "enhanced sensors"], Rows = MonitorSensorRows() },
            new() { Id = "color", Title = Loc.T("颜色", "Colors"), Rows = MonitorColorRows() },
            new()
            {
                Id = "levels", Title = Loc.T("预警", "Levels"), Words = ["温度", "变黄", "变红", "阈值", "高温", "占用过高", "CPU 温度", "GPU 温度", "状态颜色", "告警", "threshold", "level colors", "warning", "critical"], Rows = MonitorLevelRows(),
                Help = () => Loc.T("读数达到预警值时变为预警颜色，达到告警值时变为告警颜色。告警值必须高于预警值，一个数值越过另一个时，另一个随之改变。\n收起时，所有读数都按这里变色；展开时，温度、显存、硬盘和点阵中的核心会变色。",
                    "A reading takes the warning color at its warning number and the critical color at its critical number. The critical number is always the higher one: moved past each other, the other follows.\nCollapsed, every reading changes color; expanded, the temperatures, the graphics memory, the drives and the dot matrix's cores do.")
            },
            PanelSize(DeckPage.Monitor),
        ]
    };

    private void MonitorEntered() { _refreshSensors = LookAtMonitor; LookAtMonitor(); }
    private void MonitorLeft() { _refreshSensors = null; _monitorLook++; _later.Clear(); }

    // Parts of the page that take a while to make, made once it stands: a few at a time between frames, so opening the page never holds
    // the window. Each fades into the room kept for it.
    private readonly Queue<Action> _later = new();
    private void Later(FrameworkElement part, Action make)
    {
        _later.Enqueue(() =>
        {
            using (OwnFonts()) make();
            if (Soft.Enabled) part.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Soft.Quick)) { FillBehavior = FillBehavior.Stop });
        });
        if (_later.Count == 1) Dispatcher.BeginInvoke(DispatcherPriority.Background, MakeLater);
    }
    private void MakeLater()
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 8 && _later.TryDequeue(out var make)) make();
        if (_later.Count > 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, MakeLater);
    }
    // A row's control made that way.
    private RowControl Later(Func<RowControl> make)
    {
        var room = new Grid { MinHeight = 32 }; Action? update = null;
        Later(room, () => { var made = make(); room.Children.Add(made.Element); update = made.Update; update?.Invoke(); });
        return new(room, () => update?.Invoke());
    }

    // What the page says about this computer, asked off the window's thread each time the page opens or the window comes back to the
    // front. The rows show what was found last until the new answers are in; an answer that comes after the page is left is dropped.
    // Null: not asked yet.
    private int _monitorLook;
    private static List<GpuFound>? _adapters;
    private static (string? PawnIo, bool Service)? _sensors;    // PawnIO's version (null: not installed, empty: unknown), and whether the sensor service is installed
    private static IReadOnlyList<SensorStop> _sensorStops = [];
    private static Native.FrameAccess? _frameAccess;
    private void LookAtMonitor() => _ = LookAtMonitorAsync(++_monitorLook);
    private async Task LookAtMonitorAsync(int look)
    {
        // The monitor's own adapters are used while it reads them.
        bool list = _app.Monitor?.Latest?.Gpus is not { Count: > 0 };
        var (sensors, stops, access, adapters) = await Task.Run(() => ((Native.SensorSetup.PawnIoVersion, Native.SensorSetup.ServiceInstalled), Native.SensorGuard.Stops, Native.FramePermission.Current(),
            !list ? null : Native.GpuAdapters.Read().Adapters.Values.Where(adapter => !adapter.Software).OrderBy(adapter => GpuReadings.Rank(adapter.Kind)).ThenBy(adapter => adapter.Name, StringComparer.Ordinal)
                .Select(adapter => new GpuFound(adapter.Key, adapter.LegacyKey, adapter.Name, adapter.Luid, adapter.Kind, false)).ToList()));
        if (look != _monitorLook) return;
        bool changed = _sensors != sensors || _frameAccess != access || !_sensorStops.SequenceEqual(stops) || adapters is not null && (_adapters is null || !_adapters.SequenceEqual(adapters));
        _sensors = sensors; _sensorStops = stops; _frameAccess = access; _adapters = adapters ?? _adapters;
        if (sensors.PawnIoVersion is null) _uninstallFailure = null; else _installFailure = null;
        if (changed) RefreshRows();
        if (!sensors.ServiceInstalled || sensors.PawnIoVersion is null) { _sensorReading = null; return; }
        // The service answers last, as it may have to start first.
        SensorReport? report = null;
        try { report = await Task.Run(Native.SensorClient.ReadOnce); } catch (Exception ex) when (ex is not OutOfMemoryException) { Native.MonitorLog.Note("sensor service", ex); }
        if (look != _monitorLook) return;
        var said = ReadingText(report);
        if (_sensorReading != said) { _sensorReading = said; RefreshRows(); }
    }

    // A row about the expanded page: while it is changed here the panel shows the page, as with the page's size.
    private RowSpec OnMonitorPage(RowSpec row)
    {
        var make = row.Control!;
        row.Control = spec => KeepPreviewOn(make(spec));
        // A restored row changes without its own control, and leaves the panel as it is.
        return NeedsPanel(row, DeckPage.Monitor).After(() => { if (Keyboard.FocusedElement is DependencyObject at && (bool)at.GetValue(PreviewControlProperty)) ShowMonitorPage(); });
    }
    private void ShowMonitorPage()
    {
        if (!DeckPages.Shown(S, DeckPage.Monitor)) return;
        _preview = true; _app.PreviewDeck.Preview(true); _app.PreviewDeck.SelectPage(DeckPage.Monitor, remember: false);
    }

    // ---- Sources ----
    // The graphics adapter shown, on the page and in the collapsed readings alike. The name is kept for while it is not connected.
    private sealed record PickedGpu(string? Key, string? Name);
    private sealed record GpuFound(string Key, string LegacyKey, string? Name, ulong Luid, GpuKind Kind, bool NoReadings);
    // The adapters the monitor reads, or while it reads none those DXGI lists; null until either is known.
    private List<GpuFound>? GpusFound() => _app.Monitor?.Latest?.Gpus is { Count: > 0 } read
        ? [.. read.Select(gpu => new GpuFound(gpu.Key, gpu.LegacyKey, gpu.Name, gpu.Luid, gpu.Kind, gpu.NoReadings))] : _adapters;
    // Where the chosen adapter is among those found; -1 while it is not connected. Another card of the same model is never taken for it
    // (GpuChoice.Find).
    private int ChosenGpu(List<GpuFound> found) =>
        S.MonitorGpu is { } saved ? GpuChoice.Find(found, gpu => (gpu.Key, gpu.LegacyKey, gpu.Name, gpu.Luid), saved, S.MonitorGpuName) : -1;
    private (PickedGpu Value, string Name)[] GpuChoices()
    {
        var known = GpusFound(); var found = known ?? []; int chosen = ChosenGpu(found); var now = new PickedGpu(S.MonitorGpu, S.MonitorGpuName);
        var options = new List<(PickedGpu, string)> { (new(null, null), Loc.T("自动", "Auto")) };
        // An adapter without readings at the moment stays in the list, marked, and so does a chosen one that is not connected.
        for (int i = 0; i < found.Count; i++)
            options.Add((i == chosen ? now : new(found[i].Key, found[i].Name), GpuChoice.Describe(found[i].Name, found[i].Kind) + (found[i].NoReadings ? Loc.T("（暂无读数）", " (no reading)") : "")));
        if (S.MonitorGpu is not null && chosen < 0) options.Add((now, (S.MonitorGpuName ?? "GPU") + (known is null ? "" : Loc.T("（未连接）", " (not connected)"))));
        return [.. options];
    }
    private List<RowSpec> MonitorSourceRows() =>
    [
        ListRow("gpu", Loc.T("显卡", "GPU"), GpuChoices, Bind<PickedGpu>(s => new(s.MonitorGpu, s.MonitorGpuName), (s, gpu) => { s.MonitorGpu = gpu.Key; s.MonitorGpuName = gpu.Name; }))
            // The open page and the collapsed readings show the new adapter at once.
            .After(() => _app.Monitor?.ShowGpuChoice())
            .Message(() => S.MonitorGpu is not null && GpusFound() is { } found && ChosenGpu(found) < 0 ? new(Loc.T("已选择的显卡未连接，暂按“自动”显示。", "The chosen GPU is not connected; Auto is shown meanwhile."), MessageKind.Caution) : null)
            .Help(Loc.T("自动：优先显示独显，有多块独显时显示显存最大的一块；没有独显时显示占用最高的一块。选定后不随占用切换。\n在展开页中，也可以点击 GPU 读数切换显卡。",
                "Auto: prefers the discrete GPU, and with several, the one with the most memory; without one, the busiest. It does not switch as the load changes.\nOn the expanded page, clicking the GPU's reading switches GPUs too."))
            .Words("显示器适配器", "独显", "核显", "graphics card", "adapter"),
        ChoiceRow("gpuUsage", Loc.T("显卡占用率", "GPU usage"), [(GpuUsageSource.Driver, Loc.T("显卡驱动", "GPU driver")), (GpuUsageSource.Windows, "Windows")], s => s.MonitorGpuUsage, (s, v) => s.MonitorGpuUsage = v)
            .Help(Loc.T("显卡驱动：与 nvidia-smi、HWiNFO 一致；驱动没有读数时使用 Windows。\nWindows：与任务管理器一致，驱动读数不正确时选择。",
                "GPU driver: matches nvidia-smi and HWiNFO; Windows is used where the driver gives no reading.\nWindows: matches Task Manager; choose it when the driver's reading is wrong."))
            .Words("占用率不对", "任务管理器", "task manager"),
        KeepsPreview(ChoiceRow("showFree", Loc.T("容量显示", "Capacity"), [(false, Loc.T("已用", "Used")), (true, Loc.T("剩余", "Free"))], s => s.MonitorShowFree, (s, v) => s.MonitorShowFree = v))
            .Help(Loc.T("内存和硬盘显示已用还是剩余的容量，收起与展开时都适用。", "Whether memory and the drives show what is used or what is free, collapsed and expanded."))
            .Words("内存与硬盘", "剩余空间", "memory and drives", "free space"),
        ChoiceRow("traffic", Loc.T("累计流量的统计时长", "Traffic total period"),
            [(TrafficPeriod.Today, Loc.T("今天", "Today")), (TrafficPeriod.Day, Loc.T("最近 24 小时", "Last 24 hours")), (TrafficPeriod.Week, Loc.T("最近 7 天", "Last 7 days")), (TrafficPeriod.Month, Loc.T("最近 30 天", "Last 30 days"))], s => s.MonitorTrafficPeriod, (s, v) => s.MonitorTrafficPeriod = v)
            .Help(Loc.T("与 Windows 流量统计一致，最近的流量稍后计入。今天从 0 点算起。", "Matches Windows' data usage; recent traffic is counted a little later. Today counts from midnight."))
            .Words("总流量", "累计下载", "累计上传", "流量统计时长", "data usage"),
    ];
    // Pressing the row's control leaves the panel as it is while it shows the page.
    private static RowSpec KeepsPreview(RowSpec row) { var make = row.Control!; row.Control = spec => KeepPreviewOn(make(spec)); return row; }

    // ---- Colors ----
    private static MonitorPalette BasePalette(DeckSettings s) => s.MonitorPalette == MonitorPalette.Custom ? s.MonitorCustomColors.Base : s.MonitorPalette;
    private List<RowSpec> MonitorColorRows()
    {
        string schemes = Loc.T("读数配色", "Color scheme");
        (MonitorPalette, string)[] palettes = [.. new[] { MonitorPalette.Theme, MonitorPalette.Sea, MonitorPalette.Graphite, MonitorPalette.Warm }.Select(palette => (palette, MonitorColors.Name(palette)))];
        // The colors set one by one are kept apart from the scheme they stand over, so either can be restored alone.
        void Choose(MonitorPalette palette)
        {
            if (palette == S.MonitorPalette || palette == MonitorPalette.Custom) { RefreshRows(); return; }
            Change(s => { s.MonitorPalette = palette; s.MonitorCustomColors = new() { Base = palette }; }); ShowMonitorPage();
        }
        return
        [
            new RowSpec("mxPalette", schemes)
            {
                Value = Bind(BasePalette, (s, palette) => { if (s.MonitorPalette == MonitorPalette.Custom) s.MonitorCustomColors.Base = palette; else { s.MonitorPalette = palette; s.MonitorCustomColors = new() { Base = palette }; } }),
                OptionText = now => MonitorColors.Name((MonitorPalette)now!), OptionWords = [.. palettes.Select(palette => palette.Item2)],
                Control = _ =>
                {
                    // None is chosen while single colors are set over a scheme; the list says so.
                    var (segments, showSegments) = Segments(schemes, palettes, Choose);
                    var (list, showList) = DropDown(schemes, () => S.MonitorPalette == MonitorPalette.Custom ? [.. palettes, (MonitorPalette.Custom, MonitorColors.Name(MonitorPalette.Custom))] : palettes, Choose);
                    list.Visibility = Visibility.Collapsed; list.HorizontalAlignment = HorizontalAlignment.Right;
                    var both = KeepPreview(new Grid()); both.Children.Add(segments); both.Children.Add(list);
                    return new(both, () => { showSegments(S.MonitorPalette); showList(S.MonitorPalette); }, Fit: new("palette", segments, list));
                }
            }.Help(Loc.T("用于收起时和展开时的读数。选择一种配色时，单独设置的颜色随之清除。", "Colors the readings, collapsed and expanded. Choosing a scheme clears the colors set one by one."))
                .Words("快捷预设", "颜色预设", "主题", "presets", "palette", "theme"),
            new RowSpec("mxColors", Loc.T("单独设置各项颜色", "Colors one by one"))
            {
                Value = Bind<MonitorCustomColors?>(s => s.MonitorPalette == MonitorPalette.Custom && s.MonitorCustomColors.Changed ? s.MonitorCustomColors : null, (s, colors) =>
                {
                    var under = BasePalette(s);
                    if (colors is null) { s.MonitorPalette = under; s.MonitorCustomColors = new() { Base = under }; return; }
                    s.MonitorCustomColors = colors.Copy(); s.MonitorCustomColors.Base = under; s.MonitorPalette = MonitorPalette.Custom;
                })
            }.Body(MonitorRoleColors, follows: true).DefaultText(Loc.T("跟随读数配色", "As the scheme"))
                .Now(() => { int count = Enum.GetValues<MonitorRole>().Count(role => OwnColor(role) is not null); return Loc.T($"{count} 项", count == 1 ? "1 color" : $"{count} colors"); })
                .Words([.. Enum.GetValues<MonitorRole>().Select(RoleName), "各项颜色", "reading colors"]),
        ];
    }
    private string? OwnColor(MonitorRole role) => S.MonitorPalette == MonitorPalette.Custom ? S.MonitorCustomColors.Get(role) : null;

    // A color for each reading, as the panel draws it; the picker's "默认" returns it to the scheme's.
    private WrapPanel MonitorRoleColors()
    {
        var cells = KeepPreview(new WrapPanel { ItemWidth = Loc.IsEnglish ? 168 : 138, Margin = new Thickness(0, 2, 0, 2) });
        foreach (var role in Enum.GetValues<MonitorRole>())
        {
            string name = RoleName(role); string Shown() => RoleColor(MonitorThemeColors.For(S), role);
            var button = ColorButton(Loc.T($"{name}颜色", $"{name} color"), () => (OwnColor(role) ?? Shown(), OwnColor(role) is null), value => { Change(s => SetSchemeColor(s, role, value.Length > 0 ? value : null)); ShowMonitorPage(); });
            var label = TextLine(name, 12.5); label.VerticalAlignment = VerticalAlignment.Center; label.Margin = new Thickness(8, 0, 0, 0);
            var cell = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Margin = new Thickness(0, 4, 0, 4), ToolTip = RoleHelp(role) };
            cell.Children.Add(button); cell.Children.Add(label); cells.Children.Add(cell);
            _live.Add(() => { string color = Shown(); button.Foreground = UI.Brush(color); AutomationProperties.SetHelpText(button, color + (OwnColor(role) is null ? Loc.T("（默认）", " (default)") : "")); });
        }
        return cells;
    }
    // A round color that opens the picker. now: the color it starts from, and whether that is the default.
    private Button ColorButton(string name, Func<(string Color, bool Default)> now, Action<string> choose)
    {
        var button = new Button { Style = (Style)FindResource("SettingsColorButton") }; AutomationProperties.SetName(button, name);
        var popup = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        button.Click += (_, _) => { using (OwnFonts()) { var (color, standard) = now(); popup.Child = ColorPicker(color, standard, value => { popup.IsOpen = false; PopupMotion.AfterClose(() => choose(value)); }); } };
        TogglePopup(button, popup);
        return button;
    }

    // Changing a color of a scheme makes the colors the user's own, starting from that scheme; null returns a color to the scheme's,
    // and with none changed the scheme is chosen again.
    private static void SetSchemeColor(DeckSettings settings, MonitorRole role, string? color)
    {
        if (settings.MonitorPalette != MonitorPalette.Custom) settings.MonitorCustomColors = new() { Base = settings.MonitorPalette };
        settings.MonitorCustomColors.Set(role, color);
        settings.MonitorPalette = settings.MonitorCustomColors.Changed ? MonitorPalette.Custom : settings.MonitorCustomColors.Base;
    }
    // A role's color as drawn: power and the battery by the theme's power style, which the custom scheme's own colors replace.
    private static string RoleColor(MonitorColors colors, MonitorRole role) => role switch
    {
        MonitorRole.Power => PowerStyle.For(colors).Draw, MonitorRole.Battery => PowerStyle.For(colors).Normal, _ => colors[role]
    };
    private static string RoleName(MonitorRole role) => role switch
    {
        MonitorRole.Efficiency => Loc.T("能效核", "Efficiency cores"), MonitorRole.Memory => Loc.T("内存", "Memory"), MonitorRole.Gpu => "GPU",
        MonitorRole.Download => Loc.T("下载", "Download"), MonitorRole.Upload => Loc.T("上传", "Upload"), MonitorRole.Storage => Loc.T("硬盘", "Drives"),
        MonitorRole.Power => Loc.T("整机功耗", "System power"), MonitorRole.Battery => Loc.T("本机电池", "Battery"), MonitorRole.Frames => Loc.T("帧率", "Frame rate"), _ => "CPU"
    };
    // Only CPU and the efficiency cores say where they show, as both color the core columns; the others' names say it.
    private static string? RoleHelp(MonitorRole role) => role switch
    {
        MonitorRole.Cpu => Loc.T("CPU 读数与核心柱中性能核的颜色。", "The color of the CPU readings and of the performance cores in the core columns."),
        MonitorRole.Efficiency => Loc.T("核心柱中能效核的颜色。", "The color of the efficiency cores in the core columns."),
        _ => null
    };
}
