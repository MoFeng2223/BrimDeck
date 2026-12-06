using System.IO;
using System.Reflection;
using System.Text.Json;
using BrimDeck;
using BrimDeck.Core.Notices;
using BrimDeck.Modules;
using BrimDeck.WaterReminder;

internal static partial class Program
{
    private sealed class NoticeTestCommand(Action<string?> action) : IModuleCommand
    {
        public ModuleCommand Descriptor { get; } = new("Test", "Test") { Parameters = ["payload"] };
        public bool CanExecute => true;
        public Task<ModuleCommandResult> ExecuteAsync(IReadOnlyDictionary<string, string>? parameters, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            action(parameters?.GetValueOrDefault("payload"));
            return Task.FromResult(ModuleCommandResult.Completed);
        }
    }

    private static void CheckModuleLiveNotifications(App app, string root, string repository)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var moduleProperty = typeof(App).GetProperty("Modules", instance)!;
        var previous = moduleProperty.GetValue(app);
        var exiting = typeof(App).GetProperty("Exiting", instance)!;
        var noticesProperty = typeof(App).GetProperty("Notices", instance)!;
        var bindings = (IEnumerable<ModuleService>)typeof(App).GetMethod("HostApiBindings", instance)!.Invoke(app, null)!;
        var scheduler = new Scheduler();
        using var host = new ModuleHost(Path.Combine(root, "notice-modules"), scheduler, [], App.ModuleKinds(), bindings);
        moduleProperty.SetValue(app, host);
        exiting.SetValue(app, false);
        using var center = new NoticeCenter(app);
        noticesProperty.SetValue(app, center);
        typeof(NoticeCenter).GetField("_enabled", instance)!.SetValue(center, true);
        string? received = null;
        var services = new Dictionary<string, IModuleLiveNotifications>();
        var legacyServices = new Dictionary<string, IModuleNotifications>();
        ModuleLiveNoticeResult duringStartup = ModuleLiveNoticeResult.Accepted;
        ModuleDefinition Source(string id, string revision = "approved")
        {
            var definition = Def(id, c =>
            {
                var service = c.GetService<IModuleLiveNotifications>();
                services[id] = service;
                legacyServices[id] = c.GetService<IModuleNotifications>();
                duringStartup = service.Send(new("early", "Early", ""));
                c.Register<IModuleCommand>("ack", new NoticeTestCommand(value => received = value));
                return ValueTask.CompletedTask;
            }, revision);
            return definition with { Manifest = definition.Manifest with
                { Capabilities = [ModuleApi.NotificationsLive, ModuleApi.NotificationsShow, ModuleApi.UiCommands], Permissions = [ModuleApi.NotificationsShow] } };
        }
        const string first = "notice-demo-a", second = "notice-demo-b";
        var alpha = Source(first);
        var beta = Source(second);
        var alphaRule = new NoticeAppRule { Key = NoticeKeys.Module(first), Level = NoticeLevel.Silent };
        var betaRule = new NoticeAppRule { Key = NoticeKeys.Module(second), Level = NoticeLevel.Silent };
        var waterRule = new NoticeAppRule { Key = NoticeKeys.Module(WaterReminderModule.Id), Level = NoticeLevel.Silent };
        app.Settings.NoticeApps.AddRange([alphaRule, betaRule, waterRule]);

        try
        {
            host.ReconcileAsync([alpha, beta]).GetAwaiter().GetResult();
            Check("plugin notification service waits for activation to commit", duringStartup == ModuleLiveNoticeResult.NotReady && center.Hub.Notices.Count == 0);
            var a = services[first];
            var b = services[second];
            Check("unified notification service accepts both plugin sources with the same key",
                a.Send(new("shared", "Alpha", "")) == ModuleLiveNoticeResult.Accepted
                && b.Send(new("shared", "Beta", "")) == ModuleLiveNoticeResult.Accepted
                && center.Hub.Notices.Select(n => n.AppKey).Distinct().Count() == 2);
            alphaRule.Enabled = false;
            Check("the first source can be filtered without muting the second", a.Send(new("shared", "Ignored", "")) == ModuleLiveNoticeResult.Filtered
                && b.Send(new("shared", "Beta updated", "")) == ModuleLiveNoticeResult.Updated);
            alphaRule.Enabled = true;

            var parameters = new Dictionary<string, string> { ["payload"] = "original" };
            var button = new ModuleNoticeButton("go", "Confirm", "ack") { Parameters = parameters };
            var demand = new ModuleLiveNotice("click", "Action", "") { Buttons = [button] };
            Throws("the host rejects another plugin's command in a notice", () => a.Send(demand with { Buttons = [button with { CommandId = second + ":ack" }] }));
            Throws("the host rejects undeclared action parameters", () => a.Send(demand with { Buttons = [button with { Parameters = new Dictionary<string, string> { ["wrong"] = "value" } }] }));
            Throws("the host rejects a rooted icon asset", () => a.Send(demand with { IconAsset = @"C:\icon.png" }));
            Check("registered command button accepted", a.Send(demand) == ModuleLiveNoticeResult.Accepted);
            var notice = center.Hub.Notices.Single(n => n.InstanceKey.EndsWith(":click", StringComparison.Ordinal));
            var firstAction = center.Buttons(notice).Single();
            parameters["payload"] = "after-send";
            Check("clicking a current action sends a detached copy of the arguments",
                center.RunAsync(notice, firstAction).GetAwaiter().GetResult() && received == "original");
            Check("same-key replacement installs new buttons", a.Send(demand) == ModuleLiveNoticeResult.Updated);
            Check("a late click on the previous button cannot dispatch into the current notice",
                !center.RunAsync(notice, firstAction).GetAwaiter().GetResult());

            var stopwatch = new ModuleLiveNotice("stopwatch", "Stopwatch", "") { Timing = new ModuleNoticeStopwatch() };
            Check("native stopwatch is accepted", a.Send(stopwatch) == ModuleLiveNoticeResult.Accepted);
            var timer = center.Hub.Notices.Single(n => n.InstanceKey.EndsWith(":stopwatch", StringComparison.Ordinal));
            center.TimeAction(timer, NoticeClock.StopAction);
            Check("stopping the native stopwatch freezes its result and allows the key to be reused", timer.Timing is { Stopped: true, EndsAt: not null }
                && !timer.SourcePresent && center.TimeActions(timer).Count == 0 && a.Send(stopwatch) == ModuleLiveNoticeResult.Accepted);

            var countdown = new ModuleLiveNotice("countdown", "Countdown", "") { Timing = new ModuleNoticeCountdown(TimeSpan.FromSeconds(20)) };
            a.Send(countdown);
            var cancelled = center.Hub.Notices.Single(n => n.InstanceKey.EndsWith(":countdown", StringComparison.Ordinal));
            center.TimeAction(cancelled, NoticeClock.CancelAction);
            Check("native cancellation is distinct from successful completion", cancelled.Timing is { Stopped: true, Completed: false }
                && timer.Timing is { Completed: true });

            var durable = demand with { Key = "schedule", Timing = new ModuleNoticeSchedule(DateTimeOffset.UtcNow.AddMinutes(30), TimeSpan.FromMinutes(5)), PersistAcrossRestart = true };
            Check("native event can be scheduled through the real host", a.Send(durable) == ModuleLiveNoticeResult.Accepted);
            var saved = center.Hub.Notices.Single(n => n.InstanceKey.EndsWith(":schedule", StringComparison.Ordinal)).Copy();
            host.ReconcileAsync([beta]).GetAwaiter().GetResult();
            Pump();
            Check("stopping a plugin cancels its reminders and invalidates its retained buttons",
                center.Hub.Notices.All(n => n.AppKey != alphaRule.Key || !n.SourcePresent) && !center.RunAsync(notice, firstAction).GetAwaiter().GetResult());
            Throws("stopped notification handle cannot publish", () => a.Send(new("stale", "Stale", "")));
            Check("stopping the first owner does not touch the other source", center.Hub.Notices.Single(n => n.SourcePresent).AppKey == betaRule.Key);

            saved.ModuleLifetime = null;
            center.Hub.TrackRemovals = false;
            center.Hub.Load([saved], [], DateTimeOffset.UtcNow);
            Check("a saved action cannot auto-enable its owner", center.Buttons(saved).Count == 0);
            var replacement = Source(first, "different-package");
            host.ReconcileAsync([replacement, beta]).GetAwaiter().GetResult();
            Check("different plugin content cannot inherit a saved action", center.Buttons(saved).Count == 0);
            host.ReconcileAsync([alpha, beta]).GetAwaiter().GetResult();
            if (center.Hub.Find(saved.Id) is null) center.Hub.Load([saved], [], DateTimeOffset.UtcNow);
            Check("a saved action binds to the same approved package after restart",
                center.Buttons(saved).Count == 1 && center.RunAsync(saved, center.Buttons(saved).Single()).GetAwaiter().GetResult());

            var legacyA = legacyServices[first];
            var legacyB = legacyServices[second];
            var oldNotice = new ModuleNotice("legacy-one", "Original", "");
            var legacyResults = Enumerable.Range(1, 4)
                .Select(number => legacyA.Show(oldNotice with { Id = $"legacy-{number}" })).ToArray();
            Check("legacy notifications retain four admissions per plugin per minute",
                legacyResults.All(result => result is ModuleNoticeResult.Shown or ModuleNoticeResult.Queued)
                && legacyA.Show(oldNotice with { Id = "fifth" }) == ModuleNoticeResult.RateLimited);
            Check("legacy notification limits are isolated from other sources and live notifications",
                legacyB.Show(oldNotice) is ModuleNoticeResult.Shown or ModuleNoticeResult.Queued
                && services[first].Send(new("legacy-one", "Live", "")) == ModuleLiveNoticeResult.Accepted);
            const string firstLegacyKey = "legacy-1";
            Check("a throttled legacy renewal leaves the accepted notice intact",
                legacyA.Show(oldNotice with { Id = firstLegacyKey, Title = "Throttled" }) == ModuleNoticeResult.RateLimited
                && center.Hub.FindInstance(NoticeKeys.Module(first) + ":legacy:" + firstLegacyKey) is { Title: "Original", SourcePresent: true });

            var manifest = JsonSerializer.Deserialize<ModuleManifest>(File.ReadAllText(Path.Combine(repository, "mods/water-reminder/module.json")),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            var clock = new WaterClock();
            var water = new ModuleDefinition(manifest, "water-notice", true, () => new WaterReminderModule(clock));
            host.ReconcileAsync([water]).GetAwaiter().GetResult();
            var prefix = WaterReminderModule.Id + ":";
            var record = app.InvokeModuleCommandAsync(prefix + "record-drink").GetAwaiter().GetResult();
            clock.Now = clock.Now.AddHours(1);
            scheduler.Tick();
            var waterNotice = center.Hub.Notices.FirstOrDefault(n => n.AppKey == waterRule.Key && n.InstanceKey.EndsWith(":reminder", StringComparison.Ordinal));
            Check("water interval reaches the production notification center", record.Kind == ModuleCommandResultKind.Completed && waterNotice is not null);
            if (waterNotice is not null)
                Check("water notice action works through the production command dispatcher",
                    center.RunAsync(waterNotice, center.Buttons(waterNotice).Single()).GetAwaiter().GetResult()
                    && app.InvokeModuleCommandAsync(prefix + "undo-drink").GetAwaiter().GetResult().Kind == ModuleCommandResultKind.Completed);
        }
        finally
        {
            host.ReconcileAsync([]).GetAwaiter().GetResult();
            Pump();
            noticesProperty.SetValue(app, null);
            moduleProperty.SetValue(app, previous);
            exiting.SetValue(app, true);
            app.Settings.NoticeApps.Remove(alphaRule);
            app.Settings.NoticeApps.Remove(betaRule);
            app.Settings.NoticeApps.Remove(waterRule);
        }
    }
}
