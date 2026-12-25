using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using BrimDeck;

namespace ReadmeMedia;

// How long the settings window holds its thread while pages are opened, for checking, not for the README; runs only when named
// (settings-speed). A real window off the screen goes through every page twice, or through those named in BRIMDECK_SETTINGS_SHOTS,
// separated by semicolons. For each page: when its first screen stood, when it was
// complete, and the longest single turn of the thread, layout and drawing included; turns over 30 ms are named.
internal sealed partial class Renderer
{
    private async Task SettingsSpeedScene()
    {
        SettingsWindowData();
        var named = (Environment.GetEnvironmentVariable("BRIMDECK_SETTINGS_SHOTS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(name => Enum.Parse<BrimDeck.SettingsPage>(name)).ToList();
        var pages = named.Count > 0 ? named : [.. Enum.GetValues<BrimDeck.SettingsPage>(), BrimDeck.SettingsPage.Features];
        var clock = Stopwatch.StartNew();
        var window = new SettingsWindow(app) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, Width = 1040, Height = 780, ShowActivated = false, ShowInTaskbar = false };
        long made = clock.ElapsedMilliseconds; window.Show();
        Console.WriteLine($"window {made} ms, shown {clock.ElapsedMilliseconds} ms");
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
                    if (window.Place.Page == page && Shown()) continue;
                    longest = 0; which = ""; over.Clear(); clock.Restart();
                    var go = Stopwatch.StartNew(); window.Go(new(page)); double click = go.Elapsed.TotalMilliseconds;
                    long first = 0;
                    while (Building() || !Shown()) { if (first == 0 && Shown()) first = clock.ElapsedMilliseconds; await Task.Delay(1); }
                    long done = clock.ElapsedMilliseconds; if (first == 0) first = done;
                    await Task.Delay(250);
                    clock.Restart(); Program.Call(window, "RefreshRows", []); double refresh = clock.Elapsed.TotalMilliseconds;
                    Console.WriteLine($"{round + 1} {page,-9} click {click,3:0}  first {first,4}  done {done,4}  longest {longest,4:0} ({which})  refresh {refresh:0.0}{(over.Count > 1 ? "  " + string.Join("; ", over.Distinct().Take(4)) : "")}");
                }
        }
        finally { window.Dispatcher.Hooks.OperationStarted -= Began; window.Dispatcher.Hooks.OperationCompleted -= Ended;
            // Closing would save the window's size through the application.
            typeof(App).GetField("<Exiting>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(app, true); try { window.Close(); } catch (ArgumentOutOfRangeException) { } }
    }
}
