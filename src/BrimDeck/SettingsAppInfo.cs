using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// What an executable says of itself (its icon and its description) and which applications are running, read away from the window
// and kept for a while. A row shows what is known at once and is completed when the rest arrives.
public sealed partial class SettingsWindow
{
    // Executable descriptions by path; empty for one without a description to show, or that could not be read. After a while (Until, in
    // Environment.TickCount64) the file is looked at again, sooner after a failure, and read again if it was written since (an update).
    // What was known shows meanwhile.
    private sealed record AppFacts(string Description, DateTime Written, long Until);
    private const int FactsKept = 512;
    private const long FactsRest = 10 * 60_000, FactsRetry = 60_000;
    private static readonly ConcurrentDictionary<string, AppFacts> AppDescriptions = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Task> AppReads = new(StringComparer.OrdinalIgnoreCase);
    // The running applications as last found, shown while they are looked for again.
    private static IReadOnlyList<RunningApps.App>? _runningApps;

    // Reads one executable, unless it is known; several asking for the same one share the reading.
    private static Task ReadApp(string path) => path.Length == 0 ? Task.CompletedTask : AppReads.GetOrAdd(path, key => Task.Run(() => { try { LearnApp(key); } finally { AppReads.TryRemove(key, out _); } }));

    // The reading itself, on a background thread.
    private static void LearnApp(string path) { if (path.Length == 0) return; Describe(path); ProcessIcons.Prepare(path); }
    private static bool AppKnown(string path) => path.Length == 0 || AppDescriptions.TryGetValue(path, out var known) && Environment.TickCount64 < known.Until;

    private static string Describe(string path)
    {
        if (AppDescriptions.TryGetValue(path, out var known) && Environment.TickCount64 < known.Until) return known.Description;
        string description = ""; DateTime written = default;
        try
        {
            written = System.IO.File.GetLastWriteTimeUtc(path);
            if (known is not null && known.Written == written)
            {
                if (ProcessIcons.For(path) is null) ProcessIcons.Forget(path);
                AppDescriptions[path] = known with { Until = Environment.TickCount64 + FactsRest }; return known.Description;
            }
            var text = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(text) && text.Length <= 40) description = text;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { description = known?.Description ?? ""; written = default; }
        // An icon that is known stays while the file cannot be read.
        if (known is not null && written != default || ProcessIcons.For(path) is null) ProcessIcons.Forget(path);
        if (AppDescriptions.Count >= FactsKept) AppDescriptions.Clear();
        AppDescriptions[path] = new(description, written, Environment.TickCount64 + (written == default ? FactsRetry : FactsRest));
        return description;
    }

    // The executable's description, as Task Manager names apps, or the process name when it has none. Reads the file when it has not
    // been read yet; in a row use KnownAppName and ReadApp.
    private static string AppName(string processName, string path)
        => path.Length > 0 && Describe(path) is { Length: > 0 } description ? description : processName;
    // The same from what has been read; the process name until then.
    private static string KnownAppName(string processName, string path)
        => path.Length > 0 && AppDescriptions.TryGetValue(path, out var known) && known.Description.Length > 0 ? known.Description : processName;

    // The executable's icon at 16 DIP; an app whose path is unknown keeps the space, so the names stay in line.
    private static Image AppIcon(string path)
    {
        var picture = new Image { Source = ProcessIcons.For(path), Width = 16, Height = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        if (picture.Source is null && path.Length > 0) Fill();
        return picture;
        async void Fill()
        {
            await ReadApp(path);
            if (ProcessIcons.For(path) is not { } icon) return;
            picture.Source = icon; Arrive(picture);
        }
    }

    // Something read after its row was drawn fades in.
    private static void Arrive(UIElement element) { if (Soft.Enabled) element.BeginAnimation(OpacityProperty, Soft.FadeOpacity(0, 1, Soft.Short)); }

    // Fills an open menu with the running applications: those last found at once, then those found now. Each comes with its icon and
    // its name read. entries: the items to show for them; other items of the menu stay below.
    private static async void ListRunningApps(ContextMenu menu, Func<IEnumerable<(RunningApps.App App, string Name)>, IEnumerable<MenuItem>> entries)
    {
        var shown = new List<MenuItem>(); IReadOnlyList<RunningApps.App>? drawn = null;
        void Show(IReadOnlyList<RunningApps.App>? apps)
        {
            if (apps is not null && drawn is not null && apps.SequenceEqual(drawn)) return;
            foreach (var item in shown) menu.Items.Remove(item);
            shown = apps is null ? [Idle(Loc.T("正在查找运行中的应用…", "Looking for running apps…"))]
                : [.. entries(apps.Select(app => (app, KnownAppName(app.Name, app.Path))).OrderBy(entry => entry.Item2, StringComparer.CurrentCultureIgnoreCase))];
            if (shown.Count == 0) shown = [Idle(Loc.T("没有可添加的应用", "No apps to add"))];
            for (int i = 0; i < shown.Count; i++) menu.Items.Insert(i, shown[i]);
            drawn = apps;
        }
        static MenuItem Idle(string words) => new() { Header = words, IsEnabled = false };
        Show(_runningApps);
        var found = await Task.Run(() => { var apps = RunningApps.WithWindows(); foreach (var app in apps) LearnApp(app.Path); return apps; });
        _runningApps = found;
        if (menu.IsOpen) Show(found);
    }
}
