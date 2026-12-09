using BrimDeck.Core;
using BrimDeck.Modules;

namespace BrimDeck;

public partial class App
{
    private long _usageRevision, _mediaRevision, _systemRevision;
    internal ModuleSnapshotSource<ModuleUsageSnapshot> ModuleUsageSource { get; } = new(new(0, DateTimeOffset.UtcNow, Array.AsReadOnly(Array.Empty<ModuleUsageEntry>())));
    internal ModuleSnapshotSource<ModuleMediaSnapshot> ModuleMediaSource { get; } = new(new(0, DateTimeOffset.UtcNow, ModuleDataStatus.Unavailable, "unknown", "", "", "", "", null, null));
    internal ModuleSnapshotSource<ModuleSystemSnapshot> ModuleSystemSource { get; } = new(new(0, DateTimeOffset.UtcNow, ModuleDataStatus.Unavailable, null, null, null, null, null, null, null));
    internal ModuleSnapshotSource<ModuleHostStateSnapshot> ModuleHostStateSource { get; } = new(new(0, DateTimeOffset.UtcNow));
    private IEnumerable<ModuleService> HostApiBindings()
    {
        yield return ModuleService.Of<IModulePresentation>(ModuleApi.UiPresentation, scope => new PresentationWriter(this, scope));
        yield return ModuleService.Of<IModuleUsage>(ModuleApi.UsageRead, scope => new UsageReader(scope, ModuleUsageSource));
        yield return ModuleService.Of<IModuleMedia>(ModuleApi.MediaRead, scope => new MediaReader(scope, ModuleMediaSource));
        yield return ModuleService.Of<IModuleSystem>(ModuleApi.SystemRead, scope => new SystemReader(scope, ModuleSystemSource));
        yield return ModuleService.Of<IModuleHostState>(ModuleApi.HostState, scope => new HostStateReader(this, scope, ModuleHostStateSource));
        // The service is made while the module is still starting, before it is in the active table, so the activation's own
        // manifest is handed in by the registry rather than looked up later.
        yield return ModuleService.Of<IModuleHostControl>(ModuleApi.HostControl, ModuleApi.HostControl, scope => new HostControlService(this, scope, scope.Manifest));
        yield return ModuleService.Of<IModuleNotifications>(ModuleApi.NotificationsShow, scope =>
        { scope.OnDispose(() => DropModuleNotices(scope.ModuleId, scope.Lifetime)); return new NoticeWriter(this, scope); });
        yield return ModuleService.Of<IModuleLiveNotifications>(ModuleApi.NotificationsLive, ModuleApi.NotificationsShow, scope =>
        { scope.OnDispose(() => DropModuleNotices(scope.ModuleId, scope.Lifetime)); return new LiveNoticeWriter(this, scope); });
        yield return ModuleService.Of<IModuleCommands>(ModuleApi.CommandsInvoke, scope => new CommandsService(this, scope));
    }
    private void InitializeHostApiDemand()
    {
        void OnUi(Action action)
        {
            if (Exiting || Dispatcher.HasShutdownStarted) return;
            void Apply() { if (Deck is not null && !Exiting) action(); }
            if (Dispatcher.CheckAccess()) Apply(); else Dispatcher.BeginInvoke(Apply);
        }
        ModuleMediaSource.DemandChanged += _ => OnUi(StartMedia);
        ModuleSystemSource.DemandChanged += _ => OnUi(() => { UpdateSystemDemand(); UpdateMonitorExtras(); });
        // A module reading the panel's state keeps the state read while it is subscribed: the source is published from the
        // panel's own changes, so nothing runs between them.
        ModuleHostStateSource.DemandChanged += _ => OnUi(() => PublishModuleHostState(force: false));
    }
    internal void PublishModuleUsage(IReadOnlyList<ProviderSnapshot> snapshots)
    { if (!Exiting) ModuleUsageSource.Publish(ModuleHostProjection.Usage(++_usageRevision, DateTimeOffset.UtcNow, snapshots)); }
    private void PublishModuleMedia() => ModuleMediaSource.Publish(ModuleHostProjection.Media(++_mediaRevision, DateTimeOffset.UtcNow, Media?.Current));
    private void PublishModuleSystem(MonitorSnapshot snapshot) => ModuleSystemSource.Publish(ModuleHostProjection.System(++_systemRevision, snapshot));

    private abstract class SnapshotReader<T>(ModuleServiceScope scope, ModuleSnapshotSource<T> source) : IModuleSnapshotReader<T> where T : class
    {
        public virtual T GetSnapshot() => scope.Read(source);
        public IDisposable Subscribe(Action<T> listener) => scope.Subscribe(source, listener);
    }
    private sealed class UsageReader(ModuleServiceScope scope, ModuleSnapshotSource<ModuleUsageSnapshot> source) : SnapshotReader<ModuleUsageSnapshot>(scope, source), IModuleUsage;
    private sealed class SystemReader(ModuleServiceScope scope, ModuleSnapshotSource<ModuleSystemSnapshot> source) : SnapshotReader<ModuleSystemSnapshot>(scope, source), IModuleSystem
    {
        public override ModuleSystemSnapshot GetSnapshot()
        { var value = base.GetSnapshot(); return value.Status == ModuleDataStatus.Available && DateTimeOffset.UtcNow - value.ObservedAt > TimeSpan.FromSeconds(6) ? value with { Status = ModuleDataStatus.Stale } : value; }
    }
    private sealed class HostStateReader(App app, ModuleServiceScope scope, ModuleSnapshotSource<ModuleHostStateSnapshot> source) : IModuleHostState
    {
        private readonly SnapshotReader<ModuleHostStateSnapshot> _reader = new Reader(scope, source);
        public ModuleHostStateSnapshot GetSnapshot() => app.RedactHostState(_reader.GetSnapshot(), scope.ModuleId);
        public IDisposable Subscribe(Action<ModuleHostStateSnapshot> listener)
        {
            ArgumentNullException.ThrowIfNull(listener);
            return _reader.Subscribe(value => listener(app.RedactHostState(value, scope.ModuleId)));
        }
        private sealed class Reader(ModuleServiceScope scope, ModuleSnapshotSource<ModuleHostStateSnapshot> source) : SnapshotReader<ModuleHostStateSnapshot>(scope, source);
    }
    private sealed class MediaReader(ModuleServiceScope scope, ModuleSnapshotSource<ModuleMediaSnapshot> source) : SnapshotReader<ModuleMediaSnapshot>(scope, source), IModuleMedia
    {
        public override ModuleMediaSnapshot GetSnapshot()
        {
            var value = base.GetSnapshot();
            return value.PlaybackState == "playing" && value.PositionSeconds is { } position && value.DurationSeconds is { } duration
                ? value with { PositionSeconds = Math.Clamp(position + Math.Max(0, (DateTimeOffset.UtcNow - value.ObservedAt).TotalSeconds) * value.PlaybackRate, 0, duration) } : value;
        }
    }
    private sealed class NoticeWriter(App app, ModuleServiceScope scope) : IModuleNotifications
    {
        public ModuleNoticeResult Show(ModuleNotice notice)
        { scope.RequireLive(); return scope.Ready ? app.PostModuleNotice(scope.ModuleId, scope.Lifetime, notice) : ModuleNoticeResult.NotReady; }
    }
    private sealed class LiveNoticeWriter(App app, ModuleServiceScope scope) : IModuleLiveNotifications
    {
        public ModuleLiveNoticeResult Send(ModuleLiveNotice notice)
        { scope.RequireLive(); return scope.Ready ? app.SendModuleNotice(scope.ModuleId, scope.Lifetime, notice) : ModuleLiveNoticeResult.NotReady; }
        public ModuleLiveNoticeResult Cancel(string key) => Finish(key, false);
        public ModuleLiveNoticeResult Complete(string key) => Finish(key, true);
        private ModuleLiveNoticeResult Finish(string key, bool complete)
        { scope.RequireLive(); return scope.Ready ? app.FinishModuleNotice(scope.ModuleId, scope.Lifetime, key, complete) : ModuleLiveNoticeResult.NotReady; }
    }
    private sealed class PresentationWriter(App app, ModuleServiceScope scope) : IModulePresentation
    {
        public void Invalidate()
        { scope.RequireLive(); if (scope.Ready) app.QueueModuleViewsRefresh(); }
    }
}
