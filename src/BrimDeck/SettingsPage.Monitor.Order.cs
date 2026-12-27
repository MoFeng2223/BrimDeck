using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// "展开时" on the monitor's page: how the expanded page is laid out, and, while it keeps to an order, what it shows and a picture of it
// with a card for each part it keeps together (ExpandedMonitor.Blocks: CPU and GPU, memory with the network, the frame rate, the
// drives, power), stacked as the page stacks them. Dragging a card, or the arrow keys on it, moves that part on the page. The process
// list is drawn beside or under them and does not move: the page's size places it. The free arrangement is SettingsPage.Monitor.Grid.
public sealed partial class SettingsWindow
{
    private const double SketchGap = 8;

    private List<RowSpec> MonitorExpandedRows()
    {
        static bool Ordered(DeckSettings s) => !s.ExpandedCustomCards;
        string free = Loc.T("“[排版方式]”当前为“自由排布”", "The [layout] is Free now"), ordered = Loc.T("“[排版方式]”当前为“按顺序排列”", "The [layout] is In order now");
        return
        [
            OnMonitorPage(ChoiceRow("mxMode", Loc.T("排版方式", "Layout"), [(false, Loc.T("按顺序排列", "In order")), (true, Loc.T("自由排布", "Free"))], s => s.ExpandedCustomCards, (s, custom) => s.ExpandedCustomCards = custom))
                .Help(Loc.T("按顺序排列：选择要显示的内容，再拖动预览图调整位置。\n自由排布：在网格中拖动方块，自己决定位置和大小。", "In order: choose what shows, then drag the picture's parts into place.\nFree: drag tiles on a grid and decide where each stands and how large it is."))
                .Words("网格", "布局", "自定义", "仅调顺序", "网格布局", "grid", "custom", "reorder"),
            NeedsPanel(new RowSpec("mxItems", Loc.T("显示的内容", "What shows"))
            {
                Value = Bind<List<ExpandedItem>>(s => [.. ExpandedMonitor.Order.Where(item => ExpandedOf(s, item).Visible)], (s, items) => s.ExpandedReadings = [.. ExpandedMonitor.Normalize(s.ExpandedReadings).Select(reading => { reading.Visible = items.Contains(reading.Item); return reading; })])
            }, DeckPage.Monitor).Body(ExpandedChecks, follows: true).DefaultText(Loc.T("除帧率外全部显示", "All but the frame rate")).Now(() => { int count = ExpandedMonitor.Shown(S.ExpandedReadings).Count; return Loc.T($"{count} 项", count == 1 ? "1 item" : $"{count} items"); })
                .ShowIf(Ordered, "mxMode", free)
                .Message(() => ExpandedMonitor.Shown(S.ExpandedReadings).Count == 0 ? new(Loc.T("没有选择任何内容，展开后会显示提示。", "Nothing is chosen; the expanded page says so."))
                    : ExpandedOf(S, ExpandedItem.Frames).Visible && !FramesAskedAbove ? FrameMessage() : null)
                .Words([.. ExpandedMonitor.Order.Select(ExpandedName)]),
            NeedsPanel(new RowSpec("mxRows", Loc.T("排列位置", "Order on the page"))
            {
                Value = Bind<List<ExpandedItem>>(s => [.. ExpandedMonitor.Normalize(s.ExpandedReadings).Select(reading => reading.Item).Where(item => item != ExpandedItem.Processes)],
                    (s, order) => s.ExpandedReadings = ExpandedMonitor.Normalize(order.Append(ExpandedItem.Processes).Select(item => ExpandedOf(s, item))))
            }, DeckPage.Monitor).Body(ExpandedSketch, follows: true).DefaultText(Loc.T("初始顺序", "The first order")).Now(() => Loc.T("自定义顺序", "Your order"))
                .ShowIf(Ordered, "mxMode", free)
                .Help(Loc.T("直接拖动图中的内容。内存与网络可以上下调换，下载与上传可以左右调换；拖动左侧的六个点，移动整块。进程列表的位置由面板大小决定，不能拖动，放不下时不显示。图中的数值为示例。",
                    "Drag the parts of the picture. Memory and the network change places up and down, the download and the upload side by side; the six dots at the left move the whole block. The panel's size places the process list, which does not move and is left out where it has no room. The figures are examples."))
                .Words("顺序", "预览", "页面顺序", "order", "preview"),
            NeedsPanel(new RowSpec("mxGrid", Loc.T("页面排布", "Page layout"))
            {
                Value = Bind<List<ExpandedGridTile>?>(s => s.ExpandedGridTiles, (s, tiles) => s.ExpandedGridTiles = tiles is null ? null : [.. tiles])
            }, DeckPage.Monitor).Body(MonitorGridEditor, follows: true).DefaultText(Loc.T("初始排布", "The first layout")).Now(() => Loc.T("自定义排布", "Your layout"))
                .ShowIf(s => s.ExpandedCustomCards, "mxMode", ordered)
                .Message(() => !FramesAskedAbove && GridTiles().Any(tile => tile.Item == ExpandedItem.Frames) ? FrameMessage() : null)
                .Help(Loc.T("拖动方块移动位置，可以放到任意空格；拖动边缘的把手调整大小；单击右上角的叉号移出网格。放到已有方块上时，原来的方块会让到旁边或下方。CPU 和 GPU 占一行时显示总占用，占两行以上时显示各核心或各引擎。内存、下载和上传可以占两行。图中的数值为示例。",
                    "Drag a tile to any free cells, drag the handles on its edges to resize it, and click the cross at its top right to remove it. A tile dropped on another moves that one beside or below. A CPU or GPU tile one row high shows total usage; two rows or more show each core or engine. Memory, the download and the upload can take two rows. The figures are examples."))
                .Words("网格", "网格布局", "自定义布局", "grid"),
            KeepsPreview(ChoiceRow("cores", Loc.T("核心显示", "Cores"), [(CoreDisplay.Auto, Loc.T("自动", "Auto")), (CoreDisplay.Columns, Loc.T("柱状", "Columns")), (CoreDisplay.Matrix, Loc.T("点阵", "Dot matrix"))], s => s.CoreDisplay, (s, v) => s.CoreDisplay = v))
                // The collapsed core columns are drawn by it too.
                .Need(s => s.MonitorPage || s.NotchMonitor && (CompactMonitor.Visible(s.CompactReadings) & CompactMonitorItems.Columns) != 0, InPanel(DeckPage.Monitor),
                    Loc.T("需要先开启系统监控的“[展开时]”，或在收起时显示[核心柱|mxOrder]", "Turn on System monitor for [Expanded] first, or show the [core columns|mxOrder] while collapsed"))
                .Help(Loc.T("自动：核心较少时用柱状，柱子多到看不清时用点阵。收起时的核心柱也按此显示。", "Auto: columns while there are few cores, the dot matrix when there are too many columns to read. The collapsed core columns follow it too."))
                .Words("柱状", "点阵", "columns", "matrix"),
            CoreColumnsRow(),
        ];
    }
    // Permission to read the frame rate is asked for once on the page: under the collapsed readings where they show it too, unless
    // those are switched off and say nothing.
    private bool FramesAskedAbove => Reading(S, CompactMonitorItems.Frames).Visible && Blocked(_rows["mxOrder"]) is null;

    private RowSpec CoreColumnsRow()
    {
        string title = Loc.T("点阵每行核心数", "Cores per matrix row"), auto = Loc.T("自动", "Auto");
        return ShowsOnMonitorPage(new RowSpec("coreCols", title)
        {
            Value = Bind(s => s.CoreMatrixColumns, (s, v) => s.CoreMatrixColumns = v), OptionText = now => now is 0 ? auto : Loc.T($"{now} 个", $"{now}"),
            Control = row => ScaleControl(title, 0, CoreMatrix.MaxPreferredColumns, 1, Loc.T("个", ""), () => S.CoreMatrixColumns, value => SetRow(row, (int)Math.Round(value)), words: () => S.CoreMatrixColumns == 0 ? auto : null)
        }).Under().Need(s => s.CoreDisplay != CoreDisplay.Columns, "cores", Loc.T("[柱状]显示时没有点阵", "There is no matrix while the cores are [columns]"))
            .Help(Loc.T("0 为自动。空间不足时自动排列，保留保存的设置。", "0 is automatic. Where there is too little room the cores arrange themselves, and the choice is kept."));
    }

    // ---- What shows ----
    private WrapPanel ExpandedChecks()
    {
        var checks = KeepPreview(new WrapPanel { Margin = new Thickness(0, 2, -18, 2) });
        foreach (var item in ExpandedMonitor.Order)
        {
            string name = ExpandedName(item); var role = ExpandedRole(item);
            var dot = new Ellipse { Width = 8, Height = 8 }; var words = TextLine(name, 12.5);
            var check = new CheckBox { Style = (Style)FindResource("SettingsCheck"), Content = new MarkedLine(dot, words, 6), VerticalContentAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0, 2, 18, 2), ToolTip = ExpandedHelp(item) };
            AutomationProperties.SetName(check, Loc.T("展开时显示 ", "Show when expanded: ") + name); AutomationProperties.SetHelpText(check, ExpandedHelp(item));
            bool filling = false;
            void Set(bool on)
            {
                if (filling) return;
                Change(s => { var list = ExpandedMonitor.Normalize(s.ExpandedReadings); list.First(reading => reading.Item == item).Visible = on; s.ExpandedReadings = list; }); ShowMonitorPage();
                // Only a frame rate the user turns on asks for permission.
                if (on && item == ExpandedItem.Frames) AskFrameAccess();
            }
            check.Checked += (_, _) => Set(true); check.Unchecked += (_, _) => Set(false);
            _live.Add(() => { filling = true; check.IsChecked = ExpandedOf(S, item).Visible; filling = false; dot.Fill = UI.Brush(role is { } its ? RoleColor(MonitorThemeColors.For(S), its) : TextTertiary); });
            checks.Children.Add(check);
        }
        return checks;
    }

    private static string ExpandedName(ExpandedItem item) => item switch
    {
        ExpandedItem.Gpu => "GPU", ExpandedItem.Memory => Loc.T("内存", "Memory"), ExpandedItem.Download => Loc.T("下载", "Download"), ExpandedItem.Upload => Loc.T("上传", "Upload"),
        ExpandedItem.Frames => Loc.T("帧率", "Frame rate"), ExpandedItem.Storage => Loc.T("硬盘", "Drives"), ExpandedItem.Power => Loc.T("功耗与电池", "Power and battery"),
        ExpandedItem.Processes => Loc.T("进程列表", "Process list"), _ => "CPU"
    };

    private static string ExpandedHelp(ExpandedItem item) => item switch
    {
        ExpandedItem.Cpu => Loc.T("CPU 总占用和各核心的占用。", "Total CPU usage and each core's."),
        ExpandedItem.Gpu => Loc.T("GPU 占用和各引擎的占用。", "The GPU's usage and each engine's."),
        ExpandedItem.Memory => Loc.T("内存占用与提交量。", "Memory in use and the commit charge."),
        ExpandedItem.Download => Loc.T("下载速率。", "The download rate."),
        ExpandedItem.Upload => Loc.T("上传速率。", "The upload rate."),
        ExpandedItem.Frames => Loc.T("前台程序的帧率、程序名称和所在显示器的刷新率。首次开启时需要授权。",
            "The frame rate of the program in front, with its name and its display's refresh rate. Needs permission the first time."),
        ExpandedItem.Storage => Loc.T("不含 U 盘、移动硬盘、网络盘和光驱。", "USB, external, network and optical drives are not included."),
        ExpandedItem.Power => Loc.T("整机功耗和本机电池。", "System power and this PC's battery."),
        _ => Loc.T("按 CPU 或内存列出占用最高的应用。位置随面板大小，在右侧或下方。", "Lists the apps using the most CPU or memory. The panel's size places it, at the side or below.")
    };

    // The color an item is known by; the process list has none.
    private static MonitorRole? ExpandedRole(ExpandedItem item) => item switch
    {
        ExpandedItem.Cpu => MonitorRole.Cpu, ExpandedItem.Gpu => MonitorRole.Gpu, ExpandedItem.Memory => MonitorRole.Memory, ExpandedItem.Download => MonitorRole.Download,
        ExpandedItem.Upload => MonitorRole.Upload, ExpandedItem.Frames => MonitorRole.Frames, ExpandedItem.Storage => MonitorRole.Storage, ExpandedItem.Power => MonitorRole.Power, _ => null
    };
    private static ExpandedReading ExpandedOf(DeckSettings settings, ExpandedItem item) => settings.ExpandedReadings.First(reading => reading.Item == item);

    // The shown items of a block in the table's order, as its block in the sketch names them.
    private static string BlockName(IReadOnlyList<ExpandedItem> block, IReadOnlyList<ExpandedReading> readings)
        => string.Join(" + ", readings.Where(reading => reading.Visible && ExpandedMonitor.BlockOf(reading.Item) == block).Select(reading => ExpandedName(reading.Item)));

    // ---- The picture of the page ----
    // The least a part of the picture is high: the gauges are the tallest part of the page.
    private static double SketchHeight(ExpandedItem item) => item is ExpandedItem.Cpu or ExpandedItem.Gpu ? 92 : 42;
    private FrameworkElement SketchReading(ExpandedItem item, List<ReadingFace> faces)
    {
        var face = new ReadingFace(this, new ExpandedGridTile(item, null, 0, 0, 2, item is ExpandedItem.Cpu or ExpandedItem.Gpu ? 2 : 1)) { Height = SketchHeight(item) };
        faces.Add(face);
        return face;
    }
    // A part inside the memory and network card, on the picture's own ground, tall enough to take hold of.
    private Border SketchRow(FrameworkElement child) => new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 5), Child = child, Background = UI.Brush(Inset) };

    // Two parts side by side (or one above the other: vertical); dragging either past the middle of the other changes their places
    // (swap). As in the list of blocks, the other part makes way while the pointer is past its middle, and the dragged one settles in
    // its new place before the sketch is built again.
    // escape: where the drag leaves the pair (up or down for side by side parts, past the top or the bottom for parts one above the
    // other), it is handed on: side by side parts go back; parts one above the other that have changed places stay so, and the change
    // is handed on with the drag (pending), to be saved when the block is let go. It says whether the drag was taken; when not, it goes on
    // in the pair. starters: each part with how to start dragging it from a pointer pressed inside it, for a part inside to hand its drag
    // on to it, which says the same.
    private Grid SketchPair(FrameworkElement first, FrameworkElement second, Action swap, bool vertical = false, Func<MouseEventArgs, Action?, bool>? escape = null,
        Action<FrameworkElement, Func<MouseEventArgs, bool>>? starters = null)
    {
        var pair = new Grid { Background = Brushes.Transparent };
        // Where the press was, so a part that takes over a drag follows the pointer from there rather than from where it is now.
        Point pressed = default;
        pair.PreviewMouseLeftButtonDown += (_, e) => pressed = e.GetPosition(pair);
        if (vertical)
        {
            pair.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); pair.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SketchGap) });
            pair.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(second, 2);
        }
        else
        {
            pair.ColumnDefinitions.Add(new ColumnDefinition()); pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SketchGap) }); pair.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(second, 2);
        }
        pair.Children.Add(first); pair.Children.Add(second);
        var axis = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        var moves = new Dictionary<FrameworkElement, TranslateTransform> { [first] = new(), [second] = new() };
        first.RenderTransform = moves[first]; second.RenderTransform = moves[second];
        double Along(MouseEventArgs e) { var at = e.GetPosition(pair); return vertical ? at.Y : at.X; }
        double Size(FrameworkElement part) => vertical ? part.ActualHeight : part.ActualWidth;
        double Offset(FrameworkElement part) => (double)moves[part].GetValue(axis);
        void Place(FrameworkElement part, double offset) { moves[part].BeginAnimation(axis, null); moves[part].SetValue(axis, offset); }
        void Slide(FrameworkElement part, double to, Action? done = null)
        {
            double from = Offset(part);
            if (!Soft.Enabled || Math.Abs(from - to) < .1) { Place(part, to); done?.Invoke(); return; }
            var motion = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(Soft.Choose)) { EasingFunction = Soft.Out };
            if (done is not null) motion.Completed += (_, _) => done();
            moves[part].BeginAnimation(axis, motion);
        }
        bool settling = false;
        void Drag(FrameworkElement part, FrameworkElement other, int direction)
        {
            part.Cursor = Cursors.SizeAll;
            double start = double.NaN;
            Point down = default;
            bool past = false;
            double Reach() => Size(other) + SketchGap;
            void Stop(bool swapped)
            {
                if (double.IsNaN(start)) return;
                start = double.NaN;
                if (part.IsMouseCaptured) part.ReleaseMouseCapture();
                if (swapped)
                {
                    // The other part has made way already; the dragged one finishes its move, then the sketch is built in the new order.
                    settling = true;
                    Slide(part, direction * Reach(), swap);
                    return;
                }
                Slide(part, 0, () => Panel.SetZIndex(part, 0)); Slide(other, 0);
            }
            bool Begin(MouseEventArgs e)
            {
                if (settling) return false;
                Place(part, Offset(part)); Place(other, Offset(other));
                down = pressed; start = (vertical ? down.Y : down.X) - Offset(part); past = false; Panel.SetZIndex(part, 2);
                if (!part.CaptureMouse()) { start = double.NaN; Panel.SetZIndex(part, 0); return false; }
                if (e is not MouseButtonEventArgs) Follow(e);
                return true;
            }
            starters?.Invoke(part, Begin);
            part.MouseLeftButtonDown += (_, e) => { e.Handled = true; Begin(e); };
            void Follow(MouseEventArgs e)
            {
                var at = e.GetPosition(pair);
                bool leaves = vertical ? at.Y < -8 || at.Y > pair.ActualHeight + 8
                    : Math.Abs(at.Y - down.Y) > 6 && Math.Abs(at.Y - down.Y) > Math.Abs(at.X - down.X);
                if (escape is not null && leaves)
                {
                    // Over before it is handed on, so that losing the pointer to what takes it does not end it as let go.
                    double held = start; bool changed = vertical && past; start = double.NaN;
                    if (escape(e, changed ? swap : null))
                    {
                        if (changed) settling = true; else { Slide(part, 0, () => Panel.SetZIndex(part, 0)); Slide(other, 0); }
                        return;
                    }
                    start = held;
                }
                double moved = Along(e) - start;
                Place(part, direction > 0 ? Math.Clamp(moved, 0, Reach()) : Math.Clamp(moved, -Reach(), 0));
                bool now = Math.Abs(Offset(part)) > Reach() / 2;
                if (now != past) { past = now; Slide(other, now ? -direction * (Size(part) + SketchGap) : 0); }
            }
            part.MouseMove += (_, e) =>
            {
                if (double.IsNaN(start) || !part.IsMouseCaptured) return;
                Follow(e);
                e.Handled = true;
            };
            part.MouseLeftButtonUp += (_, e) => { if (!double.IsNaN(start)) { e.Handled = true; Stop(past); } };
            // LostMouseCapture bubbles: only the part's own loss ends its drag, not a part inside it handing its drag on.
            part.LostMouseCapture += (_, e) => { if (e.OriginalSource == part) Stop(false); };
        }
        Drag(first, second, 1); Drag(second, first, -1);
        return pair;
    }

    // The inside of the memory and network block when it shows more than one thing, as the page shows it at its usual sizes: memory
    // on a row and the network on the next (a very short page puts the two on one line, in the same order), the two rates halves of
    // the network's row. Every part is a whole row's height to take hold of. Dragged across, the two rates change sides; dragged up or
    // down, a rate takes the network's row along. Either row dragged up or down changes places with the other inside the block, and
    // dragged on out of it takes the whole block (grip), the change kept. swap: Memory to change memory and the network round,
    // Download the rates.
    private FrameworkElement MetricsInside(IReadOnlyList<ExpandedReading> readings, Action<ExpandedItem> swap, SketchGrip grip, List<ReadingFace> faces)
    {
        var shown = readings.Where(reading => reading.Visible && ExpandedMonitor.BlockOf(reading.Item)[0] == ExpandedItem.Memory).Select(reading => reading.Item).ToList();
        var rates = shown.Where(item => item != ExpandedItem.Memory).ToList();
        // A rate dragged up or down takes the network's row, which changes places with memory inside the block and, dragged on out
        // of it, takes the whole block; without memory, the rate takes the block at once.
        Func<MouseEventArgs, bool>? row = null; bool Whole(MouseEventArgs e, Action? pending) => grip.Start?.Invoke(e, pending) == true;
        FrameworkElement network = rates.Count == 1 ? SketchRow(SketchReading(rates[0], faces))
            : SketchPair(SketchRow(SketchReading(rates[0], faces)), SketchRow(SketchReading(rates[1], faces)), () => swap(ExpandedItem.Download),
                escape: (e, _) => row is not null ? row(e) : Whole(e, null));
        if (!shown.Contains(ExpandedItem.Memory)) return network;
        var memory = SketchRow(SketchReading(ExpandedItem.Memory, faces));
        void Starters(FrameworkElement part, Func<MouseEventArgs, bool> begin) { if (part == network) row = begin; }
        return shown[0] == ExpandedItem.Memory
            ? SketchPair(memory, network, () => swap(ExpandedItem.Memory), vertical: true, escape: Whole, starters: Starters)
            : SketchPair(network, memory, () => swap(ExpandedItem.Memory), vertical: true, escape: Whole, starters: Starters);
    }

    // Where the page puts the process list at the size set for it, by its own layout.
    private ExpandedList ListPlace()
    {
        double height = S.MonitorHeight; var header = PanelHeader.ForPanel(height);
        return ExpandedLayout.For(ExpandedMonitor.Shown(S.ExpandedReadings), S.MonitorWidth - 2 * header.ContentSide, height - header.Row - MainWindow.MonitorBottom(height),
            new ExpandedContent(Math.Max(1, GridDriveLetters().Length), 1), main: S.MonitorMain).List;
    }

    // The page as a picture: the shown blocks in the page's order, the process list where the page puts it. Built again when what it shows
    // changes; a drag reorders its cards in place.
    private Border ExpandedSketch()
    {
        var host = KeepPreview(new Border { CornerRadius = new CornerRadius(10), Background = UI.Brush(Inset), BorderBrush = UI.Brush(_palette.CardLine), BorderThickness = new Thickness(1), Padding = new Thickness(10, 10, 10, 10 - SketchGap), Margin = new Thickness(0, 4, 0, 6) });
        string built = ""; var faces = new List<ReadingFace>(); StackPanel? cards = null;
        void Build()
        {
            var readings = ExpandedMonitor.Normalize(S.ExpandedReadings);
            var blocks = ExpandedMonitor.BlocksIn(readings).Where(block => block[0] != ExpandedItem.Processes && BlockName(block, readings).Length > 0).ToList();
            string NameOf(IReadOnlyList<ExpandedItem> block) => BlockName(block, readings);
            bool processes = ExpandedOf(S, ExpandedItem.Processes).Visible;
            var place = processes ? ListPlace() : ExpandedList.None;
            string Key(IEnumerable<IReadOnlyList<ExpandedItem>> list) => string.Join("|", list.Select(NameOf)) + "|" + processes + place;
            string key = Key(blocks);
            if (key == built) return;
            built = key; faces.Clear();
            var grid = new Grid();
            if (blocks.Count == 0 && !processes)
            {
                var none = TextLine(Loc.T("没有选择任何内容。", "Nothing is chosen."), 12, TextTertiary);
                none.HorizontalAlignment = HorizontalAlignment.Center; none.VerticalAlignment = VerticalAlignment.Center;
                grid.Height = 64; grid.Margin = new Thickness(0, 0, 0, SketchGap); grid.Children.Add(Inked(none));
                host.Child = grid;
                return;
            }
            var stack = cards = new StackPanel();
            void Swap(ExpandedItem item) => Change(s => s.ExpandedReadings = ExpandedMonitor.Swap(s.ExpandedReadings, item));
            foreach (var block in blocks)
            {
                // Memory and the network show their parts when there is more than one, to be changed round by dragging.
                var grip = new SketchGrip(); var shown = block.Where(item => readings.Any(reading => reading.Item == item && reading.Visible)).ToList();
                bool parts = block[0] == ExpandedItem.Memory && shown.Count > 1; FrameworkElement inside;
                if (parts) inside = MetricsInside(readings, Swap, grip, faces);
                else
                {
                    var line = new UniformGridRow(16); foreach (var item in shown) line.Children.Add(SketchReading(item, faces));
                    inside = line;
                }
                stack.Children.Add(SketchBlock(block, NameOf(block), inside, parts, grip, stack, () => cards, order =>
                {
                    built = Key(order.Select(ExpandedMonitor.BlockOf));
                    Change(s => s.ExpandedReadings = ExpandedMonitor.Arrange(s.ExpandedReadings, order));
                }));
            }
            if (blocks.Count > 0) { grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.Children.Add(stack); }
            if (processes)
            {
                // The process list: dashed, as it has no fixed place; alone it takes the page, and without room it says so.
                bool side = blocks.Count > 0 && place == ExpandedList.Side, left = blocks.Count > 0 && place == ExpandedList.None;
                var list = new Grid { Margin = new Thickness(side ? SketchGap : 0, 0, 0, SketchGap), ToolTip = ExpandedHelp(ExpandedItem.Processes), ClipToBounds = true, Background = Brushes.Transparent };
                var outline = new Rectangle { RadiusX = 8, RadiusY = 8, StrokeThickness = 1, StrokeDashArray = [4, 3], Stroke = UI.Brush(_palette.InputBorder) };
                list.Children.Add(outline);
                if (left)
                {
                    var none = TextLine(Loc.T("当前面板大小放不下进程列表，增加宽度或高度后显示。", "The process list has no room at the panel's present size; it shows once the panel is wider or higher."), 12, TextSecondary);
                    none.TextWrapping = TextWrapping.Wrap; none.Margin = new Thickness(12, 9, 12, 9); list.Children.Add(none);
                }
                else
                {
                    // Beside the cards, as many rows as they leave room for, without making them higher.
                    var face = new ReadingFace(this, new ExpandedGridTile(ExpandedItem.Processes, null, 0, 0, 1, 4)) { Margin = new Thickness(10, 8, 10, 6), Height = side ? 0 : blocks.Count > 0 ? 116 : 150, VerticalAlignment = VerticalAlignment.Top };
                    faces.Add(face); list.Children.Add(face);
                    if (side) list.SizeChanged += (_, _) => face.Height = Math.Max(0, list.ActualHeight - 14);
                }
                if (side) { grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) }); Grid.SetColumn(list, 1); }
                else { foreach (var _ in Enumerable.Range(0, 2)) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Grid.SetRow(list, 1); }
                grid.Children.Add(list);
            }
            host.Child = grid;
        }
        _live.Add(() => { Build(); foreach (var face in faces) face.Show(later: true); });
        return host;
    }

    // How a part inside a block hands its drag on to the block: the block sets Start once it is made.
    // pending: a change made inside the block on the way (memory and the network changed round), saved when the block is let go.
    // Says whether it took the drag: not when it is the only block.
    private sealed class SketchGrip { public Func<MouseEventArgs, Action?, bool>? Start; }

    // A block of the picture on a card of its own, named by what it shows; parts: what is inside moves by itself. moved: the shown
    // blocks' new order (each named by its first item), after a drag or Alt+Up/Down. cards: the blocks as they stand, built again by a
    // change inside one of them.
    private Border SketchBlock(IReadOnlyList<ExpandedItem> block, string name, FrameworkElement inside, bool parts, SketchGrip grip, StackPanel stack, Func<StackPanel?> cards, Action<List<ExpandedItem>> moved)
    {
        // The six dots move the whole card; so does the rest of it, but for parts inside that move by themselves.
        var dots = Grip(TextTertiary); dots.Margin = new Thickness(8, 0, 7, 0);
        var line = new DockPanel(); DockPanel.SetDock(dots, Dock.Left); line.Children.Add(dots); line.Children.Add(inside);
        var view = new GripHandle
        {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Background = UI.Brush(_palette.Card), BorderBrush = UI.Brush(_palette.CardLine), Padding = parts ? new Thickness(0, 6, 6, 6) : new Thickness(0, 8, 14, 7),
            Margin = new Thickness(0, 0, 0, SketchGap), Child = line, Tag = block[0], Cursor = Cursors.SizeAll, Focusable = true,
            FocusVisualStyle = (Style)FindResource("SettingsFocus"), RenderTransform = new TranslateTransform()
        };
        view.MouseEnter += (_, _) => view.BorderBrush = UI.Brush(_palette.InputBorder); view.MouseLeave += (_, _) => view.BorderBrush = UI.Brush(_palette.CardLine);
        AutomationProperties.SetName(view, Loc.T($"{name}：拖动，或按 ↑、↓ 键调整顺序", $"{name}: drag, or press Up or Down, to move it"));
        List<ExpandedItem> Order() => [.. stack.Children.OfType<Border>().Select(child => (ExpandedItem)child.Tag)];

        Border[] blocks = []; double[] tops = [], heights = [];
        // A change made inside the block on its way out of it (memory and the network changed round), saved when the block is let go.
        Action? pending = null;
        int from = -1, target = -1; double grab = 0;
        void Measure()
        {
            blocks = [.. stack.Children.OfType<Border>()];
            heights = [.. blocks.Select(child => child.ActualHeight)];
            tops = new double[blocks.Length];
            for (int i = 1; i < blocks.Length; i++) tops[i] = tops[i - 1] + heights[i - 1] + SketchGap;
        }
        // The others' places with the dragged block at slot `to`.
        void Arrange(int to)
        {
            var others = blocks.Where((_, i) => i != from).ToList();
            others.Insert(to, blocks[from]);
            double y = 0;
            foreach (var other in others)
            {
                int i = Array.IndexOf(blocks, other);
                if (i != from) AnimateRow(other, y - tops[i]);
                y += heights[i] + SketchGap;
            }
        }
        void End(bool commit)
        {
            if (from < 0) return;
            int start = from, end = target; from = -1;
            var after = pending; pending = null;
            if (view.IsMouseCaptured) view.ReleaseMouseCapture();
            double shown = tops[start] + RowTransform(view).Y;
            if (commit && end != start)
            {
                var others = blocks.Where((_, i) => i != start).ToList();
                stack.Children.Remove(view); stack.Children.Insert(end, view);
                double settled = others.Take(end).Sum(other => heights[Array.IndexOf(blocks, other)] + SketchGap);
                foreach (var other in others) SetRowOffset(other, 0);
                SetRowOffset(view, shown - settled);
                // Its place and a change made inside it on the way are saved together. The change builds the sketch again.
                OnceRefreshed(() => { moved(Order()); after?.Invoke(); });
                Settle(settled);
                return;
            }
            foreach (var other in blocks) if (other != view) AnimateRow(other, 0);
            after?.Invoke();
            Settle(tops[start]);
            // Glides from where it was let go to its place, in the sketch as it stands.
            void Settle(double place)
            {
                var card = cards()?.Children.OfType<Border>().FirstOrDefault(child => Equals(child.Tag, view.Tag)) ?? view;
                Panel.SetZIndex(card, 2); SetRowOffset(card, shown - place); AnimateRow(card, 0, () => Panel.SetZIndex(card, 0));
            }
        }
        // Takes the whole block, pressed on it or carried on from a part inside it (grip). Held where it was pressed: a part that hands
        // its drag on after the pointer has moved, the block jumps to the pointer and follows it, rather than trailing behind.
        double press = 0;
        view.PreviewMouseLeftButtonDown += (_, e) => press = e.GetPosition(stack).Y;
        bool Begin(MouseEventArgs e)
        {
            Measure();
            from = target = Array.IndexOf(blocks, view);
            if (from < 0 || blocks.Length < 2) { from = -1; return false; }
            grab = press - tops[from] - RowTransform(view).Y;
            view.Focus(); Panel.SetZIndex(view, 2);
            if (view.CaptureMouse()) return true;
            from = -1; Panel.SetZIndex(view, 0); return false;
        }
        grip.Start = (e, change) => { if (!Begin(e)) return false; pending = change; Follow(e); return true; };
        view.MouseLeftButtonDown += (_, e) => { Begin(e); e.Handled = true; };
        void Follow(MouseEventArgs e)
        {
            if (from < 0 || !view.IsMouseCaptured) return;
            double top = Math.Clamp(e.GetPosition(stack).Y - grab, 0, tops[^1] + heights[^1] - heights[from]);
            SetRowOffset(view, top - tops[from]);
            // A block above stays above until the dragged block's top passes its middle; a block below moves above once the dragged
            // block's bottom passes its middle. (Their middles alone kept a tall block from ever passing a short last one.)
            int to = Enumerable.Range(0, blocks.Length).Count(i => i < from ? top >= tops[i] + heights[i] / 2 : i > from && top + heights[from] > tops[i] + heights[i] / 2);
            if (to != target) { target = to; Arrange(to); }
        }
        view.MouseMove += (_, e) => Follow(e);
        view.MouseLeftButtonUp += (_, e) => { if (from >= 0) { End(true); e.Handled = true; } };
        // LostMouseCapture bubbles: a part inside handing its drag on to the block loses the capture to it, and that must not end the
        // block's drag that has just begun. Only the block's own loss ends it.
        view.LostMouseCapture += (_, e) => { if (e.OriginalSource == view) End(false); };
        view.KeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is not (Key.Up or Key.Down) || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Alt) || from >= 0) return;
            e.Handled = true;
            int at = stack.Children.IndexOf(view), to = at + (key == Key.Up ? -1 : 1);
            if (to < 0 || to >= stack.Children.Count) return;
            // The two cards glide to each other's place.
            var other = (Border)stack.Children[to]; double mine = view.ActualHeight + SketchGap, theirs = other.ActualHeight + SketchGap;
            stack.Children.Remove(view); stack.Children.Insert(to, view);
            view.Focus();
            SetRowOffset(view, to > at ? -theirs : theirs); AnimateRow(view, 0); SetRowOffset(other, to > at ? mine : -mine); AnimateRow(other, 0);
            moved(Order());
        };
        return view;
    }
}

// Children side by side at one width, gap apart.
internal sealed class UniformGridRow(double gap) : Panel
{
    private double Share(double width) => double.IsFinite(width) ? Math.Max(0, (width - gap * (InternalChildren.Count - 1)) / Math.Max(1, InternalChildren.Count)) : double.PositiveInfinity;
    protected override Size MeasureOverride(Size available)
    {
        double width = 0, height = 0;
        foreach (UIElement child in InternalChildren) { child.Measure(new Size(Share(available.Width), available.Height)); width += child.DesiredSize.Width; height = Math.Max(height, child.DesiredSize.Height); }
        return new(double.IsFinite(available.Width) ? available.Width : width + gap * Math.Max(0, InternalChildren.Count - 1), height);
    }
    protected override Size ArrangeOverride(Size final)
    {
        double share = Share(final.Width), x = 0;
        foreach (UIElement child in InternalChildren) { child.Arrange(new Rect(x, 0, share, final.Height)); x += share + gap; }
        return final;
    }
}
