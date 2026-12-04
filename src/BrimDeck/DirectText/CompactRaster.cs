using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BrimDeck;

internal static class CompactRaster
{
    internal static LayoutRequest Request(string text, Typeface face, double size) => new(text,
        new TextStyle(face.FontFamily.Source, (float)size, face.Weight.ToOpenTypeWeight(), face.Style != FontStyles.Normal));

    // The retained WPF drawing also references the bitmap. Clear the image and mask on unload
    // so a detached element kept for reuse no longer holds its pixel buffer through its visual.
    private sealed class Slot(DirectTextRenderer.RasterKey key, BitmapSource bitmap)
    {
        internal readonly DirectTextRenderer.RasterKey Key = key;
        internal readonly ImageDrawing Drawing = new() { ImageSource = bitmap };
        private ImageBrush? _mask;
        internal long Bytes => (long)Key.Width * Key.Height * 4;
        internal ImageBrush Mask(Rect bounds)
        {
            _mask ??= new ImageBrush(Drawing.ImageSource) { ViewportUnits = BrushMappingMode.Absolute };
            _mask.Viewport = bounds;
            return _mask;
        }
        internal void Release()
        {
            Drawing.ImageSource = null;
            if (_mask != null) _mask.ImageSource = null;
        }
    }

    private sealed class Images(Visual visual)
    {
        private readonly List<Slot> _pieces = [];
        internal readonly TextPlacement? Placement = visual is FrameworkElement element ? new TextPlacement(element) : null;
        private WeakReference<DrawingContext>? _context;
        private int _next;
        internal long Bytes => _pieces.Sum(p => p.Bytes);
        internal void Clear() { foreach (var piece in _pieces) piece.Release(); _pieces.Clear(); _context = null; _next = 0; }
        internal Slot Get(DrawingContext dc, TextImage image, DirectLayout layout)
        {
            if (_context == null || !_context.TryGetTarget(out var last) || last != dc)
            {
                if (_next < _pieces.Count) _pieces.RemoveRange(_next, _pieces.Count - _next);
                (_context ??= new(dc)).SetTarget(dc);
                _next = 0;
            }
            int slot = _next++;
            if (slot < _pieces.Count && _pieces[slot].Key == image.Key) return _pieces[slot];
            var entry = new Slot(image.Key, DirectTextRenderer.Current.Raster(image.Key, layout));
            if (slot < _pieces.Count) _pieces[slot] = entry;
            else _pieces.Add(entry);
            return entry;
        }
    }

    private static readonly ConditionalWeakTable<Visual, Images> Owners = new();
    internal static long BitmapBytes(Visual owner) => Owners.TryGetValue(owner, out var images) ? images.Bytes : 0;
    private static Images For(Visual owner) => Owners.GetValue(owner, visual =>
    {
        var images = new Images(visual);
        if (visual is FrameworkElement element) element.Unloaded += (_, _) => images.Clear();
        return images;
    });

    internal static PixelGrid Grid(Visual owner, double dpi) => For(owner).Placement?.At(dpi) ?? PixelGrid.Of(owner, dpi);

    private readonly record struct Calibration(LayoutRequest Sample, double Sx, double Sy, double XPhase, double MiddlePhase, bool Aliased);
    private static readonly Dictionary<Calibration, double> Rises = [];
    private static int _fontVersion = -1;

    // Centre by the reference ink in device pixels. Hinting and the system's contrast curve affect its first
    // and last rows. Measure that same native raster at the requested phase once per sample, scale and phase.
    internal static double Rise(LayoutRequest request, InkKind kind, PixelGrid grid, double x, double middle, bool aliased)
    {
        if (_fontVersion != Fonts.Version) { Rises.Clear(); _fontVersion = Fonts.Version; }
        var sample = request with { Text = kind switch { InkKind.Wide => request.Text.Trim(), InkKind.Digits => "0123456789", _ => "HEXZ" } };
        double xPhase = PixelGrid.Phase(x * grid.X + grid.PhaseX);
        double yPhase = PixelGrid.Phase(middle * grid.Y + grid.PhaseY);
        var key = new Calibration(sample, grid.X, grid.Y, xPhase, yPhase, aliased);
        if (Rises.TryGetValue(key, out double known)) return known;
        var renderer = DirectTextRenderer.Current;
        var layout = renderer.Layout(sample);
        var phase = new PixelGrid(grid.X, grid.Y, xPhase, yPhase);
        double top = (layout.Overhang.Top - (layout.Metrics.LayoutHeight + layout.Overhang.Bottom)) / 2;
        double bestTop = top, bestError = double.PositiveInfinity;
        double? below = null, above = null;
        for (int i = 0; i < 8; i++)
        {
            var image = TextImage.At(layout, sample, phase, 0, top, Colors.White, aliased, compact: true);
            var pixels = renderer.RenderPixels(image.Key, layout);
            double error = InkMiddle(pixels, image.Key.Width, image.Key.Height) + image.Destination.Y * grid.Y;
            if (!double.IsFinite(error)) break;
            if (Math.Abs(error) < bestError) { bestError = Math.Abs(error); bestTop = top; }
            if (bestError < .055) break;
            // The coverage changes in steps. Once two origins straddle the desired centre, a
            // full error correction can keep jumping over the best phase (e.g. 晴天 at 14.5 DIP).
            if (error < 0) below = top; else above = top;
            top = below is { } lo && above is { } hi ? (lo + hi) / 2 : top - error / grid.Y;
        }
        double rise = bestTop + layout.Baseline;
        if (Rises.Count >= 2048) Rises.Clear();
        Rises[key] = rise;
        return rise;
    }

    private static double InkMiddle(byte[] pixels, int width, int height)
    {
        int stride = 4 * width;
        int first = -1, last = -1;
        byte upper = 0, lower = 0;
        for (int y = 0; y < height; y++)
        {
            byte coverage = 0;
            for (int x = y * stride + 3; x < (y + 1) * stride; x += 4) coverage = Math.Max(coverage, pixels[x]);
            if (coverage <= 5) continue;
            if (first < 0) { first = y; upper = coverage; }
            last = y; lower = coverage;
        }
        return first < 0 ? double.NaN : (first + 1 - upper / 255d + last + lower / 255d) / 2;
    }

    internal static double Draw(DrawingContext dc, Visual owner, LayoutRequest request, InkKind kind, Brush brush,
        double x, double middle, PixelGrid grid, IReadOnlyList<(int Start, int Length, Brush Brush)>? ranges)
    {
        bool aliased = TextOptions.GetTextRenderingMode(owner) == TextRenderingMode.Aliased;
        double baseline = CompactText.Place(request, kind, grid, x, middle, aliased);
        var layout = DirectTextRenderer.Current.Layout(request);
        var solid = ranges is null ? brush as SolidColorBrush : null;
        var image = TextImage.At(layout, request, grid, x, baseline - layout.Baseline, solid?.Color ?? Colors.White, aliased, compact: true);
        var slot = For(owner).Get(dc, image, layout);
        if (solid != null)
        {
            dc.PushOpacity(solid.Opacity);
            slot.Drawing.Rect = image.Destination;
            dc.DrawDrawing(slot.Drawing);
            dc.Pop();
        }
        else
        {
            // The karaoke brushes move in the marquee's coordinates. Keep their color and animation in WPF,
            // using only the native glyph coverage as a mask.
            dc.PushOpacityMask(slot.Mask(image.Destination));
            if (ranges is null) dc.DrawRectangle(brush, null, image.Destination);
            else foreach (var (start, length, paint) in ranges)
            {
                layout.Native.HitTestTextPosition((uint)start, false, out var from);
                layout.Native.HitTestTextPosition((uint)(start + length - 1), true, out var to);
                double left = start == 0 ? image.Destination.Left : x + from.X;
                double right = start + length == request.Text.Length ? image.Destination.Right : x + to.X;
                dc.DrawRectangle(paint, null, new Rect(new Point(left, image.Destination.Top), new Point(right, image.Destination.Bottom)));
            }
            dc.Pop();
        }
        return layout.Metrics.WidthIncludingTrailingWhitespace;
    }
}
