using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using BrimDeck;

namespace ReadmeMedia;

// How long the settings window holds its thread while pages are opened, for checking, not for the README; runs only when named
// (settings-speed). A real window off the screen goes through every page twice, or through those named in BRIMDECK_SETTINGS_SHOTS
// (page or page/below), separated by semicolons. For each page: when its first screen stood, when it was
// complete, and the longest single turn of the thread, layout and drawing included; turns over 30 ms are named.
internal sealed partial class Renderer
{
    private async Task SettingsSpeedScene()
    {
        SettingsWindowData();
        // As the application does when it starts; otherwise the first page with themes would pay for it.
        Program.Call(app, "ApplyPanelTheme", [typeof(bool), typeof(bool)], true, false);
        var named = (Environment.GetEnvironmentVariable("BRIMDECK_SETTINGS_SHOTS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(name => name.Split('/', 2)).Select(name => new SettingsPlace(Enum.Parse<BrimDeck.SettingsPage>(name[0]), Sub: name.Length > 1 ? name[1] : null)).ToList();
        var pages = named.Count > 0 ? named : [.. Enum.GetValues<BrimDeck.SettingsPage>().Append(BrimDeck.SettingsPage.Features).Select(page => new SettingsPlace(page))];
        var clock = Stopwatch.StartNew();
        var window = new SettingsWindow(app) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, Width = 1040, Height = 780, ShowActivated = false, ShowInTaskbar = false };
        long made = clock.ElapsedMilliseconds; window.Show();
        Console.WriteLine($"window {made} ms, shown {clock.ElapsedMilliseconds} ms");
        // "Usage/*": every page below it.
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        IEnumerable<string> Below(BrimDeck.SettingsPage page)
        {
            object spec = ((System.Collections.IDictionary)Program.Field(window, "_pages")!)[page]!; object? Of(object owner, string name) => owner.GetType().GetProperty(name, Any)!.GetValue(owner);
            foreach (object sub in (System.Collections.IEnumerable)Of(spec, "Subs")!) yield return (string)Of(sub, "Id")!;
            if (Of(spec, "MadeSubs") is Delegate made) foreach (object sub in (System.Collections.IEnumerable)made.DynamicInvoke()!) yield return (string)((System.Runtime.CompilerServices.ITuple)sub)[0]!;
        }
        pages = [.. pages.SelectMany(page => page.Sub != "*" ? [page] : Below(page.Page).Select(sub => page with { Sub = sub }))];
        double longest = 0; string which = ""; var starts = new Dictionary<DispatcherOperation, long>(); var over = new List<string>();
        void Began(object? _, DispatcherHookEventArgs e) => starts[e.Operation] = Stopwatch.GetTimestamp();
        void Ended(object? _, DispatcherHookEventArgs e)
        {
            if (!starts.Remove(e.Operation, out long from)) return;
            double took = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            string name = e.Operation.Priority + " " + (typeof(DispatcherOperation).GetProperty("Name", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(e.Operation) as string ?? "");
            if (took > longest) { longest = took; which = name; }
            if (took > 30) over.Add($"{took:0} ms {name}");
        }
        bool Building() => (bool)typeof(SettingsWindow).GetProperty("Building", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
        bool Shown() { var host = Program.Field(window, "_host")!; return host.GetType().GetProperty("Shown")!.GetValue(host) == Program.Field(window, "_content"); }
        window.Dispatcher.Hooks.OperationStarted += Began; window.Dispatcher.Hooks.OperationCompleted += Ended;
        try
        {
            for (int round = 0; round < 2; round++)
                foreach (var page in pages)
                {
                    if (window.Place.Page == page.Page && window.Place.Sub == page.Sub && Shown()) continue;
                    longest = 0; which = ""; over.Clear(); clock.Restart();
                    var go = Stopwatch.StartNew(); window.Go(page); double click = go.Elapsed.TotalMilliseconds;
                    long first = 0;
                    while (Building() || !Shown()) { if (first == 0 && Shown()) first = clock.ElapsedMilliseconds; await Task.Delay(1); }
                    long done = clock.ElapsedMilliseconds; if (first == 0) first = done;
                    await Task.Delay(250);
                    clock.Restart(); Program.Call(window, "RefreshRows", []); double refresh = clock.Elapsed.TotalMilliseconds;
                    Console.WriteLine($"{round + 1} {page.Page + (page.Sub is null ? "" : "/" + page.Sub),-9} click {click,3:0}  first {first,4}  done {done,4}  longest {longest,4:0} ({which})  refresh {refresh:0.0}{(over.Count > 1 ? "  " + string.Join("; ", over.Distinct().Take(4)) : "")}");
                }
        }
        finally { window.Dispatcher.Hooks.OperationStarted -= Began; window.Dispatcher.Hooks.OperationCompleted -= Ended;
            // Closing would save the window's size through the application.
            typeof(App).GetField("<Exiting>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(app, true); try { window.Close(); } catch (ArgumentOutOfRangeException) { } }
    }
}
