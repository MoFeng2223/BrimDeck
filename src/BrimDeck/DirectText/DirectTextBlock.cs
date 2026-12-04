using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BrimDeck;

internal sealed class DirectTextBlock : FrameworkElement
{
    private const FrameworkPropertyMetadataOptions MeasureFlags = FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;
    private const FrameworkPropertyMetadataOptions Inherit = FrameworkPropertyMetadataOptions.Inherits;
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(DirectTextBlock), new FrameworkPropertyMetadata("", MeasureFlags,
        (d, e) => UIElementAutomationPeer.FromElement((DirectTextBlock)d)?.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, e.OldValue, e.NewValue)));
    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(typeof(DirectTextBlock), new FrameworkPropertyMetadata(Fonts.Panel, MeasureFlags | Inherit));
    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(typeof(DirectTextBlock), new FrameworkPropertyMetadata(13d, MeasureFlags | Inherit));
    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(typeof(DirectTextBlock), new FrameworkPropertyMetadata(FontWeights.Normal, MeasureFlags | Inherit));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(DirectTextBlock),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender | Inherit));
    public static readonly DependencyProperty TextWrappingProperty = DependencyProperty.Register(nameof(TextWrapping), typeof(TextWrapping), typeof(DirectTextBlock), new FrameworkPropertyMetadata(TextWrapping.NoWrap, MeasureFlags));
    public static readonly DependencyProperty TextTrimmingProperty = DependencyProperty.Register(nameof(TextTrimming), typeof(TextTrimming), typeof(DirectTextBlock), new FrameworkPropertyMetadata(TextTrimming.CharacterEllipsis, MeasureFlags));
    public static readonly DependencyProperty TextAlignmentProperty = DependencyProperty.Register(nameof(TextAlignment), typeof(TextAlignment), typeof(DirectTextBlock), new FrameworkPropertyMetadata(TextAlignment.Left, MeasureFlags));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public TextWrapping TextWrapping { get => (TextWrapping)GetValue(TextWrappingProperty); set => SetValue(TextWrappingProperty, value); }
    public TextTrimming TextTrimming { get => (TextTrimming)GetValue(TextTrimmingProperty); set => SetValue(TextTrimmingProperty, value); }
    public TextAlignment TextAlignment { get => (TextAlignment)GetValue(TextAlignmentProperty); set => SetValue(TextAlignmentProperty, value); }

    private bool _tabular, _inkCentered;
    private int? _suffixStart;
    private Color _suffixColor;
    private DirectTextRenderer.RasterKey? _key;
    private readonly ImageDrawing _image = new();
    private readonly TextPlacement _placement;
    internal long BitmapBytes => _image.ImageSource is BitmapSource bitmap ? (long)bitmap.PixelWidth * bitmap.PixelHeight * 4 : 0;

    public DirectTextBlock()
    {
        _placement = new TextPlacement(this);
        Unloaded += (_, _) => { _image.ImageSource = null; _key = null; InvalidateVisual(); };
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    public static DirectTextBlock Line(string text, double size, string color, FontWeight? weight = null) => new()
    { Text = text, FontSize = size, Foreground = UI.Brush(color), FontFamily = Fonts.Text, FontWeight = weight ?? FontWeights.Normal };

    public static DirectTextBlock Wrapped(string text, double size, string color) => new()
    { Text = text, FontSize = size, Foreground = UI.Brush(color), FontFamily = Fonts.Text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None };

    public static DirectTextBlock Centered(string text, double size, string color, FontWeight? weight = null, FontFamily? font = null)
    {
        var block = Line(text, size, color, weight);
        block.FontFamily = font ?? Fonts.Panel;
        block.VerticalAlignment = VerticalAlignment.Center;
        block._tabular = true;
        return block;
    }

    public static DirectTextBlock Fixed(string text, double size, double height, string color, FontWeight? weight = null, FontFamily? font = null)
    {
        var block = Centered(text, size, color, weight, font);
        block.Height = height;
        return block;
    }

    public static DirectTextBlock CenteredSymbol(string text, double size, string color, FontWeight? weight = null)
    {
        var block = Centered(text, size, color, weight);
        block._inkCentered = true;
        return block;
    }

    // A quota value and its smaller annotation share the same shaped line and baseline, including under trimming.
    internal void AppendSuffix(string suffix, string color)
    {
        _suffixStart = Text.Length;
        _suffixColor = ((SolidColorBrush)UI.Brush(color)).Color;
        Text += suffix;
    }

    private LayoutRequest Request(double width)
    {
        var style = new TextStyle(FontFamily.Source, (float)FontSize, FontWeight.ToOpenTypeWeight(), Tabular: _tabular);
        TextTail? tail = _suffixStart is { } start && start < Text.Length ? new(start, new(Fonts.Panel.Source, 11, 400)) : null;
        return new(Text, style, (float)Math.Clamp(width, .001, 65536), TextWrapping != TextWrapping.NoWrap,
            TextTrimming != TextTrimming.None && double.IsFinite(width), tail, TextAlignment == TextAlignment.Center);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var layout = DirectTextRenderer.Current.Layout(Request(availableSize.Width));
        var metrics = layout.Metrics;
        double height = _inkCentered ? metrics.LayoutHeight + layout.Overhang.Bottom + layout.Overhang.Top : metrics.Height;
        return new Size(Math.Min(availableSize.Width, metrics.WidthIncludingTrailingWhitespace), Math.Max(0, height));
    }

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var grid = _placement.At(VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (RenderSize.Width <= 0 || RenderSize.Height <= 0 || Text.Length == 0 || Foreground is not SolidColorBrush brush)
        { _image.ImageSource = null; _key = null; return; }
        var request = Request(RenderSize.Width);
        var renderer = DirectTextRenderer.Current;
        var layout = renderer.Layout(request);
        // BlockLineHeight places the baseline at the primary family's baseline/line-spacing ratio,
        // even for fallback glyphs and smaller annotations in the same fixed-height line.
        double top = double.IsNaN(Height) ? 0 : Height * FontFamily.Baseline / FontFamily.LineSpacing - layout.Baseline;
        if (_inkCentered)
            top = (RenderSize.Height + layout.Overhang.Top - (layout.Metrics.LayoutHeight + layout.Overhang.Bottom)) / 2;
        var image = TextImage.At(layout, request, grid, 0, top, brush.Color,
            TextOptions.GetTextRenderingMode(this) == TextRenderingMode.Aliased, _suffixColor);
        if (_key != image.Key)
        {
            _image.ImageSource = renderer.Raster(image.Key, layout);
            _key = image.Key;
        }
        drawing.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        drawing.PushOpacity(brush.Opacity);
        _image.Rect = image.Destination;
        drawing.DrawDrawing(_image);
        drawing.Pop();
        drawing.Pop();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // TextElement.Foreground normally lets WPF update the brush inside a retained glyph drawing.
        // Our drawing records the brush's color and opacity separately; a brush subproperty needs another draw.
        if (e.Property == ForegroundProperty) InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hit) =>
        new Rect(RenderSize).Contains(hit.HitPoint) ? new PointHitTestResult(this, hit.HitPoint) : null;

    protected override AutomationPeer OnCreateAutomationPeer() => new TextPeer(this);
    private sealed class TextPeer(DirectTextBlock block) : FrameworkElementAutomationPeer(block)
    {
        protected override string GetNameCore() => block.Text;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetClassNameCore() => nameof(DirectTextBlock);
    }
}
