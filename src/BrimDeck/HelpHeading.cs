using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck;

// A label followed by its info icon, or by a bare icon button. The label is centred in the height the panel is given by its letters as
// drawn, not by its line box, and the icon's centre goes on the letters' middle. Both go by the sample of the letters' kind
// (MarkedLine.LineMiddle), not by the words themselves: placed on the weight of each title's own strokes, the icon stood half a pixel
// above the letters of "布局" and a pixel below those of "避让规则". The letters sit at a different height in the label's box at each
// display scale, and a fixed offset cannot follow them: at 150% a 1 DIP nudge measured at another scale left the icon 1.5 pixels low.
internal sealed class HelpHeading : Panel
{
    private readonly TextBlock _label;
    private readonly (FrameworkElement Icon, TranslateTransform Shift)[] _icons;

    // The info icon, and what stands after it.
    public HelpHeading(TextBlock label, params FrameworkElement[] icons)
    {
        _label = label; label.VerticalAlignment = VerticalAlignment.Top; Children.Add(label);
        _icons = [.. icons.Select(icon => (icon, new TranslateTransform()))];
        foreach (var (icon, shift) in _icons) { icon.VerticalAlignment = VerticalAlignment.Top; icon.RenderTransform = shift; Children.Add(icon); }
    }

    protected override Size MeasureOverride(Size available)
    {
        var free = new Size(double.PositiveInfinity, available.Height);
        foreach (UIElement each in Children) each.Measure(free);
        return new Size(Children.Cast<UIElement>().Sum(each => each.DesiredSize.Width), Children.Cast<UIElement>().Max(each => each.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        // On a whole device pixel, where the letters were measured; half a pixel over goes to the room above, as for the other words in a row.
        double ink = _label.Margin.Top + MarkedLine.LineMiddle(_label, scale), top = MarkedLine.Centred(final.Height, ink, scale);
        _label.Arrange(new Rect(0, top, _label.DesiredSize.Width, _label.DesiredSize.Height));
        // To the nearest half of a device pixel, where a round mark is drawn the same above its middle as below it.
        double middle = Math.Round((top + ink) * scale * 2, MidpointRounding.AwayFromZero) / (scale * 2);
        double x = _label.DesiredSize.Width;
        foreach (var (icon, shift) in _icons) { Place(icon, shift, x, middle); x += icon.DesiredSize.Width; }
        return final;
    }
    private static void Place(FrameworkElement icon, TranslateTransform shift, double x, double middle)
    {
        icon.Arrange(new Rect(x, middle - icon.DesiredSize.Height / 2, icon.DesiredSize.Width, icon.DesiredSize.Height));
        // Layout rounding moves the icon's box, and again the mark inside it, to whole device pixels; at 150% the two
        // together left the mark half a pixel low. The shift takes the remainder back.
        var mark = (icon as Decorator)?.Child as FrameworkElement ?? (icon as ContentControl)?.Content as FrameworkElement ?? icon;
        // A path is drawn from the top of its box at the size it was given, also where rounding made the box larger (14.4 for 14
        // at 125%).
        double half = (mark is System.Windows.Shapes.Path { Stretch: Stretch.None } && double.IsFinite(mark.Height) ? mark.Height : mark.RenderSize.Height) / 2;
        // Its middle across too: a mark that turns has only that in one place.
        double center = VisualTreeHelper.GetOffset(icon).Y + mark.TranslatePoint(new Point(mark.RenderSize.Width / 2, half), icon).Y;
        shift.Y = middle - center;
    }

    // The baseline moves with the display scale even when the label's size in DIPs stays the same.
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateArrange();
}
