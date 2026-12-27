using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// The collapsed island's surface for the settings window's previews of what stands on it.
internal static class CollapsedRowPreview
{
    // The surface holding child: a capsule, or a notch hanging from the top of the frame. scale: enlarges its corners with its height.
    public static FrameworkElement Surface(DeckSettings settings, FrameworkElement child, double height, double padding, double scale = 1)
    {
        bool capsule = settings.Style == CompactStyle.Capsule; var look = PanelTheme.Main;
        child.VerticalAlignment = VerticalAlignment.Center; child.HorizontalAlignment = HorizontalAlignment.Center;
        var island = new IslandBorder
        {
            Background = UI.Brush(look.Hex("surface")), MaterialOpacity = 1, Height = height, Child = child, Padding = new Thickness(padding, 0, padding, 0),
            ShoulderRadius = capsule ? 0 : 8 * scale, CornerRadius = capsule ? new CornerRadius(height / 2) : new CornerRadius(0, 0, 12 * scale, 12 * scale),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = capsule ? VerticalAlignment.Center : VerticalAlignment.Top
        };
        PanelTheme.Dress(island);
        return island;
    }
}
