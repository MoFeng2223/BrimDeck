using System.Collections.Concurrent;
using System.Diagnostics;

namespace BrimDeck;

// What an executable says about itself: its description, by which Task Manager names apps, and its icon (ProcessIcons). Read reads the
// file and belongs on a background thread; Name gives what was read and never waits.
internal static class AppFacts
{
    private static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    public static bool Known(string path) => path.Length == 0 || Names.ContainsKey(path);
    // The process name until the description is known, and for a file without one.
    public static string Name(string process, string path) => path.Length > 0 && Names.TryGetValue(path, out var name) && name.Length > 0 ? name : process;

    public static void Read(string path)
    {
        if (path.Length == 0) return;
        ProcessIcons.Prepare(path);
        if (Names.ContainsKey(path)) return;
        string description = "";
        try { if (FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 and <= 40 } text) description = text; }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { }
        Names[path] = description;
    }
}
