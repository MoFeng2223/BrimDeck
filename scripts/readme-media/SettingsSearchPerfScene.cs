using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The settings' search, for checking, not for the README; both run only when named. The window's content stands in a window of its
// own that is never shown, as in SettingsCentreCheck. BRIMDECK_SEARCH_DATA=heavy adds applications, tools and sources of notices,
// as on a PC that has used BrimDeck for a while.
//
// settings-search-perf: how long the search holds its thread. The words in BRIMDECK_SEARCH_TEXT ("鼠标穿透" unless set) are typed a
// character at a time and deleted again, and in between the field is given the keyboard with the words in it and the list closed;
// all of it BRIMDECK_SEARCH_ROUNDS times (7 unless set). For each step: the search's own work until the list is filled (search), what
// the text box does after that (field: the input method is told there, which takes tens of milliseconds every few changes, with or
// without a search), the layout that follows, and what the dispatcher runs later (the rest of a long list). The parts of a search are
// timed alone as well. A step whose search and layout take more than BRIMDECK_SEARCH_LIMIT ms in their middle round (no limit unless
// set) fails the check.
//
// settings-search-found: what is found and shown for the words in BRIMDECK_SEARCH_WORDS (separated by semicolons; a set of its own
// unless given), written to search-found.txt, with a picture of each list (search-<n>.png): every word typed into an empty field
// with nothing kept of an earlier list, then all of them one after another without the list closing in between, then with the list
// closed and opened again. The list keeps its lines for the next results (SettingsWindow.HitLine), so each way must give the same
// results in the same order, the same lines with the same names, switches and states, and the same picture: any difference fails the
// check. Two builds are compared by the files.
//
// settings-search-held: the field while a key is held. The words are typed, and then deleted by Backspace, at the pace of a held key
// (BRIMDECK_SEARCH_PACE ms, 33 unless set), whether or not the one before is done. For each key: how long it waits for its turn, how
// long the field and the search hold the thread for it (own: the field after the search has heard of the change), and when, counted from the press, the changed words are laid out; then how
// often the list was made, and when it was there after the last key.
internal sealed partial class Renderer
{
    private sealed class SearchStage(SettingsWindow window, FrameworkElement root, HwndSource source, double width, double height) : IDisposable
    {
        public SettingsWindow Window => window;
        public FrameworkElement Root => root;
        public TextBox Box { get; } = (TextBox)Program.Field(window, "_searchBox")!;
        public void Lay() { root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout(); }
        public FrameworkElement? List => Program.Field(window, "_hits") as FrameworkElement;
        public System.Collections.IList Found => (System.Collections.IList)Program.Field(window, "_found")!;
        public int Lines => ((System.Collections.ICollection)Program.Field(window, "_lines")!).Count;
        public void Call(string name) => (typeof(SettingsWindow).GetMethod(name, Program.Any, Type.EmptyTypes) ?? throw new MissingMethodException(nameof(SettingsWindow), name)).Invoke(window, []);
        // The words in the field and what they find, without the wait between the two (SettingsWindow.SearchSoon).
        public void Put(string text) { Box.Text = text; SearchNow(); }
        public void SearchNow() => typeof(SettingsWindow).GetMethod("SearchNow", Program.Any, Type.EmptyTypes)?.Invoke(window, []);
        public void Focus() => Box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, null, Box) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
        public void Dispose() { source.RootVisual = null; source.Dispose(); try { window.Close(); } catch (ArgumentOutOfRangeException) { } }
    }

    private async Task<SearchStage> SearchStageAsync()
    {
        // BRIMDECK_SEARCH_SETTINGS: a folder with a settings.json to search in instead of the invented settings (a copy: it may be
        // written to), with its animations as they are set there.
        if (Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_SETTINGS") is { Length: > 0 } folder) { _settings = new SettingsStore(folder).Load(); Program.SetProperty(app, "Settings", _settings); }
        else _settings.Animations = false;
        SettingsWindowData();
        if (Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_DATA") == "heavy")
        {
            _settings.AgentHarnessesFound = [.. BrimDeck.Core.Agents.AgentHarnesses.All.Select(tool => tool.Id)];
            foreach (var added in ProviderCatalog.Sources.Where(one => _settings.Apps.All(app => app.QuotaSource != one)).Take(6).ToList()) _settings.AddColumn(new AppEntry { QuotaSource = added, UsageSource = ProviderCatalog.UsageBeside(added) });
            for (int i = 0; i < 40; i++) _settings.NoticeApps.Add(new BrimDeck.Core.Notices.NoticeAppRule { Key = "windows:Contoso.Application" + i, Name = "Contoso " + i });
            for (int i = 0; i < 8; i++) _settings.NoticeApps.Add(new BrimDeck.Core.Notices.NoticeAppRule { Key = "cli:build" + i, Name = "build" + i });
            _settings.MailAccounts.Add(new BrimDeck.Core.Mail.MailAccount { Id = new Guid(7, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), Provider = BrimDeck.Core.Mail.MailProviders.Gmail, Address = "linchen.dev@gmail.com" });
        }
        // The same names for the same things in every run, so that two runs can be compared.
        for (int i = 0; i < _settings.Apps.Count; i++) _settings.Apps[i].InstanceId = new Guid(i + 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        _settings.UsageColumns = UsageColumn.Each(_settings.Apps);
        const double width = 1040, height = 780;
        var window = new SettingsWindow(app);
        var root = window.RootVisual; var resources = window.Resources; window.Content = null; root.Resources = resources;
        System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily);
        root.UseLayoutRounding = true; root.SnapsToDevicePixels = true; TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        var source = new HwndSource(new HwndSourceParameters("settings-search") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080, PositionX = -20000, PositionY = -20000, Width = (int)width, Height = (int)height }) { RootVisual = root };
        var stage = new SearchStage(window, root, source, width, height);
        // The page behind the list: BRIMDECK_SEARCH_PAGE, the first one unless set.
        var page = Enum.TryParse<BrimDeck.SettingsPage>(Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_PAGE"), out var asked) ? asked : BrimDeck.SettingsPage.General;
        window.Go(new(page)); stage.Lay(); await Settle(); stage.Lay();
        return stage;
    }

    private async Task SettingsSearchPerfScene()
    {
        // Nothing holds the window or its list once it closed: this method has let go of both by now.
        var (closedWindow, itsList) = await SettingsSearchMeasured();
        for (int i = 0; i < 3; i++) { await Settle(); GC.Collect(); GC.WaitForPendingFinalizers(); }
        GC.Collect();
        Console.WriteLine($"after the window closed: the window {(closedWindow.IsAlive ? "is still held" : "is let go")}, its list {(itsList.IsAlive ? "is still held" : "is let go")}");
    }

    private async Task<(WeakReference Window, WeakReference List)> SettingsSearchMeasured()
    {
        string text = Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_TEXT") is { Length: > 0 } given ? given : Loc.T("鼠标穿透", "click-through");
        int rounds = int.TryParse(Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_ROUNDS"), out int asked) ? asked : 7;
        double limit = double.TryParse(Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_LIMIT"), CultureInfo.InvariantCulture, out double most) ? most : double.PositiveInfinity;
        using var stage = await SearchStageAsync(); var window = stage.Window; var box = stage.Box;

        // What the dispatcher runs of its own between two steps; the steps' own continuations wait at ApplicationIdle.
        double later = 0; var pieces = new List<double>(); var starts = new Dictionary<DispatcherOperation, long>();
        void Began(object? _, DispatcherHookEventArgs e) { if (e.Operation.Priority > DispatcherPriority.ApplicationIdle) starts[e.Operation] = Stopwatch.GetTimestamp(); }
        void Ended(object? _, DispatcherHookEventArgs e) { if (starts.Remove(e.Operation, out long from)) { double took = Stopwatch.GetElapsedTime(from).TotalMilliseconds; later += took; pieces.Add(took); } }
        // The search hears of a change before this does: until here it is the search's work, after it the text box's own. The search
        // itself waits for the keys to rest; here it is done at once, and timed with what it did as it heard of the change.
        long began = 0; double searched = 0; box.TextChanged += (_, _) => searched = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        var steps = new List<(string Name, List<(double Search, double Field, double Layout, double Later, double Made, int Collected, int Full, double Paused)> Rounds, int Found, int Lines)>();
        async Task Step(string name, Action change, int round, bool typed = true)
        {
            later = 0; starts.Clear(); pieces.Clear();
            long bytes = GC.GetAllocatedBytesForCurrentThread(); int collections = GC.CollectionCount(0), full = GC.CollectionCount(2); var paused = GC.GetTotalPauseDuration();
            began = Stopwatch.GetTimestamp(); change(); double changed = Stopwatch.GetElapsedTime(began).TotalMilliseconds; if (!typed) searched = changed;
            long due = Stopwatch.GetTimestamp(); stage.SearchNow(); double waited = Stopwatch.GetElapsedTime(due).TotalMilliseconds;
            int lines = stage.Lines;
            long from = Stopwatch.GetTimestamp(); stage.Lay(); double laid = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            double made = (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024d; collections = GC.CollectionCount(0) - collections; full = GC.CollectionCount(2) - full; double pause = (GC.GetTotalPauseDuration() - paused).TotalMilliseconds;
            window.Dispatcher.Hooks.OperationStarted += Began; window.Dispatcher.Hooks.OperationCompleted += Ended;
            for (int i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.Dispatcher.Hooks.OperationStarted -= Began; window.Dispatcher.Hooks.OperationCompleted -= Ended;
            // The rows made later are laid out as well.
            from = Stopwatch.GetTimestamp(); stage.Lay(); later += Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            if (steps.All(step => step.Name != name)) steps.Add((name, [], stage.Found.Count, lines));
            steps.First(step => step.Name == name).Rounds.Add((searched + waited, changed - searched, laid, later, made, collections, full, pause));
        }

        // The window's first search: the field gets the keyboard empty, as from a click, and the first letter follows.
        await Step("focus  (empty)", stage.Focus, 0, typed: false); double ahead = later; var aheadPieces = pieces.OrderDescending().ToList();
        for (int round = 0; round < rounds; round++)
        {
            for (int i = 1; i <= text.Length; i++) { string typed = text[..i]; await Step("type   " + typed, () => box.Text = typed, round); }
            // The list closed with the words left in the field, as after a click beside it.
            stage.Call("CloseHits"); stage.Lay(); await Settle();
            await Step("focus  " + text, stage.Focus, round, typed: false);
            for (int i = text.Length - 1; i >= 0; i--) { string left = text[..i]; await Step("delete " + (left.Length > 0 ? left : "(empty)"), () => box.Text = left, round); }
        }
        Console.WriteLine($"settings-search-perf: \"{text}\", {rounds} rounds, data {Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_DATA") ?? "light"}; ms as least / middle / first round; KB made and collections of the middle round, full collections of all rounds, ms paused for collections");
        Console.WriteLine($"collector: concurrent {System.Runtime.GCSettings.LatencyMode != System.Runtime.GCLatencyMode.Batch}, conserve {AppContext.GetData("System.GC.ConserveMemory") ?? Environment.GetEnvironmentVariable("DOTNET_GCConserveMemory")}, gen0 budget {AppContext.GetData("System.GC.Gen0MaxBudget") ?? Environment.GetEnvironmentVariable("DOTNET_GCgen0MaxBudget")}, tiered {AppContext.GetData("System.Runtime.TieredCompilation") ?? Environment.GetEnvironmentVariable("DOTNET_TieredCompilation")}");
        Console.WriteLine($"{"step",-22} {"found",5} {"rows",4}  {"search",-20} {"layout",-20} {"search+layout",-20} {"later",-20} {"field",-20} {"KB",6} {"GCs",3} {"full",4} {"paused",-20}");
        static string Three(IEnumerable<double> all) { var list = all.ToList(); var sorted = list.Order().ToList(); return string.Create(CultureInfo.InvariantCulture, $"{sorted[0],5:0.0} /{sorted[sorted.Count / 2],5:0.0} /{list[0],6:0.0}"); }
        static double Middle(IEnumerable<double> all) { var sorted = all.Order().ToList(); return sorted[sorted.Count / 2]; }
        // A letter typed while that goes on waits for the piece under way, not for all of it.
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"after the first focus: {ahead:0.0} ms of work later in {aheadPieces.Count} pieces, the longest {string.Join(", ", aheadPieces.Take(5).Select(one => one.ToString("0.0", CultureInfo.InvariantCulture)))} ms"));
        var slow = new List<string>();
        foreach (var (name, all, found, lines) in steps)
        {
            Console.WriteLine($"{name,-22} {found,5} {lines,4}  {Three(all.Select(one => one.Search)),-20} {Three(all.Select(one => one.Layout)),-20} {Three(all.Select(one => one.Search + one.Layout)),-20} {Three(all.Select(one => one.Later)),-20} {Three(all.Select(one => one.Field)),-20} {all[all.Count / 2].Made,6:0} {all[all.Count / 2].Collected,3} {all.Sum(one => one.Full),4} {Three(all.Select(one => one.Paused)),-20}");
            if (all.Count > 1 && Middle(all.Select(one => one.Search + one.Layout)) > limit) slow.Add(name.Trim());
        }

        // The parts of a search, each alone.
        var findables = typeof(SettingsWindow).GetMethod("Findables", Program.Any)!;
        object? Get(object target, string name) => target.GetType().GetProperty(name, Program.Any)!.GetValue(target);
        void Timed(string name, Action act, int times = 20)
        {
            var took = new List<double>();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < times; i++) { long from = Stopwatch.GetTimestamp(); act(); took.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds); }
            Console.WriteLine($"{name,-40} {Three(took)}  {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024d / times,6:0} KB");
        }
        List<object> All() => [.. ((System.Collections.IEnumerable)findables.Invoke(window, [])!).Cast<object>()];
        Console.WriteLine($"parts ({All().Count} things to find, {((System.Collections.IDictionary)Program.Field(window, "_rows")!).Count} rows):");
        Timed("list what there is to find", () => All());
        var listed = All();
        Timed("their explanations", () => { foreach (var thing in listed) (Get(thing, "Help") as Func<string>)?.Invoke(); });
        Timed("their states", () => { foreach (var thing in listed) (Get(thing, "State") as Func<string?>)?.Invoke(); });
        Timed("Find \"" + text + "\"", () => window.Find(text));
        Timed("Find \"" + text[..1] + "\"", () => window.Find(text[..1]));
        foreach (string name in new[] { "ReadUnreadAgents", "ReadSignedIn" }) Timed(name, () => stage.Call(name));
        // What drawing the list costs where a window is drawn in software, as this draws and as the app draws all its windows
        // (Direct3D9Block): the render thread's work, which the steps above do not have. The longest list of the words, its shadow
        // alone, the whole window with the list open, and nothing, for what a picture costs by itself; at the scale of the screen
        // in BRIMDECK_SEARCH_SCALE (1 unless set).
        stage.Put(text[..1]); stage.Lay(); await Settle(); stage.Lay();
        double scale = double.TryParse(Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_SCALE"), CultureInfo.InvariantCulture, out double larger) ? larger : 1;
        void Drawn(string name, Visual? what) => Timed(name, () => { var picture = new RenderTargetBitmap((int)(1040 * scale), (int)(780 * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); if (what is not null) picture.Render(what); }, 10);
        Drawn("draw: an empty picture", null); Drawn("draw: the list", stage.List); Drawn("draw: its shadow", Program.Field(window, "_hitShade") as Visual); Drawn("draw: the whole window", stage.Root);
        // What the list keeps after it closed, and with the words gone.
        // Before it nothing is kept of an earlier list (ForgetHits, where the list is kept at all).
        long Held() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return GC.GetTotalMemory(true); }
        var forget = typeof(SettingsWindow).GetMethod("ForgetHits", Program.Any, Type.EmptyTypes);
        box.Text = ""; forget?.Invoke(window, []); stage.Lay(); await Settle(); long empty = Held();
        stage.Put(text[..1]); stage.Lay(); await Settle(); stage.Lay(); await Settle(); long open = Held(); int longestList = stage.Found.Count;
        stage.Call("CloseHits"); stage.Lay(); await Settle(); long closed = Held();
        box.Text = ""; forget?.Invoke(window, []); stage.Lay(); await Settle(); long forgotten = Held();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"managed memory, against a window with no list: {(open - empty) / 1024d:0} KB more with the longest list open ({longestList} found), {(closed - empty) / 1024d:0} KB more once it closed, {(forgotten - empty) / 1024d:0} KB more with the list let go"));
        if (slow.Count > 0) throw new InvalidOperationException($"The settings' search held its thread for more than {limit} ms: {string.Join(", ", slow)}.");
        // The window closes with a list that was open and closed, which is where a kept one stays.
        stage.Put(text); stage.Lay(); await Settle(); var shown = new WeakReference(stage.List); stage.Call("CloseHits"); stage.Lay(); await Settle();
        return (new WeakReference(window), shown);
    }

    private async Task SettingsSearchHeldScene()
    {
        int pace = int.TryParse(Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_PACE"), out int asked) ? asked : 33;
        string[] texts = Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_TEXT") is { Length: > 0 } given ? given.Split(';') : ["notification sound", "天气通知声音设置"];
        // One letter deleted leaves nothing in the field, so words are two letters at least.
        texts = [.. texts.Where(text => text.Length > 1)];
        using var stage = await SearchStageAsync(); var window = stage.Window; var box = stage.Box;
        int Made() => (int)Program.Field(window, "_showing")!;
        static string Four(List<double> all) { var sorted = all.Order().ToList(); return string.Create(CultureInfo.InvariantCulture, $"{sorted[sorted.Count / 2],6:0.0} /{sorted[(int)(sorted.Count * .95)],6:0.0} /{sorted[^1],6:0.0}"); }
        Console.WriteLine($"settings-search-held: a key every {pace} ms, data {Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_DATA") ?? "light"}; ms as middle / 95 % / most");
        long heard = 0; box.TextChanged += (_, _) => heard = Stopwatch.GetTimestamp();
        stage.Focus(); await Settle();
        foreach (string text in texts)
            foreach (bool deleting in new[] { false, true })
            {
                List<double> waited = [], took = [], own = [], laid = []; int made = 0; double last = 0;
                for (int round = 0; round < 5; round++)
                {
                    // The first is not counted: it runs code for the first time.
                    if (round == 1) { waited.Clear(); took.Clear(); own.Clear(); laid.Clear(); made = 0; last = 0; }
                    box.Text = deleting ? text : ""; box.CaretIndex = box.Text.Length; stage.Lay(); await Settle(); await Task.Delay(300); await Settle();
                    // Down to the last letter: with nothing left the list closes.
                    int keys = deleting ? text.Length - 1 : text.Length, before = Made(), seen = before; long changed = 0; var done = new TaskCompletionSource();
                    void Watch(object? _, DispatcherHookEventArgs e) { if (Made() != seen) { seen = Made(); changed = Stopwatch.GetTimestamp(); } }
                    window.Dispatcher.Hooks.OperationCompleted += Watch;
                    long start = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 20; long Due(int key) => start + key * pace * Stopwatch.Frequency / 1000;
                    var presser = new Thread(() =>
                    {
                        for (int i = 0; i < keys; i++)
                        {
                            int key = i; while (Stopwatch.GetTimestamp() < Due(key)) Thread.Sleep(1);
                            long pressed = Stopwatch.GetTimestamp();
                            window.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                            {
                                long from = Stopwatch.GetTimestamp(); waited.Add(Stopwatch.GetElapsedTime(pressed, from).TotalMilliseconds);
                                if (deleting) System.Windows.Documents.EditingCommands.Backspace.Execute(null, box); else { box.AppendText(text[key].ToString()); box.CaretIndex = box.Text.Length; }
                                took.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds); own.Add(Stopwatch.GetElapsedTime(heard).TotalMilliseconds);
                                window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { stage.Lay(); laid.Add(Stopwatch.GetElapsedTime(pressed).TotalMilliseconds); if (key == keys - 1) done.TrySetResult(); });
                            });
                        }
                    }) { IsBackground = true };
                    presser.Start(); await done.Task; await Task.Delay(400); await Settle();
                    window.Dispatcher.Hooks.OperationCompleted -= Watch;
                    string left = deleting ? text[..1] : text; if (box.Text != left) throw new InvalidOperationException($"The field has \"{box.Text}\" and not \"{left}\".");
                    made += seen - before; last = Math.Max(last, Stopwatch.GetElapsedTime(Due(keys - 1), changed).TotalMilliseconds);
                }
                Console.WriteLine($"{(deleting ? "delete" : "type  ")} \"{text}\": waited {Four(waited)}, held {Four(took)} (own {Four(own)}), laid out after {Four(laid)}; {made / 4d:0.#} lists for {(deleting ? text.Length - 1 : text.Length)} keys, the last at most {last:0} ms after the last key");
            }
    }

    private async Task SettingsSearchFoundScene()
    {
        string[] words = Environment.GetEnvironmentVariable("BRIMDECK_SEARCH_WORDS") is { Length: > 0 } given ? given.Split(';') : Loc.IsEnglish
            ? ["click", "click-through", "theme", "Theme", "the me", "workbody", "agant", "gpt", "wsl", "weather", "zzzzqqqq", "a", "claude", "mail", " font  size "]
            : ["鼠", "鼠标", "鼠标穿", "鼠标穿透", "主题", "theme", "Work Buddy", "workbody", "agant", "gpt", "wsl", "天气", "微信", "邮箱", "zzzzqqqq", "的", "a", " 字体  大小 ", "穿透 鼠标", "快捷键"];
        using var stage = await SearchStageAsync(); var window = stage.Window; var box = stage.Box;
        var text = new StringBuilder(); int pictures = 0; var first = new Dictionary<string, (string Said, byte[] Drawn)>(); var other = new List<string>();
        // Nothing is being read for an icon.
        var loading = (IReadOnlyCollection<string>)Program.Field(Program.GetProperty(Program.GetProperty(app, "Notices")!, "Icons")!, "_loading")!;
        object? Get(object target, string name) => target.GetType().GetProperty(name, Program.Any)!.GetValue(target);
        BitmapSource Cut(FrameworkElement list)
        {
            var bounds = list.TransformToAncestor(stage.Root).TransformBounds(new Rect(list.RenderSize));
            var bitmap = new RenderTargetBitmap(1040, 780, 96, 96, PixelFormats.Pbgra32); bitmap.Render(stage.Root);
            return new CroppedBitmap(bitmap, new Int32Rect((int)bounds.X, (int)bounds.Y, (int)Math.Min(bounds.Width, 1040 - bounds.X), (int)Math.Min(bounds.Height, 780 - bounds.Y)));
        }
        static byte[] Pixels(BitmapSource cut) { var pixels = new byte[cut.PixelWidth * cut.PixelHeight * 4]; cut.CopyPixels(pixels, cut.PixelWidth * 4, 0); return pixels; }
        async Task Shown(string how, string word)
        {
            stage.Lay(); await Settle(); stage.Lay();
            // Icons read from files come a little later, and then come in softly: until two pictures are the same.
            for (string? before = null; ;)
            {
                for (int i = 0; i < 200 && loading.Count > 0; i++) await Task.Delay(15);
                await Task.Delay(150); stage.Lay(); await Settle(); stage.Lay();
                string now = stage.List is { } drawn ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Pixels(Cut(drawn)))) : "";
                if (now == before) break;
                before = now;
            }
            text.AppendLine($"== {how} \"{word}\""); int from = text.Length;
            // What was found, in its order, by what the list goes by.
            foreach (var hit in stage.Found.Cast<object>()) { var thing = Get(hit, "Thing")!; var match = Get(hit, "Match")!; text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  {Get(thing, "Page")}/{Get(thing, "Kind")}/{Get(thing, "Place")}/{Get(thing, "Id")}/{Get(thing, "Title")}  score {Get(match, "Score")} by {Get(match, "By")} help {Get(match, "InHelp")} related {Get(hit, "Related")} number {Get(hit, "Number")}")); }
            if (stage.List is not { } list) { text.AppendLine("  (no list)"); Same(text.ToString(from, text.Length - from), []); return; }
            // What stands in the list, as it is read and as a screen reader hears it.
            void Walk(DependencyObject parent, int depth)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    var child = VisualTreeHelper.GetChild(parent, i);
                    if (child is UIElement { Visibility: not Visibility.Visible }) continue;
                    if (child is TextBlock said) { text.AppendLine($"  {new string(' ', depth)}\"{said.Text}\" [{string.Join('|', said.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text))}] {said.FontSize} {(said.Foreground as SolidColorBrush)?.Color}"); continue; }
                    if (child is System.Windows.Controls.Primitives.ButtonBase button) text.AppendLine($"  {new string(' ', depth)}{child.GetType().Name} \"{System.Windows.Automation.AutomationProperties.GetName(button)}\" tag {button.Tag} on {(button as System.Windows.Controls.Primitives.ToggleButton)?.IsChecked} enabled {button.IsEnabled} focusable {button.Focusable}");
                    Walk(child, depth + (child is System.Windows.Controls.Primitives.ButtonBase ? 1 : 0));
                }
            }
            Walk(list, 0);
            text.AppendLine($"  status \"{System.Windows.Automation.AutomationProperties.GetItemStatus(box)}\" picked {Program.Field(window, "_hit")} size {list.ActualWidth:0.##} x {list.ActualHeight:0.##}");
            var cut = Cut(list); string said = text.ToString(from, text.Length - from);
            text.AppendLine($"  picture {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Pixels(cut)))[..16]}");
            Write(cut, Path.Combine(output, $"search-{++pictures:000}.png"));
            Same(said, Pixels(cut));
            // A list made for these words alone, one that showed other results before and one that was closed in between show the same.
            void Same(string said, byte[] drawn)
            {
                if (!first.TryGetValue(word, out var alone)) { first[word] = (said, drawn); return; }
                if (alone.Said != said) other.Add($"{how} \"{word}\": other lines than in a list made for it alone");
                else if (!alone.Drawn.AsSpan().SequenceEqual(drawn)) other.Add($"{how} \"{word}\": drawn otherwise than in a list made for it alone");
            }
        }
        // The field has the keyboard before anything is typed into it, and what is read from then on (how the tools on this PC stand)
        // has come: until the states of all that can be found stay as they are for a second.
        stage.Focus(); var things = typeof(SettingsWindow).GetMethod("Findables", Program.Any)!;
        string States() => string.Join('\n', ((System.Collections.IEnumerable)things.Invoke(window, [])!).Cast<object>().Select(thing => ((Func<string?>?)Get(thing, "State"))?.Invoke()));
        for (int same = 0, tries = 0; same < 5 && tries < 150; tries++) { string before = States(); await Task.Delay(200); await Settle(); same = States() == before ? same + 1 : 0; }
        // Into an empty field, the list made for these words alone: nothing is kept of the one before.
        var forget = typeof(SettingsWindow).GetMethod("ForgetHits", Program.Any, Type.EmptyTypes);
        foreach (string word in words) { box.Text = ""; forget?.Invoke(window, []); stage.Lay(); stage.Put(word); await Shown("alone", word); }
        // One after another, as when typing on: the list stays open and changes.
        box.Text = ""; stage.Lay();
        foreach (string word in words) { stage.Put(word); await Shown("after another", word); }
        // Closed with the words in the field and opened again, as after a click beside it and one in the field.
        foreach (string word in words.Take(6)) { stage.Put(word); stage.Lay(); await Settle(); stage.Call("CloseHits"); stage.Lay(); await Settle(); stage.Focus(); await Shown("opened again", word); }
        File.WriteAllText(Path.Combine(output, "search-found.txt"), text.ToString(), new UTF8Encoding(false));
        Console.WriteLine($"settings-search-found: {words.Length} words, {pictures} lists written to {output}");
        foreach (string one in other) Console.WriteLine("OTHER " + one);
        if (other.Count > 0) throw new InvalidOperationException("The search's list does not show the same for the same words.");
    }
}
