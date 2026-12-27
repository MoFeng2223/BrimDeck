using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace BrimDeck;

// Choices shown as pictures: cards of one width in as many columns as fit (CardGrid), each a picture in a frame with its name under it.
public sealed partial class SettingsWindow
{
    // A theme's card: its picture in the frame, and its name (SettingsOptionCard).
    private const double OptionCardHeight = CompactStylePreview.ThemeHeight + 9 + 30;
    // Element: what goes into the grid. Mark: shows the card as chosen or not, without choosing it.
    private sealed record OptionCard(FrameworkElement Element, RadioButton Button, Action<bool> Mark);

    private OptionCard Card(string group, string name, FrameworkElement picture, Action chosen)
    {
        var button = CardButton(group, name, picture); bool marking = false;
        button.Checked += (_, _) => { if (!marking) chosen(); };
        return new(button, button, on => { marking = true; button.IsChecked = on; marking = false; });
    }

    private RadioButton CardButton(string group, string name, object picture)
    {
        var button = new RadioButton { Style = (Style)FindResource("SettingsOptionCard"), GroupName = group, Content = picture };
        var (line, mark) = CardName(name, out _); button.Tag = line; button.ToolTip = null;
        AutomationProperties.SetName(button, name);
        button.Checked += (_, _) => mark(true); button.Unchecked += (_, _) => mark(false);
        return button;
    }

    // The panel on a desktop (DesktopPreview), three cards in a line, whatever the window's width; a wider page leaves the rest empty.
    // picture: the panel's picture for a value. within: what the cards choose, for a screen reader, where their names alone do not say it.
    private RowControl DesktopCards<T>(string? within, bool expanded, IReadOnlyList<T> values, Func<T, string> name, Func<T, string> picture, Func<object?> now, Action<T> choose) where T : notnull
    {
        const double frame = 9;
        var grid = new CardGrid { Columns = values.Count, Gap = DesktopPreview.Gap, MaxWidth = values.Count * (DesktopPreview.Width + frame) + (values.Count - 1) * DesktopPreview.Gap, HorizontalAlignment = HorizontalAlignment.Left };
        string group = "desktop" + Guid.NewGuid().ToString("N"); var cards = new List<(T Value, OptionCard Card, Viewbox Place)>(); bool drawn = false;
        foreach (var value in values)
        {
            // As large as the picture that comes into it.
            var place = new Viewbox { Child = new Border { Width = DesktopPreview.Width, Height = expanded ? DesktopPreview.Expanded : DesktopPreview.Collapsed } };
            var card = Card(group, name(value), place, () => choose(value));
            // The row dims what cannot be used as a whole; the card's own dimming would come on top of it.
            card.Button.Opacity = 1; if (within is not null) AutomationProperties.SetName(card.Button, within + " · " + name(value));
            cards.Add((value, card, place)); grid.Children.Add(card.Element);
        }
        return new(grid, () =>
        {
            foreach (var (value, card, _) in cards) card.Mark(Equals(value, now()));
            if (drawn) return;
            drawn = true; foreach (var (value, _, place) in cards) Later(place, () => DesktopPreview.Card(picture(value), expanded));
        });
    }

    // Pictures that take a while to draw, and the end of a long list, come after the page: a few at a time, between the frames, each
    // fading into its place. Leaving the page drops what is still to come.
    private readonly Queue<Action> _later = [];
    private bool _laterAsked;
    private void Later(Decorator place, Func<FrameworkElement> draw)
    {
        Later(() => { var picture = draw(); place.Child = picture; Soft.Enter(picture, 0); });
    }
    // part: what make fills, faded in.
    private void Later(FrameworkElement part, Action make) => Later(() => { make(); Soft.Enter(part, 0); });
    private void Later(Action make) { _later.Enqueue(make); AskLater(); }
    private void AskLater()
    {
        if (_laterAsked) return;
        _laterAsked = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _laterAsked = false;
            var spent = Stopwatch.StartNew();
            // Their layout comes on top of making them, so two are enough at once.
            using (OwnFonts()) for (int i = 0; i < 2 && spent.ElapsedMilliseconds < 4 && _later.TryDequeue(out var draw); i++) draw();
            if (_later.Count > 0) AskLater();
        });
    }

    // A card's name in the middle under its picture, with a tick before it while it is chosen.
    private (FrameworkElement Line, Action<bool> Mark) CardName(string name, out TextBlock label)
    {
        var text = label = TextLine(name, 12.5, TextSecondary); text.TextTrimming = TextTrimming.CharacterEllipsis;
        var tick = Stroke("M 3.1,7.4 L 5.8,10 L 10.9,4.4", 14, 14, TextPrimary); tick.StrokeThickness = 1.75;
        const double gap = 6;
        var line = new MarkedLine(tick, text, gap) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        void Mark(bool on)
        {
            tick.Visibility = on ? Visibility.Visible : Visibility.Collapsed; line.Margin = new Thickness(on ? 0 : -gap, 0, 0, 0);
            text.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            text.SetResourceReference(TextBlock.ForegroundProperty, on ? "SettingsTextPrimary" : "SettingsTextSecondary");
        }
        Mark(false);
        return (line, Mark);
    }
}

// Lays its children out in columns of one width, as many as fit when each is at least Least wide.
internal sealed class CardGrid : Panel
{
    public double Least { get; init; } = 150;
    // Always this many columns, however narrow they are; 0 for as many as fit.
    public int Columns { get; init; }
    public double Gap { get; init; } = 12;
    // Between one line of cards and the next.
    public double Below { get; init; } = 12;
    // How many children there will be, each as high as Row, once those still to come are added: the grid takes their room already.
    public int Expected { get; set; }
    public double Row { get; init; }

    private (int Columns, double Width) Plan(double width)
    {
        if (!double.IsFinite(width)) return (Math.Max(1, InternalChildren.Count), Least);
        int columns = Columns > 0 ? Columns : Math.Max(1, (int)((width + Gap) / (Least + Gap)));
        return (columns, Math.Max(0, (width - Gap * (columns - 1)) / columns));
    }
    private List<double> Rows(int columns)
    {
        var rows = new List<double>();
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            if (i % columns == 0) rows.Add(0);
            rows[^1] = Math.Max(rows[^1], InternalChildren[i].DesiredSize.Height);
        }
        while (rows.Count * columns < Expected) rows.Add(Row);
        return rows;
    }
    protected override Size MeasureOverride(Size available)
    {
        var (columns, width) = Plan(available.Width);
        foreach (UIElement child in InternalChildren) child.Measure(new Size(width, double.PositiveInfinity));
        var rows = Rows(columns);
        return new Size(double.IsFinite(available.Width) ? available.Width : columns * width + Gap * (columns - 1), rows.Sum() + Below * Math.Max(0, rows.Count - 1));
    }
    protected override Size ArrangeOverride(Size final)
    {
        var (columns, width) = Plan(final.Width);
        var rows = Rows(columns); double top = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            if (i > 0 && i % columns == 0) top += rows[i / columns - 1] + Below;
            InternalChildren[i].Arrange(new Rect(i % columns * (width + Gap), top, width, rows[i / columns]));
        }
        return final;
    }
}
