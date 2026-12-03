namespace BrimDeck.Modules;

public enum ModuleNoticeCategory { Message, Task, Success, Warning, Error, Info }
public enum ModuleNoticePriority { Low, Normal, High }

public abstract record ModuleNoticeTiming
{
    private protected ModuleNoticeTiming() { }
}
public sealed record ModuleNoticeCountdown(TimeSpan Duration) : ModuleNoticeTiming;
public sealed record ModuleNoticeStopwatch : ModuleNoticeTiming;
public sealed record ModuleNoticeSchedule(DateTimeOffset StartsAt, TimeSpan Lead) : ModuleNoticeTiming
{
    public DateTimeOffset? EndsAt { get; init; }
}

public sealed record ModuleNoticeButton(string Key, string Label, string CommandId)
{
    public IReadOnlyDictionary<string, string>? Parameters { get; init; }
}

public sealed record ModuleLiveNotice(string Key, string Title, string Body)
{
    public ModuleNoticeCategory Category { get; init; } = ModuleNoticeCategory.Message;
    public ModuleNoticePriority Priority { get; init; } = ModuleNoticePriority.Normal;
    public double? ProgressPercent { get; init; }
    public string? IconAsset { get; init; }
    public ModuleNoticeTiming? Timing { get; init; }
    public IReadOnlyList<ModuleNoticeButton> Buttons { get; init; } = [];
    // Native timing can survive a restart while notification history is enabled. An untimed message belongs to its activation.
    public bool PersistAcrossRestart { get; init; }
}

public enum ModuleLiveNoticeResult { Accepted, Updated, Filtered, RateLimited, Unavailable, NotReady, NotFound, Expired }

public interface IModuleLiveNotifications
{
    // Sending again with the same key updates the existing notice in place.
    ModuleLiveNoticeResult Send(ModuleLiveNotice notice);
    // Cancels a reminder or withdraws a notice. Complete retains the result and stops any native clock.
    ModuleLiveNoticeResult Cancel(string key);
    ModuleLiveNoticeResult Complete(string key);
}
