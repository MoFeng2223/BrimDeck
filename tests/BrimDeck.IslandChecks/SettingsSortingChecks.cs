using System.Windows;
using System.Windows.Controls;
using BrimDeck;
using BrimDeck.Core;

// Putting the settings' items in order (SettingsSorting), without a window: a drag across the lines of a wrapping panel and past
// items of other heights, a press that moves nothing, a drag taken back, the keyboard, and what is switched off keeping its place; and
// the samples that stand for the parts and pages where their order is set (OrderSamples).
internal static class SettingsSortingChecks
{
    public static int Run()
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // Lines of 100: a and b, then c and d; without a, b and c share the first.
        var (wrap, words, order, said) = Made(new WrapPanel { Width = 100 }, true, [(60, 20), (40, 20), (30, 20), (50, 20)]);
        words.Press(wrap.Children.OfType<Border>().First(), wrap, new Point(10, 10));
        words.Follow(new Point(12, 11)); words.End(true);
        Check(order() == "abcd" && said is [false], "A press that hardly moves changes nothing.");
        Drag(wrap, words, 0, new Point(10, 10), new Point(55, 30), true);
        Check(order() == "bcad", "The first item was dropped on the second line: " + order());
        Check(said is [false, true], "The new order is said once.");
        string before = order(); Drag(wrap, words, 0, new Point(5, 5), new Point(90, 90), false);
        Check(order() == before && said is [false, true, false], "A drag taken back changes nothing.");
        var first = wrap.Children.OfType<Border>().First();
        words.Step(first, -1); Check(order() == before, "The first item cannot go further up.");
        words.Step(first, 1); Check(order() == $"{before[1]}{before[0]}{before[2..]}", "A key moves an item one place.");

        // A short item goes past a tall one once it is past the middle of the room they take.
        var (stack, lines, lined, _) = Made(new StackPanel(), false, [(100, 20), (100, 200), (100, 20)]);
        Drag(stack, lines, 0, new Point(5, 5), new Point(5, 85), true); Check(lined() == "abc", "Not yet past the tall one: " + lined());
        Drag(stack, lines, 0, new Point(5, 5), new Point(5, 125), true); Check(lined() == "bac", "Past the tall one: " + lined());

        Lead();
        static List<int> Saved(int[] whole, int[] rows) => SettingsSorting.Reorder(whole, item => item, rows);
        Check(Saved([1, 2, 3, 4, 5], [5, 3, 1]).SequenceEqual([5, 2, 3, 4, 1]), "What has no row keeps its place.");
        Check(Saved([1, 2, 3], []).SequenceEqual([1, 2, 3]) && Saved([1, 2, 3], [9, 3, 2, 1]).SequenceEqual([3, 2, 1]), "No row, or the row of an item removed meanwhile, changes nothing else.");
        var settings = new DeckSettings { NotchTransfer = true, ShelfShown = ShelfShown.Clipboard };
        Check(!Features.ShowsCollapsed(settings, CompactPart.Transfer), "The file count needs the file transfer.");
        settings.ShelfShown = ShelfShown.Both; Check(Features.ShowsCollapsed(settings, CompactPart.Transfer), "The file count shows with it.");
        Samples();
        Console.WriteLine("settings-sorting: PASS");
        return 0;
    }

    // An item that cannot be moved stands first; one let go of is said to be so once, also when it is moved again before it is in its place.
    private static void Lead()
    {
        var panel = new WrapPanel { Width = 100 }; var held = new List<string>(); string Shown() => string.Concat(panel.Children.OfType<FrameworkElement>().Select(item => item.Tag));
        var sorting = new SettingsSorting(panel, true, _ => { }) { Lifted = (item, up) => held.Add($"{item.Tag}{(up ? "+" : "-")}") };
        Border Item(double width, char tag) { var item = new Border { Width = width, Height = 20, Tag = tag }; sorting.Attach(item, item, item, alt: false); return item; }
        var lead = new Border { Width = 40, Height = 20, Tag = 'L' }; Border a = Item(30, 'a'), b = Item(30, 'b'), c = Item(30, 'c');
        sorting.Arrange([a, b, c], lead); Lay(panel); Check(Shown() == "Labc", "The fixed item stands first: " + Shown());
        // L, a and b share the first line; c is dragged to its start.
        sorting.Press(c, c, new Point(5, 25)); sorting.Follow(new Point(5, 5)); sorting.End(true, animate: false); Lay(panel);
        Check(Shown() == "Lcab", "Nothing goes before the fixed item: " + Shown());
        held.Clear(); sorting.Press(c, c, new Point(45, 5)); sorting.Follow(new Point(80, 5)); sorting.End(true); sorting.Arrange([c, a, b], lead); Lay(panel);
        Check(held is ["c+", "c-"] && Shown() == "Lcab", "An item let go of is said so once: " + string.Join(' ', held));
        sorting.Step(c, -1); Check(Shown() == "Lcab", "A key does not move an item before the fixed one.");
        sorting.Arrange([b, c, a], null); Check(Shown() == "bca", "The fixed item can go: " + Shown());
    }

    // Every part and page has a sample that leaves room at its sides in the narrowest window's columns (50), and is no higher than its place.
    private static void Samples()
    {
        foreach (object key in new[] { OrderSamples.Cover }.Concat(Features.All.Select(feature => (object)feature.Part)).Concat(DeckPages.Order.Cast<object>()))
        {
            var sample = OrderSamples.Create(key, 1); sample.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); var size = sample.DesiredSize;
            Check(size.Width is > 8 and <= 42 && size.Height is > 8 and <= 36, $"The sample of {key} is {size.Width:0.#} by {size.Height:0.#}.");
        }
    }

    private static (Panel, SettingsSorting, Func<string>, List<bool>) Made(Panel panel, bool wraps, (double Width, double Height)[] sizes)
    {
        var said = new List<bool>(); var sorting = new SettingsSorting(panel, wraps, said.Add);
        foreach (var (width, height) in sizes)
        {
            var item = new Border { Width = width, Height = height, Tag = (char)('a' + panel.Children.Count) };
            sorting.Attach(item, item, item, alt: false); panel.Children.Add(item);
        }
        Lay(panel);
        return (panel, sorting, () => string.Concat(panel.Children.OfType<Border>().Select(item => item.Tag)), said);
    }
    private static void Drag(Panel panel, SettingsSorting sorting, int item, Point from, Point to, bool drop)
    {
        var moved = panel.Children.OfType<Border>().ElementAt(item);
        sorting.Press(moved, moved, from); sorting.Follow(to); sorting.End(drop, animate: false); Lay(panel);
    }
    private static void Lay(Panel panel) { panel.Measure(new Size(100, 1000)); panel.Arrange(new Rect(panel.DesiredSize)); panel.UpdateLayout(); }
    private static void Check(bool holds, string message) { if (!holds) throw new InvalidOperationException(message); }
}
