using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The tabs under a page's title, one per section, with a line under the marked one. The line's two ends move apart from each
// other: the one ahead arrives first and the other follows, so the line grows on the way and is as wide as the words again where
// it stops. The tabs scroll sideways when the window is too narrow for them.
internal sealed class SettingsTabs : Grid
{
    // From a tab's edge to its words; the first words stand in line with the page's title.
    public const double Side = 11;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    private readonly TabLine _line = new() { Height = 2, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Stretch, IsHitTestVisible = false };
    private readonly ScrollViewer _scroll;
    private readonly List<(string Id, Button Button, TextBlock Label)> _tabs = [];
    // Over an end of the row that goes on out of view.
    private readonly Rectangle _before = Edge(HorizontalAlignment.Left), _after = Edge(HorizontalAlignment.Right);
    private static Rectangle Edge(HorizontalAlignment side) => new() { Width = 36, HorizontalAlignment = side, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private Brush _on = Brushes.Black, _off = Brushes.Gray;
    private Style? _style;
    private string? _marked;

    public SettingsTabs()
    {
        var inner = new Grid(); inner.Children.Add(_row); inner.Children.Add(_line);
        _scroll = new ScrollViewer { Content = inner, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        _scroll.PreviewMouseWheel += (_, e) => { if (_scroll.ScrollableWidth <= 0) return; _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta / 2d); e.Handled = true; };
        Children.Add(_scroll); Children.Add(_before); Children.Add(_after);
        _scroll.ScrollChanged += (_, _) =>
        {
            _before.Visibility = _scroll.HorizontalOffset > .5 ? Visibility.Visible : Visibility.Collapsed;
            _after.Visibility = _scroll.HorizontalOffset < _scroll.ScrollableWidth - .5 ? Visibility.Visible : Visibility.Collapsed;
        };
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Place(false));
    }

    public void Colors(Brush on, Brush off, Brush line, Color surface, Style style)
    {
        _on = on; _off = off; _line.Fill = line; _style = style;
        var clear = Color.FromArgb(0, surface.R, surface.G, surface.B);
        _before.Fill = new LinearGradientBrush(surface, clear, 0); _after.Fill = new LinearGradientBrush(clear, surface, 0);
    }

    public void Set(IReadOnlyList<(string Id, string Title)> tabs, Action<string> chosen)
    {
        _row.Children.Clear(); _tabs.Clear(); _line.Forget();
        foreach (var (id, title) in tabs)
        {
            var label = Words(title); label.Foreground = _off;
            // Room for the words in bold, so the tabs beside a marked one stay where they are.
            var bold = Words(title); bold.FontWeight = FontWeights.SemiBold; bold.Height = 0; bold.Opacity = 0; bold.IsHitTestVisible = false; AutomationProperties.SetIsOffscreenBehavior(bold, IsOffscreenBehavior.Offscreen); ((BrowserLabel)bold).Silent = true;
            var stack = new StackPanel(); stack.Children.Add(label); stack.Children.Add(bold); label.HorizontalAlignment = HorizontalAlignment.Center;
            var button = new Button { Style = _style, Content = stack, Padding = new Thickness(Side, 8, Side, 10) };
            AutomationProperties.SetName(button, title);
            button.Click += (_, _) => chosen(id);
            button.MouseEnter += (_, _) => label.Foreground = _on; button.MouseLeave += (_, _) => { if (_marked != id) label.Foreground = _off; };
            _tabs.Add((id, button, label)); _row.Children.Add(button);
        }
        _marked = null;
        Tidy();
    }
    private static TextBlock Words(string text) => new BrowserLabel { Text = text, FontSize = 13, TextWrapping = TextWrapping.NoWrap };

    public void Show(string id, bool shown)
    {
        if (_tabs.FirstOrDefault(tab => tab.Id == id).Button is not { } button) return;
        var now = shown ? Visibility.Visible : Visibility.Collapsed;
        if (button.Visibility == now) return;
        button.Visibility = now; Tidy(); Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Place(false));
    }
    // One section needs no tab.
    private void Tidy() { if (Parent is Border holder) holder.Visibility = _tabs.Count(tab => tab.Button.Visibility == Visibility.Visible) > 1 ? Visibility.Visible : Visibility.Collapsed; }

    public void Mark(string? id)
    {
        if (_marked == id && id is not null) return;
        _marked = id;
        foreach (var (tab, button, label) in _tabs)
        {
            bool on = tab == id;
            label.Foreground = on || button.IsMouseOver ? _on : _off; label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            AutomationProperties.SetItemStatus(button, on ? Loc.T("当前位置", "Current") : "");
        }
        if (IsLoaded) UpdateLayout();
        Place(true);
    }

    private void Place(bool move)
    {
        var tab = _tabs.FirstOrDefault(tab => tab.Id == _marked);
        if (tab.Button is null || tab.Button.Visibility != Visibility.Visible || tab.Button.ActualWidth <= 0) { _line.Forget(); return; }
        double left = tab.Label.TranslatePoint(new Point(), _row).X;
        _line.To(left, left + tab.Label.ActualWidth, move && Soft.Enabled);
        if (_scroll.ScrollableWidth <= 0) return;
        double x = tab.Button.TranslatePoint(new Point(), _row).X;
        _scroll.ScrollToHorizontalOffset(x - _scroll.ViewportWidth / 2 + tab.Button.ActualWidth / 2);
    }

    private sealed class TabLine : FrameworkElement
    {
        private static readonly DependencyProperty LeftProperty = DependencyProperty.Register("LineLeft", typeof(double), typeof(TabLine), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
        private static readonly DependencyProperty RightProperty = DependencyProperty.Register("LineRight", typeof(double), typeof(TabLine), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
        private (double Left, double Right)? _to;
        public Brush Fill { get; set; } = Brushes.Blue;

        public void Forget() { _to = null; Stop(); SetValue(LeftProperty, 0d); SetValue(RightProperty, 0d); }
        private void Stop() { BeginAnimation(LeftProperty, null); BeginAnimation(RightProperty, null); }

        public void To(double left, double right, bool move)
        {
            if (_to is { } now && Math.Abs(now.Left - left) < .01 && Math.Abs(now.Right - right) < .01) return;
            double from = (double)GetValue(LeftProperty), end = (double)GetValue(RightProperty);
            bool first = _to is null; double way = Math.Abs(left - (_to?.Left ?? left)); bool ahead = left > (_to?.Left ?? left);
            _to = (left, right); Stop(); SetValue(LeftProperty, left); SetValue(RightProperty, right);
            if (first || !move) return;
            // The farther it goes, the sooner the end behind sets off, so that the line does not grow too long.
            double m = Math.Min(1, 72 / Math.Max(1, way));
            var lead = new BezierEase(.3, .6, .2, 1); var tail = new BezierEase(.3 + .2 * m, .6 - .6 * m, .2, 1);
            DoubleAnimation Move(double a, double b, bool leading) => new(a, b, TimeSpan.FromSeconds(leading ? .24 : .3 + .06 * m)) { EasingFunction = leading ? lead : tail, FillBehavior = FillBehavior.Stop };
            BeginAnimation(LeftProperty, Move(from, left, !ahead)); BeginAnimation(RightProperty, Move(end, right, ahead));
        }

        protected override void OnRender(DrawingContext context)
        {
            double left = (double)GetValue(LeftProperty), right = (double)GetValue(RightProperty);
            if (right > left) context.DrawRoundedRectangle(Fill, null, new Rect(left, 0, right - left, ActualHeight), 1, 1);
        }
    }
}
