using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace BrimDeck;

// A drawn mark after the words of a link in a line of text that may wrap (SettingsWindow.InlineLink): as high as the words' size, its
// middle on the middle of their letters as the screen draws them, as a mark beside the words of a line is (MarkedLine).
//
// The line gives it a box as high as the mark, which stands on the line's baseline (TextBlock.BaselineOffset) and lies within the
// letters' own height, so the line is no higher for it and its words stand where they stood. The letters are drawn on a baseline
// moved to a whole device pixel (BrowserRaster), and a text with UseLayoutRounding moves the box's top to one: with the baseline a
// whole number of pixels below the box's top, the two move alike, and the mark keeps its place over the letters' baseline at any
// place in the text and any scale. kind: what the words are centred by (CompactText.Kind).
internal sealed class InlineMark : FrameworkElement
{
    // Between the words and the mark, a space the line does not break at: the mark never starts a line by itself.
    internal const string Glue = "\u00A0";
    // The size the mark's lines are given for, how thick they are at that size, and how far after the words it stands.
    private const double Drawn = 13, Thick = 1.4, Gap = 5;

    private readonly Geometry _lines;
    private readonly Brush _stroke;
    private readonly InkKind _kind;
    private Geometry? _mark;
    private Pen? _pen;
    private double _size, _pixels, _left, _top;

    public InlineMark(string lines, Brush stroke, InkKind kind)
    {
        _lines = Geometry.Parse(lines); _stroke = stroke; _kind = kind;
        // To the fraction of a pixel, as the other drawn marks (SettingsWindow.Stroke).
        UseLayoutRounding = false; SnapsToDevicePixels = false;
    }

    protected override Size MeasureOverride(Size available)
    {
        // By the scale of the text it stands in: the mark itself joins the window only when the text is arranged, after this.
        Visual text = this; for (DependencyObject? up = Parent; up is not null; up = LogicalTreeHelper.GetParent(up)) if (up is TextBlock block) { text = block; break; }
        double size = TextElement.GetFontSize(this), pixels = UI.PixelsPerDip(text);
        if (size != _size || pixels != _pixels)
        {
            _size = size; _pixels = pixels;
            var face = new Typeface(TextElement.GetFontFamily(this), TextElement.GetFontStyle(this), TextElement.GetFontWeight(this), TextElement.GetFontStretch(this));
            double glue = new FormattedText(Glue, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.Black, pixels).WidthIncludingTrailingWhitespace;
            _left = Math.Max(0, Gap - glue);
            _mark = SettingsWindow.Middled(SettingsWindow.Scaled(_lines, size / Drawn), size);
            _pen = new Pen(_stroke, Thick * size / Drawn) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; _pen.Freeze();
            // The box around the middle of the letters, as nearly as whole pixels from its top to the baseline allow; the mark in it
            // exactly there.
            double rise = CompactText.InkRise(face, size, _kind, pixels), baseline = Math.Round((size / 2 + rise) * pixels) / pixels;
            _top = baseline - rise - size / 2;
            TextBlock.SetBaselineOffset(this, baseline);
            InvalidateVisual();
        }
        return new Size(_left + size, size);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_mark is null) return;
        // The pointer finds the link over the mark and the room before it too.
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        drawing.PushTransform(new TranslateTransform(_left, _top));
        drawing.DrawGeometry(null, _pen, _mark);
        drawing.Pop();
    }

    // The letters lie on other pixels at another scale, and the box with them.
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateMeasure();
}
