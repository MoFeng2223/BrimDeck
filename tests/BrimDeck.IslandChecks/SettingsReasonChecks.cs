using System.Collections;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Native;

// dotnet run -c Release --project tests/BrimDeck.IslandChecks -- settings-reasons [zh-CN|en-US] [folder]
// Why a row of the settings cannot be used ("Turn on X first"): every reason names what to change, and each name in it leads there just as
// a search does: the same place on the page, the same mark, and the same way back. Without a window on screen. With a folder it draws
// the usual cases there.
internal static partial class SettingsSwitchChecks
{
    // The reasons no setting of BrimDeck can answer: the player reports no progress, Windows keeps the notifications, no new version yet.
    private static bool Nowhere(string row) => row.StartsWith("lead.", StringComparison.Ordinal) || row.EndsWith(".ban", StringComparison.Ordinal) || row == "route";

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) => throw new HttpRequestException("offline");
    }
    private sealed class NoDesktop : IDesktopSources
    {
        public string? ReadGrokBuildToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
    }

    public static int RunReasons(string[] args)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        string? folder = args.FirstOrDefault(arg => arg is not ("zh-CN" or "en-US"));
        var data = Directory.CreateTempSubdirectory("brim-reasons-").FullName;
        try
        {
            foreach (var language in args.Intersect(["zh-CN", "en-US"]).DefaultIfEmpty("both").SelectMany(one => one == "both" ? ["zh-CN", "en-US"] : new[] { one }))
            {
                Loc.Use(language); var app = ReasonsApp(data);
                CheckReasons(app); if (folder is not null) { Directory.CreateDirectory(folder); DrawReasons(app, folder); }
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { try { Directory.Delete(data, true); } catch (IOException) { } }
    }

    // An App that was not started, with what the pages read made on an empty folder and nothing of this PC in it.
    private static App ReasonsApp(string data)
    {
        var app = (App)RuntimeHelpers.GetUninitializedObject(typeof(App)); var offline = new HttpClient(new NoNetwork());
        typeof(BrimDeck.App).Assembly.GetType("BrimDeck.WeatherData")!.GetProperty("Offline", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, true);
        var settings = new DeckSettings { Animations = false, AgentHarnessesFound = ["claude", "codex"], Apps = [.. new[] { ProviderId.Codex, ProviderId.Claude, ProviderId.Codex, ProviderId.Claude, ProviderId.Codex }.Select(id => new AppEntry { QuotaSource = id, UsageSource = id })],
            LyricPlayers = [new("player", "Player")] };
        settings.Normalize();
        Set(app, "Settings", settings); Set(app, "Exiting", true); Set(app, "Displays", new[] { new DisplayInfo("one", "One", "one", 1, true, new(0, 0, 1920, 1080)), new DisplayInfo("two", "Two", "two", 2, false, new(1920, 0, 1920, 1080)) });
        Set(app, "Prices", new Pricing(data, offline)); Set(app, "Store", new SettingsStore(data)); Set(app, "Secrets", new ProviderSecrets(data)); Set(app, "Lifetime", new CancellationTokenSource());
        Set(app, "Updates", new AppUpdates(new ThemeInteractionChecks.NoUpdates(), data));
        Set(app, "Usage", new UsageService(new NoDesktop(), DataLocations.Resolve(data, data, data, data, data, data), offline));
        Set(app, "Shelf", new ShelfService(data, Dispatcher.CurrentDispatcher)); Set(app, "ClipboardSync", new ClipboardSyncService(app, data));
        Set(app, "Lyrics", new LyricsService(offline, () => [], Path.Combine(data, "lyrics.json")));
        Set(app, "LocalLyrics", new LocalLyricsLibrary(Path.Combine(data, "local-lyrics.json"), _ => null, watch: false));
        var devices = (DeviceBatteries)RuntimeHelpers.GetUninitializedObject(typeof(DeviceBatteries)); typeof(DeviceBatteries).GetField("_roster", Fields)!.SetValue(devices, new DeviceRoster()); typeof(DeviceBatteries).GetField("_disposed", Fields)!.SetValue(devices, true);
        Set(devices, "Showing", Array.Empty<DeviceBattery>()); Set(app, "Devices", devices); typeof(App).GetField("_devicePaceLoaded", Fields)!.SetValue(app, true);
        var notices = (NoticeCenter)RuntimeHelpers.GetUninitializedObject(typeof(NoticeCenter)); typeof(NoticeCenter).GetField("_app", Fields)!.SetValue(notices, app);
        Set(notices, "Icons", new NoticeIcons(Dispatcher.CurrentDispatcher, _ => Task.FromResult<byte[]?>(null), _ => false)); Set(notices, "Hub", new BrimDeck.Core.Notices.NoticeHub()); Set(notices, "BannerRegistry", new NoBanners());
        typeof(NoticeCenter).GetField("_quiet", Fields)!.SetValue(notices, RuntimeHelpers.GetUninitializedObject(typeof(NoticeCenter).GetField("_quiet", Fields)!.FieldType)); Set(app, "Notices", notices);
        // The panel is not made either; the pages ask it for the collapsed shape and its scale.
        var deck = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow)); typeof(MainWindow).GetField("_app", Fields)!.SetValue(deck, app); typeof(MainWindow).GetField("_scale", Fields)!.SetValue(deck, 1d);
        Set(deck, "Collapsed", CollapsedGeometry.Resolve(new DeckSettings(), CompactStyle.Notch, new(0, 0, 1920, 1080), new(0, 0, 1920, 1040)));
        Set(app, "Deck", deck);
        // The lists an App starts with, all empty.
        foreach (var list in typeof(App).GetFields(Fields).Where(list => list.FieldType.Namespace == "System.Collections.Generic" && list.FieldType.IsClass && list.GetValue(app) is null)) list.SetValue(app, Activator.CreateInstance(list.FieldType));
        return app;
    }

    // The settings window's content, laid out in a window of its own that is never shown.
    private sealed class ReasonsWindow : IDisposable
    {
        public readonly SettingsWindow Window; public readonly FrameworkElement Root; private readonly HwndSource _source;
        public ReasonsWindow(App app, double width = 1040, double height = 780)
        {
            Window = new SettingsWindow(app) { AgentBrimPresent = () => true, AgentWslDistros = () => [], AgentHookState = _ => default, SwitchOnQoderTokens = _ => { }, AppInstalled = _ => false, BrimOnPath = () => true };
            Root = (FrameworkElement)Window.RootVisual; var resources = Window.Resources; Window.Content = null; Root.Resources = resources; TextElement.SetFontFamily(Root, Window.FontFamily);
            Root.UseLayoutRounding = true; Root.Width = width; Root.Height = height; Root.HorizontalAlignment = HorizontalAlignment.Left; Root.VerticalAlignment = VerticalAlignment.Top;
            _source = new HwndSource(new HwndSourceParameters("settings-reasons") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080, PositionX = -20000, PositionY = -20000, Width = 3000, Height = 2400 }) { RootVisual = Root };
            Settle();
        }
        public T Field<T>(string name) => (T)typeof(SettingsWindow).GetField(name, Fields)!.GetValue(Window)!;
        public Dictionary<string, RowSpec> Rows => Field<Dictionary<string, RowSpec>>("_rows");
        public double Top => Field<ScrollViewer>("_scroll").VerticalOffset;
        public (Border Element, TextBlock? Reason) Drawn(string id)
        {
            var drawn = Field<IDictionary>("_drawn")[id] ?? throw new InvalidOperationException(id + " is not on the page.");
            return ((Border)drawn.GetType().GetProperty("Element")!.GetValue(drawn)!, (TextBlock?)drawn.GetType().GetProperty("Reason")!.GetValue(drawn));
        }
        // The rows marked as just gone to. Two of the feature switches share a line.
        public Border[] Marked => [.. Field<IDictionary>("_drawn").Keys.Cast<string>().Select(id => Drawn(id).Element).Distinct().Where(element => element.Background is SolidColorBrush { HasAnimatedProperties: true })];
        public void Unmark() { foreach (var id in Field<IDictionary>("_drawn").Keys.Cast<string>().ToList()) Drawn(id).Element.Background = Brushes.Transparent; }
        public void Settle() { for (int i = 0; i < 3; i++) { Root.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, () => { }); } Root.UpdateLayout(); }
        public void Go(SettingsPlace place) { Window.Go(place); Settle(); }
        public void Refresh() { Window.RefreshRows(); Settle(); }
        public void Dispose() { _source.Dispose(); }
    }
    private static List<Hyperlink> Links(TextBlock line) => [.. line.Inlines.OfType<Hyperlink>()];
    private static string Words(Hyperlink link) => string.Concat(link.Inlines.OfType<Run>().Select(run => run.Text));

    private static void CheckReasons(App app)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var shown = new ReasonsWindow(app); var window = shown.Window; var wrong = new List<string>();
        LinkedText Reason(RowNeed need) => (LinkedText)Call(window, "ReasonOf", need)!;
        // ---- What they say, on every page and those below them
        _ = ((IEnumerable<RowSpec>)Call(window, "Everything")!).ToList();
        var said = new List<(RowSpec Row, int At, RowNeed Need, LinkedText Text)>(); int none = 0;
        foreach (var row in shown.Rows.Values.ToList())
        {
            foreach (var (need, at) in row.Needs.Select((need, at) => (need, at)).Append((row.ShownNeed!, -1)))
            {
                if (need is null || need is { Row: null, Reason: null }) continue;
                var text = Reason(need); string about = $"{row.Id}: {text.Text}";
                if (text.Text.Length == 0 || text.Text.IndexOfAny(['[', ']', '|', '{']) >= 0) wrong.Add(about + " (not written right)");
                if (need.Row is { } first && !shown.Rows.ContainsKey(first)) wrong.Add($"{about} (no row {first})");
                foreach (var name in text.Names) if ((name.Row ?? need.Row) is not { } to || !shown.Rows.ContainsKey(to)) wrong.Add($"{about} (a name leads nowhere)");
                if (text.Names.Length == 0) { none++; if (need.Row is not null || !Nowhere(row.Id)) wrong.Add(about + " (names nothing to change)"); }
                said.Add((row, at, need, text));
            }
        }
        Check(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Check(said.Count > 150, $"Only {said.Count} reasons were found.");
        if (Environment.GetEnvironmentVariable("BRIMDECK_REASONS_LIST") is { Length: > 0 } list)
            File.WriteAllLines(list, said.Select(one => string.Join('\t', one.Row.Page, one.Row.Sub, one.Row.Id, one.At < 0 ? "shown" : "need", one.Text.Text, string.Join(", ", one.Text.Names.Select(name => one.Text.Text.Substring(name.At, name.Length) + " → " + (name.Row ?? one.Need.Row))))));

        // ---- Where they lead: each of them once from each page, with its need taken as not met
        int links = 0;
        foreach (var (row, at, need, text) in said.Where(one => one.Text.Names.Length > 0).DistinctBy(one => (one.Row.Page, one.Text.Text, one.Need.Row, one.At < 0)))
        {
            for (int index = 0; index < text.Names.Length; index++)
            {
                string from = $"{row.Id}: {text.Text} [{index}]"; OpenMoments(app, shown);
                // Its own page is described again as it opens, so the row is taken from there; the features' line is not one of its own.
                shown.Go(new(row.Page, Row: row.Id));
                // One that is away on a page below leads to what it needs on the page above, so its own page is opened for it.
                if (row.Sub is { } below && window.Place.Sub != below) shown.Go(new(row.Page, Sub: below));
                var now = shown.Rows[row.Id];
                var needs = now.Needs.ToList(); var was = (now.Shown, now.ShownNeed); bool table = row.Page == SettingsPage.Features;
                var unmet = (at < 0 ? now.ShownNeed! : now.Needs[at]) with { Met = _ => false };
                if (table && unmet.Row == InPanelOf(row)) { CheckFeatureLink(app, shown, row); links++; break; }
                now.Needs.Clear(); now.Needs.Add(unmet); if (now.Shown is not null) now.ShowIf(_ => true);
                try
                {
                    shown.Refresh(); shown.Unmark();
                    var line = shown.Drawn(row.Id).Reason ?? Tree(shown.Drawn(row.Id).Element).OfType<TextBlock>().First(block => Links(block).Count > 0);
                    // Another reason can stand first: what this one names cannot be changed itself.
                    var need2 = (RowNeed)Call(window, "Blocked", now, 0)!; var words = Reason(need2); var made = Links(line);
                    if (made.Count != words.Names.Length || !made.Select(Words).SequenceEqual(words.Names.Select(name => words.Text.Substring(name.At, name.Length)))) { wrong.Add($"{from}: the line links {string.Join(", ", made.Select(Words))}"); continue; }
                    string all = string.Concat(line.Inlines.Select(inline => inline is Hyperlink link ? Words(link) : ((Run)inline).Text));
                    if (all != words.Text && !(table && all.EndsWith(words.Text, StringComparison.Ordinal))) { wrong.Add($"{from}: the line reads {all}"); continue; }
                    if (index >= made.Count) continue;
                    string named = words.Names[index].Row ?? need2.Row!, to = ((RowNeed?)Call(window, "HeldBy", named, 0))?.Row ?? named;
                    var start = (window.Place, shown.Top); var target = shown.Rows[to];
                    links++; made[index].DoClick(); shown.Settle();
                    (SettingsPlace Place, double Top, Border[] Marked) after = (window.Place, shown.Top, shown.Marked);
                    if (after.Place != new SettingsPlace(target.Page, target.Section, target.Sub)) wrong.Add($"{from}: led to {after.Place} in place of {to}");
                    else if (after.Marked is not [var marked] || marked != shown.Drawn(to).Element) wrong.Add($"{from}: {after.Marked.Length} rows are marked, not {to}");
                    else
                    {
                        double y = marked.TranslatePoint(new Point(), shown.Field<ScrollViewer>("_scroll")).Y;
                        // One higher than the page, such as the list of themes, shows from its top.
                        if (y < 0 || y + Math.Min(marked.ActualHeight, 300) > shown.Field<ScrollViewer>("_scroll").ViewportHeight) wrong.Add($"{from}: {to} is not in view ({y:0})");
                        if (Tree(marked).OfType<TextBlock>().FirstOrDefault() is null) wrong.Add($"{from}: {to} is empty");
                    }
                    Call(window, "Travel", -1); shown.Settle();
                    if (window.Place.Page != start.Place.Page || window.Place.Sub != start.Place.Sub || Math.Abs(shown.Top - start.Top) > 1) wrong.Add($"{from}: back leads to {window.Place} at {shown.Top:0}, not {start.Place} at {start.Top:0}");
                    Call(window, "Travel", 1); shown.Settle();
                    // The tab marked goes by where the page stands then, as after a search.
                    if (window.Place.Page != after.Place.Page || window.Place.Sub != after.Place.Sub || Math.Abs(shown.Top - after.Top) > 1) wrong.Add($"{from}: forward leads to {window.Place} at {shown.Top:0}, not {after.Place} at {after.Top:0}");
                    Call(window, "Travel", -1); shown.Settle();
                    // The same from a search, where it finds the row: one whose section is away now is not found.
                    if (!target.Searched || target.Title.Length == 0 || target.SectionShown?.Invoke(app.Settings) == false) continue;
                    var hits = window.Find(target.SearchTitle ?? target.TitleNow?.Invoke() ?? target.Title).Where(hit => hit.Thing.Title == (target.SearchTitle ?? target.TitleNow?.Invoke() ?? target.Title))
                        // Those of one name on several pages are one result that opens into them.
                        .SelectMany(hit => hit.Members ?? [hit]).ToList(); bool same = false;
                    foreach (var hit in hits)
                    {
                        shown.Unmark(); hit.Thing.Go(); shown.Settle();
                        same = window.Place == after.Place && shown.Marked is [var one] && one == shown.Drawn(to).Element && Math.Abs(shown.Top - after.Top) < 1;
                        Call(window, "Travel", -1); shown.Settle(); if (same) break;
                    }
                    if (!same) wrong.Add($"{from}: a search for {target.Title} ({hits.Count}) does not lead to {to} the same way");
                }
                catch (Exception ex) when (ex is not InvalidOperationException { Message: "stop" }) { wrong.Add($"{from}: {ex}"); }
                finally { now.Needs.Clear(); now.Needs.AddRange(needs); if (was.Shown is { } shows) now.ShowIf(shows, null, null); if (now.ShownNeed != was.ShownNeed) wrong.Add(from + ": the row lost its need"); }
            }
        }
        Check(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        CheckHeldReasons(app, shown); CheckRealReasons(app);
        Console.WriteLine($"settings-reasons {Loc.Language}: PASS, {said.Count} reasons ({said.DistinctBy(one => one.Text.Text).Count()} different, {none} that no setting answers), {links} links followed, {watch.Elapsed.TotalSeconds:0} s");
    }
    // The rows of a moment's own effect stand on the page while it is open.
    private static void OpenMoments(App app, ReasonsWindow shown)
    {
        foreach (var moment in Enum.GetValues<AgentMoment>()) { shown.Field<HashSet<AgentMoment>>("_momentsOpen").Add(moment); app.Settings.AgentStyles[0].Of(moment).Own = true; }
    }
    private static string InPanelOf(RowSpec row) => "page." + Features.All.First(feature => row.Id == "in." + feature.Part).Page;

    // The table of the features says in its own words that the other switch of a line comes first.
    private static void CheckFeatureLink(App app, ReasonsWindow shown, RowSpec row)
    {
        var feature = Features.All.First(feature => row.Id == "in." + feature.Part); var s = app.Settings; bool was = feature.InPanel!(s);
        try
        {
            feature.SetPanel!(s, false); shown.Refresh(); shown.Unmark(); var element = shown.Drawn(row.Id).Element;
            var links = Tree(element).OfType<TextBlock>().SelectMany(Links).ToList();
            Check(links is [var link] && Words(link) == Loc.T("展开时", "Expanded"), row.Id + " does not link the switch it needs.");
            links[0].DoClick(); shown.Settle(); Check(shown.Marked is [var marked] && marked == element, row.Id + " does not lead to the switch it needs.");
        }
        finally { feature.SetPanel!(s, was); shown.Refresh(); }
    }

    // What the first need names cannot be changed either: the reason and its link name what comes first, as they do for the row of a
    // style that is not laid out; the same words can lead to another row.
    private static void CheckHeldReasons(App app, ReasonsWindow shown)
    {
        var s = app.Settings; var window = shown.Window; string Said(string id) => ((LinkedText)Call(window, "ReasonOf", Call(window, "Blocked", shown.Rows[id], 0))!).Text;
        // The letters of the reset times need words beside the rings, and those need the rings.
        var detail = shown.Rows.Values.First(row => row.Needs.Any(need => need.Row == "ringWords"));
        var part = Features.All.First(feature => feature.Part == CompactPart.Rings); bool rings = part.InPart(s);
        var need = detail.Needs.First(need => need.Row == "ringWords") with { Met = _ => false };
        part.SetPart(s, false);
        Check(((RowNeed)Call(window, "First", need, 0)!).Row == "in.Rings", "A need that cannot be seen to itself is named all the same.");
        part.SetPart(s, true); Check(((RowNeed)Call(window, "First", need, 0)!).Row == "ringWords", "A need that can be seen to is passed over.");
        part.SetPart(s, rings);
        // Off the page, a row leads to what brings it there; the ones of another style are brought by the link itself.
        Check(((RowNeed?)Call(window, "HeldBy", "cAuto", 0)) is null, "A row of the other style counts as out of reach.");
        var was = (s.MusicPage, s.LyricsEnabled, s.MusicText); (s.MusicPage, s.LyricsEnabled, s.MusicText) = (true, false, CompactMusicText.Title);
        string sub = shown.Rows["lead.pl_qqmusic"].Sub!; shown.Go(new(SettingsPage.Music, Sub: sub)); string one = Said("lead.pl_qqmusic");
        foreach (var (panel, to) in new[] { (true, "mpLyrics"), (false, "page.Music") })
        {
            s.MusicPage = panel; shown.Go(new(SettingsPage.Music, Sub: sub)); shown.Refresh(); Check(Said("lead.pl_qqmusic") == one, "The words for the lyrics changed.");
            Links(shown.Drawn("lead.pl_qqmusic").Reason!)[0].DoClick(); shown.Settle(); Check(shown.Marked is [var marked] && marked == shown.Drawn(to).Element, "The lyrics' timing does not lead to " + to);
        }
        (s.MusicPage, s.LyricsEnabled, s.MusicText) = was; shown.Refresh();
    }

    // With the settings as a user has them, nothing forced: where a search or a link leads, written out here. The keyboard goes along.
    private static void CheckRealReasons(App app)
    {
        var s = app.Settings; int number = 0;
        void Feature(CompactPart part, bool bar, bool panel) { var feature = Features.All.First(feature => feature.Part == part); feature.SetPart(s, bar); feature.SetPanel?.Invoke(s, panel); }
        // link: which name of the row's reason (or message) is clicked; null for a search that finds the row.
        void Leads(string id, int? link, string to, Action set)
        {
            var before = s.Copy(); number++;
            try
            {
                set(); using var shown = new ReasonsWindow(app); var window = shown.Window; string about = $"case {number}, {id}";
                // As in the window in front, where the keyboard follows; this one is never shown.
                window.SetValue((DependencyPropertyKey)typeof(Window).GetField("IsActivePropertyKey", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!, true);
                var row = shown.Rows[id]; var target = shown.Rows[to];
                if (link is { } index)
                {
                    shown.Go(new(row.Page, Row: id)); shown.Unmark();
                    var links = Tree(shown.Drawn(id).Element).OfType<TextBlock>().Where(line => line.IsVisible).SelectMany(Links).ToList(); Check(links.Count > index, $"{about}: only {links.Count} links");
                    links[index].DoClick();
                }
                else
                {
                    var hit = window.Find(row.Title).FirstOrDefault(hit => hit.Thing.Title == row.Title); Check(hit is not null, about + ": not found as a row that is not shown");
                    hit!.Thing.Go(); shown.Settle();
                }
                shown.Settle(); var marked = shown.Marked;
                Check(window.Place == new SettingsPlace(target.Page, target.Section, target.Sub) && marked is [var one] && one == shown.Drawn(to).Element, $"{about}: led to {window.Place}, {marked.Length} marked, not to {to}");
                // Only a window on screen gets the keyboard. The row is made to take it as it is gone to (Land), and is not focusable otherwise.
                Check(marked[0].Focusable, $"{about}: the keyboard was not taken along");
                Check(shown.Drawn(to).Reason is not { IsVisible: true } || to is "clockColor", $"{about}: {to} cannot be changed either: {shown.Drawn(to).Reason?.Text}");
            }
            finally { foreach (var property in typeof(DeckSettings).GetProperties().Where(property => property is { CanRead: true, CanWrite: true } && property.GetIndexParameters().Length == 0)) property.SetValue(s, property.GetValue(before)); }
        }
        // Not on the page, found by a search.
        Leads("clockGradient", null, "clockColor", () => { Feature(CompactPart.Clock, true, false); s.ClockColor = ClockColor.White; });
        Leads("clockGradient", null, "in.Clock", () => { Feature(CompactPart.Clock, false, false); s.ClockColor = ClockColor.White; });
        Leads("mxGrid", null, "mxMode", () => { s.MonitorPage = true; s.ExpandedCustomCards = false; });
        Leads("mxGrid", null, "page.Monitor", () => { Feature(CompactPart.Monitor, true, false); s.ExpandedCustomCards = false; });
        Leads("mxGrid", null, "page.Monitor", () => { Feature(CompactPart.Monitor, false, false); s.ExpandedCustomCards = false; });
        Leads("shelfShare", null, "shelfArrange", () => { s.ClipboardPage = true; s.ShelfShown = ShelfShown.Both; s.ShelfArrangement = ShelfArrangement.Stacked; });
        Leads("shelfShare", null, "shelfShown", () => { s.ClipboardPage = true; s.ShelfShown = ShelfShown.Files; s.ShelfArrangement = ShelfArrangement.Stacked; });
        // On the page and not to be changed.
        Leads("nWidth", 0, "nAuto", () => { s.Style = CompactStyle.Notch; s.NotchAutoWidth = true; });
        Leads("cWidth", 0, "cAuto", () => { s.Style = CompactStyle.Notch; s.CapsuleAutoWidth = true; });
        Leads("mText", 0, "in.Music", () => Feature(CompactPart.Music, false, true));
        Leads("lineProgress", 1, "in.Equalizer", () => { Feature(CompactPart.Music, false, false); Feature(CompactPart.Equalizer, false, false); });
        Leads("hk.Notices", 1, "page.Notices", () => Feature(CompactPart.Notices, false, false));
        Leads("in.Agenda", 0, "page.Agenda", () => s.AgendaPage = false);
        Leads("defaultPage", 0, "page.Music", () => { s.MusicPage = false; s.DefaultPage = DefaultDeckPage.Music; });
    }

    private static void DrawReasons(App app, string folder)
    {
        var s = app.Settings; string language = Loc.IsEnglish ? "en" : "zh";
        void Draw(string name, SettingsPlace place, double width, Action set, string? after = null)
        {
            set();
            foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
            {
                s.Theme = theme; using var shown = new ReasonsWindow(app, width); shown.Go(place); Pump(400); shown.Unmark(); Pump(50);
                if (after is not null) { Links(Tree(shown.Drawn(after).Element).OfType<TextBlock>().First(block => Links(block).Count > 0))[0].DoClick(); shown.Settle(); Pump(400); }
                const double scale = 1.5; var picture = new RenderTargetBitmap((int)(width * scale), (int)(780 * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); picture.Render(shown.Root);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(picture)); using var file = File.Create(Path.Combine(folder, $"{name}-{language}-{(theme == SettingsTheme.Dark ? "dark" : "light")}.png")); encoder.Save(file);
            }
        }
        Draw("same-section", new(SettingsPage.Look, Row: "nWidth"), 1040, () => { s.Style = CompactStyle.Notch; s.NotchAutoWidth = true; });
        Draw("same-section-after", new(SettingsPage.Look, Row: "nWidth"), 1040, () => { }, "nWidth");
        Draw("two-names", new(SettingsPage.Look, Row: "lineProgress"), 1040, () => { s.Style = CompactStyle.Line; foreach (var feature in Features.All.Where(feature => feature.Part is CompactPart.Music or CompactPart.Equalizer)) { feature.SetPart(s, false); feature.SetPanel?.Invoke(s, false); } });
        Draw("two-names-narrow", new(SettingsPage.Look, Row: "lineProgress"), 840, () => { });
        Draw("other-page", new(SettingsPage.Music, Row: "mText"), 1040, () => { s.NotchMusic = false; });
        Draw("other-page-after", new(SettingsPage.Music, Row: "mText"), 1040, () => { }, "mText");
        Draw("features", new(SettingsPage.Features), 1040, () => { s.ClipboardPage = false; s.Style = CompactStyle.Line; s.LineOpens = IndicatorOpens.Panel; s.NoticesPage = false; Features.All.First(feature => feature.Part == CompactPart.Notices).SetPart(s, true); });
        Draw("features-narrow", new(SettingsPage.Features), 840, () => { });
        Draw("lyrics-wrap", new(SettingsPage.Music, Sub: "pl_qqmusic", Row: "lead.pl_qqmusic"), 840, () => { s.LyricsEnabled = false; s.MusicText = CompactMusicText.Title; });
        Draw("cores", new(SettingsPage.Monitor, Row: "cores"), 840, () => { s.MonitorPage = false; s.NotchMonitor = true; foreach (var reading in s.CompactReadings) if ((reading.Item & CompactMonitorItems.Columns) != 0) reading.Visible = false; });
    }
}
