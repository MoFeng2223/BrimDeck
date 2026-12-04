using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.WIC;
using TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode;
using DWeight = Vortice.DirectWrite.FontWeight;

namespace BrimDeck;

internal readonly record struct TextStyle(string Chain, float Size, int Weight, bool Italic = false, bool Tabular = false);
internal readonly record struct TextTail(int Start, TextStyle Style);
internal readonly record struct LayoutRequest(string Text, TextStyle Style, float Width = 65536,
    bool Wrap = false, bool Trim = false, TextTail? Tail = null, bool Center = false);

// The origin's device-pixel phase and both scale factors. Translation by whole pixels can reuse the same bitmap.
internal readonly record struct PixelGrid(double X, double Y, double PhaseX, double PhaseY)
{
    public static PixelGrid Of(Visual visual, double dpi)
    {
        var source = PresentationSource.FromVisual(visual);
        Visual root = visual;
        while (VisualTreeHelper.GetParent(root) is Visual parent) root = parent;
        var matrix = source?.CompositionTarget?.TransformToDevice ?? new Matrix(dpi, 0, 0, dpi, 0, 0);
        var transform = visual.TransformToAncestor(root);
        Point Device(double x, double y) => matrix.Transform(transform.Transform(new Point(x, y)));
        var origin = Device(0, 0);
        double sx = Device(1, 0).X - origin.X, sy = Device(0, 1).Y - origin.Y;
        return new(sx > 0 ? sx : dpi, sy > 0 ? sy : dpi, Phase(origin.X), Phase(origin.Y));
    }

    internal static double Phase(double x) => Math.Round(x - Math.Floor(x), 6) % 1;
}

internal sealed class DirectLayout(IDWriteTextLayout native) : IDisposable
{
    public readonly IDWriteTextLayout Native = native;
    public readonly TextMetrics Metrics = native.Metrics;
    public readonly float Baseline = native.LineMetrics[0].Baseline;
    public readonly OverhangMetrics Overhang = native.OverhangMetrics;
    public void Dispose() => Native.Dispose();
}

internal sealed class DirectTextRenderer
{
    // The app and the off-screen render checks both create WPF visuals on an STA dispatcher.
    private static readonly Lazy<DirectTextRenderer> Shared = new(() => new DirectTextRenderer());
    public static DirectTextRenderer Current
    {
        get
        {
            Application.Current?.Dispatcher.VerifyAccess();
            return Shared.Value;
        }
    }

    private readonly IDWriteFactory3 _write = Factory();
    private readonly ID2D1Factory _draw = D2D1.D2D1CreateFactory<ID2D1Factory>();
    private readonly IWICImagingFactory _wic = new();
    private readonly IDWriteRenderingParams _parameters;
    private readonly IDWriteRenderingParams3 _compactParameters;
    private readonly IDWriteTypography _tabular;
    private readonly Dictionary<TextStyle, IDWriteTextFormat1> _formats = [];
    private readonly Dictionary<LayoutRequest, DirectLayout> _layouts = [];
    private readonly Dictionary<string, IDWriteFontFallback> _fallbacks = [];
    private int _version = -1;
    private string _locale = "";

    private DirectTextRenderer()
    {
        _parameters = _write.CreateRenderingParams();
        using var defaults = _parameters.QueryInterface<IDWriteRenderingParams1>();
        _compactParameters = _write.CreateCustomRenderingParams(defaults.Gamma, defaults.EnhancedContrast,
            defaults.GrayscaleEnhancedContrast, 0, PixelGeometry.Flat, RenderingMode1.NaturalSymmetric, GridFitMode.Disabled);
        _tabular = _write.CreateTypography();
        _tabular.AddFontFeature(new FontFeature { NameTag = FontFeatureTag.TabularFigures, Parameter = 1 });
    }

    private static IDWriteFactory3 Factory()
    {
        using var factory = DWrite.DWriteCreateFactory<IDWriteFactory3>();
        return (IDWriteFactory3?)factory.QueryInterfaceOrNull<IDWriteFactory8>()
            ?? (IDWriteFactory3?)factory.QueryInterfaceOrNull<IDWriteFactory7>()
            ?? (IDWriteFactory3?)factory.QueryInterfaceOrNull<IDWriteFactory6>()
            ?? factory.QueryInterface<IDWriteFactory5>();
    }

    private unsafe IDWriteFontFallback Fallback(string chain)
    {
        if (_fallbacks.TryGetValue(chain, out var fallback)) return fallback;
        var families = chain.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        using var builder = _write.CreateFontFallbackBuilder();
        // One mapping with an ordered family array. The builder copies the UTF-16 names before returning.
        if (families.Length > 1)
        {
            var names = new nint[families.Length - 1];
            try
            {
                for (int i = 0; i < names.Length; i++) names[i] = Marshal.StringToCoTaskMemUni(families[i + 1]);
                fixed (nint* pointers = names)
                    builder.AddMapping([new UnicodeRange { Last = 0x10FFFF }], 1, (nint)pointers, (uint)names.Length, null, null, null, 1);
            }
            finally { foreach (var name in names) Marshal.FreeCoTaskMem(name); }
        }
        using var system = _write.SystemFontFallback;
        builder.AddMappings(system);
        return _fallbacks[chain] = builder.CreateFontFallback();
    }

    private IDWriteTextFormat1 Format(TextStyle style)
    {
        if (_formats.TryGetValue(style, out var format)) return format;
        using var basic = _write.CreateTextFormat(style.Chain.Split(',')[0].Trim(), null, (DWeight)style.Weight,
            style.Italic ? Vortice.DirectWrite.FontStyle.Italic : Vortice.DirectWrite.FontStyle.Normal,
            Vortice.DirectWrite.FontStretch.Normal, style.Size, _locale);
        format = basic.QueryInterface<IDWriteTextFormat1>();
        format.FontFallback = Fallback(style.Chain);
        return _formats[style] = format;
    }

    private static void Clear<TKey, TValue>(Dictionary<TKey, TValue> entries) where TKey : notnull where TValue : IDisposable
    {
        foreach (var value in entries.Values) value.Dispose();
        entries.Clear();
    }

    public DirectLayout Layout(LayoutRequest request)
    {
        if (_version != Fonts.Version || _locale != CultureInfo.CurrentUICulture.Name || _formats.Count >= 192)
        {
            Clear(_layouts); Clear(_formats); Clear(_fallbacks);
            _version = Fonts.Version; _locale = CultureInfo.CurrentUICulture.Name;
        }
        if (_layouts.TryGetValue(request, out var layout)) return layout;
        if (_layouts.Count >= 768) Clear(_layouts);
        var format = Format(request.Style);
        var native = _write.CreateTextLayout(request.Text, format, request.Width, 65536);
        native.WordWrapping = request.Wrap ? WordWrapping.Wrap : WordWrapping.NoWrap;
        if (request.Center) native.TextAlignment = Vortice.DirectWrite.TextAlignment.Center;
        if (request.Trim)
        {
            using var sign = _write.CreateEllipsisTrimmingSign(format);
            native.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character }, sign);
        }
        if (request.Style.Tabular) native.SetTypography(_tabular, new TextRange(0, (uint)request.Text.Length));
        if (request.Tail is { } tail)
        {
            var range = TailRange(request, tail);
            native.SetFontFamilyName(tail.Style.Chain.Split(',')[0].Trim(), range);
            native.SetFontSize(tail.Style.Size, range);
            native.SetFontWeight((DWeight)tail.Style.Weight, range);
        }
        return _layouts[request] = new DirectLayout(native);
    }

    private static TextRange TailRange(LayoutRequest request, TextTail tail) =>
        new((uint)tail.Start, (uint)(request.Text.Length - tail.Start));

    internal readonly record struct RasterKey(LayoutRequest Request, int Width, int Height, double ScaleX, double ScaleY,
        double OriginX, double OriginY, Color Color, Color TailColor, bool Aliased, int FontVersion, bool Compact);

    // OriginX/Y are device pixels inside the tightly bounded bitmap. DWrite lays out in DIPs.
    internal byte[] RenderPixels(RasterKey key, DirectLayout layout)
    {
        using var bitmap = _wic.CreateBitmap((uint)key.Width, (uint)key.Height, Vortice.WIC.PixelFormat.Format32bppPBGRA);
        using var target = _draw.CreateWicBitmapRenderTarget(bitmap, new RenderTargetProperties(RenderTargetType.Software,
            new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            (float)(96 * key.ScaleX), (float)(96 * key.ScaleY), RenderTargetUsage.None, FeatureLevel.Default));
        target.TextAntialiasMode = key.Aliased ? TextAntialiasMode.Aliased : TextAntialiasMode.Grayscale;
        target.TextRenderingParams = key.Compact && !key.Aliased ? _compactParameters : _parameters;
        ID2D1SolidColorBrush Brush(Color c) => target.CreateSolidColorBrush(new Vortice.Mathematics.Color4(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f));
        using var brush = Brush(key.Color);
        using var tailBrush = key.Request.Tail.HasValue ? Brush(key.TailColor) : null;
        var range = key.Request.Tail is { } tail ? TailRange(key.Request, tail) : default;
        if (tailBrush != null) layout.Native.SetDrawingEffect(tailBrush, range);
        try
        {
            target.BeginDraw();
            target.Clear(new Vortice.Mathematics.Color4(0, 0, 0, 0));
            target.DrawTextLayout(new Vector2((float)(key.OriginX / key.ScaleX), (float)(key.OriginY / key.ScaleY)),
                layout.Native, brush, DrawTextOptions.NoSnap);
            target.EndDraw().CheckError();
        }
        finally { if (tailBrush != null) layout.Native.SetDrawingEffect(null, range); }
        var pixels = new byte[checked(key.Width * key.Height * 4)];
        bitmap.CopyPixels((uint)key.Width * 4, pixels);
        return pixels;
    }

    public BitmapSource Raster(RasterKey key, DirectLayout layout)
    {
        var pixels = RenderPixels(key, layout);
        var image = BitmapSource.Create(key.Width, key.Height, 96 * key.ScaleX, 96 * key.ScaleY, PixelFormats.Pbgra32, null, pixels, key.Width * 4);
        image.Freeze();
        return image;
    }
}

internal readonly record struct TextImage(DirectTextRenderer.RasterKey Key, Rect Destination)
{
    public static TextImage At(DirectLayout layout, LayoutRequest request, PixelGrid grid, double x, double y,
        Color color, bool aliased, Color tail = default, bool compact = false)
    {
        var ink = layout.Overhang;
        double px = x * grid.X + grid.PhaseX, py = y * grid.Y + grid.PhaseY;
        // Ink bounds include fallback glyphs, italic overhang and all wrapped lines. One guard pixel for antialiasing.
        double left = Math.Floor(px - ink.Left * grid.X) - 1, top = Math.Floor(py - ink.Top * grid.Y) - 1;
        int width = Math.Max(1, (int)(Math.Ceiling(px + (layout.Metrics.LayoutWidth + ink.Right) * grid.X) + 1 - left));
        int height = Math.Max(1, (int)(Math.Ceiling(py + (layout.Metrics.LayoutHeight + ink.Bottom) * grid.Y) + 1 - top));
        return new(new(request, width, height, grid.X, grid.Y, Math.Round(px - left, 6), Math.Round(py - top, 6), color,
            tail, aliased, Fonts.Version, compact), new Rect((left - grid.PhaseX) / grid.X, (top - grid.PhaseY) / grid.Y, width / grid.X, height / grid.Y));
    }
}
