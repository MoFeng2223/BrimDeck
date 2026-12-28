namespace BrimDeck.Core;

// One reading of a monitor: its context, the app that is answered for, and how that app's window fills the screen while it is
// behind the foreground one (Desktop otherwise). Together they decide the window rule (DeckSettings.Behavior).
public readonly record struct ScreenReading(ScreenContext Context, string App, string Path, ScreenContext Background = ScreenContext.Desktop);

public static class ScreenPolicy
{
    // What changed between two polls of the foreground window: the context itself, only the app behind it (or how that app fills
    // the screen from behind), or nothing.
    // The panel folds away only for a context change; an app change under the same context re-resolves the app rules
    // without touching its shape.
    public enum ForegroundChange { None, Context, App }

    // taken: what the panel last read for itself between two polls (as it starts, or as it applies its settings), when it
    // did. A poll that finds something else reports a change even if the last poll found the same: the panel is laid out for
    // a context or an app that no poll saw (the lock screen still up as BrimDeck starts and gone before the first poll), and with
    // nothing reported it kept that one's rule for good.
    public static ForegroundChange WhatChanged(ScreenReading now, ScreenReading previous, ScreenReading? taken = null)
    {
        var own = taken ?? previous;
        return now.Context != previous.Context || now.Context != own.Context ? ForegroundChange.Context
            : now != previous || now != own ? ForegroundChange.App
            : ForegroundChange.None;
    }

    // A panel has given the keyboard up and no other window is in front yet (front is the panel or none): what is read of the
    // foreground then says nothing about the user's app. ends: when that stops being waited for.
    public static bool HandingOver(nint front, nint panel, long now, long ends) => now < ends && (front == 0 || front == panel);

    public static ScreenContext Classify(bool coversMonitor, bool hasCaption, bool maximized)
    {
        if (coversMonitor && !hasCaption) return ScreenContext.Borderless;
        if (maximized) return ScreenContext.Maximized;
        return coversMonitor ? ScreenContext.Borderless : ScreenContext.Desktop;
    }

    // Whether a saved rule is about the app the context was detected for. The name is the process name and the path the
    // executable; either one saved in a rule is enough. A rule that names a path also matches by name, so it keeps
    // working when the executable's path cannot be read, for example for a process running as administrator.
    public static bool Matches(FullscreenRule? exception, string? processName, string? imagePath)
    {
        if (exception is null) return false;
        return SamePath(exception.Path, imagePath) || SameName(exception.Name, processName);
    }

    // The rule among these for an app: the one that names its executable, else the first that names its process, so that two apps
    // whose executables share a file name each follow their own.
    public static FullscreenRule? RuleFor(IReadOnlyList<FullscreenRule> rules, string? processName, string? imagePath)
        => rules.FirstOrDefault(rule => SamePath(rule.Path, imagePath)) ?? rules.FirstOrDefault(rule => SameName(rule.Name, processName));

    // The setting list's identity: the path when one is saved, the process name otherwise. Case and slash direction do not
    // make a second entry.
    public static string Key(FullscreenRule exception)
        => NormalizePath(exception.Path) is { Length: > 0 } path
            ? "path:" + path.ToLowerInvariant()
            : "name:" + NormalizeName(exception.Name).ToLowerInvariant();

    // Process names are compared without the .exe suffix, so an entry may be saved either way.
    public static string NormalizeName(string? name)
    {
        var text = (name ?? "").Trim();
        return text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? text[..^4].Trim() : text;
    }

    public static string NormalizePath(string? path) => (path ?? "").Trim().Replace('/', '\\');

    private static bool SamePath(string? left, string? right)
    {
        var path = NormalizePath(left);
        return path.Length > 0 && string.Equals(path, NormalizePath(right), StringComparison.OrdinalIgnoreCase);
    }

    private static bool SameName(string? left, string? right)
    {
        var name = NormalizeName(left);
        return name.Length > 0 && string.Equals(name, NormalizeName(right), StringComparison.OrdinalIgnoreCase);
    }
}
