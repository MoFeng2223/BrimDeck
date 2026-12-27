using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BrimDeck;

// The settings window's pictures of the island or the panel on a desktop. All stand on one desktop, the demonstrations' own
// (Assets\Demos\wallpaper.jpg). The cards' panels (Assets\Previews) are taken from the panel itself with made-up content by
// scripts/readme-media (the settings-cards scene) and are the same for everyone, whatever theme, font and pages this BrimDeck is set
// to; only the language follows the interface.
internal static class DesktopPreview
{
    // A card's picture: how wide it is at most, how high with the collapsed island and with the open panel, and the space between cards.
    public const double Width = 239, Collapsed = 84, Expanded = 128, Gap = 16;
    // How large the panel is shown against its own size, and how many pixels its pictures have for each DIP shown.
    public const double ClosedZoom = .82, StyleZoom = .72, OpenZoom = .47, Detail = 3;

    // Kept only while something shows it.
    private static readonly WeakReference<BitmapSource?> Kept = new(null);
    private static BitmapSource Wallpaper
    {
        get
        {
            // Half its size: enough for a card at 200 %, and quicker to read and to draw.
            if (!Kept.TryGetTarget(out var picture)) Kept.SetTarget(picture = DemoPictures.Shared("wallpaper.jpg", 840));
            return picture!;
        }
    }

    // The desktop across a surface of any width, from its middle.
    public static ImageBrush Desktop() => Desktop(new Rect(0, 0, 1, 1));
    private static ImageBrush Desktop(Rect part)
    {
        var brush = new ImageBrush(Wallpaper) { Stretch = Stretch.UniformToFill, Viewbox = part };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality); brush.Freeze();
        return brush;
    }

    // A card's picture, which shrinks with the card. name: the panel's picture, without the language.
    public static FrameworkElement Card(string name, bool expanded)
    {
        double height = expanded ? Expanded : Collapsed;
        // The part of the desktop behind it: how wide the whole desktop would be, and where the part begins.
        var (whole, left, top) = expanded ? (300d, 30d, 34d) : (340d, 50d, 64d); double tall = whole * Wallpaper.PixelHeight / Wallpaper.PixelWidth;
        var panel = DemoPictures.Read("previews." + name);
        var image = new Image { Source = panel, Width = panel.PixelWidth / Detail, Height = panel.PixelHeight / Detail, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var scene = new Grid { Width = Width, Height = height, UseLayoutRounding = false, IsHitTestVisible = false };
        scene.Children.Add(new Border { CornerRadius = new CornerRadius(7), Background = Desktop(new Rect(left / whole, top / tall, Width / whole, height / tall)) });
        scene.Children.Add(image);
        return new Viewbox { Child = scene, Stretch = Stretch.Uniform };
    }
}
