using BrimDeck.Core.Notices;
using BrimDeck.Modules;

namespace BrimDeck;

internal sealed partial class NoticeCenter
{
    private const int LegacyModuleIntakeLimit = 4;
    private const int LegacyModuleQueueLimit = 16;
    private static readonly TimeSpan LegacyModuleIntakeWindow = TimeSpan.FromMinutes(1);

    internal ModuleLiveNoticeResult PostModule(NoticeInput input)
    {
        if (!_enabled || _disposed) return ModuleLiveNoticeResult.Unavailable;
        if (input.ModuleStayMilliseconds is not null)
        {
            if (!Settings.NoticeReceives(input.AppKey)) return ModuleLiveNoticeResult.Filtered;
            var previous = Hub.FindInstance(input.InstanceKey);
            var queued = _app.Decks.SelectMany(deck => Attention.Queued(deck.NoticeLane))
                .Where(item => item.Payload is Notice { ModuleStayMilliseconds: not null })
                .Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
            if (previous is null || !(Shown(previous) || queued.Contains(previous.Id)))
            {
                if (queued.Count >= LegacyModuleQueueLimit
                    || !Admit("legacy-" + input.AppKey, LegacyModuleIntakeLimit, LegacyModuleIntakeWindow))
                    return ModuleLiveNoticeResult.RateLimited;
                if (previous is not null) FinishModule(previous, complete: false);
            }
        }
        else if (!Admit(input.AppKey)) return ModuleLiveNoticeResult.RateLimited;
        var outcome = Receive(input);
        return outcome.Receipt switch
        {
            NoticeReceipt.Accepted => ModuleLiveNoticeResult.Accepted,
            NoticeReceipt.Updated => ModuleLiveNoticeResult.Updated,
            _ => ModuleLiveNoticeResult.Filtered
        };
    }

    internal void FinishModule(Notice notice, bool complete, bool cancelled = false)
    {
        Withdraw(notice.Id);
        Hub.FinishModuleNotice(notice, DateTimeOffset.UtcNow, complete, cancelled);
    }

    internal bool LegacyModuleNoticeShown(string owner, string key)
        => Hub.FindInstance(NoticeKeys.Module(owner) + ":legacy:" + key) is { } notice && Shown(notice);

    private bool CanUseTimeActions(Notice notice) => notice.Origin != NoticeOrigin.Module
        || _enabled && notice.SourcePresent && Settings.NoticeReceives(notice.AppKey) && _app.ModuleNoticeOwnerReady(notice);

    private bool CanRemind(Notice notice) => notice.Origin != NoticeOrigin.Module || _app.ModuleNoticeOwnerReady(notice);

    private bool ModulePresentationBlocked(Notice notice) => notice.Origin == NoticeOrigin.Module
        && (!notice.SourcePresent || !Settings.NoticeReceives(notice.AppKey) || Level(notice, DateTimeOffset.UtcNow) == NoticeLevel.Silent
            || !_app.ModuleNoticeOwnerReady(notice));

    internal void ModuleNoticeOwnersChanged()
    {
        if (_disposed) return;
        foreach (var notice in Hub.Notices)
            if (notice.Origin == NoticeOrigin.Module && notice.SourcePresent && notice.ModuleLifetime is null)
                _app.ModuleNoticeOwnerReady(notice);
        DropMissing();
        ScheduleDue();
        Changed?.Invoke();
    }
}
