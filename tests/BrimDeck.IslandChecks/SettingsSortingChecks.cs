using System.Windows;
using System.Windows.Controls;
using BrimDeck;
using BrimDeck.Core;

// Putting the settings' items in order (SettingsSorting), without a window: a drag across the lines of a wrapping panel and past
// items of other heights, a press that moves nothing, a drag taken back, the keyboard, and what is switched off keeping its place.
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

        static List<int> Saved(int[] whole, int[] rows) => SettingsSorting.Reorder(whole, item => item, rows);
        Check(Saved([1, 2, 3, 4, 5], [5, 3, 1]).SequenceEqual([5, 2, 3, 4, 1]), "What has no row keeps its place.");
        Check(Saved([1, 2, 3], []).SequenceEqual([1, 2, 3]) && Saved([1, 2, 3], [9, 3, 2, 1]).SequenceEqual([3, 2, 1]), "No row, or the row of an item removed meanwhile, changes nothing else.");
        var settings = new DeckSettings { NotchTransfer = true, ShelfShown = ShelfShown.Clipboard };
        Check(!Features.ShowsCollapsed(settings, CompactPart.Transfer), "The file count needs the file transfer.");
        settings.ShelfShown = ShelfShown.Both; Check(Features.ShowsCollapsed(settings, CompactPart.Transfer), "The file count shows with it.");
        Console.WriteLine("settings-sorting: PASS");
        return 0;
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
