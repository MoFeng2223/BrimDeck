using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;

// "settings-search-shown": how long the settings' search takes in a window that is shown, and how much the thread that draws
// works for it, which the scenes of scripts/readme-media do not have: they lay out in a window that is never shown, and nothing is
// drawn there. The app draws all its windows in software (Direct3D9Block), and so does this unless BRIMDECK_SEARCH_SOFTWARE is 0.
// A window beyond every screen, which is where this one is unless BRIMDECK_SEARCH_AT gives its left and top ("200,120"), is laid out
// but hardly drawn (the drawing thread worked 47 ms in a run of 3 s): the drawing is in these times only for a window on a screen,
// which nobody may be using meanwhile. It is never activated, and nothing is typed or clicked.
// The words of BRIMDECK_SEARCH_TEXT ("鼠标穿透" unless set) are put into the field a letter at a time, the list is closed and the
// field is told it has the keyboard again, and the words are taken away a letter at a time, each searched without the wait the
// field gives the keys (SettingsWindow.SearchSoon); BRIMDECK_SEARCH_ROUNDS times (5 unless
// set). For each step: the search's own work as the text changes (search), the layout after it (layout), handing the picture over
// and waiting for the drawing thread to have taken it (drawn), these three together (first), and all of it until the rest of a
// long list is made and drawn as well (all), with the pictures made meanwhile; then what each thread worked over all the steps.
// BRIMDECK_SEARCH_SETTINGS names a folder with a settings.json to search in (a copy: it may be written to); BRIMDECK_SEARCH_SIZE
// the window's size ("1100x800" unless set); BRIMDECK_SEARCH_ZOOM draws everything so many times as large, for a screen of a larger
// scale than the one the window is on.
// The field does not really have the keyboard, so what an input method does as the text changes is not in these times.
internal static partial class SettingsSwitchChecks
{
    public static int SearchShown()
    {
        static string Env(string name, string otherwise) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } given ? given : otherwise;
        bool software = Env("BRIMDECK_SEARCH_SOFTWARE", "1") == "1";
        if (software) RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var app = (App)RuntimeHelpers.GetUninitializedObject(typeof(App));
        string empty = Path.Combine(AppContext.BaseDirectory, "empty-settings"), given = Env("BRIMDECK_SEARCH_SETTINGS", "");
        var settings = given.Length > 0 ? new SettingsStore(given).Load() : new DeckSettings { AgentHarnessesFound = [.. AgentHarnesses.All.Select(h => h.Id)] };
        Loc.Use(Env("BRIMDECK_SEARCH_LANGUAGE", "zh-CN"));
        Set(app, "Settings", settings);
        Set(app, "Exiting", true);
        Set(app, "Displays", Array.Empty<BrimDeck.Native.DisplayInfo>());
        using var prices = new Pricing(empty);
        Set(app, "Prices", prices);
        Set(app, "Updates", new AppUpdates(new ThemeInteractionChecks.NoUpdates(), empty));
        var notices = (NoticeCenter)RuntimeHelpers.GetUninitializedObject(typeof(NoticeCenter));
        Set(app, "Store", new SettingsStore(empty));
        typeof(NoticeCenter).GetField("_app", Fields)!.SetValue(notices, app);
        Set(notices, "Icons", new NoticeIcons(Dispatcher.CurrentDispatcher, _ => Task.FromResult<byte[]?>(null), _ => false));
        Set(notices, "Hub", new NoticeHub());
        Set(notices, "BannerRegistry", new NoBanners());
        Set(app, "Notices", notices);
        using var usage = new UsageService(null!, DataLocations.Resolve(empty, empty, empty, null, null)); Set(app, "Usage", usage);
        var size = Env("BRIMDECK_SEARCH_SIZE", "1100x800").Split('x').Select(part => double.Parse(part, CultureInfo.InvariantCulture)).ToArray();
        double zoom = double.Parse(Env("BRIMDECK_SEARCH_ZOOM", "1"), CultureInfo.InvariantCulture);
        var at = Env("BRIMDECK_SEARCH_AT", "-16000,-16000").Split(',').Select(part => double.Parse(part, CultureInfo.InvariantCulture)).ToArray();
        var window = new SettingsWindow(app)
        {
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = at[0], Top = at[1], Width = size[0] * zoom, Height = size[1] * zoom,
            AgentBrimPresent = () => true, AgentWslDistros = () => [], SwitchOnQoderTokens = _ => { }, AppInstalled = _ => false, BrimOnPath = () => true,
            AgentHookState = _ => HookState.Missing
        };
        if (zoom != 1) window.RootVisual.LayoutTransform = new ScaleTransform(zoom, zoom);
        window.Show();
        Until(() => !(bool)typeof(SettingsWindow).GetProperty("Building", Fields)!.GetValue(window)!, 20000); Pump(500);
        window.Go(new(SettingsPage.General)); Until(() => !(bool)typeof(SettingsWindow).GetProperty("Building", Fields)!.GetValue(window)!, 20000); Pump(500);
        var box = Tree(window).OfType<TextBox>().Single(one => AutomationProperties.GetAutomationId(one) == "settings-search");
        object? Get(string name) => typeof(SettingsWindow).GetField(name, Fields)!.GetValue(window);
        void Call(string name) => typeof(SettingsWindow).GetMethod(name, Fields, Type.EmptyTypes)!.Invoke(window, []);
        // The picture of what is laid out is on the screen when this returns: what is to be drawn is handed over at once
        // (MediaContext.CompleteRender) and the thread that draws has drawn it (the channel's SyncFlush).
        var media = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext")!;
        object context = media.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, [typeof(Dispatcher)])!.Invoke(null, [window.Dispatcher])!;
        var complete = media.GetMethod("CompleteRender", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        var channel = media.GetProperty("Channel", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!; var flush = channel.PropertyType.GetMethod("SyncFlush", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        void Shown() { complete.Invoke(context, null); flush.Invoke(channel.GetValue(context), null); }
        void Drawn() { window.UpdateLayout(); Shown(); }
        static double Since(long from) => Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        int pictures = 0; CompositionTarget.Rendering += (_, _) => pictures++;
        var steps = new List<(string Name, List<(double Search, double Layout, double Draw, double All, int Pictures)> Rounds, int Found)>();
        void Step(string name, Action change)
        {
            Drawn(); pictures = 0;
            long began = Stopwatch.GetTimestamp(); change(); double search = Since(began);
            long from = Stopwatch.GetTimestamp(); window.UpdateLayout(); double layout = Since(from);
            from = Stopwatch.GetTimestamp(); Shown(); double draw = Since(from);
            // What follows of itself (the rest of a long list, a few lines at a time), each picture as it comes, and the last one.
            for (int i = 0; i < 3; i++) { window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); Drawn(); }
            double all = Since(began);
            if (steps.All(step => step.Name != name)) steps.Add((name, [], ((System.Collections.ICollection)Get("_found")!).Count));
            steps.First(step => step.Name == name).Rounds.Add((search, layout, draw, all, pictures));
        }
        string text = Env("BRIMDECK_SEARCH_TEXT", "鼠标穿透"); int rounds = int.Parse(Env("BRIMDECK_SEARCH_ROUNDS", "5"), CultureInfo.InvariantCulture);
        void Focus() => box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, null, box) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
        // What each thread of this process works while the steps run: the one that draws is another than this one.
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        uint here = GetCurrentThreadId();
        Dictionary<int, double> Worked() { using var process = Process.GetCurrentProcess(); return process.Threads.Cast<ProcessThread>().ToDictionary(thread => thread.Id, thread => thread.TotalProcessorTime.TotalMilliseconds); }
        var before = Worked(); long started = Stopwatch.GetTimestamp();
        Step("focus  (empty)", Focus);
        for (int round = 0; round < rounds; round++)
        {
            for (int i = 1; i <= text.Length; i++) { string typed = text[..i]; Step("type   " + typed, () => { box.Text = typed; Call("SearchNow"); }); }
            Call("CloseHits"); Drawn(); window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); Drawn();
            Step("focus  " + text, Focus);
            for (int i = text.Length - 1; i >= 0; i--) { string left = text[..i]; Step("delete " + (left.Length > 0 ? left : "(empty)"), () => { box.Text = left; Call("SearchNow"); }); }
        }
        var scale = PresentationSource.FromVisual(window)!.CompositionTarget.TransformToDevice;
        double lasted = Since(started); var after = Worked();
        var busy = after.Select(thread => (thread.Key, Took: thread.Value - before.GetValueOrDefault(thread.Key))).Where(thread => thread.Took >= 1).OrderByDescending(thread => thread.Took).ToList();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"threads at work in {lasted:0} ms: {string.Join(", ", busy.Take(6).Select(thread => (thread.Key == here ? "this one " : "") + thread.Took.ToString("0", CultureInfo.InvariantCulture) + " ms"))}"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"settings-search-shown: \"{text}\", {rounds} rounds, drawn in {(software ? "software" : "what WPF chose, tier " + (RenderCapability.Tier >> 16))}{(at[0] <= -16000 ? " (beyond every screen: hardly drawn)" : "")}, window {window.ActualWidth:0} x {window.ActualHeight:0} at {scale.M11:0.##}x{(zoom != 1 ? " zoomed " + zoom.ToString(CultureInfo.InvariantCulture) + "x" : "")}, settings {(given.Length > 0 ? "given" : "default")}; ms as least / middle / first round"));
        Console.WriteLine($"{"step",-20} {"found",5}  {"search",-20} {"layout",-20} {"drawn",-20} {"first (these three)",-20} {"all",-22} pictures");
        static string Three(IEnumerable<double> all) { var list = all.ToList(); var sorted = list.Order().ToList(); return string.Create(CultureInfo.InvariantCulture, $"{sorted[0],5:0.0} /{sorted[sorted.Count / 2],5:0.0} /{list[0],6:0.0}"); }
        foreach (var (name, all, found) in steps)
            Console.WriteLine($"{name,-20} {found,5}  {Three(all.Select(one => one.Search)),-20} {Three(all.Select(one => one.Layout)),-20} {Three(all.Select(one => one.Draw)),-20} {Three(all.Select(one => one.Search + one.Layout + one.Draw)),-20} {Three(all.Select(one => one.All)),-22} {all.OrderBy(one => one.Pictures).ElementAt(all.Count / 2).Pictures}");
        window.Close();
        return 0;
    }
}
