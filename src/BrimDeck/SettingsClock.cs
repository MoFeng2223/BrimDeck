using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private static string ColorName(ClockColor color) => color switch
    {
        ClockColor.Amber => Loc.T("琥珀", "Amber"), ClockColor.Cyan => Loc.T("青色", "Cyan"), ClockColor.Pink => Loc.T("粉色", "Pink"),
        ClockColor.Lime => Loc.T("柠檬绿", "Lime"), ClockColor.Gradient => Loc.T("渐变", "Gradient"), ClockColor.Cover => Loc.T("跟随封面", "Cover color"),
        ClockColor.Custom => Loc.T("自定义颜色", "Custom color"), _ => Loc.T("主题默认色", "Theme default")
    };
    // The cover swatch shows a sample cover color under its note.
    private Brush ColorSwatchFill(ClockColor color) => color switch
    {
        ClockColor.Gradient => ClockFace.Fill(S.ClockGradient.Select(ClockFace.Parse).ToList()),
        ClockColor.Custom => ClockFace.Fill([ClockFace.Parse(S.ClockCustomColor)]),
        ClockColor.Cover => ClockFace.Fill([SampleCover]),
        // As the panel draws them on the current theme's surface.
        _ => ClockFace.Fill([PanelTheme.Readable(ClockFace.Preset(color), PanelThemes.TextContrast)])
    };
    private static readonly Color SampleCover = Color.FromRgb(0xE0, 0xA4, 0x8C);
    // A mark over a swatch (the cover's note, the custom color's pencil): dark on light colors and light on dark ones.
    private static string SwatchInk(Color under) => .2126 * under.R + .7152 * under.G + .0722 * under.B > 150 ? "#B3202027" : "#E6FFFFFF";
    // A pencil over the custom color marks it as editable.
    private static FrameworkElement Pencil(Color under)
    {
        var path = new Path { Data = Geometry.Parse("M 4.5,19.5 L 5.5,15 L 16,4.5 L 19.5,8 L 9,18.5 Z M 14,6.5 L 17.5,10"), Stroke = UI.Brush(SwatchInk(under)),
            StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        var canvas = new Canvas { Width = 24, Height = 24 }; canvas.Children.Add(path);
        return new Viewbox { Width = 12, Height = 12, Child = canvas, IsHitTestVisible = false, UseLayoutRounding = false };
    }
    private void AttachClockPicker(ButtonBase target, Func<string> current, string standard, Action<string> apply) => AttachClockPicker(target, current, () => standard, apply);
    // Opens the color picker under the button with the color as it is when clicked; "默认" restores the standard one.
    private void AttachClockPicker(ButtonBase target, Func<string> current, Func<string> standard, Action<string> apply)
    {
        var popup = new Popup { PlacementTarget = target, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        popup.Opened += (_, _) => target.IsHitTestVisible = false;
        PopupMotion.Attach(popup);
        popup.Closed += (_, _) => target.IsHitTestVisible = true;
        target.Click += (_, _) =>
        {
            string color = current(), fallback = standard();
            popup.Child = ColorPicker(color, string.Equals(color, fallback, StringComparison.OrdinalIgnoreCase), value => { popup.IsOpen = false; PopupMotion.AfterClose(() => apply(value.Length > 0 ? value : fallback)); });
            PopupMotion.Open(popup);
        };
    }
}
