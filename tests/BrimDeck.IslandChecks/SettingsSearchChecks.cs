using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using BrimDeck;
using BrimDeck.Core;

// The settings' search: what is not there yet is found with the button that adds it, a switch in the list acts and leaves the list
// open, and the list is told of changes made elsewhere.
internal static partial class SettingsSwitchChecks
{
    private static void CheckSearch(App app, SettingsWindow window)
    {
        object? Get(string name) => typeof(SettingsWindow).GetField(name, Fields)!.GetValue(window);
        Border? List() => (Border?)Get("_hits");
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Settled() { Until(() => !(bool)typeof(SettingsWindow).GetProperty("Building", Fields)!.GetValue(window)!); Pump(60); }
        void Key_(UIElement on, Key key) { on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); }
        // Alt or Shift held elsewhere on this PC counts for the keys sent here; without either being let go, the keys are not checked.
        bool Free() { for (int i = 0; i < 100 && Keyboard.Modifiers != ModifierKeys.None; i++) Pump(30); if (Keyboard.Modifiers == ModifierKeys.None) return true; Console.WriteLine($"Keys not checked: {Keyboard.Modifiers} is held."); return false; }
        Button Named(DependencyObject root, string name) => Tree(root).OfType<Button>().First(one => AutomationProperties.GetName(one) == name);
        var before = app.Settings;
        window.SettingsChange = (next, _) => { next.Normalize(); Set(app, "Settings", next); };
        var folder = Path.Combine(AppContext.BaseDirectory, "empty-settings");
        // The added application's page asks whether it is signed in; there is no keeper of secrets here, so it is not.
        using var usage = new UsageService(null!, DataLocations.Resolve(folder, folder, folder, null, null)); Set(app, "Usage", usage);
        window.Go(new(SettingsPage.General)); Settled();
        var box = Tree(window).OfType<TextBox>().Single(one => AutomationProperties.GetAutomationId(one) == "settings-search");
        string add = Loc.T("添加", "Add") + " WorkBuddy", show = Loc.T("显示 ", "Show ") + "WorkBuddy";
        // Another window that becomes active meanwhile takes the keyboard, and the list closes; the field brings it back.
        void Held() { Until(box.Focus); window.UpdateLayout(); }
        void Call(string name) => typeof(SettingsWindow).GetMethod(name, Fields, System.Type.EmptyTypes)!.Invoke(window, null);
        bool Waits() => (bool)typeof(SettingsWindow).GetProperty("SearchWaits", Fields)!.GetValue(window)!;
        void Type(string text) { box.Focus(); box.Text = ""; box.Text = text; Pump(60); Held(); }
        CheckBox Shown() { Held(); return Tree(List()!).OfType<CheckBox>().First(one => AutomationProperties.GetName(one) == show); }

        // The search waits for the keys to rest, and is done or dropped where the results are asked for or the list closes.
        void CheckWaiting()
        {
            string weather = Loc.T("天气", "weather"); string Searched() => (string)Get("_searched")!; int Lists() => (int)Get("_showing")!;
            // A Backspace held: the field follows each, the list only the last. Another window that takes the keyboard closes the list, and it is done again.
            for (int tries = 0; ; tries++)
            {
                Type("workbuddy"); var stays = List(); int lists = Lists(); bool left = false, early = false; void Left(object s, KeyboardFocusChangedEventArgs e) => left = true;
                box.LostKeyboardFocus += Left; box.CaretIndex = box.Text.Length;
                while (box.Text.Length > 4) { EditingCommands.Backspace.Execute(null, box); early |= Lists() != lists || Searched() != "workbuddy" || List() != stays; Pump(20); }
                early |= Lists() != lists; if (!left) Until(() => !Waits()); Pump(200); box.LostKeyboardFocus -= Left;
                if (left && tries < 5) continue;
                Check(!left && !early && box.Text == "work" && Searched() == "work" && List() == stays && Lists() == lists + 1, $"Deleting did not search once, for the words left: {Lists() - lists} lists, the last for {Searched()}{(early ? ", early" : "")}{(left ? ", without the keyboard" : "")}.");
                Check(((List<SettingsWindow.SearchHit>)Get("_found")!).Select(hit => hit.Same).SequenceEqual(window.Find("work").Select(hit => hit.Same)), "The list is not that of the words left.");
                break;
            }
            // Nothing left: closed at once, with nothing to come.
            box.Text = "wor"; Check(Waits(), "A deletion did not wait."); box.Text = ""; Check(List() is null && !Waits(), "The list stayed without words, or a search was still to come.");
            Pump(200); Check(List() is null, "A list came up without words.");
            // Closed, or left, while a search waits: none comes up.
            Type("workbuddy"); box.Text = "workbudd"; Call("CloseHits"); Pump(250); Check(List() is null, "A closed list came up again.");
            Type("workbuddy"); box.Text = "workbudd"; window.RootVisual.Focus(); Pump(250); Check(List() is null, "A list came up in a field that was left.");
            // An input method's word for the letters typed is no deletion.
            bool Shorter(string from, string to) => (bool)typeof(SettingsWindow).GetMethod("Shortened", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [from, to])!;
            Check(Shorter("aab", "ab") && Shorter("abc", "") && !Shorter("shubiao", "鼠标") && !Shorter("ab", "ab") && !Shorter("ab", "abc"), "Typing and deleting are not told apart.");
            // The list still shows the words before: what is clicked there is what opens, and Enter opens what the words in the field find.
            Type("workbuddy"); box.Text = weather; var first = ((List<SettingsWindow.SearchHit>)Get("_found")!)[0].Thing; Check(Waits() && first.Page == SettingsPage.Usage, "The search did not wait, or the list was not that of before.");
            Click(Tree(List()!).OfType<Button>().First(one => AutomationProperties.GetName(one).StartsWith("WorkBuddy", StringComparison.Ordinal))); Settled(); Pump(200);
            Check(window.Place.Page == SettingsPage.Usage && List() is null, "A click in the list of the words before opened something else.");
            if (Free())
            {
                Type("workbuddy"); box.Text = weather; Key_(box, Key.Enter); Settled();
                Check(window.Place.Page == SettingsPage.Weather && List() is null && !Waits(), "Enter opened a result of the words before.");
            }
            window.Go(new(SettingsPage.General)); Settled(); Type("workbuddy");
        }

        var hits = window.Find("workbuddy");
        Check(hits[0].Thing is { Page: SettingsPage.Usage, Title: "WorkBuddy", Button: not null } && hits.Any(hit => hit.Thing is { Page: SettingsPage.Agents, Title: "WorkBuddy", Switch: not null }), "WorkBuddy was not found where it is and where it is not yet.");
        // Its color in the theme, a row of its name, follows too, and is no page or section.
        Check(hits.Where(hit => hit.Related && hit.Thing.Kind is SettingsWindow.FoundKind.Page or SettingsWindow.FoundKind.Section).Select(hit => (hit.Thing.Page, hit.Thing.Kind)).SequenceEqual([(SettingsPage.Usage, SettingsWindow.FoundKind.Page), (SettingsPage.Usage, SettingsWindow.FoundKind.Section), (SettingsPage.Agents, SettingsWindow.FoundKind.Page), (SettingsPage.Agents, SettingsWindow.FoundKind.Section)]),
            "The pages that have WorkBuddy do not follow it.");

        // Added from the list: its page opens, and it can be taken back.
        void Set_(Action<DeckSettings> edit) { var next = app.Settings.Copy(); edit(next); typeof(SettingsWindow).GetMethod("Write", Fields, [typeof(DeckSettings), typeof(DeckRefresh)])!.Invoke(window, [next, DeckRefresh.All]); }
        int apps = app.Settings.Apps.Count; Type("workbuddy");
        Click(Named(List()!, add)); Settled();
        Check(app.Settings.Apps.Count == apps + 1 && app.Settings.Apps[^1] is { QuotaSource: ProviderId.WorkBuddy, UsageSource: ProviderId.WorkBuddy } made && app.Settings.UsageColumns[^1].Accounts.SequenceEqual([made.InstanceId]) && window.Place.Sub == app.Settings.UsageColumns[^1].Id.ToString("N") && List() is null, "The application was not added, or its page did not open.");
        Click(Tree(window).OfType<Button>().First(one => one.Content is "撤销" or "Undo" || AutomationProperties.GetName(one) == Loc.T("撤销", "Undo"))); Settled();
        Check(app.Settings.Apps.Count == apps && window.Place is { Page: SettingsPage.Usage, Sub: null }, "Adding the application was not taken back.");
        Type("workbuddy"); Click(Named(List()!, add)); Settled();
        // A switch in the list acts, and the list and the field stay as they are.
        Type("workbuddy"); var list = List()!; var toggle = Tree(list).OfType<CheckBox>().First(one => AutomationProperties.GetName(one) == show); bool was = app.Settings.UsageColumns[^1].Enabled;
        toggle.IsChecked = !was; Pump(60);
        Check(app.Settings.UsageColumns[^1].Enabled == !was && (List() == list && Tree(list).Contains(toggle) || !box.IsKeyboardFocused), "The switch did nothing, or the list did not stay.");
        app.Settings.UsageColumns[^1].Enabled = was; typeof(SettingsWindow).GetMethod("RefreshRows", Fields)!.Invoke(window, null);
        Check(toggle.IsChecked == was || List() != list, "The list did not take up a change made elsewhere.");
        // The list stays while the words change, and a line kept from other results stands for what is found now: each switch is that
        // one's, where that one's is, and switches it.
        void Switches(string when)
        {
            var found = (List<SettingsWindow.SearchHit>)Get("_found")!; int lines = ((System.Collections.ICollection)Get("_lines")!).Count;
            var due = found.Take(lines).Select(hit => hit.Thing.Switch).Where(one => one?.On() is not null).Select(one => (one!.Name, one.On() == true));
            Check(due.SequenceEqual(Tree(List()!).OfType<CheckBox>().Where(one => one.IsVisible).Select(one => (AutomationProperties.GetName(one), one.IsChecked == true))), "The list's switches are not those of what was found " + when + ".");
        }
        Type(Loc.T("天气", "weather")); Switches("for words typed into an empty field"); list = List()!;
        // A press held on a line is on what stands there: once the line stands for something else, it has let go of the pointer.
        var held = Tree(list).OfType<Button>().First(one => one.IsVisible); bool pressed = held.CaptureMouse();
        box.Text = "workbuddy"; Pump(60);
        // The search for other words waits for the press to be over, so that a click opens what it was made on; asked for at once, it does not.
        Check(!held.IsMouseCaptured || Waits() && Tree(list).OfType<Button>().First(one => one.IsVisible) == held, "The list changed under a press.");
        Call("SearchNow"); Held(); Switches("after other words"); Check(List() == list, "The list was made anew as the words changed.");
        if (!pressed) Console.WriteLine("A press held on a line not checked: the pointer could not be taken.");
        Check(!held.IsMouseCaptured && Tree(list).Contains(held), "A line that stands for something else still holds the press on what it stood for.");
        toggle = Shown(); toggle.IsChecked = !was; Pump(60); Check(app.Settings.UsageColumns[^1].Enabled == !was, "A line kept from other results switched nothing, or something else.");
        box.Text = Loc.T("天气", "weather"); Pump(60); Held(); Switches("as the words changed back");
        Check(!Tree(List()!).OfType<CheckBox>().Any(one => AutomationProperties.GetName(one) == show), "A switch out of sight is still called by what it was for.");
        app.Settings.UsageColumns[^1].Enabled = was; typeof(SettingsWindow).GetMethod("RefreshRows", Fields)!.Invoke(window, null);
        // A closed list is kept, hidden in the window: nothing in it is called by a result any more, and its switches switch nothing.
        Type("workbuddy"); toggle = Shown(); box.Text = ""; Pump(60);
        Check(List() is null && !Tree(window).OfType<CheckBox>().Any(one => !one.IsVisible && AutomationProperties.GetName(one) == show), "A switch of a closed list is still called by what it was for.");
        toggle.IsChecked = !was; Pump(60); Check(app.Settings.UsageColumns[^1].Enabled == was, "A switch of a closed list still switches.");
        // Opened again while something else is open in its layer (a menu), the list is over it, as the later of the two.
        var layer = (Canvas)Get("_sourceLayer")!; var other = new Border(); layer.Children.Add(other);
        box.Text = "workbuddy"; Pump(60); Held(); Check(List() is { } again && layer.Children[^1] == again, "The list opened under what was open before it."); layer.Children.Remove(other);
        CheckWaiting();
        // Tab goes to the switch of the result chosen, Shift+Tab back.
        if (Free())
        {
            toggle = Shown(); list = List()!; Key_(box, Key.Tab); Check(toggle.IsKeyboardFocused, "Tab did not reach the result's switch.");
            Pump(60); Check(List() == list || !toggle.IsKeyboardFocused, "The list closed as its switch took the keyboard.");
            toggle = Shown(); list = List()!; Key_(box, Key.Tab);
            Key_(toggle, Key.Tab); Check(box.IsKeyboardFocused && !toggle.Focusable, "The keyboard did not come back to the field.");
        }
        Shown(); list = List()!;
        Click(Tree(list).OfType<Button>().First(one => AutomationProperties.GetName(one).StartsWith("WorkBuddy", StringComparison.Ordinal))); Settled();
        Check(window.Place.Sub == app.Settings.UsageColumns[^1].Id.ToString("N"), "A result did not lead to the application's page.");

        // The one chosen stays chosen as the results before it change.
        Type("workbuddy"); List<SettingsWindow.SearchHit> Found() => (List<SettingsWindow.SearchHit>)Get("_found")!;
        int agent = Found().FindIndex(hit => hit.Thing is { Page: SettingsPage.Agents, Title: "WorkBuddy" }); typeof(SettingsWindow).GetMethod("PickHit", Fields)!.Invoke(window, [agent, false]);
        var twin = app.Settings.Apps[^1].Copy(); twin.InstanceId = Guid.NewGuid(); Set_(s => s.AddColumn(twin));
        Check(Found().FindIndex(hit => hit.Thing is { Page: SettingsPage.Agents, Title: "WorkBuddy" }) is var moved && moved == agent + 1 && (int)Get("_hit")! == moved, "Another result was chosen as the list changed.");
        // Two accounts of one source, put the other way round: the one chosen is the same account.
        int second = Found().FindIndex(hit => hit.Thing.Id == twin.InstanceId.ToString("N")); typeof(SettingsWindow).GetMethod("PickHit", Fields)!.Invoke(window, [second, false]);
        void Swap() => Set_(s => (s.UsageColumns[^1], s.UsageColumns[^2]) = (s.UsageColumns[^2], s.UsageColumns[^1]));
        Swap(); Check(second > 0 && Found()[(int)Get("_hit")!].Thing.Id == twin.InstanceId.ToString("N"), "The other account of the same source was chosen.");
        Swap();
        Set_(s => s.Apps.RemoveAt(s.Apps.Count - 1));

        // With the feature off, it is switched on with it; the row alone leads to the list the application is added from.
        Set_(s => { s.Apps.RemoveAt(s.Apps.Count - 1); s.UsagePage = s.NotchSummary = s.CapsuleSummary = false; });
        window.Go(new(SettingsPage.General)); Settled(); Type("workbuddy");
        Check(!Tree(List()!).OfType<Button>().Any(one => AutomationProperties.GetName(one) == add), "An application was offered as if its feature were on.");
        Click(Named(List()!, Loc.T("开启并添加", "Turn on and add") + " WorkBuddy")); Settled();
        Check(app.Settings.UsagePage && app.Settings.Apps.Count == apps + 1, "The feature was not switched on with the application.");
        Set_(s => s.Apps.RemoveAt(s.Apps.Count - 1));
        // The list, too, closes when another window becomes active.
        bool keys = Free();
        for (int i = 0; keys && i < 4 && app.Settings.Apps.Count == apps; i++)
        {
            window.Go(new(SettingsPage.General)); Settled(); Type("workbuddy");
            Click(Tree(List()!).OfType<Button>().First(one => AutomationProperties.GetName(one).StartsWith("WorkBuddy", StringComparison.Ordinal))); Settled(); Pump(100);
            Check(window.Place is { Page: SettingsPage.Usage, Sub: null }, "The result of an application not added did not lead to the applications.");
            var menu = ((HashSet<FrameworkElement>)Get("_shownPopups")!).SingleOrDefault();
            if (menu is not null && Tree(menu).OfType<TextBox>().FirstOrDefault() is { } field && field.Focus()) { Key_(field, Key.Enter); Pump(300); }
        }
        Settled();
        Check(!keys || app.Settings.Apps.Count == apps + 1 && app.Settings.Apps[^1].QuotaSource == ProviderId.WorkBuddy, "Enter did not add the application the search was for.");

        // A misspelt name; a tool not on this PC; a feature's switches with the feature.
        Type("workbody"); Check(Tree(List()!).OfType<TextBlock>().Any(line => line.Text.Contains("“WorkBuddy”")), "A misspelt name was not recognized.");
        Type("agant"); Check(Tree(List()!).OfType<TextBlock>().Any(line => line.Text.Contains("“Agent”")), "A page's misspelt name was not recognized.");
        Type("zzzzqqqq"); if (Free()) { Held(); Key_(box, Key.Tab); }
        // Switched from here, a row is written as its own switch does: the hours chosen are there again.
        Set_(s => { s.PanelTheme = PanelThemes.IslandHoliday; s.ThemeDaylight = "09:10-17:20"; });
        void Follow(bool on) => window.Find(Loc.T("跟随系统深浅", "Follow Windows")).Single(hit => hit.Thing is { Kind: SettingsWindow.FoundKind.Row, Switch: not null } && hit.Match.Named).Thing.Switch!.Set(on);
        string hours = app.Settings.ThemeDaylight; Follow(true); string followed = app.Settings.ThemeDaylight; Follow(false);
        Check(hours.Length > 0 && followed == PanelThemes.SystemDaylight && app.Settings.ThemeDaylight == hours, $"The hours chosen were lost: {hours}, {followed}, {app.Settings.ThemeDaylight}.");
        Check(window.Find("dola").Any(hit => hit.Thing is { Page: SettingsPage.Agents, Button: not null }), "A supported tool that is not here was not found.");
        Check(window.Find(Loc.T("天气", "Weather")).Count(hit => hit.Thing is { Page: SettingsPage.Weather, Switch: not null }) >= 2, "The feature's switches do not stand with the feature.");
        Type(""); Check(List() is null, "The list stayed without words.");
        typeof(SettingsWindow).GetMethod("Write", Fields, [typeof(DeckSettings), typeof(DeckRefresh)])!.Invoke(window, [before, DeckRefresh.All]); window.SettingsChange = null; Pump(60);
    }
}
