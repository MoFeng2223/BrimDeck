using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// Diagrams for the cards that choose the open music page's layout: the cover, the title and the artist, and the lyric lines with the
// current one stronger, where the page puts them (MusicLayout). The cover and the lyrics come and go with what the page shows. Drawn in
// the settings' own colors.
internal static class MusicLyricsPreview
{
    private const double Width = 200, Height = 84;

    public static FrameworkElement Create(SettingsPalette palette, MusicLyricsLayout layout, MusicLyricsAlign align, bool cover, bool lyrics)
    {
        var ink = UI.Brush(palette.InputBorder); var canvas = new Canvas { Width = Width, Height = Height, Background = UI.Brush(palette.Inset), IsHitTestVisible = false };
        void Put(double x, double y, double width, double height, double radius, double strength)
        {
            var part = new Rectangle { Width = width, Height = height, RadiusX = radius, RadiusY = radius, Fill = ink, Opacity = strength };
            Canvas.SetLeft(part, x); Canvas.SetTop(part, y); canvas.Children.Add(part);
        }
        // A line of words from x, or around it.
        void Words(double x, double y, double width, double strength, bool centered = false) => Put(centered ? x - width / 2 : x, y, width, 4, 2, strength);
        void Titles(double x, double y, double width, bool centered = false) { Words(x, y, width, .8, centered); Words(x, y + 10, width * .65, .45, centered); }
        void Lines(double x, double y, double step, double[] widths, int current, bool centered = false) { for (int i = 0; i < widths.Length; i++) Words(x, y + i * step, widths[i], i == current ? .8 : .35, centered); }

        if (layout == MusicLyricsLayout.Columns)
        {
            // Without the lyrics the only column stands in the middle, with no divider.
            double middle = lyrics ? 50 : Width / 2;
            if (cover) Put(middle - 17, 13, 34, 34, 4, .55);
            Titles(middle, cover ? 55 : 35, 48, centered: true);
            if (lyrics) { Put(94, 14, 1, 56, 0, .5); Lines(110, 16, 12, [54, 64, 72, 62, 50], 2); }
        }
        else if (cover)
        {
            Put(18, 16, 52, 52, 4, .55);
            Titles(82, lyrics ? 18 : 35, 60);
            if (lyrics) Lines(82, 42, 11, [72, 92, 80], 1);
        }
        else
        {
            bool centered = align == MusicLyricsAlign.Center; double x = centered ? Width / 2 : 18;
            Titles(x, 14, 64, centered); Lines(x, 42, 11, [88, 70, 88], 1, centered);
        }
        return new Border { CornerRadius = new CornerRadius(9), Background = UI.Brush(palette.Inset), Child = new Viewbox { Child = canvas, Stretch = Stretch.Uniform, Margin = new Thickness(2) } };
    }
}
