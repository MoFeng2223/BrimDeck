using System.IO;
using System.Text.Json;
using BrimDeck.Core.Notices;
using BrimDeck.Modules;

namespace BrimDeck;

public partial class App
{
    private sealed record NoticeCommand(string Id, Dictionary<string, string>? Parameters);

    private ModuleNoticeResult PostModuleNotice(string owner, CancellationToken lifetime, ModuleNotice notice)
    {
        if (!Dispatcher.CheckAccess()) return Dispatcher.Invoke(() => PostModuleNotice(owner, lifetime, notice));
        if (Exiting || Dispatcher.HasShutdownStarted || lifetime.IsCancellationRequested) return ModuleNoticeResult.Unavailable;
        var value = NormalizeLegacyNotice(notice);
        var category = value.Tone switch
        {
            ModuleNoticeTone.Success => ModuleNoticeCategory.Success,
            ModuleNoticeTone.Warning => ModuleNoticeCategory.Warning,
            _ => ModuleNoticeCategory.Info
        };
        var result = SendModuleNotice(owner, lifetime, new(value.Id, value.Title, value.Message)
        {
            Category = category, ProgressPercent = value.ProgressPercent
        }, value.DurationMilliseconds);
        return result switch
        {
            ModuleLiveNoticeResult.Accepted or ModuleLiveNoticeResult.Updated => Notices.LegacyModuleNoticeShown(owner, value.Id)
                ? ModuleNoticeResult.Shown : ModuleNoticeResult.Queued,
            ModuleLiveNoticeResult.RateLimited => ModuleNoticeResult.RateLimited,
            ModuleLiveNoticeResult.NotReady => ModuleNoticeResult.NotReady,
            _ => ModuleNoticeResult.Unavailable
        };
    }

    internal static ModuleNotice NormalizeLegacyNotice(ModuleNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        ModuleIds.Require(notice.Id);
        if (string.IsNullOrWhiteSpace(notice.Title) || notice.Title.Length > 60 || notice.Message is null || notice.Message.Length > 160
            || !Enum.IsDefined(notice.Tone) || notice.ProgressPercent is { } progress && !double.IsFinite(progress))
            throw InvalidModuleNotice("Notice title, message, tone or progress is invalid.");
        return notice with { DurationMilliseconds = Math.Clamp(notice.DurationMilliseconds, 900, 8000),
            ProgressPercent = notice.ProgressPercent is { } value ? Math.Clamp(value, 0, 100) : null };
    }

    private ModuleLiveNoticeResult SendModuleNotice(string owner, CancellationToken lifetime, ModuleLiveNotice message, int? legacyStay = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Exiting || Dispatcher.HasShutdownStarted || lifetime.IsCancellationRequested) return ModuleLiveNoticeResult.Unavailable;
        if (!Dispatcher.CheckAccess()) return Dispatcher.Invoke(() => SendModuleNotice(owner, lifetime, message, legacyStay));
        if (Modules.Modules.FirstOrDefault(module => module.Id == owner && module.Status == ModuleStatus.Ready) is not { } module
            || lifetime != Modules.CommandLifetime(owner)) return ModuleLiveNoticeResult.NotReady;
        ModuleIds.Require(message.Key);
        if (string.IsNullOrWhiteSpace(message.Title) || message.Title.Length > 120 || message.Body is null || message.Body.Length > 2048
            || !Enum.IsDefined(message.Category) || !Enum.IsDefined(message.Priority)
            || message.ProgressPercent is { } progress && (!double.IsFinite(progress) || progress is < 0 or > 100)
            || message.Timing is not null && message.ProgressPercent is not null || message.PersistAcrossRestart && message.Timing is null)
            throw InvalidModuleNotice("Invalid title, body, category, priority, progress, or timing.");

        string source = NoticeKeys.Module(owner);
        string instance = source + (legacyStay is null ? ":" : ":legacy:") + message.Key;
        var now = DateTimeOffset.UtcNow;
        var existing = Notices.Hub.FindInstance(instance);
        if (existing is not null)
        {
            if (!OwnsModuleNotice(existing, owner, module.Revision, lifetime)) return ModuleLiveNoticeResult.Unavailable;
            if (existing.Transient == message.PersistAcrossRestart
                || message.Timing is not null && existing.Timing?.Kind != ModuleTimingKind(message.Timing))
                throw InvalidModuleNotice("To change a notice's timing or persistence, cancel it or use a new key.");
        }
        var timing = existing?.Timing ?? BuildModuleTiming(message.Timing, now);
        if (existing is null && timing is { Kind: NoticeTimeKind.Event, Stage: 2 }) return ModuleLiveNoticeResult.Expired;
        var actions = ModuleNoticeActions(owner, message.Buttons);
        var icon = ModuleNoticeIcon(owner, message.IconAsset);
        return Notices.PostModule(new NoticeInput
        {
            Origin = NoticeOrigin.Module, AppKey = source, AppName = module.Name, AppId = module.Revision, InstanceKey = instance,
            Title = message.Title, Body = message.Body, Category = (NoticeCategory)message.Category, PriorityHint = (NoticePriority)message.Priority,
            Progress = message.ProgressPercent / 100, IconRef = icon, Actions = actions,
            Capabilities = actions.Count == 0 ? NoticeCapabilities.None : NoticeCapabilities.Actions,
            Timing = timing, Transient = !message.PersistAcrossRestart, RefreshOnly = true, ModuleLifetime = lifetime, ModuleStayMilliseconds = legacyStay
        });
    }

    private ModuleLiveNoticeResult FinishModuleNotice(string owner, CancellationToken lifetime, string key, bool complete)
    {
        ModuleIds.Require(key);
        if (Exiting || Dispatcher.HasShutdownStarted || lifetime.IsCancellationRequested) return ModuleLiveNoticeResult.Unavailable;
        if (!Dispatcher.CheckAccess()) return Dispatcher.Invoke(() => FinishModuleNotice(owner, lifetime, key, complete));
        var module = Modules.Modules.FirstOrDefault(module => module.Id == owner && module.Status == ModuleStatus.Ready);
        if (module is null || lifetime != Modules.CommandLifetime(owner)) return ModuleLiveNoticeResult.NotReady;
        var notice = Notices.Hub.FindInstance(NoticeKeys.Module(owner) + ":" + key);
        if (notice is null || !OwnsModuleNotice(notice, owner, module.Revision, lifetime)) return ModuleLiveNoticeResult.NotFound;
        Notices.FinishModule(notice, complete);
        return ModuleLiveNoticeResult.Updated;
    }

    private static bool OwnsModuleNotice(Notice notice, string owner, string revision, CancellationToken lifetime) =>
        notice.Origin == NoticeOrigin.Module && notice.AppKey == NoticeKeys.Module(owner) && notice.AppId == revision
        && (notice.ModuleLifetime == lifetime || notice.ModuleLifetime is null && !notice.Transient);

    internal bool ModuleNoticeOwnerReady(Notice notice)
    {
        if (ModuleNoticeLifetime(notice) is not { } lifetime) return false;
        notice.ModuleLifetime ??= lifetime;
        return true;
    }

    private CancellationToken? ModuleNoticeLifetime(Notice notice)
    {
        if (Exiting || Modules is null || notice.Origin != NoticeOrigin.Module || !NoticeKeys.IsModule(notice.AppKey)) return null;
        string owner = notice.AppKey[NoticeKeys.ModulePrefix.Length..];
        var lifetime = Modules.CommandLifetime(owner);
        if (lifetime.IsCancellationRequested || Modules.ManifestOf(owner)?.Permissions.Contains(ModuleApi.NotificationsShow, StringComparer.Ordinal) != true
            || Modules.Modules.FirstOrDefault(module => module.Id == owner && module.Status == ModuleStatus.Ready) is not { } module
            || !OwnsModuleNotice(notice, owner, module.Revision, lifetime)) return null;
        return lifetime;
    }

    internal async Task<bool> RunModuleNoticeAction(Notice notice, NoticeAction action)
    {
        if (ModuleNoticeLifetime(notice) is not { } lifetime || !notice.SourcePresent || action.Value is null
            || !notice.Actions.Any(current => ReferenceEquals(current, action))) return false;
        NoticeCommand? command;
        try { command = JsonSerializer.Deserialize<NoticeCommand>(action.Value); }
        catch (JsonException) { return false; }
        string owner = notice.AppKey[NoticeKeys.ModulePrefix.Length..];
        if (command is null || !TryNoticeCommand(owner, command.Id, command.Parameters, out var entry)) return false;
        var result = await InvokeModuleCommandAsync(entry, command.Parameters, ModuleCommandOrigin.User, lifetime);
        return result.Kind == ModuleCommandResultKind.Completed;
    }

    private IReadOnlyList<NoticeAction> ModuleNoticeActions(string owner, IReadOnlyList<ModuleNoticeButton> buttons)
    {
        if (buttons is null || buttons.Count > 4) throw InvalidModuleNotice("A notice may have up to four buttons.");
        var result = new List<NoticeAction>(buttons.Count);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var button in buttons)
        {
            if (button is null) throw InvalidModuleNotice("Notice buttons cannot be empty.");
            ModuleIds.Require(button.Key);
            if (button.Key == "default" || !keys.Add(button.Key) || string.IsNullOrWhiteSpace(button.Label) || button.Label.Length > 60
                || button.Parameters?.Count > 8)
                throw InvalidModuleNotice("Invalid button key, label or arguments.");
            var parameters = button.Parameters is null ? null : new Dictionary<string, string>(button.Parameters, StringComparer.Ordinal);
            if (!TryNoticeCommand(owner, button.CommandId, parameters, out var command))
                throw InvalidModuleNotice("A button must name a registered command of its own plugin and use only declared arguments.");
            result.Add(new(button.Key, button.Label, Value: JsonSerializer.Serialize(new NoticeCommand(command.Id, parameters)), Primary: result.Count == 0));
        }
        return result;
    }

    private bool TryNoticeCommand(string owner, string id, IReadOnlyDictionary<string, string>? parameters, out Contribution<IModuleCommand> entry)
    {
        entry = null!;
        if (string.IsNullOrEmpty(id) || id.Length > 160) return false;
        string fullId = id.Contains(':') ? id : owner + ":" + id;
        if (Modules.Registry.List<IModuleCommand>().FirstOrDefault(command => command.Id == fullId && command.ModuleId == owner) is not { } found) return false;
        var declared = Modules.Invoke(owner, "notification command arguments", () => found.Value.Descriptor.Parameters);
        if (parameters is { Count: > 0 } && (parameters.Count > 8 || declared is null || parameters.Any(pair => pair.Key.Length > 60
            || !declared.Contains(pair.Key, StringComparer.Ordinal) || pair.Value is null || pair.Value.Length > 240))) return false;
        entry = found;
        return true;
    }

    private string? ModuleNoticeIcon(string owner, string? asset)
    {
        if (asset is null) return null;
        var module = ExternalModules.FirstOrDefault(module => module.Manifest.Id == owner);
        if (module is null || asset.Length is 0 or > 200 || Path.IsPathRooted(asset) || asset.Contains(':'))
            throw InvalidModuleNotice("Use a local image inside the plugin package.");
        string root = Path.GetFullPath(module.Directory) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Combine(root, asset));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || NoticeIcons.ReadLocal(path) is null)
            throw InvalidModuleNotice("The plugin icon is missing, unsupported, or outside its package.");
        return "file:" + path;
    }

    private static NoticeTimeKind ModuleTimingKind(ModuleNoticeTiming timing) => timing switch
    {
        ModuleNoticeCountdown => NoticeTimeKind.Countdown,
        ModuleNoticeStopwatch => NoticeTimeKind.Stopwatch,
        ModuleNoticeSchedule => NoticeTimeKind.Event,
        _ => throw InvalidModuleNotice("Unknown timing type.")
    };

    private static NoticeTiming? BuildModuleTiming(ModuleNoticeTiming? timing, DateTimeOffset now) => timing switch
    {
        null => null,
        ModuleNoticeCountdown(var duration) when duration >= TimeSpan.FromSeconds(1) && duration <= TimeSpan.FromDays(31)
            => new() { Kind = NoticeTimeKind.Countdown, Native = true, StartsAt = now, EndsAt = now + duration },
        ModuleNoticeStopwatch => new() { Kind = NoticeTimeKind.Stopwatch, Native = true, StartsAt = now },
        ModuleNoticeSchedule schedule when schedule.Lead >= TimeSpan.Zero && schedule.Lead <= TimeSpan.FromDays(7)
            && schedule.StartsAt >= now.AddDays(-1) && schedule.StartsAt <= now.AddYears(1)
            && (schedule.EndsAt is null || schedule.EndsAt > schedule.StartsAt && schedule.EndsAt <= schedule.StartsAt.AddDays(366))
            => new() { Kind = NoticeTimeKind.Event, Native = true, StartsAt = schedule.StartsAt, EndsAt = schedule.EndsAt,
                RemindAt = schedule.StartsAt - schedule.Lead, Stage = schedule.StartsAt <= now ? 2 : schedule.StartsAt - schedule.Lead <= now ? 1 : 0 },
        _ => throw InvalidModuleNotice("Invalid countdown duration or schedule time.")
    };

    private static ModuleApiException InvalidModuleNotice(string message) => new("invalid-notice", message);

    private void DropModuleNotices(string owner, CancellationToken? lifetime)
    {
        if (Dispatcher.HasShutdownStarted) return;
        void Drop()
        {
            if (Exiting || Notices is null) return;
            string source = NoticeKeys.Module(owner);
            Notices.Hub.RetireModuleSourceBeforeLoad(source);
            foreach (var notice in Notices.Hub.Notices.Where(notice => notice.Origin == NoticeOrigin.Module
                && notice.AppKey == source && notice.SourcePresent
                && (lifetime is null || notice.ModuleLifetime == lifetime || notice.ModuleLifetime is null && Modules.CommandLifetime(owner).IsCancellationRequested)).ToArray())
                Notices.FinishModule(notice, complete: false);
        }
        if (Dispatcher.CheckAccess()) Drop(); else Dispatcher.BeginInvoke(Drop);
    }
}
