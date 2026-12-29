using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

// The settings' long lists, whose rows are made a few at a time: one put in another order before the rest of it is made keeps
// everything, a drag only holds the rest up, all of it is made in the end, and nothing more is made once its page is left.
internal static partial class SettingsSwitchChecks
{
    // A press on a result, or on the list's scroll bar, leaves the keyboard in the search field: the list goes as soon as the field
    // loses it, before the button is let go, and the press would lead nowhere. A press on empty space does close the list.
    private static void CheckSearchPress(SettingsWindow window)
    {
        window.Go(new(SettingsPage.Controls)); Pump(50);
        var box = Tree(window).OfType<TextBox>().Single(one => AutomationProperties.GetAutomationId(one) == "settings-search");
        Border? List() => (Border?)typeof(SettingsWindow).GetField("_hits", Fields)!.GetValue(window);
        void Press(UIElement on) { on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent }); Pump(50); }
        box.Focus(); box.Text = Loc.T("常规", "General"); Pump(50);
        Check(box.IsKeyboardFocused && List() is not null, "The search did not open its list.");
        var list = List()!; var first = Tree(list).OfType<Button>().First();
        Press(Tree(first).OfType<TextBlock>().First());
        Check(List() == list && box.IsKeyboardFocused, "A press on a result closed the list before the click.");
        first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Until(() => window.Place.Page == SettingsPage.General);
        Check(List() is null, "The list stayed open over the page it led to.");
        box.Focus(); box.Text = "AI"; Pump(50);
        Check(List() is not null, "The search did not open its list again."); list = List()!;
        Press(Tree(list).OfType<System.Windows.Controls.Primitives.Thumb>().First());
        Check(List() == list && box.IsKeyboardFocused, "A press on the scroll bar closed the results.");
        Press((UIElement)window.RootVisual);
        Check(List() is null && !box.IsKeyboardFocused, "A press on empty space left the results open.");
        box.Clear();
    }

    private static void CheckLists(App app, SettingsWindow window, NoBanners banners)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("brim-lists-").FullName;
        using var shelf = new ShelfService(folder, Dispatcher.CurrentDispatcher);
        Set(app, "Shelf", shelf);
        // One panel that was never made, asked only for its settings.
        var deck = RuntimeHelpers.GetUninitializedObject(typeof(MainWindow)); typeof(MainWindow).GetField("_app", Fields)!.SetValue(deck, app); Set(app, "Deck", deck);
        typeof(App).GetField("_otherDecks", Fields)!.SetValue(app, new Dictionary<string, MainWindow>());
        // The search asks every row whether it is shown and what it lists, the sync rows and the shelf's categories among them.
        using (var sync = new ClipboardSyncService(app, folder)) { Set(app, "ClipboardSync", sync); CheckSearchPress(window); CheckSearch(app, window); CheckSearchCoverage(app, window); }
        Set(app, "ClipboardSync", RuntimeHelpers.GetUninitializedObject(typeof(App).GetProperty("ClipboardSync", Fields | BindingFlags.Public)!.PropertyType));
        app.Settings.Apps = [.. Enumerable.Range(0, 300).Select(at => new AppEntry { Site = $"https://{at}.example" })];
        app.Settings.UsageColumns = [.. app.Settings.Apps.Select(one => new UsageColumn { Accounts = [one.InstanceId], Enabled = false })];
        app.Settings.ProfileRules = [.. Enumerable.Range(0, Profiles.MaximumRules).Select(at => new ProfileRule { Name = "rule" + at })];
        app.Settings.FullscreenRules = [.. Enumerable.Range(0, AppPresets.MaximumFullscreenExceptions).Select(at => new FullscreenRule("screen" + at, ""))];
        app.Settings.NoticeApps = [.. Enumerable.Range(0, 100).Select(at => new NoticeAppRule { Key = "windows:Test.App" + at, Name = "Test " + at })];
        for (int at = 0; at < 300; at++) shelf.Data.Clips.Add(new ClipEntry { Text = "phrase " + at, Manual = true, Categories = [ShelfData.Favorites] });
        foreach (var side in new[] { ShelfSide.Clipboard, ShelfSide.Files }) for (int at = 0; at < 150; at++) Shelf.AddCategory(shelf.Data, side, "Category " + at, []);

        T Field<T>(string name) => (T)typeof(SettingsWindow).GetField(name, Fields)!.GetValue(window)!;
        Border[] Tagged(Panel list) => [.. list.Children.OfType<Border>().Where(row => row.Tag is Guid)];
        // The list whose rows stand for these items, as soon as it has some of them.
        Panel ListOf(ICollection<Guid> ids)
        {
            Panel? list = null;
            Until(() => (list = Tree(Field<StackPanel>("_content")).OfType<Border>().FirstOrDefault(row => row.Tag is Guid id && ids.Contains(id))?.Parent as Panel) is not null, 5000, 1);
            return list!;
        }
        // The page opened anew, its list caught with some of its rows made and not all.
        (Panel List, int Made) Begun(SettingsPlace place, ICollection<Guid> ids)
        {
            window.Go(new(SettingsPage.General)); window.Go(place);
            var list = ListOf(ids); Until(() => Tagged(list).Length > 1, 5000, 1); int made = Tagged(list).Length;
            Check(made < ids.Count, $"All {made} rows of {place.Page} were made at once.");
            return (list, made);
        }
        // Takes hold of a row, as a press on its handle does.
        void Hold(Border row)
        {
            var handle = Tree(row).OfType<Border>().First(part => part.Cursor == Cursors.SizeAll);
            handle.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        }
        // The app here has only what is needed to take the new settings: it fails as it goes on to apply them.
        void Take(Action save) { var before = app.Settings; try { save(); } catch (NullReferenceException) when (!ReferenceEquals(before, app.Settings)) { } window.RefreshRows(); }
        // The first row dropped after the last one made: the rows made changed places, and nothing else.
        void Moved(string what, IReadOnlyList<Guid> before, IReadOnlyList<Guid> after, int made)
            => Check(after.SequenceEqual([.. before.Skip(1).Take(made - 1), before[0], .. before.Skip(made)]), $"{what}: {before.Count} became {after.Distinct().Count()}, or those not made yet moved.");

        SettingsPlace usage = new(SettingsPage.Usage), clipCats = new(SettingsPage.Shelf, Sub: "clipCats"), fileCats = new(SettingsPage.Shelf, Sub: "fileCats"), rules = new(SettingsPage.Profiles, "auto");
        Guid[] Apps() => [.. app.Settings.UsageColumns.Select(one => one.Id)];
        var was = app.Settings.Apps.ToDictionary(one => one.InstanceId, one => one.Site); var ids = Apps();
        var (list, made) = Begun(usage, ids);
        Hold(list.Children.OfType<Border>().First());
        Check(typeof(SettingsWindow).GetField("_appDrag", Fields)!.GetValue(window) is not null, "The row was not taken hold of.");
        made = Tagged(list).Length; Pump(60);
        Check(Tagged(list).Length == made, "Rows were made during a drag.");
        window.UpdateAppDrag(1e6); Take(() => window.EndAppDrag(true, false));
        Moved("The apps", ids, Apps(), made);
        Check(app.Settings.Apps.All(one => was[one.InstanceId] == one.Site), "An app lost what was set for it.");
        Until(() => Tagged(list).Select(row => (Guid)row.Tag).SequenceEqual(Apps()), 8000);
        ids = Apps(); (list, _) = Begun(usage, ids);
        Hold(list.Children.OfType<Border>().First()); Pump(30); window.EndAppDrag(false);
        Until(() => Tagged(list).Length == ids.Length, 8000);

        foreach (var (place, side) in new[] { (clipCats, ShelfSide.Clipboard), (fileCats, ShelfSide.Files) })
        {
            Guid[] Own() => [.. shelf.Data.OwnCategories(side).Select(one => one.Id)];
            ids = Own(); (list, _) = Begun(place, ids);
            Hold(Tagged(list)[0]); made = Tagged(list).Length; window.UpdateAppDrag(1e6); window.EndAppDrag(true, false);
            Moved("The categories", ids, Own(), made);
            Until(() => Tagged(list).Select(row => (Guid)row.Tag).SequenceEqual(Own()), 8000);
        }

        // The rules are put in order by SettingsSorting, which the handle's own handlers know.
        Guid[] Rules() => [.. app.Settings.ProfileRules.Select(rule => rule.Id)];
        ids = Rules(); (list, _) = Begun(rules, ids); made = Tagged(list).Length;
        Take(() => SortingOf(Tagged(list)[1]).Step(Tagged(list)[1], -1));
        Check(Rules().SequenceEqual([ids[1], ids[0], .. ids.Skip(2)]), "A rule moved up took those not made yet along.");
        // A press that moves nothing holds the rest up no longer than it lasts.
        var sorting = SortingOf(Tagged(list)[0]); sorting.Press(Tagged(list)[0], Tagged(list)[0], new Point()); Pump(30); sorting.End(true);
        Until(() => Tagged(list).Length == ids.Length, 8000);

        // Left before all is made: the page gone, and one of the same kind opened after it.
        void Left(Panel left, string what) { int count = left.Children.Count; Pump(250); Check(left.Children.Count == count, $"{what}: {left.Children.Count - count} more rows were made after the page was left."); }
        foreach (var (place, of, next) in new[] { (usage, Apps(), new SettingsPlace(SettingsPage.General)), (rules, Rules(), new(SettingsPage.General)), (clipCats, [.. shelf.Data.OwnCategories(ShelfSide.Clipboard).Select(one => one.Id)], fileCats) })
        { (list, _) = Begun(place, of); window.Go(next); Left(list, place.Page + " " + place.Sub); }

        int Texts(string start) => Tree(Field<StackPanel>("_content")).OfType<TextBlock>().Count(text => text.Text.StartsWith(start, StringComparison.Ordinal));
        window.Go(new(SettingsPage.Shelf, Sub: "phrases")); Until(() => Texts("phrase ") == 300, 8000);
        window.Go(new(SettingsPage.Window)); Until(() => Texts("screen") == 2 * AppPresets.MaximumFullscreenExceptions, 8000); // Its name and its file.

        // A hundred sources whose banners are not known yet are read once each.
        foreach (var part in new[] { "_quiet", "_windows" }) { var field = typeof(NoticeCenter).GetField(part, Fields)!; field.SetValue(app.Notices, RuntimeHelpers.GetUninitializedObject(field.FieldType)); }
        window.Go(new(SettingsPage.General)); Pump(100); banners.Reads.Clear();
        window.Go(new(SettingsPage.Notices)); Until(() => Texts("Test ") == 100, 8000);
        // One reading at a time: this page's waits for one still under way. The pause after it is for a second one, which must not come.
        List<KeyValuePair<string, int>> Read() => [.. banners.Reads.Where(one => one.Key.StartsWith("Test.App", StringComparison.Ordinal))];
        Until(() => Read().Count == 100, 8000); Pump(300); var read = Read();
        Check(read.Count == 100 && read.All(one => one.Value == 1), $"{read.Count} sources were read {read.Sum(one => one.Value)} times.");

        (list, _) = Begun(usage, Apps()); window.Close(); Left(list, "The window closed");
        System.IO.Directory.Delete(folder, true);
    }

    private static SettingsSorting SortingOf(Border row)
    {
        var handle = Tree(row).OfType<Border>().First(part => part.Cursor == Cursors.SizeAll);
        var store = typeof(UIElement).GetProperty("EventHandlersStore", Fields)!.GetValue(handle)!;
        var handlers = (RoutedEventHandlerInfo[])store.GetType().GetMethod("GetRoutedEventHandlers")!.Invoke(store, [UIElement.MouseLeftButtonDownEvent])!;
        return handlers.Select(info => info.Handler.Target!).SelectMany(target => target.GetType().GetFields(Fields | BindingFlags.Public).Select(field => field.GetValue(target))).OfType<SettingsSorting>().First();
    }
}
