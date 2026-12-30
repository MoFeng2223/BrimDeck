using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// How long the settings window takes to show a page after a click at the left, for checking, not for the README; runs only when
// named (settings-speed). A real window off the screen goes through every page three times, or through those named in
// BRIMDECK_SETTINGS_SHOTS (page, page/below, page/* for every page below, "back" and "forward"), separated by semicolons. A page is
// opened as a click at the left opens it; a page below, as a link does (Go).
//
// For each page, in ms from the click: "shown", when the new page took the place of the one before; "frame", when the window's thread
// had laid it out and handed its first picture to the render thread; "busy", how much of that the thread worked, split into
// building the rows, layout with drawing, and the rest; "raster", how long the render thread then took to draw it
// (BRIMDECK_SETTINGS_SYNC=1 only: the window's thread waits for it, which it does not do in use); "done", when the whole page was
// built; "longest", the longest single turn of the thread.
// BRIMDECK_SETTINGS_DATA: "blank" for new settings, "rich" for many applications, accounts, cities, sources and themes; otherwise
// the settings of the README's pictures. BRIMDECK_SETTINGS_ROUNDS: how often each page is opened. BRIMDECK_SETTINGS_OPS=1 names every
// turn of the thread up to the first picture. BRIMDECK_SETTINGS_CSV: a file the numbers are also written to.
// BRIMDECK_SETTINGS_PICTURES: a folder, to compare the first picture of a page with the page at rest. BRIMDECK_SETTINGS_CHECKS=1:
// instead of the times, where a change of page ends when it is hurried or aimed at a place (Checks). At the end, the memory the
// process holds with the window open and after it is closed.
internal sealed partial class Renderer
{
    private async Task SettingsSpeedScene()
    {
        static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;
        string data = Env("BRIMDECK_SETTINGS_DATA") ?? "plain"; bool sync = Env("BRIMDECK_SETTINGS_SYNC") == "1", names = Env("BRIMDECK_SETTINGS_OPS") == "1";
        int rounds = int.TryParse(Env("BRIMDECK_SETTINGS_ROUNDS"), out int asked) ? asked : 3;
        if (data == "blank") { var fresh = new DeckSettings { Language = language }; fresh.Normalize(); _settings = fresh; Program.SetProperty(app, "Settings", fresh); }
        SettingsWindowData();
        // What the pages read from the data folder (themes, where the data is) comes from an empty folder of this run.
        string original = DataHome.Default, home = Path.Combine(Path.GetTempPath(), "BrimDeck-SettingsSpeed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home); DataHome.UseDefault(home);
        if (data == "rich") SettingsRichData(home);
        // As the application does when it starts; otherwise the first page with themes would pay for it.
        Program.Call(app, "ApplyPanelTheme", [typeof(bool), typeof(bool), typeof(bool)], true, false, false);
        var clock = Stopwatch.StartNew();
        var window = new SettingsWindow(app) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, Width = 1040, Height = 780, ShowActivated = false, ShowInTaskbar = false };
        long made = clock.ElapsedMilliseconds; window.Show();
        var source = PresentationSource.FromVisual(window)!;
        Console.WriteLine($"data {data}, window {made} ms, shown {clock.ElapsedMilliseconds} ms, scale {source.CompositionTarget.TransformToDevice.M11:0.##}, render tier {System.Windows.Media.RenderCapability.Tier >> 16}, mode {((System.Windows.Interop.HwndTarget)source.CompositionTarget).RenderMode}, process {System.Windows.Media.RenderOptions.ProcessRenderMode}");

        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var pagesField = (System.Collections.IDictionary)Program.Field(window, "_pages")!;
        IEnumerable<string> Below(BrimDeck.SettingsPage page)
        {
            object spec = pagesField[page]!; object? Of(object owner, string name) => owner.GetType().GetProperty(name, Any)!.GetValue(owner);
            foreach (object sub in (System.Collections.IEnumerable)Of(spec, "Subs")!) yield return (string)Of(sub, "Id")!;
            if (Of(spec, "MadeSubs") is Delegate madeSubs) foreach (object sub in (System.Collections.IEnumerable)madeSubs.DynamicInvoke()!) yield return (string)((ITuple)sub)[0]!;
        }
        // A place, or a step back (-1) or forward (1).
        var steps = new List<(SettingsPlace Place, int Travel, string Name)>();
        foreach (var name in (Env("BRIMDECK_SETTINGS_SHOTS") ?? string.Join(';', Enum.GetNames<BrimDeck.SettingsPage>())).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (name is "back" or "forward") { steps.Add((default, name == "back" ? -1 : 1, name)); continue; }
            var parts = name.Split('/', 2); var page = Enum.Parse<BrimDeck.SettingsPage>(parts[0]);
            if (parts.Length == 1) steps.Add((new(page), 0, name));
            else foreach (var sub in parts[1] == "*" ? Below(page) : [parts[1]]) steps.Add((new(page, Sub: sub), 0, page + "/" + sub));
        }

        var mediaContext = typeof(System.Windows.Media.Visual).Assembly.GetType("System.Windows.Media.MediaContext")!;
        object media = mediaContext.GetMethod("From", Any | System.Reflection.BindingFlags.Static, [typeof(Dispatcher)])!.Invoke(null, [window.Dispatcher])!;
        var completeRender = mediaContext.GetMethod("CompleteRender", Any)!;
        var nameOf = typeof(DispatcherOperation).GetProperty("Name", Any);
        var building = typeof(SettingsWindow).GetProperty("Building", Any)!; object host = Program.Field(window, "_host")!; var shownPage = host.GetType().GetProperty("Shown")!;
        bool Building() => (bool)building.GetValue(window)!;
        // The page before, until the new one takes its place.
        object? left = null;
        // The page before the last change of page: nothing is to hold it once it is off the screen.
        WeakReference? gone = null;
        bool Shown() => shownPage.GetValue(host) is { } page && page == Program.Field(window, "_content") && page != left;

        var ops = new List<(long From, long To, DispatcherPriority Priority, string Name)>(); var starts = new Dictionary<DispatcherOperation, long>();
        long shown = 0, frame = 0, done = 0, text = 0; double raster = 0; TaskCompletionSource? finished = null; int blank = 0, labels = 0; TimeSpan jitAt = default; double jitOwn = 0; int grayAtFrame = 0;
        // BRIMDECK_SETTINGS_PICTURES: a folder. The window as its first picture of a page shows it and as it is once the page is complete
        // are compared there, and both are kept where they differ: what comes late or moves after the page has appeared.
        string? pictures = Env("BRIMDECK_SETTINGS_PICTURES"); if (pictures is not null) Directory.CreateDirectory(pictures);
        System.Windows.Media.Imaging.BitmapSource? firstPicture = null; var nextPictures = new List<(double At, System.Windows.Media.Imaging.BitmapSource Picture)>(); long clickedAt = 0;
        System.Windows.Media.Imaging.BitmapSource Picture()
        {
            var root = window.RootVisual; var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(root); bitmap.Freeze(); return bitmap;
        }
        static (double Share, int Top, int Bottom) Differs(System.Windows.Media.Imaging.BitmapSource a, System.Windows.Media.Imaging.BitmapSource b)
        {
            int width = a.PixelWidth, height = a.PixelHeight, stride = width * 4; var one = new byte[stride * height]; var other = new byte[stride * height];
            a.CopyPixels(one, stride, 0); b.CopyPixels(other, stride, 0); int count = 0, top = -1, bottom = -1;
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                int at = y * stride + x * 4;
                if (Math.Abs(one[at] - other[at]) > 12 || Math.Abs(one[at + 1] - other[at + 1]) > 12 || Math.Abs(one[at + 2] - other[at + 2]) > 12) { count++; if (top < 0) top = y; bottom = y; }
            }
            return (count * 100.0 / (width * height), top, bottom);
        }
        void Save(System.Windows.Media.Imaging.BitmapSource picture, string name)
        {
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
            using var file = File.Create(Path.Combine(pictures!, name + ".png")); encoder.Save(file);
        }
        var scroll = (ScrollViewer)Program.Field(window, "_scroll")!;
        // The words of the new page that the window shows, and how many of them are not drawn yet.
        int gray = 0;
        (int All, int Blank) Words()
        {
            int all = 0, none = 0; gray = 0; var view = new Rect(0, 0, scroll.ViewportWidth, scroll.ViewportHeight);
            void Walk(DependencyObject at)
            {
                if (at is UIElement { IsVisible: false }) return;
                if (at is BrowserLabel { ActualWidth: > 0, ActualHeight: > 0 } label && label.Text.Length + label.Inlines.Count > 0 && label.Opacity > 0 && label.TransformToAncestor(scroll).TransformBounds(new Rect(label.RenderSize)).IntersectsWith(view)) { all++; if (!label.IsPainted) none++; else if (!label.OnGround) gray++; }
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++) Walk(System.Windows.Media.VisualTreeHelper.GetChild(at, i));
            }
            Walk((DependencyObject)Program.Field(window, "_content")!); return (all, none);
        }
        void Began(object? _, DispatcherHookEventArgs e) => starts[e.Operation] = Stopwatch.GetTimestamp();
        void Ended(object? _, DispatcherHookEventArgs e)
        {
            if (!starts.Remove(e.Operation, out long from) || finished is null) return;
            long now = Stopwatch.GetTimestamp();
            ops.Add((from, now, e.Operation.Priority, nameOf?.GetValue(e.Operation) as string ?? ""));
            if (shown == 0) { if (Shown()) shown = now; }
            else if (frame == 0 && e.Operation.Priority == DispatcherPriority.Render && from >= shown)
            {
                frame = now; if (pictures is not null) firstPicture = Picture(); jitOwn = (System.Runtime.JitInfo.GetCompilationTime(currentThread: true) - jitAt).TotalMilliseconds; (labels, blank) = Words(); grayAtFrame = gray; if (blank == 0) text = now;
                // The render thread draws what it was handed while the window's thread goes on; waited for here, it is timed.
                if (sync) { window.UpdateLayout(); completeRender.Invoke(media, null); raster = Stopwatch.GetElapsedTime(now).TotalMilliseconds; }
            }
            else if (frame != 0 && pictures is not null && e.Operation.Priority == DispatcherPriority.Render && nextPictures.Count < 6) nextPictures.Add((Ms(clickedAt, now), Picture()));
            if (frame != 0 && text == 0 && Words().Blank == 0) text = Stopwatch.GetTimestamp();
            if (frame != 0 && text != 0 && done == 0 && !Building() && Shown()) { done = now; finished.TrySetResult(); }
        }
        static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;
        // BRIMDECK_SETTINGS_CHECKS=1: instead of the times, where a change of page ends when it is hurried or aimed at a place, one
        // line each; a build that behaves as another prints the same lines but those that begin with "note".
        async Task Checks()
        {
            var held = ((Panel)host).Children; var coming = typeof(SettingsWindow).GetProperty("Coming", Any)!; var drawn = (System.Collections.IDictionary)Program.Field(window, "_drawn")!;
            double? atSight = null, inPicture = null; Action? whenComing = null, whenSeen = null; int hurried = 0, turns = 0; var pages = Enum.GetValues<BrimDeck.SettingsPage>();
            void Watch(object? _, DispatcherHookEventArgs e)
            {
                if (whenComing is { } act && (bool)coming.GetValue(window)!) { whenComing = null; act(); }
                if (atSight is null) { if (Shown()) { atSight = scroll.VerticalOffset; if (whenSeen is { } seen) { whenSeen = null; seen(); } } }
                else if (inPicture is null && e.Operation.Priority == DispatcherPriority.Render) inPicture = scroll.VerticalOffset;
                // What follows a click runs after this thread's other work, so a page asked for from here comes between any two turns of it.
                if (hurried > 0 && ++turns % 2 == 0) window.Go(new(pages[(--hurried * 7 + 3) % pages.Length]));
            }
            // Until the page is complete and nothing scrolls any more.
            async Task Rest()
            {
                double top;
                do { top = scroll.VerticalOffset; await Task.Delay(150); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
                while (Building() || shownPage.GetValue(host) != Program.Field(window, "_content") || top != scroll.VerticalOffset);
            }
            void Click(BrimDeck.SettingsPage page) => ((ButtonBase)((ITuple)((System.Collections.IDictionary)Program.Field(window, "_navigationItems")!)[page]!)[0]!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            string State() => $"at {window.Place.Page}{(window.Place.Sub is { } sub ? "/" + sub : "")}, {held.Count} page held, top {scroll.VerticalOffset:0} of {scroll.ScrollableHeight:0}";
            // Where the page stood when it took the place of the one before, in the picture after that, and in the end.
            async Task<string> Aimed(Action open)
            {
                left = Program.Field(window, "_content"); atSight = inPicture = null; open(); if (Shown()) atSight = scroll.VerticalOffset;
                await Rest();
                return $"top at first sight {atSight:0}, in the first picture {inPicture:0}, at rest {scroll.VerticalOffset:0}";
            }
            string Where(string id) => drawn.Contains(id) && drawn[id]!.GetType().GetProperty("Element")!.GetValue(drawn[id]) is FrameworkElement { IsVisible: true } row
                ? $"the row {row.TranslatePoint(new Point(), scroll).Y:0} below the top of a window of {scroll.ViewportHeight:0}" : "the row not there";
            window.Dispatcher.Hooks.OperationCompleted += Watch;
            try
            {
                Click(BrimDeck.SettingsPage.General); Click(BrimDeck.SettingsPage.Look); Click(BrimDeck.SettingsPage.Window); await Rest();
                Console.WriteLine("three clicks at once: " + State());

                whenComing = () => window.Go(new(BrimDeck.SettingsPage.Clock)); Click(BrimDeck.SettingsPage.Monitor); await Rest();
                Console.WriteLine($"another page while one was coming{(whenComing is null ? "" : " (never coming)")}: " + State());
                whenComing = null;

                int then = 0; left = Program.Field(window, "_content"); atSight = null; whenSeen = () => { then = held.Count; window.Go(new(BrimDeck.SettingsPage.Shelf)); };
                Click(BrimDeck.SettingsPage.Notices); await Rest();
                Console.WriteLine($"note: {then} page held as the next one was asked for");
                Console.WriteLine("another page as one appeared: " + State());

                Click(BrimDeck.SettingsPage.Notices); await Rest();
                string id = drawn.Keys.Cast<string>().Last(key => Where(key) != "the row not there");
                Click(BrimDeck.SettingsPage.General); await Rest();
                Console.WriteLine($"to the row {id} of another page: " + await Aimed(() => window.Go(new(BrimDeck.SettingsPage.Notices, Row: id))) + ", " + Where(id) + "; " + State());
                scroll.ScrollToTop(); await Rest();
                window.Go(new(BrimDeck.SettingsPage.Notices, Row: id)); await Rest();
                Console.WriteLine($"to the row {id} of the page open: " + Where(id) + "; " + State());

                var sections = (System.Collections.IEnumerable)Program.Field(window, "_sections")!;
                Click(BrimDeck.SettingsPage.Window); await Rest();
                object last = ((ITuple)sections.Cast<object>().Last())[0]!; string section = (string)last.GetType().GetProperty("Id")!.GetValue(last)!;
                Click(BrimDeck.SettingsPage.General); await Rest();
                Console.WriteLine($"to the section {section} of another page: " + await Aimed(() => window.Go(new(BrimDeck.SettingsPage.Window, Section: section))) + "; " + State());

                Click(BrimDeck.SettingsPage.Look); await Rest();
                scroll.ScrollToVerticalOffset(420); await Rest();
                Click(BrimDeck.SettingsPage.General); await Rest();
                Console.WriteLine("back to a page left half way down: " + await Aimed(() => Program.Call(window, "Travel", [typeof(int)], -1)) + "; " + State());
                Console.WriteLine("forward again: " + await Aimed(() => Program.Call(window, "Travel", [typeof(int)], 1)) + "; " + State());

                if (Below(BrimDeck.SettingsPage.Usage).FirstOrDefault() is { } below)
                {
                    Click(BrimDeck.SettingsPage.Usage); await Rest();
                    scroll.ScrollToVerticalOffset(300); await Rest();
                    Console.WriteLine($"to the page below {below}: " + await Aimed(() => window.Go(new(BrimDeck.SettingsPage.Usage, Sub: below))) + "; " + State());
                    Console.WriteLine("back from it: " + await Aimed(() => Program.Call(window, "Travel", [typeof(int)], -1)) + "; " + State());
                }

                // Forty pages one upon another, each asked for two turns of the thread after the one before.
                hurried = 40; window.Go(new(BrimDeck.SettingsPage.Look));
                while (hurried > 0) await Task.Delay(50);
                await Rest();
                Console.WriteLine("forty pages in a hurry: " + State());

                // The window is closed while a page is coming.
                Click(BrimDeck.SettingsPage.Agents);
            }
            finally { window.Dispatcher.Hooks.OperationCompleted -= Watch; }
        }
        var rows = new List<string> { "data,round,page,click,shown,frame,busy,build,layout,other,turns,raster,done,longest,longestName,after,jit" };
        var results = new Dictionary<string, List<(double Shown, double Frame, double Busy, double Longest)>>();
        window.Dispatcher.Hooks.OperationStarted += Began; window.Dispatcher.Hooks.OperationCompleted += Ended;
        try
        {
            // The page the window opened on is complete before anything is timed.
            while (Building() || !Shown()) await Task.Delay(20);
            await Task.Delay(400);
            Console.WriteLine("opened on " + window.Place.Page);
            if (Env("BRIMDECK_SETTINGS_CHECKS") == "1") { await Checks(); return; }
            Console.WriteLine("memory, first page:    " + Memory());
            for (int round = 1; round <= rounds; round++)
                foreach (var (place, travel, name) in steps)
                {
                    if (travel == 0 && window.Place.Page == place.Page && window.Place.Sub == place.Sub) continue;
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    ops.Clear(); shown = frame = done = text = 0; raster = 0; finished = new(TaskCreationOptions.RunContinuationsAsynchronously); left = Program.Field(window, "_content");
                    var jitBefore = System.Runtime.JitInfo.GetCompilationTime(); int jitCount = (int)System.Runtime.JitInfo.GetCompiledMethodCount();
                    jitAt = System.Runtime.JitInfo.GetCompilationTime(currentThread: true);
                    long start = Stopwatch.GetTimestamp(); clickedAt = start; nextPictures.Clear();
                    if (travel != 0) Program.Call(window, "Travel", [typeof(int)], travel);
                    else if (place.Sub is null) ((ButtonBase)((ITuple)((System.Collections.IDictionary)Program.Field(window, "_navigationItems")!)[place.Page]!)[0]!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    else window.Go(place);
                    long clicked = Stopwatch.GetTimestamp();
                    // Shown at once: the picture follows all the same.
                    if (Shown()) shown = clicked;
                    await finished.Task;
                    long last = done; double jit = (System.Runtime.JitInfo.GetCompilationTime() - jitBefore).TotalMilliseconds; jitCount = (int)System.Runtime.JitInfo.GetCompiledMethodCount() - jitCount;
                    // What the page reads as it is entered, and what it puts off, come after.
                    await Task.Delay(300); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    finished = null; gone = new(left!); left = null;
                    string moved = "";
                    if (pictures is not null && firstPicture is not null)
                    {
                        // Pictures that fade in and marks that glide have come to rest.
                        await Task.Delay(700); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                        var settled = Picture(); var (share, top, bottom) = Differs(firstPicture, settled);
                        moved = $"  late {share:0.00}%" + (share > 0 ? $" (y {top}-{bottom})" : "") + " then " + string.Join(" ", nextPictures.Select(next => $"{Differs(next.Picture, settled).Share:0.00}@{next.At:0}"));
                        string kept = $"{data}-{round}-{name.Replace('/', '_')}"; Save(settled, kept + "-settled"); if (share > .02) Save(firstPicture, kept + "-first");
                        firstPicture = null;
                    }
                    var before = ops.Where(op => op.To <= frame).ToList();
                    double build = before.Where(op => op.Name.Contains("BuildTurn") || op.Name.Contains("BuildPage") || op.Name.Contains("Navigate") || op.Name.Contains("FinishBuild")).Sum(op => Ms(op.From, op.To));
                    double layout = before.Where(op => op.Priority == DispatcherPriority.Render || op.Priority == DispatcherPriority.Loaded).Sum(op => Ms(op.From, op.To));
                    double busy = Ms(start, clicked) + before.Sum(op => Ms(op.From, op.To));
                    var longest = ops.Where(op => op.To <= last).OrderByDescending(op => op.To - op.From).FirstOrDefault();
                    var after = ops.Where(op => op.From > last).OrderByDescending(op => op.To - op.From).FirstOrDefault();
                    int turns = before.Count(op => op.Name.Contains("BuildTurn") || op.Name.Contains("BuildPage"));
                    Console.WriteLine($"{round} {name,-22} click {Ms(start, clicked),5:0.0}  shown {Ms(start, shown),6:0.0}  frame {Ms(start, frame),6:0.0}  busy {busy,6:0.0} (build {build,5:0.0} layout {layout,5:0.0} other {busy - build - layout,5:0.0}, {turns,2} turns)"
                        + moved + $"  text {Ms(start, text),6:0.0} ({blank} blank, {grayAtFrame} gray of {labels})" + (sync ? $"  raster {raster,5:0.0}" : "") + $"  jit {jitOwn,5:0.0} of {jit,5:0.0}/{jitCount,-4}  done {Ms(start, done),6:0.0}  longest {Ms(longest.From, longest.To),5:0.0} {Short(longest.Name)}  after {Ms(after.From, after.To),5:0.0} {Short(after.Name)}");
                    rows.Add(string.Join(',', data, round, name, Ms(start, clicked).ToString("0.0"), Ms(start, shown).ToString("0.0"), Ms(start, frame).ToString("0.0"), busy.ToString("0.0"), build.ToString("0.0"), layout.ToString("0.0"),
                        (busy - build - layout).ToString("0.0"), turns, raster.ToString("0.0"), Ms(start, done).ToString("0.0"), Ms(longest.From, longest.To).ToString("0.0"), Short(longest.Name), Ms(after.From, after.To).ToString("0.0"), jitOwn.ToString("0.0")));
                    if (!results.TryGetValue(name, out var list)) results[name] = list = [];
                    list.Add((Ms(start, shown), Ms(start, frame), busy, Ms(longest.From, longest.To)));
                    if (names) foreach (var op in ops.Where(op => op.To <= frame || op.From <= last)) Console.WriteLine($"      {Ms(start, op.From),7:0.0} +{Ms(op.From, op.To),6:0.0}  {op.Priority,-12} {Short(op.Name)}");
                }
            Console.WriteLine();
            // The first time in this process, the second, and from the third on (the least and the middle one): the code of a page is
            // compiled as it first runs and once more when it has run often.
            Console.WriteLine($"{"frame, ms",-22} {"first",6} {"second",7} {"least",6} {"middle",7}   {"busy",5} {"longest",8}");
            static double Mid(IEnumerable<double> values) { var sorted = values.OrderBy(v => v).ToList(); return sorted.Count == 0 ? 0 : sorted[sorted.Count / 2]; }
            foreach (var (name, list) in results)
            {
                var later = list.Skip(2).DefaultIfEmpty(list[^1]).ToList();
                Console.WriteLine($"{name,-22} {list[0].Frame,6:0} {(list.Count > 1 ? list[1].Frame : 0),7:0} {later.Min(one => one.Frame),6:0} {Mid(later.Select(one => one.Frame)),7:0}   {Mid(later.Select(one => one.Busy)),5:0} {Mid(later.Select(one => one.Longest)),8:0}");
            }
            // Read in a turn of its own: what this method has had in its hands since its last wait is not counted as held.
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Console.WriteLine("memory, window open:   " + Memory());
            Console.WriteLine("the page before the last one: " + (gone is null ? "none" : gone.IsAlive ? "still held" : "let go"));
            if (Env("BRIMDECK_SETTINGS_CSV") is { } file) File.WriteAllLines(file, rows);
        }
        finally { window.Dispatcher.Hooks.OperationStarted -= Began; window.Dispatcher.Hooks.OperationCompleted -= Ended;
            // Closing would save the window's size through the application.
            typeof(App).GetField("<Exiting>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(app, true); try { window.Close(); } catch (ArgumentOutOfRangeException) { }
            // What the window held is let go as the thread comes to rest.
            for (int i = 0; i < 3; i++) { await Task.Delay(200); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
            Console.WriteLine("memory, window closed: " + Memory());
            DataHome.UseDefault(original); try { Directory.Delete(home, true); } catch (IOException) { } }
        // The private working set is the figure the Task Manager shows.
        static string Memory()
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); using var process = Process.GetCurrentProcess();
            long set = (long)typeof(App).GetMethod("PrivateWorkingSet", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, null)!;
            return $"private working set {set / 1048576.0:0.0} MB, private bytes {process.PrivateMemorySize64 / 1048576.0:0.0} MB, managed {GC.GetTotalMemory(true) / 1048576.0:0.0} MB";
        }
        static string Short(string? name) => name is null ? "" : name.Replace("System.Windows.", "").Replace("BrimDeck.", "").Replace(",", ";") is var text && text.Length > 60 ? text[..60] : name.Replace("System.Windows.", "").Replace("BrimDeck.", "").Replace(",", ";");
    }

    // Settings as after some months of use: many applications, mail accounts, cities, notice sources, profiles with rules and themes
    // of the user's own.
    private void SettingsRichData(string home)
    {
        var s = _settings;
        s.Apps = [.. new[] { ProviderId.Claude, ProviderId.Codex, ProviderId.GrokBuild, ProviderId.Antigravity, ProviderId.GlmChina, ProviderId.DeepSeek, ProviderId.Kimi, ProviderId.OpenRouter, ProviderId.Copilot, ProviderId.Qoder, ProviderId.Trae, ProviderId.Doubao }
            .Select(id => new AppEntry { QuotaSource = id, UsageSource = ProviderCatalog.IsUsageSource(id) ? id : ProviderId.Claude })];
        s.UsagePage = s.MusicPage = s.MonitorPage = s.ClipboardPage = s.DevicesPage = s.NoticesPage = s.AgendaPage = true;
        s.WeatherCities = [new("浦东新区 · 上海市 · 中国", 31.22, 121.54), new("海淀区 · 北京市 · 中国", 39.96, 116.30), new("南山区 · 深圳市 · 广东省 · 中国", 22.53, 113.93),
            new("西湖区 · 杭州市 · 浙江省 · 中国", 30.26, 120.13), new("Brooklyn · Kings County · New York · United States", 40.65, -73.95), new("Shibuya · Tokyo · Japan", 35.66, 139.70)];
        s.MailAccounts = [new() { Provider = BrimDeck.Core.Mail.MailProviders.Qq, Address = "lin.chen@qq.com" }, new() { Provider = BrimDeck.Core.Mail.MailProviders.Custom, Address = "lin.chen@company.com", Host = "imap.company.com", UserName = "c00123456" },
            new() { Provider = BrimDeck.Core.Mail.MailProviders.Custom, Address = "lin@example.org", Host = "imap.example.org", UserName = "lin", Enabled = false }];
        s.NoticeApps = [.. new[] { "WeChat", "QQ", "钉钉", "飞书", "Outlook", "Teams", "Slack", "Telegram", "Discord", "Steam", "网易云音乐", "Edge", "Chrome", "企业微信" }
            .Select((name, i) => new BrimDeck.Core.Notices.NoticeAppRule { Key = "windows:" + name, Name = name, Enabled = i % 5 != 4, Level = (BrimDeck.Core.Notices.NoticeLevel)(i % 3) })];
        s.ClipboardExcluded = ["keepass", "1password", "bitwarden", "mstsc"];
        s.FullscreenRules = [.. new[] { "cs2", "eldenring", "potplayer", "vlc", "powerpnt" }.Select(name => new FullscreenRule { Name = name })];
        var profiles = new[] { "工作", "游戏", "演示" }.Select(name => new DeckProfile { Name = name }).ToList();
        s.Profiles = profiles;
        s.ProfileRules = [.. new[] { "devenv", "cs2", "powerpnt", "obs64" }.Select((name, i) => new ProfileRule { Name = name, Profile = profiles[i % profiles.Count].Id })];
        // Themes of the user's own: the built-in ones under other names.
        string themes = Path.Combine(home, "themes"); Directory.CreateDirectory(themes); int made = 0;
        var core = typeof(DeckSettings).Assembly;
        foreach (string resource in core.GetManifestResourceNames().Where(name => name.StartsWith("BrimDeck.Core.Themes.") && name.EndsWith(".json")).Take(8))
        {
            using var reader = new StreamReader(core.GetManifestResourceStream(resource)!);
            string json = reader.ReadToEnd(), id = resource["BrimDeck.Core.Themes.".Length..^".json".Length];
            if (!json.Contains("\"id\": \"" + id + "\"")) continue;
            File.WriteAllText(Path.Combine(themes, "my-" + id + ".json"), json.Replace("\"id\": \"" + id + "\"", "\"id\": \"my-" + id + "\""));
            made++;
        }
        Console.WriteLine($"rich data: {s.Apps.Count} applications, {s.WeatherCities.Count} cities, {s.MailAccounts.Count} mail accounts, {s.NoticeApps.Count} notice sources, {s.Profiles.Count} profiles, {made} themes");
    }
}
