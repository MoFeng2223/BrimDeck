using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using Path = System.Windows.Shapes.Path;

namespace BrimDeck;

// The icons of the panel's pages, as strokes: the page switch's buttons (MainWindow.xaml) and the settings' order of the pages
// (OrderSamples) draw the same ones. In a box of 24, the notices' bell in one of 16. Tray: the clipboard page while it shows the
// file transfer alone or in front.
public static class PageIcons
{
    public static readonly Geometry Usage = Frozen("M 4,21 L 4,16 M 9,21 L 9,13 M 14,21 L 14,15 M 19,21 L 19,10 M 3,12 L 9,6 L 14,10 L 21,3 M 16,3 L 21,3 L 21,8");
    public static readonly Geometry Music = Frozen("M 9,18 V 5.5 L 20,3.3 V 16 M 9,18 A 3,3 0 1 1 3,18 A 3,3 0 1 1 9,18 M 20,16 A 3,3 0 1 1 14,16 A 3,3 0 1 1 20,16");
    public static readonly Geometry Monitor = Frozen("M 2,12 H 5.6 L 9.2,3.6 L 14.8,20.4 L 18.4,12 H 22");
    public static readonly Geometry Clipboard = Frozen("M 8.5,4.5 H 6.5 A 2,2 0 0 0 4.5,6.5 V 19.5 A 2,2 0 0 0 6.5,21.5 H 17.5 A 2,2 0 0 0 19.5,19.5 V 6.5 A 2,2 0 0 0 17.5,4.5 H 15.5 M 9.5,2.5 H 14.5 A 1,1 0 0 1 15.5,3.5 V 5.5 A 1,1 0 0 1 14.5,6.5 H 9.5 A 1,1 0 0 1 8.5,5.5 V 3.5 A 1,1 0 0 1 9.5,2.5 Z M 8.5,11.5 H 15.5 M 8.5,15.5 H 13");
    public static readonly Geometry Tray = Frozen("M 3,13 L 6,5 H 18 L 21,13 V 18 A 1.5,1.5 0 0 1 19.5,19.5 H 4.5 A 1.5,1.5 0 0 1 3,18 Z M 3,13 H 8.5 L 10,15 H 14 L 15.5,13 H 21");
    public static readonly Geometry Weather = Frozen("M12 2v2M4.93 4.93l1.41 1.41M20 12h2M19.07 4.93l-1.41 1.41M15.95 12.65a4 4 0 0 0-5.93-4.13M13 22H7a5 5 0 1 1 4.9-6H13a3 3 0 0 1 0 6z");
    public static readonly Geometry Devices = Frozen("M 5,6 H 16 A 3,3 0 0 1 19,9 V 15 A 3,3 0 0 1 16,18 H 5 A 3,3 0 0 1 2,15 V 9 A 3,3 0 0 1 5,6 Z M 22,10.5 V 13.5 M 6.5,10 V 14 M 10.5,10 V 14 M 14.5,10 V 14");
    public static readonly Geometry Notices = Frozen("M 2,12.5 H 14 M 3.5,12.5 V 6 A 4.5,4.5 0 0 1 12.5,6 V 12.5 M 6.5,13 A 1.5,1.5 0 0 0 9.5,13");
    public static readonly Geometry Agenda = Frozen("M8 2.5V6M16 2.5V6M5 4.5h14a2 2 0 0 1 2 2v13a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-13a2 2 0 0 1 2-2zM3 10h18M9 15.5l2 2 4-4");

    // A page's icon as it stands on its button, where it is 16 DIP.
    internal static FrameworkElement Create(DeckPage page, Brush ink, double size)
    {
        Path Stroke(Geometry data, double width, bool round = true)
        {
            var cap = round ? PenLineCap.Round : PenLineCap.Flat;
            return new() { Data = data, Stroke = ink, StrokeThickness = width, StrokeStartLineCap = cap, StrokeEndLineCap = cap, StrokeLineJoin = PenLineJoin.Round };
        }

        var icon = page switch
        {
            DeckPage.Notices => new Grid { Width = 16, Height = 16, Children = { Stroke(Notices, 1.1) } },
            // Drawn smaller and higher in its box, as on its button (MainWindow.xaml, WeatherPageButton).
            DeckPage.Weather => new Grid { Width = 16, Height = 16, Children = { Scaled(Stroke(Weather, 1.89), 14, new Thickness(1, .5, 1, 1.5)) } },
            DeckPage.Music => Scaled(Stroke(Music, 1.65, round: false), 16),
            _ => Scaled(Stroke(page switch { DeckPage.Monitor => Monitor, DeckPage.Clipboard => Clipboard, DeckPage.Devices => Devices, DeckPage.Agenda => Agenda, _ => Usage }, 1.65), 16)
        };
        return new Viewbox { Width = size, Height = size, Child = icon, UseLayoutRounding = false };
    }
    // The file transfer's tray.
    internal static FrameworkElement CreateTray(Brush ink, double size)
        => new Viewbox { Width = size, Height = size, UseLayoutRounding = false, Child = Scaled(new Path { Data = Tray, Stroke = ink, StrokeThickness = 1.65, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round }, 16) };
    private static FrameworkElement Scaled(Path path, double size, Thickness margin = default) => new Viewbox { Width = size, Height = size, Margin = margin, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
    private static Geometry Frozen(string data) { var geometry = Geometry.Parse(data); geometry.Freeze(); return geometry; }
}
