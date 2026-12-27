using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// "预警" on the monitor's page: the colors every reading takes at its warning and its critical number, and for each kind of reading
// the two numbers and colors of its own (MonitorLimits).
public sealed partial class SettingsWindow
{
    private const string Yellow = "#F6CF65", Orange = "#EDA067", Red = "#EC4141", Rose = "#D16BA5";
    private static (string Color, string Name)[] LevelColors =>
        [(Yellow, Loc.T("黄色", "Yellow")), (Orange, Loc.T("橙色", "Orange")), (Red, Loc.T("红色", "Red")), (Rose, Loc.T("玫红色", "Rose"))];
    private static string LevelName(bool critical) => critical ? Loc.T("告警", "Critical") : Loc.T("预警", "Warning");
    // As the panel draws them, on the panel theme in use.
    private string LevelShown(bool critical, string? own = null) => own is not null ? PanelTheme.Readable(own, PanelThemes.LevelContrast) : critical ? MonitorThemeColors.Critical(S) : MonitorThemeColors.Warning(S);

    // The kinds, each with its row's name, its unit and what its row explains.
    private static (MonitorLimit Kind, string Id, string Title, string Unit, string? Help, string[] Words)[] LimitKinds =>
    [
        (MonitorLimit.Cpu, "cpu", Loc.T("CPU 占用", "CPU usage"), "%", null, []),
        (MonitorLimit.CpuTemperature, "cpuT", Loc.T("CPU 温度", "CPU temperature"), "°C", Loc.T("处理器的正常温度因型号而异，可以按自己的电脑调整。", "What is normal differs from one processor to another; set it to suit yours."), ["高温", "heat"]),
        (MonitorLimit.Gpu, "gpu", Loc.T("GPU 占用", "GPU usage"), "%", null, ["显卡", "引擎", "engines"]),
        (MonitorLimit.GpuTemperature, "gpuT", Loc.T("GPU 温度", "GPU temperature"), "°C", null, ["显卡", "高温", "heat"]),
        (MonitorLimit.Vram, "vram", Loc.T("显存占用", "Graphics memory"), "%", null, ["VRAM"]),
        (MonitorLimit.Memory, "mem", Loc.T("内存占用", "Memory usage"), "%", Loc.T($"按已用内存和内存提交量中较高的一项判断。没有修改时，提交量单独按 {MemorySample.ElevatedCommit * 100:0}% 和 {MemorySample.CriticalCommit * 100:0}% 判断。",
            $"Goes by the higher of the memory in use and the commit charge. Until changed, the commit charge goes by {MemorySample.ElevatedCommit * 100:0}% and {MemorySample.CriticalCommit * 100:0}%."), ["提交量", "commit"]),
        (MonitorLimit.Storage, "disk", Loc.T("硬盘占用", "Drive usage"), "%", Loc.T("已用空间与读写利用率都按这组数值判断。", "The space in use and the active time both go by these numbers."), ["利用率", "空间", "active time"]),
        (MonitorLimit.StorageTemperature, "diskT", Loc.T("硬盘温度", "Drive temperature"), "°C", Loc.T("没有修改时，优先使用硬盘自身提供的温度上限。", "Until changed, a drive that gives its own limits goes by those."), ["高温", "heat"]),
        (MonitorLimit.Download, "down", Loc.T("下载速度", "Download speed"), "MB/s", null, ["网速", "network"]),
        (MonitorLimit.Upload, "up", Loc.T("上传速度", "Upload speed"), "MB/s", null, ["网速", "network"]),
    ];

    private List<RowSpec> MonitorLevelRows()
    {
        RowSpec Shared(string id, string title, bool critical, (string, string)[] choices, Func<DeckSettings, string?> get, Action<DeckSettings, string?> set)
        {
            string theme = critical ? PanelTheme.CriticalDefault : PanelTheme.WarningDefault;
            // The theme's own color, picked again, is the theme's again.
            return HexColorRow(id, title, [("", critical ? Loc.T("主题的告警色", "The theme's critical color") : Loc.T("主题的预警色", "The theme's warning color"), () => UI.Brush(PanelTheme.Readable(critical ? PanelTheme.CriticalDefault : PanelTheme.WarningDefault, PanelThemes.LevelContrast))),
                    .. choices.Select(choice => (choice.Item1, choice.Item2, (Func<Brush>)(() => UI.Brush(LevelShown(critical, choice.Item1)))))],
                Bind<string>(s => get(s) ?? "", (s, color) => set(s, color.Length == 0 || string.Equals(color, theme, StringComparison.OrdinalIgnoreCase) ? null : color)), theme)
                .Help(Loc.T("下面没有单独选择颜色的各项使用这个颜色。", "Used by every reading below without a color of its own.")).Words("状态颜色", "变色", "level colors", critical ? "变红" : "变黄");
        }
        (string, string)[] Named(params string[] colors) => [.. LevelColors.Where(color => colors.Contains(color.Color)).OrderBy(color => Array.IndexOf(colors, color.Color))];
        List<RowSpec> rows =
        [
            Shared("warnColor", Loc.T("统一的预警颜色", "Warning color for all"), false, Named(Orange, Yellow), s => s.CompactWarningColor, (s, color) => s.CompactWarningColor = color).Demo("level"),
            Shared("critColor", Loc.T("统一的告警颜色", "Critical color for all"), true, Named(Red, Rose), s => s.CompactCriticalColor, (s, color) => s.CompactCriticalColor = color),
            new RowSpec("lvHead", Loc.T("各项单独设置", "Each on its own")) { Control = _ => LimitHead() }.NotSearched(),
        ];
        foreach (var (kind, id, title, unit, help, words) in LimitKinds)
        {
            string Numbers(MonitorLimitChoice choice)
            {
                var (warning, critical, _) = MonitorLimits.Usual(kind); var said = Loc.T($"{choice.Warning ?? warning:0} 和 {choice.Critical ?? critical:0} {unit}", $"{choice.Warning ?? warning:0} and {choice.Critical ?? critical:0} {unit}");
                if (choice.WarningColor is { } yellow) said += Loc.T("，预警颜色 ", ", warning color ") + yellow;
                if (choice.CriticalColor is { } red) said += Loc.T("，告警颜色 ", ", critical color ") + red;
                return said;
            }
            var row = new RowSpec("lv." + id, title)
            {
                Value = Bind<MonitorLimitChoice>(s => s.MonitorLimits.Get(kind), (s, choice) => s.MonitorLimits.Set(kind, choice)),
                OptionText = now => Numbers((MonitorLimitChoice)now!), Control = own => Later(() => LimitControl(own, kind, unit))
            }.Under().Words([.. words, "预警", "告警", "阈值", "warning", "critical", "threshold"]);
            rows.Add(help is null ? row : row.Help(help));
        }
        return rows;
    }

    // Two groups of a color and a number after a slider with a knob for each number, laid out alike in every row and in the heading
    // over them. Where the window is narrow the slider is shorter and the numbers go without their steppers.
    private sealed class LimitColumns(FrameworkElement slider, FrameworkElement warning, FrameworkElement critical) : Grid
    {
        private bool? _wide;
        public void Lay(bool wide)
        {
            if (_wide == wide) return;
            if (_wide is null)
            {
                foreach (var _ in Enumerable.Range(0, 5)) ColumnDefinitions.Add(new ColumnDefinition());
                foreach (var (element, column) in new[] { (slider, 0), (warning, 2), (critical, 4) }) { SetColumn(element, column); Children.Add(element); }
            }
            _wide = wide;
            double[] widths = wide ? [118, 16, 178, 14, 178] : [86, 10, 126, 8, 126];
            for (int i = 0; i < widths.Length; i++) ColumnDefinitions[i].Width = new GridLength(widths[i]);
        }
    }
    private bool WideWindow => RootVisual.ActualWidth is 0 or >= 900;
    // Follows the window's width while it is on screen, and is laid out before the first measure.
    private RowControl FollowingWidth(FrameworkElement element, Action<bool> lay, Action update)
    {
        FrameworkElement root = RootVisual; void Fit(object? sender, SizeChangedEventArgs e) => lay(root.ActualWidth is 0 or >= 900);
        element.Loaded += (_, _) => { root = RootVisual; root.SizeChanged -= Fit; root.SizeChanged += Fit; lay(WideWindow); }; element.Unloaded += (_, _) => root.SizeChanged -= Fit;
        lay(WideWindow);
        return new(element, () => { lay(WideWindow); update(); });
    }
    private RowControl LimitHead()
    {
        TextBlock Words(string text) { var words = TextLine(text, 12, TextSecondary); words.VerticalAlignment = VerticalAlignment.Center; words.HorizontalAlignment = HorizontalAlignment.Left; return words; }
        var columns = new LimitColumns(new Border(), Inked(Words(LevelName(false))), Inked(Words(LevelName(true))));
        return FollowingWidth(columns, columns.Lay, () => { });
    }

    private RowControl LimitControl(RowSpec row, MonitorLimit kind, string unit)
    {
        MonitorLimitChoice Now() => (MonitorLimitChoice)ValueOf(row)!;
        double Number(bool critical) => critical ? S.MonitorLimits.Critical(kind) : S.MonitorLimits.Warning(kind);
        double most = MonitorLimits.Usual(kind).Most;
        // A number typed or stepped past the other one takes that one with it, which is said.
        void Type(bool critical, double number)
        {
            double other = Number(!critical); SetRow(row, MonitorLimits.With(kind, Now(), critical, number));
            if (Number(!critical) is var moved && moved != other)
                Toast(Loc.T($"告警值必须高于预警值，{LevelName(!critical)}值已同时改为 {moved:0} {unit}", $"The critical number must be the higher one; the {(critical ? "warning" : "critical")} number is now {moved:0} {unit}"));
        }
        var updates = new List<Action>(); var fits = new List<Action<bool>>();
        FrameworkElement Level(bool critical)
        {
            string level = LevelName(critical), title = Loc.T($"{row.Title}的{level}", $"{row.Title}, {level.ToLowerInvariant()}");
            string? Own() => critical ? Now().CriticalColor : Now().WarningColor;
            var color = LevelColorButton(Loc.T($"{row.Title}的{level}颜色", $"{row.Title}, {level.ToLowerInvariant()} color"), critical, Own, picked => SetRow(row, critical ? Now() with { CriticalColor = picked } : Now() with { WarningColor = picked }));
            color.ToolTip = Loc.T($"{level}颜色", $"{level} color");
            var (number, show) = NumberControl(title, () => critical ? (2, most) : (1, most - 1), 1, unit, () => Number(critical), value => Type(critical, value), width: 134);
            // Where there is little room the steppers go (NumberBox: they and the line before them come first).
            var parts = ((Panel)number.Child).Children.Cast<FrameworkElement>().ToList();
            fits.Add(wide =>
            {
                foreach (var part in parts.Take(3)) part.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
                // Room for a rate of 2000 MB/s, the longest.
                number.Width = wide ? 134 : 84;
            });
            updates.Add(() => { color.Foreground = UI.Brush(LevelShown(critical, Own())); show(); });
            var line = new DockPanel(); DockPanel.SetDock(number, Dock.Right); number.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(number); color.HorizontalAlignment = HorizontalAlignment.Left; line.Children.Add(color);
            return line;
        }
        var slider = new LimitSlider(this, row.Title, unit, most, Number, () => Now(), (critical, value, from) => SetRow(row, MonitorLimits.With(kind, from, critical, value)));
        updates.Add(() => slider.Show(LevelShown(false, Now().WarningColor), LevelShown(true, Now().CriticalColor)));
        var columns = new LimitColumns(slider, Level(false), Level(true));
        return FollowingWidth(columns, wide => { columns.Lay(wide); foreach (var fit in fits) fit(wide); }, () => { foreach (var update in updates) update(); });
    }

    // A level's color: the one for all readings, four named ones, or any other. own: null while the one for all is used.
    private Button LevelColorButton(string name, bool critical, Func<string?> own, Action<string?> choose)
    {
        var button = new Button { Style = (Style)FindResource("SettingsColorButton") }; AutomationProperties.SetName(button, name);
        var menu = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        var picker = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        PopupMotion.Attach(picker);
        void Pick()
        {
            using (OwnFonts()) picker.Child = ColorPicker(own() ?? (critical ? S.CompactCriticalColor ?? PanelTheme.CriticalDefault : S.CompactWarningColor ?? PanelTheme.WarningDefault), own() is null,
                picked => { picker.IsOpen = false; PopupMotion.AfterClose(() => choose(picked.Length > 0 ? picked : null)); });
            PopupMotion.Open(picker);
        }
        FrameworkElement Menu()
        {
            var items = new StackPanel();
            void Item(string text, string? color, bool on, Action act)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(new Ellipse { Width = 12, Height = 12, Fill = color is null ? ColorSwatchFill(ClockColor.Gradient) : UI.Brush(color), VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false });
                var words = TextLine(text, 12.5, TextPrimary, on ? FontWeights.SemiBold : FontWeights.Normal); words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(8, 0, 0, 0); line.Children.Add(Inked(words));
                var item = ActionButton("", () => { menu.IsOpen = false; PopupMotion.AfterClose(act); }); Lined(item, line); item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                item.Padding = new Thickness(9, 0, 9, 0); item.MinHeight = 31; item.Margin = new Thickness(0, 1, 0, 1); if (on) item.Background = UI.Brush(Inset);
                AutomationProperties.SetName(item, text); AutomationProperties.SetHelpText(item, on ? Loc.T("已选", "Chosen") : ""); items.Children.Add(item);
            }
            string? now = own(); bool named = LevelColors.Any(color => string.Equals(color.Color, now, StringComparison.OrdinalIgnoreCase));
            Item(Loc.T("使用统一的颜色", "The color for all"), LevelShown(critical), now is null, () => choose(null));
            foreach (var (color, text) in LevelColors) Item(text, LevelShown(critical, color), string.Equals(color, now, StringComparison.OrdinalIgnoreCase), () => choose(color));
            Item(Loc.T("自定义颜色…", "Another color…"), now is not null && !named ? LevelShown(critical, now) : null, now is not null && !named, Pick);
            return new Border { Child = items, MinWidth = 168, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(4) };
        }
        button.Click += (_, _) => { using (OwnFonts()) menu.Child = Menu(); };
        TogglePopup(button, menu);
        return button;
    }

    // A track with two knobs, the warning number's at the left and the critical one's at the right, colored after each in its level's
    // color. A long range (the network's) is laid out by its cube root, so the small numbers have room. A press takes the nearer knob.
    // The critical knob's way starts one knob further right than the other's and ends as much further, so the two never cover each other
    // however close their numbers are.
    private sealed class LimitSlider : Grid
    {
        private const double Knob = 14, Apart = Knob + 2;
        private readonly double _most; private readonly string _unit;
        private readonly Func<bool, double> _number; private readonly Func<MonitorLimitChoice> _choice; private readonly Action<bool, double, MonitorLimitChoice> _set;
        private readonly LimitKnob[] _knobs; private readonly Border[] _rails;
        // Grab: how far from the knob's middle it was taken.
        private (bool Critical, MonitorLimitChoice From, double Grab)? _held;
        private bool Rooted => _most > 500;

        // number: the present warning (false) or critical number; set: a new one, over the choice as the drag began.
        public LimitSlider(SettingsWindow owner, string title, string unit, double most, Func<bool, double> number, Func<MonitorLimitChoice> choice, Action<bool, double, MonitorLimitChoice> set)
        {
            _most = most; _unit = unit; _number = number; _choice = choice; _set = set;
            Height = 24; Background = Brushes.Transparent; Cursor = Cursors.Hand; VerticalAlignment = VerticalAlignment.Center;
            Border Rail() => new() { Height = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            _rails = [Rail(), Rail(), Rail()]; _rails[0].SetResourceReference(Border.BackgroundProperty, "SettingsTrackBrush");
            foreach (var rail in _rails) Children.Add(rail);
            _knobs = [.. new[] { false, true }.Select(critical => new LimitKnob(this, critical, Loc.T($"{title}的{LevelName(critical)}值", $"{title}, {LevelName(critical).ToLowerInvariant()} number"), (Style)owner.FindResource("SettingsFocus")))];
            foreach (var knob in _knobs) Children.Add(knob);
            SizeChanged += (_, _) => Place();
            MouseLeftButtonDown += (_, e) => { Press(e.GetPosition(this).X); e.Handled = true; };
            MouseMove += (_, e) => { if (_held is { } held && IsMouseCaptured) Drag(held, e.GetPosition(this).X); };
            MouseLeftButtonUp += (_, e) => { if (_held is null) return; _held = null; ReleaseMouseCapture(); e.Handled = true; };
            LostMouseCapture += (_, _) => _held = null;
        }

        public double Number(bool critical) => _number(critical);
        public (double Min, double Max) Range(bool critical) => critical ? (2, _most) : (1, _most - 1);
        public string Say(bool critical) => $"{Number(critical):0} {_unit}";
        private double Share(double number) => Rooted ? Math.Cbrt(number / _most) : number / _most;
        private double At(double share)
        {
            share = Math.Clamp(share, 0, 1);
            if (!Rooted) return Math.Round(share * _most);
            double number = share * share * share * _most, step = number < 20 ? 1 : number < 100 ? 5 : number < 500 ? 10 : 50;
            return Math.Round(number / step) * step;
        }
        private double Way => Math.Max(1, ActualWidth - Knob - Apart);
        // Where a knob's middle stands, and the number a middle there stands for.
        private double Middle(bool critical) => Knob / 2 + (critical ? Apart : 0) + Share(Number(critical)) * Way;
        private double Under(bool critical, double x) => At((x - Knob / 2 - (critical ? Apart : 0)) / Way);

        private void Press(double x)
        {
            bool upper = Math.Abs(x - Middle(true)) < Math.Abs(x - Middle(false)); double off = x - Middle(upper);
            // Taken by itself, a knob stays until the pointer moves; beside it, it comes to the pointer.
            _knobs[upper ? 1 : 0].Focus(); _held = (upper, _choice(), Math.Abs(off) <= Knob / 2 ? off : 0);
            if (!CaptureMouse()) { _held = null; return; }
            if (_held.Value.Grab != off) Drag(_held.Value, x);
        }
        private void Drag((bool Critical, MonitorLimitChoice From, double Grab) held, double x)
        { var (low, high) = Range(held.Critical); if (Math.Clamp(Under(held.Critical, x - held.Grab), low, high) is var next && next != Number(held.Critical)) _set(held.Critical, next, held.From); }
        // One step along, by what the track can show where it is laid out by its cube root.
        public void Step(bool critical, int way)
        {
            double now = Number(critical), next = now + way;
            if (Rooted) for (double share = Share(now); next == now + way && share is >= 0 and <= 1; share += way * .004) if (At(share) != now && Math.Sign(At(share) - now) == way) { next = At(share); break; }
            Put(critical, next);
        }
        public void Put(bool critical, double number) { var (low, high) = Range(critical); number = Math.Clamp(Math.Round(number), low, high); if (number != Number(critical)) _set(critical, number, _choice()); }

        public void Show(string warning, string critical)
        {
            _rails[1].Background = UI.Brush(warning); _rails[2].Background = UI.Brush(critical); Place();
            foreach (var knob in _knobs) knob.Said();
        }
        private void Place()
        {
            double warning = Middle(false), critical = Middle(true);
            void Rail(int index, double from, double to) { _rails[index].Margin = new Thickness(from, 0, 0, 0); _rails[index].Width = Math.Max(0, to - from); }
            Rail(0, Knob / 2, warning); Rail(1, warning, critical); Rail(2, critical, ActualWidth - Knob / 2);
            _knobs[0].Margin = new Thickness(warning - Knob / 2, 0, 0, 0); _knobs[1].Margin = new Thickness(critical - Knob / 2, 0, 0, 0);
        }
    }
    // One knob, moved by the arrow keys and read as a slider.
    private sealed class LimitKnob : Border
    {
        private readonly LimitSlider _slider; private readonly bool _critical; private double _said = double.NaN;
        public LimitKnob(LimitSlider slider, bool critical, string name, Style focus)
        {
            _slider = slider; _critical = critical;
            Width = Height = 14; CornerRadius = new CornerRadius(7); Background = Brushes.White; BorderBrush = UI.Brush("#B6BCC6"); BorderThickness = new Thickness(.6);
            HorizontalAlignment = HorizontalAlignment.Left; VerticalAlignment = VerticalAlignment.Center; Focusable = true; FocusVisualStyle = focus;
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Direction = 270, Opacity = .45 };
            AutomationProperties.SetName(this, name);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int way = e.Key is Key.Right or Key.Up ? 1 : e.Key is Key.Left or Key.Down ? -1 : 0;
            if (way == 0) { base.OnKeyDown(e); return; }
            _slider.Step(_critical, way); e.Handled = true;
        }
        public void Said()
        {
            double now = _slider.Number(_critical); if (now == _said) return;
            if (!double.IsNaN(_said)) (UIElementAutomationPeer.FromElement(this))?.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, _said, now);
            _said = now;
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer(LimitKnob owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
        {
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
            protected override string GetClassNameCore() => nameof(LimitKnob);
            protected override string GetHelpTextCore() => owner._slider.Say(owner._critical);
            public override object GetPattern(PatternInterface pattern) => pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
            public void SetValue(double value) => owner._slider.Put(owner._critical, value);
            public double Value => owner._slider.Number(owner._critical);
            public bool IsReadOnly => !owner.IsEnabled;
            public double Minimum => owner._slider.Range(owner._critical).Min;
            public double Maximum => owner._slider.Range(owner._critical).Max;
            public double LargeChange => 5;
            public double SmallChange => 1;
        }
    }
}
