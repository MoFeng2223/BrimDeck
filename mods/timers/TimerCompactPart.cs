using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Loc = BrimDeck.ModuleLocalization;
using UI = BrimDeck.ModuleUi;

namespace BrimDeck.Timers;

internal sealed class TimerCompactPart(TimerWorkspace workspace) : IModuleCompactPart
{
    public bool Active => workspace.Timer.Active && !workspace.FocusIslandActive;
    public IModuleView CreateView(ModuleViewContext context) => new TimerCompactView(workspace, context);
}

internal sealed class TimerCompactView : StackPanel, IModuleView, IModuleCompactWidth, IModuleLayoutView
{
    private const double IconSize = 15, IconGap = 3;
    private readonly TimerWorkspace _workspace;
    private readonly ModuleViewContext _context;
    private readonly IDisposable _appearance;
    private IModuleDurationClock? _clock;
    private TextBlock? _fallback;
    private FrameworkElement _icon = null!;
    private Viewbox _time = null!;
    private double _viewportWidth = double.PositiveInfinity, _viewportHeight = 24;
    private double _scale = 1;
    private int _minuteDigits;
    private long _lastSeconds = -1;
    private string? _lastLabel;
    private string _color = "";

    public FrameworkElement Element => this;
    public double? PreferredWidth => Math.Ceiling((IconSize + IconGap) * _scale + (_clock?.ReservedWidth ?? _fallback!.MinWidth));
    public double? PreferredHeight => Math.Ceiling((IconSize + IconGap + 18) * _scale);
    public void SetViewport(ModuleViewport viewport) => SetViewport(viewport.Width, viewport.Height, viewport.ContentScale);

    internal TimerCompactView(TimerWorkspace workspace, ModuleViewContext context)
    {
        _workspace = workspace;
        _context = context;
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        _appearance = context.OnAppearanceChanged(_ => Rebuild());
        workspace.Changed += Refresh;
        workspace.AppearanceChanged += Rebuild;
    }

    public void SetViewport(double width, double height, double scale = 1)
    {
        _viewportWidth = width;
        _viewportHeight = height;
        scale = Math.Clamp(scale, .75, 2);
        if (Math.Abs(scale - _scale) < .001)
        {
            ArrangeReading();
            return;
        }
        _scale = scale;
        Rebuild();
        _workspace.InvalidatePresentation();
    }

    public void Refresh()
    {
        var timer = _workspace.Timer;
        long seconds = ReadSeconds(timer);
        int digits = MinuteDigits(timer, seconds);
        bool widthChanged = digits != _minuteDigits;
        if (widthChanged || ReadColor() != _color)
        {
            Rebuild();
            if (widthChanged) _workspace.InvalidatePresentation();
            return;
        }

        var time = Format(seconds);
        if (_lastSeconds != seconds)
        {
            _lastSeconds = seconds;
            if (_clock is not null) _clock.SetSeconds(seconds);
            if (_fallback is not null) _fallback.Text = time;
        }

        string label = TimerVisuals.PhaseName(timer);
        if (timer.Status == TimerStatus.Paused) label += Loc.T("（已暂停）", " (paused)");
        string description = label + "  " + time;
        if (description == _lastLabel) return;
        _lastLabel = description;
        ToolTip = description;
        AutomationProperties.SetName(this, description);
    }

    private static long ReadSeconds(TimerSession timer) => (long)(timer.Mode == TimerMode.Stopwatch
        ? Math.Floor(timer.ElapsedSeconds) : Math.Ceiling(timer.RemainingSeconds));

    private static int MinuteDigits(TimerSession timer, long seconds)
    {
        long maximum = Math.Max(seconds, (long)timer.DurationSeconds);
        return Math.Max(2, (maximum / 60).ToString(CultureInfo.InvariantCulture).Length);
    }

    private static string Format(long seconds) =>
        FormattableString.Invariant($"{seconds / 60:00}:{seconds % 60:00}");

    private string ReadColor()
    {
        var appearance = _context.Appearance;
        if (appearance.HighContrast) return UI.Primary;
        if (_workspace.Timer is { Phase: TimerPhase.ShortBreak, Status: TimerStatus.Running or TimerStatus.Paused })
            return TimerVisuals.BreakAccent(appearance.Dark);
        return appearance.Dark ? "#FFC247" : "#8A5700";
    }

    private void Rebuild()
    {
        _minuteDigits = MinuteDigits(_workspace.Timer, ReadSeconds(_workspace.Timer));
        _lastSeconds = -1;
        _color = ReadColor();
        _icon = TimerVisuals.Icon(_color, IconSize * _scale);
        _time = new Viewbox { StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Center };
        Children.Clear();
        Children.Add(_icon);
        _clock = _context.CreateDurationClock((Color)ColorConverter.ConvertFromString(_color), _minuteDigits, _scale);
        _fallback = null;
        if (_clock is not null) _time.Child = _clock.Element;
        else
        {
            _fallback = UI.Centered(new string('0', _minuteDigits) + ":00", 12 * _scale, _color);
            _fallback.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _fallback.MinWidth = _fallback.DesiredSize.Width;
            _time.Child = _fallback;
        }
        Children.Add(_time);
        ArrangeReading();
        Refresh();
    }

    private void ArrangeReading()
    {
        bool stacked = _viewportHeight > 24 && _viewportWidth < PreferredWidth.GetValueOrDefault();
        Orientation = stacked ? Orientation.Vertical : Orientation.Horizontal;
        HorizontalAlignment = stacked ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        _icon.HorizontalAlignment = HorizontalAlignment.Center;
        _icon.Margin = stacked ? new Thickness(0, 0, 0, IconGap * _scale) : new Thickness(0, 0, IconGap * _scale, 0);
        _time.MaxWidth = stacked ? Math.Max(1, _viewportWidth) : double.PositiveInfinity;
    }

    public void Dispose()
    {
        _appearance.Dispose();
        _workspace.Changed -= Refresh;
        _workspace.AppearanceChanged -= Rebuild;
        Children.Clear();
    }
}
