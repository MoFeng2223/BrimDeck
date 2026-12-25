using System.Windows;
using System.Windows.Controls;

namespace BrimDeck;

// Cards of one width in as many columns as fit, each at least Least wide; the columns share the width, so the cards reach both edges.
internal sealed class SettingsCardGrid : Panel
{
    public double Least { get; init; } = 96;
    public double Gap { get; init; } = 12;
    // Between one line of cards and the next, whose cards end with their names.
    public double Below { get; init; } = 8;

    private (int Columns, double Width) Fit(double width)
    {
        if (!double.IsFinite(width)) return (Math.Max(1, InternalChildren.Count), Least);
        int columns = Math.Max(1, (int)Math.Floor((width + Gap + .01) / (Least + Gap)));
        return (columns, Math.Max(0, (width - (columns - 1) * Gap) / columns));
    }
    protected override Size MeasureOverride(Size available)
    {
        var (columns, width) = Fit(available.Width); double height = 0, row = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            if (i > 0 && i % columns == 0) { height += row + Below; row = 0; }
            InternalChildren[i].Measure(new Size(width, double.PositiveInfinity)); row = Math.Max(row, InternalChildren[i].DesiredSize.Height);
        }
        return new Size(columns * width + (columns - 1) * Gap, height + row);
    }
    protected override Size ArrangeOverride(Size final)
    {
        var (columns, width) = Fit(final.Width); double top = 0;
        for (int start = 0; start < InternalChildren.Count; start += columns)
        {
            var row = InternalChildren.Cast<UIElement>().Skip(start).Take(columns).ToList(); double height = row.Max(card => card.DesiredSize.Height);
            for (int i = 0; i < row.Count; i++) row[i].Arrange(new Rect(i * (width + Gap), top, width, height));
            top += height + Below;
        }
        return final;
    }
}
