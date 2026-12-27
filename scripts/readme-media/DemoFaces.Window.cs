using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The pictures of the demonstrations in SettingsDemos.Window.cs (DemoFacesScene).
internal sealed partial class Renderer
{
    // The settings window as it is when BrimDeck is new, on the page with "raise once", and what it says after the button is used. Its
    // other pages name displays, accounts and folders of this PC; this one names nothing.
    private async Task DemoFacesWindow()
    {
        const double wide = 840, high = 500, scale = 1.5;
        // Where the demonstration clicks (SettingsWindow.RaiseButton).
        var click = (Point)typeof(SettingsWindow).GetField("RaiseButton", Program.Any)!.GetValue(null)!;
        var usual = new DeckSettings { Language = _settings.Language, Theme = SettingsTheme.Light, Animations = false };
        foreach (var property in typeof(DeckSettings).GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)) if (property is { CanRead: true, CanWrite: true } && property.GetIndexParameters().Length == 0) property.SetValue(_settings, property.GetValue(usual));
        var window = new SettingsWindow(app); var place = new SettingsPlace(BrimDeck.SettingsPage.Window, "top"); window.Go(place);
        var root = window.RootVisual; var resources = window.Resources; window.Content = null; root.Resources = resources;
        System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily); TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        void Lay() { root.Measure(new Size(wide, high)); root.Arrange(new Rect(0, 0, wide, high)); root.UpdateLayout(); }
        Lay(); await Settle(); Program.Call(window, "RefreshRows", []); Lay(); window.Go(place); await Settle(); Lay();
        BitmapSource Take() { var taken = new RenderTargetBitmap((int)(wide * scale), (int)(high * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); taken.Render(root); taken.Freeze(); return taken; }
        void Keep(string name, BitmapSource picture) { Write(picture, System.IO.Path.Combine(output, name + ".png")); _faces[name] = new { w = picture.PixelWidth / scale, h = picture.PixelHeight / scale }; Console.WriteLine($"{name}: {picture.PixelWidth} x {picture.PixelHeight} pixels"); }
        string raise = Loc.T("置顶", "Raise"); var button = Below(root).OfType<Button>().Single(button => button.Content as string == raise);
        var box = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
        if (!Rect.Inflate(box, -6, -6).Contains(click)) throw new InvalidOperationException($"The demonstration clicks at {click}, the button is at {box}.");
        Keep("settings", Take());
        Program.Call(window, "Toast", [typeof(string), typeof(Action)], Loc.T("已置顶一次", "Raised once"), null); Lay(); await Settle(); Lay();
        var toast = (FrameworkElement)Program.Field(window, "_toast")!; var said = toast.TransformToAncestor(root).TransformBounds(new Rect(toast.RenderSize));
        // Centred as the message is, and down to the window's edge.
        int left = (int)Math.Floor((said.X - 2) * scale), top = (int)Math.Floor((said.Y - 2) * scale), all = (int)(wide * scale);
        Keep("settings-raised", new CroppedBitmap(Take(), new Int32Rect(left, top, all - 2 * left, (int)(high * scale) - top)));
        window.Close(); await DemoFresh();
    }

    private static IEnumerable<DependencyObject> Below(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var below in Below(child)) yield return below; }
    }
}
