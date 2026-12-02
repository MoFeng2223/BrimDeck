using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// The clock in the middle of the header, and the page switch fitted to the room left of it: the pages that do not fit go into the
// more button's list. The capsule under the chosen button is placed in MainWindow.PageSwitch.cs.
public partial class MainWindow
{
    // The clock always stands in the middle of the panel. The page switch keeps to the room left of it; FitPageSwitch moves the
    // pages that do not fit there into the more button's list.
    private void PlaceClock()
    {
        ClockLabel.HorizontalAlignment = HorizontalAlignment.Center;
        ClockLabel.Margin = new Thickness(0);
        RenderPageNavigation();
    }

    // Each page button is 28 DIP wide with 1 DIP between buttons, inside the switch's 2 DIP padding; the more button is 40 DIP.
    // Where all the pages would fit with buttons a little narrower, down to 24 DIP (as wide as they are high), the buttons narrow
    // and no page goes to the more button.
    private const double SwitchButtonWidth = 28, SwitchNarrowWidth = 24, SwitchMoreWidth = 40, ClockGap = 8, PagerGap = 11;

    // The number of page buttons in the switch, whether the more button shows, and the buttons' width, as FitPageSwitch last set them.
    private (int Direct, bool More, double Each) _switchFit;
    // The usage page's application pager (‹ 1/2 ›) while the usage page shows it; 0 otherwise.
    private double PagerWidth()
    {
        if (!IsUsagePage || _details || ApplicationPages.Children.Count == 0) return 0;
        double width = 0;
        foreach (UIElement child in ApplicationPages.Children) { child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); width += child.DesiredSize.Width; }
        return width;
    }

    // What the more button's icon was last made for.
    private object? _moreGlyphKey;

    // Three dots, or the chosen page's icon while the chosen page is in the list; a dot while the notices page is in the list and
    // has notices not seen yet, unless the button already shows the bell with its own dot.
    private void UpdateMoreButton()
    {
        var chosen = _pagesInMenu.FirstOrDefault(page => page.Id == CurrentPageId);
        PageMoreButton.Foreground = UI.Brush(chosen is not null ? Look.Primary : Look.Secondary);
        object glyph = chosen?.BuiltIn is { } builtIn ? (builtIn, ShelfPageIcon.Data, NoticesBadge.Visibility, NoticesBadge.Fill) : "dots";
        if (!Equals(glyph, _moreGlyphKey))
        {
            _moreGlyphKey = glyph;
            PageMoreGlyph.Content = chosen?.BuiltIn is { } selected ? PageGlyph(selected, PageMoreButton) : MoreDots(PageMoreButton);
        }
        PageMoreBadge.Visibility = _pagesInMenu.Any(page => page.BuiltIn == DeckPage.Notices) && CurrentPage != DeckPage.Notices && NoticesBadge.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(PageMoreButton, chosen is null ? Loc.T("更多页面", "More pages")
            : Loc.T("更多页面：", "More pages: ") + (chosen.BuiltIn is { } page ? PageTitle(page) : Loc.T(chosen.Title, chosen.TitleEn)));
    }

    private void PageMore_Click(object sender, RoutedEventArgs e) => OpenPagesMenu();

    // The page's names, as the settings' list of pages gives them.
    private string PageTitle(DeckPage page) => page switch
    {
        DeckPage.Music => Loc.T("音乐", "Music"),
        DeckPage.Monitor => Loc.T("系统监控", "System monitor"),
        DeckPage.Clipboard => Settings.ShelfShown switch
        {
            ShelfShown.Clipboard => Loc.T("剪贴板", "Clipboard"),
            ShelfShown.Files => Loc.T("文件中转", "File transfer"),
            _ => Loc.T("剪贴板与文件中转", "Clipboard and file transfer")
        },
        DeckPage.Devices => Loc.T("设备电量", "Device batteries"),
        DeckPage.Notices => Loc.T("通知", "Notices"),
        DeckPage.Agenda => Loc.T("计划", "Planner"),
        DeckPage.Weather => Loc.T("天气", "Weather"),
        DeckPage.Usage => Loc.T("AI 用量", "AI usage"),
        // A page added later and not named here shows no name of another page.
        _ => page.ToString()
    };

    // A copy of the page button's icon as it is drawn now (the clipboard page's icon and the bell's dot change). Its lines take
    // the foreground of the given button, or the menu's secondary color without one.
    private FrameworkElement PageGlyph(DeckPage page, Button? owner)
        => PageButton(page).Content is UIElement icon && CopyGlyph(icon, owner) is FrameworkElement copy ? copy : MoreDots(owner);
    private UIElement? CopyGlyph(UIElement part, Button? owner)
    {
        switch (part)
        {
            case Path path:
                var copy = new Path
                {
                    Data = path.Data?.CloneCurrentValue(), Fill = path.Fill, StrokeThickness = path.StrokeThickness, Stretch = path.Stretch,
                    StrokeStartLineCap = path.StrokeStartLineCap, StrokeEndLineCap = path.StrokeEndLineCap, StrokeLineJoin = path.StrokeLineJoin,
                    Clip = path.Clip?.CloneCurrentValue(), Visibility = path.Visibility, IsHitTestVisible = false
                };
                if (path.Stroke is not null) Paint(copy, owner);
                return copy;
            case Viewbox box:
                return new Viewbox { Width = box.Width, Height = box.Height, Child = box.Child is { } inner ? CopyGlyph(inner, owner) : null };
            case Panel panel:
                Panel copied = panel is Canvas ? new Canvas() : new Grid();
                copied.Width = panel.Width; copied.Height = panel.Height;
                foreach (UIElement child in panel.Children) if (CopyGlyph(child, owner) is { } c) copied.Children.Add(c);
                return copied;
            default:
                return null;
        }
    }
    // Three dots across a 16 DIP box, drawn like the page icons: a 24 unit drawing at 16.
    private FrameworkElement MoreDots(Button? owner)
    {
        var dots = new Path { Data = Geometry.Parse("M 5,12 L 5,12 M 12,12 L 12,12 M 19,12 L 19,12"), StrokeThickness = 2.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        Paint(dots, owner);
        return new Viewbox { Width = 16, Height = 16, Child = new Canvas { Width = 24, Height = 24, Children = { dots } } };
    }
    private void Paint(Shape shape, Button? owner)
    {
        if (owner is null) shape.Stroke = UI.Brush(Look.Secondary);
        else shape.SetBinding(Shape.StrokeProperty, new Binding(nameof(Button.Foreground)) { Source = owner });
    }
}
