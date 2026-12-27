using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BrimDeck;

// The outline that shows which control of a settings window the keyboard is on, drawn by the FocusVisualStyles in SettingsResources.xaml,
// which WPF puts up only while the focus is moved with the keyboard. It takes its place and its corners from the control's own frame, so
// it fits every control without a copy of its measures: on the frame's edge, within the control, where nothing around it can cut it off
// and it meets no neighbour; or, with a Gap, around a mark that has a color or a frame of its own that it has to stand apart from.
internal class FocusFrame : FrameworkElement
{
    public const double Line = 1.5;
    // What the templates call the part that is the control's outline; a rounded border as large as the control is it as well.
    private static readonly HashSet<string> Frames = ["Chrome", "Selection", "Item", "Track", "Knob", "Box", "Ring"];
    // A round handle that can stand on the outline, which then passes behind it.
    public const string Over = "Over";

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(FocusFrame),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    // The room left between the frame and the outline around it. Unset, the outline is on the frame's edge.
    public double Gap { get; set; } = double.NaN;
    // How far within the edge the outline lies: on a button filled with a color.
    public double Inset { get; set; }
    // For words without a frame: the room at their left and right.
    public double Sides { get; set; }
    // The room left at the edge of one of several controls that stand edge to edge (a choice beside the chosen one, which has a frame of its
    // own; the - and + within a number's frame), so that the outline does not run along the frame next to it. A chosen one is outlined on its frame.
    public double Apart { get; set; }
    // The corners where the control has no frame.
    public double Radius { get; set; } = 4;

    private FrameworkElement? _frame, _over;
    private Rect _drawn = Rect.Empty, _handle = Rect.Empty;
    private bool _chosen;
    private bool Chosen => Focused is ToggleButton { IsChecked: true };
    private UIElement? _root;

    public FocusFrame()
    {
        Loaded += (_, _) =>
        {
            Leave();
            // What is outlined can move or change its size while it has the focus: a slider's knob, a row that opens.
            LayoutUpdated += Follow;
            // A press of the mouse that leaves the focus where it is does not take the outline away in WPF. It goes until the next key.
            _root = PresentationSource.FromVisual(this)?.RootVisual as UIElement;
            if (_root is null) return;
            _root.PreviewMouseDown += Hide; _root.PreviewKeyDown += Show;
        };
        Unloaded += (_, _) => Leave();
    }
    private void Leave()
    {
        LayoutUpdated -= Follow;
        if (_root is not null) { _root.PreviewMouseDown -= Hide; _root.PreviewKeyDown -= Show; _root = null; }
    }
    // Windows can be set to show the keyboard's outlines always.
    private void Hide(object sender, MouseButtonEventArgs e) { if (!SystemParameters.KeyboardCues) Visibility = Visibility.Hidden; }
    private void Show(object sender, KeyEventArgs e) => Visibility = Visibility.Visible;
    private void Follow(object? sender, EventArgs e) { if (Place() != _drawn || Handle() != _handle || Chosen != _chosen) InvalidateVisual(); }

    // What WPF puts over the control to hold this element. lines: also over a text, for a link in it.
    private Adorner? Holder(bool lines = false)
    {
        DependencyObject? up = this;
        while (up is not null and not Adorner) { up = VisualTreeHelper.GetParent(up); if (up is Canvas && !lines) return null; }
        return up as Adorner;
    }
    // The control the keyboard is on; null for a link within a text, which has one of these for each line it is on.
    protected FrameworkElement? Focused => Holder()?.AdornedElement as FrameworkElement;

    // Cut off only by what scrolls, which cuts off everything in it. WPF cuts an outline by every element around the control as well, and
    // one that whole pixels left a fraction too small for its content took a side of the outline away.
    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        if (Holder(lines: true) is { IsClipEnabled: true } holder) holder.IsClipEnabled = false;
    }

    private static FrameworkElement? Named(DependencyObject under, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
            if (VisualTreeHelper.GetChild(under, i) is FrameworkElement part && (part.Name == name ? part : Named(part, name)) is { } found) return found;
        return null;
    }
    private static FrameworkElement FrameOf(FrameworkElement control)
    {
        if (control is Border { CornerRadius.TopLeft: > 0 }) return control;
        var parts = new Queue<DependencyObject>(); parts.Enqueue(control);
        while (parts.TryDequeue(out var part))
        {
            if (part is FrameworkElement { IsVisible: true, ActualWidth: > 0 } element and (Border or Shape) && (Frames.Contains(element.Name)
                || element is Border { CornerRadius.TopLeft: > 0 } && element.RenderSize == control.RenderSize)) return element;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(part); i++) parts.Enqueue(VisualTreeHelper.GetChild(part, i));
        }
        return control;
    }

    // Where a part is from the control. WPF lays this element exactly over the control, so the control's coordinates are its own.
    protected static Rect Place(FrameworkElement part, FrameworkElement control) => part == control ? new Rect(control.RenderSize)
        : control.FindCommonVisualAncestor(part) is null ? Rect.Empty : part.TransformToVisual(control).TransformBounds(new Rect(part.RenderSize));
    private Rect Place()
    {
        if (Focused is not { } control) return Rect.Empty;
        if (_frame is not { IsVisible: true } || control.FindCommonVisualAncestor(_frame) is null) { _frame = FrameOf(control); _over = Named(control, Over); }
        return Place(_frame, control);
    }
    private Rect Handle() => _over is { IsVisible: true } over && Focused is { } control ? Place(over, control) : Rect.Empty;

    protected sealed override void OnRender(DrawingContext drawing)
    {
        _drawn = Place(); _handle = Handle(); _chosen = Chosen;
        // A menu opened from code is not in the window's tree, where the styles' accent is; the menu carries it (AppMenu).
        if ((Stroke ?? Focused?.TryFindResource("SettingsAccent") as Brush) is { } stroke) Draw(drawing, stroke, _drawn);
    }
    protected virtual void Draw(DrawingContext drawing, Brush stroke, Rect place)
    {
        if (place.IsEmpty) return;
        // Everything in whole device pixels, as the frames are, so that the four sides are equally sharp and thick.
        double pixels = UI.PixelsPerDip(this);
        double Whole(double size) => Math.Round(size * pixels, MidpointRounding.AwayFromZero) / pixels;
        double line = Math.Max(1 / pixels, Whole(Line)), radius = _frame switch
        {
            Border border => border.CornerRadius.TopLeft,
            Ellipse => place.Height / 2,
            Rectangle box => box.RadiusX,
            _ => Radius
        };
        if (Apart > 0 && !_chosen)
        {
            place.Inflate(-Whole(Apart), -Whole(Apart)); radius -= Whole(Apart);
            if (place.IsEmpty) return;
        }
        // A filled button's color starts within a border that does not show.
        if (Inset > 0 && _frame is Border { BorderThickness.Left: > 0 and var unseen, BorderBrush: null or SolidColorBrush { Color.A: 0 } })
        {
            place.Inflate(-Whole(unseen), -Whole(unseen)); radius -= Whole(unseen) / 2;
            if (place.IsEmpty) return;
        }
        double outwards = double.IsNaN(Gap) ? -Whole(Inset) - line / 2 : Whole(Gap) + line / 2;
        place.Inflate(outwards + Whole(Sides), outwards);
        if (place.Width <= 0 || place.Height <= 0) return;
        radius = Math.Clamp(radius + outwards, 0, Math.Min(place.Width, place.Height) / 2);
        if (!_handle.IsEmpty) drawing.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(Rect.Inflate(place, line, line)), new EllipseGeometry(_handle)));
        drawing.DrawRoundedRectangle(null, new Pen(stroke, line), place, radius, radius);
        if (!_handle.IsEmpty) drawing.Pop();
    }
}

// Where no outline fits, a soft fill in the accent. The info mark (ⓘ) is a circle already, and an outline around it was a second one: it
// turns to the accent itself on a soft disc. A link within a sentence stands so close to the words and quotation marks beside it that an
// outline ran over them: it is underlined and has the fill behind it.
internal sealed class FocusMark : FocusFrame
{
    protected override void Draw(DrawingContext drawing, Brush stroke, Rect _)
    {
        void Fill(Action draw) { drawing.PushOpacity(.2); draw(); drawing.Pop(); }
        var control = Focused;
        if (control is null) { Fill(() => drawing.DrawRoundedRectangle(stroke, null, new Rect(RenderSize), 3, 3)); return; }
        if (control is not Border { Child: Path { Data: { } shape } mark }) return;
        var place = Place(mark, control); if (place.IsEmpty) return;
        var middle = new Point(place.X + place.Width / 2, place.Y + place.Height / 2);
        Fill(() => drawing.DrawEllipse(stroke, null, middle, place.Width / 2 + 3, place.Height / 2 + 3));
        double scale = place.Width / mark.Width;
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, place.X, place.Y));
        drawing.DrawGeometry(null, new Pen(stroke, mark.StrokeThickness + .2) { StartLineCap = mark.StrokeStartLineCap, EndLineCap = mark.StrokeEndLineCap }, shape);
        drawing.Pop();
    }
}
