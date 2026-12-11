using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Modules;

namespace BrimDeck.WaterReminder;

internal abstract class WaterView(WaterReminderModule module, ModuleViewContext context) : Grid, IModuleView, IModuleLayoutView
{
    private bool _disposed;
    protected WaterData Data => module.Data;
    protected ModuleViewContext Context => context;
    protected bool Chinese => context.Translate("zh", "en") == "zh";
    protected string T(string zh, string en) => context.Translate(zh, en);
    public FrameworkElement Element => this;

    protected void Listen()
    {
        module.Changed += Refresh;
        context.OnAppearanceChanged(_ => Refresh());
    }

    public void Refresh()
    {
        if (_disposed || context.Lifetime.IsCancellationRequested) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(Refresh)); return; }
        Render();
    }

    protected abstract void Render();
    public abstract void SetViewport(ModuleViewport viewport);
    public void SetViewport(double width, double height, double scale = 1) => SetViewport(new(width, height) { ContentScale = scale });
    public void Dispose() { if (_disposed) return; _disposed = true; module.Changed -= Refresh; Children.Clear(); }

    protected static TextBlock Text(string text, double size, string token = "PanelPrimary")
    {
        var label = ModuleUi.Text(text, size);
        label.SetResourceReference(TextBlock.ForegroundProperty, token);
        return label;
    }

    protected Grid Dial(double size, bool compact = false)
    {
        var ring = ModuleUi.Ring(Data.Progress, size, Math.Max(1, size * .11));
        ring.HorizontalAlignment = HorizontalAlignment.Center;
        ring.VerticalAlignment = VerticalAlignment.Center;
        var drop = new Path
        {
            Data = Geometry.Parse(WaterReminderModule.Drop),
            Width = size * (compact ? .35 : .47), Height = size * (compact ? .43 : .57),
            Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = new TranslateTransform(0, compact ? -size / 16 : 0)
        };
        drop.SetResourceReference(Shape.FillProperty, "PanelAccent");
        AutomationProperties.SetAutomationId(drop, "water-drop");
        ring.Children.Add(drop);
        return ring;
    }
}

internal sealed class WaterPart(WaterReminderModule module) : IModuleCompactPart
{
    public IModuleView CreateView(ModuleViewContext context) => new PartView(module, context);

    private sealed class PartView : WaterView, IModuleCompactWidth
    {
        private const double Diameter = 16, LabelSize = 10, Gap = 3;
        private readonly TextBlock _measure = Text("", LabelSize);
        private double _width = 40, _height = 16, _scale = 1, _labelWidth;
        public double? PreferredWidth => Diameter + Gap + Math.Ceiling(_labelWidth) + 1;
        public double? PreferredHeight => 28;
        public double? CompactWidth => Diameter;
        public bool ScaleWithIsland => true;
        internal PartView(WaterReminderModule module, ModuleViewContext context) : base(module, context)
        {
            AutomationProperties.SetAutomationId(this, "water-compact");
            Listen();
        }

        public override void SetViewport(ModuleViewport viewport)
        {
            _width = viewport.Width; _height = viewport.Height; _scale = viewport.ContentScale;
            Refresh();
        }

        protected override void Render()
        {
            string value = Data.Options.Format(Data.Total, Chinese);
            double diameter = Math.Max(1, Math.Min(Diameter * _scale, Math.Min(_width, _height)));
            var font = ModuleUi.PanelFont;
            if (_measure.Text != value || !Equals(_measure.FontFamily, font))
            {
                _measure.Text = value;
                _measure.FontFamily = font;
                _measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                _labelWidth = _measure.DesiredSize.Width;
            }
            var dial = Dial(diameter, compact: true);
            var line = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            line.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            line.Children.Add(dial);
            double labelSpace = _width - diameter - Gap * _scale;
            if (labelSpace >= Math.Min(_labelWidth, 12) * _scale)
            {
                var total = Text(value, LabelSize * _scale);
                total.FontFamily = font;
                total.Margin = new Thickness(Gap * _scale, 0, 0, 0);
                total.MaxWidth = labelSpace;
                total.TextTrimming = TextTrimming.CharacterEllipsis;
                total.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(total, 1);
                line.Children.Add(total);
            }
            else if (_height >= diameter + 10 * _scale)
            {
                var total = Text(value, 8 * _scale);
                total.MaxWidth = _width;
                total.TextTrimming = TextTrimming.CharacterEllipsis;
                total.HorizontalAlignment = HorizontalAlignment.Center;
                line.RowDefinitions.Add(new() { Height = GridLength.Auto });
                line.RowDefinitions.Add(new() { Height = GridLength.Auto });
                Grid.SetRow(total, 1);
                line.Children.Add(total);
            }
            ToolTip = T($"今日饮水 {value} / {Data.Options.Format(Data.Options.Goal, true)} · {Data.Total} ml",
                $"Today's water {value} / {Data.Options.Format(Data.Options.Goal, false)} · {Data.Total} mL");
            AutomationProperties.SetName(this, ToolTip.ToString());
            Children.Clear();
            Children.Add(line);
        }
    }
}

internal sealed class WaterPage : WaterView
{
    private readonly StackPanel _content = new();
    private readonly Grid _dial = new() { Width = 55, Height = 55, Margin = new Thickness(0, 0, 14, 0) };
    private readonly TextBlock _title = Text("", 14, "PanelSecondary"), _total = Text("", 30),
        _goal = Text("", 12, "PanelSecondary"), _schedule = Text("", 12, "PanelSecondary"), _status = Text("", 11, "PanelSecondary");
    private readonly Button _record, _undo, _reset, _test, _settings;
    private bool _confirmReset;
    private readonly WaterReminderModule _module;

    internal WaterPage(WaterReminderModule module, ModuleViewContext context) : base(module, context)
    {
        _module = module;
        AutomationProperties.SetAutomationId(this, "water-page");
        Background = Brushes.Transparent;
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_dial, Dock.Left); header.Children.Add(_dial);
        var numbers = new StackPanel(); numbers.Children.Add(_title); numbers.Children.Add(_total); numbers.Children.Add(_goal);
        header.Children.Add(numbers); _content.Children.Add(header);
        _schedule.TextWrapping = _status.TextWrapping = TextWrapping.Wrap;
        _content.Children.Add(_schedule);

        var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 2) };
        _record = Button("water-record", () => Run("record-drink"));
        _record.SetResourceReference(Control.BackgroundProperty, "PanelFillSelected");
        _undo = Button("water-undo", () => Run("undo-drink"));
        _reset = Button("water-reset", ConfirmReset);
        _test = Button("water-test", () => Run("test-reminder"));
        _settings = Button("water-settings", () => context.OpenSettings(WaterReminderModule.Id + ":preferences"));
        foreach (var button in new[] { _record, _undo, _reset, _test, _settings }) actions.Children.Add(button);
        _content.Children.Add(actions);
        _content.Children.Add(_status);
        Children.Add(new Viewbox { Child = _content, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Top });
        Listen();
    }

    private Button Button(string id, Action action)
    {
        var button = ModuleUi.Button(Context, "", action);
        button.MinHeight = 30;
        button.SetResourceReference(StyleProperty, "PanelOutlineButton");
        button.Margin = new Thickness(0, 0, 6, 5);
        AutomationProperties.SetAutomationId(button, id);
        return button;
    }

    private void ConfirmReset()
    {
        if (_confirmReset) Run("reset-today");
        else
        {
            _confirmReset = true;
            _status.Text = T("再次点击确认重置今日记录。", "Click again to confirm resetting today's intake.");
            Refresh();
        }
    }

    private async void Run(string id)
    {
        _confirmReset = false;
        try
        {
            var result = await _module.Invoke(id, Context.Lifetime);
            if (Context.Lifetime.IsCancellationRequested) return;
            _status.Text = result.Kind == ModuleCommandResultKind.Completed
                ? id == "test-reminder" ? T("测试提醒已提交给 BrimDeck。", "Test reminder sent to BrimDeck.") : ""
                : (Chinese ? result.Message : result.MessageEn) ?? T("操作暂不可用。", "Action unavailable.");
            Refresh();
        }
        catch (OperationCanceledException) when (Context.Lifetime.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (Context.Lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            _module.Report(error);
            if (!Context.Lifetime.IsCancellationRequested) _status.Text = T("无法完成饮水操作。", "The water action could not be completed.");
        }
    }

    public override void SetViewport(ModuleViewport viewport)
    {
        double inset = Math.Max(14, viewport.HorizontalInset);
        _content.Margin = new Thickness(inset, 10, inset, 8);
        _content.Width = Math.Max(1, viewport.Width - 2 * inset);
        _total.FontSize = 30 * Math.Clamp(viewport.ContentScale, .75, 1.7);
    }

    protected override void Render()
    {
        var options = Data.Options;
        _title.Text = T("今日饮水目标", "Daily water goal");
        _total.Text = options.Format(Data.Total, Chinese);
        _goal.Text = T($"目标 {options.Format(options.Goal, true)} · 已记录 {Data.Total} ml", $"Goal {options.Format(options.Goal, false)} · Logged {Data.Total} mL");
        _schedule.Text = options.Mode switch
        {
            ReminderMode.Interval => T($"每次饮水后 {options.IntervalMinutes} 分钟提醒", $"Remind {options.IntervalMinutes} minutes after a drink"),
            ReminderMode.FixedTimes => T("固定提醒 " + options.FixedTimes, "Fixed reminders " + options.FixedTimes),
            _ => T("饮水提醒已关闭", "Reminders are off")
        };
        _dial.Children.Clear(); _dial.Children.Add(Dial(55));
        _record.Content = T("记一次饮水", "Log a drink");
        _undo.Content = T("撤销一次", "Undo");
        _reset.Content = _confirmReset ? T("确认重置", "Confirm reset") : T("重置今日", "Reset today");
        _test.Content = T("测试提醒", "Test reminder");
        _settings.Content = T("饮水设置", "Settings");
        _undo.IsEnabled = _reset.IsEnabled = Data.Drinks.Length > 0;
    }
}
