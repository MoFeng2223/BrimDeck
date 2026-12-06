using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Modules;
using BrimDeck.Timers;
using System.Windows.Media;

internal static partial class Program
{
    private static void TimerPluginChecks()
    {
        string packaged = _artifacts.Timers;
        string root = Path.Combine(_root, "external-timers"), installed = Path.Combine(root, "mods"), data = Path.Combine(root, "data");
        var receipts = new Dictionary<string, string>();
        ModuleBundleInstaller.Install(Path.GetDirectoryName(packaged)!, installed, receipts);
        var catalog = new ModuleCatalog(installed, Path.Combine(root, "cache"), [typeof(ModuleUi).Assembly, typeof(DeckSettings).Assembly]);
        var found = catalog.Discover().Single();
        Check("complete timer example is a discoverable ordinary DLL module", found.Manifest.Id == "timers" && found.Manifest.ApiMinor == 12 && catalog.Failures.Count == 0);
        Check("timer package contains its own domain implementation and no SDK copies", File.Exists(Path.Combine(found.Directory, "BrimDeck.Timers.Core.dll"))
            && !Directory.EnumerateFiles(found.Directory).Any(f => Path.GetFileName(f) is "BrimDeck.UI.dll" or "BrimDeck.Core.dll" or "BrimDeck.Modules.Abstractions.dll"));
        var scheduler = new Scheduler();
        var notices = new TimerNotices();
        var services = new[]
        {
            ModuleService.Of<IModulePresentation>(ModuleApi.UiPresentation, scope => new TestPresentation(scope)),
            ModuleService.Of<IModuleLiveNotifications>(ModuleApi.NotificationsLive, ModuleApi.NotificationsShow, _ => notices)
        };
        using var host = new ModuleHost(data, scheduler, [], App.ModuleKinds(), services);
        var definition = catalog.Definition(found, true); host.ReconcileAsync([definition]).GetAwaiter().GetResult();
        Check("timer activates without a builtin factory or private preference service", host.Modules.Single() is { Status: ModuleStatus.Ready, BuiltIn: false });
        Check("all three widgets and four settings contributions use the public registries", host.Registry.List<ModuleWidget>().Count == 3 && host.Registry.List<IModuleSettings>().Count == 4);
        var page = host.Registry.List<ModulePage>().Single(); var activity = host.Registry.List<IModuleActivity>().Single();
        var readout = host.Registry.List<IModuleCompactPart>().Single().Value;
        Check("idle timer declares a compact contribution without occupying the row", !readout.Active);
        var context = AssemblyLoadContext.GetLoadContext(activity.Value.GetType().Assembly);
        Check("timer DLL is isolated in the external collectible load context", context is { IsCollectible: true } && context != AssemblyLoadContext.Default);
        Check("timer module does not reference the desktop or host Core implementation", activity.Value.GetType().Assembly.GetReferencedAssemblies().All(a => a.Name is not ("BrimDeck" or "BrimDeck.Core")));
        Check("desktop does not reference timer implementation assemblies", typeof(App).Assembly.GetReferencedAssemblies().All(a => a.Name is not ("BrimDeck.Timers" or "BrimDeck.Timers.Core")));
        Check("timer has no special access to shared UI internals", !typeof(ModuleUi).Assembly.GetCustomAttributes<System.Runtime.CompilerServices.InternalsVisibleToAttribute>().Any(a => a.AssemblyName is "BrimDeck.Timers" or "BrimDeck.MiniApps"));
        var general = host.Registry.List<IModuleSettings>().Single(s => s.Id == "timers:general").Value;
        var focus = host.Registry.List<IModuleSettings>().Single(s => s.Id == "timers:pomodoro").Value;
        Check("separate focus island is off by default", focus.Read("focus-island") is false);
        var owner = new Grid(); int controls = 0;
        foreach (int mode in new[] { 0, 1, 2 })
        {
            general.Write("default", mode);
            var viewContext = new ModuleViewContext(owner, _ => { }, _ => { }, _ => controls++);
            using var mounted = new ModuleViewHost(host, "timers", viewContext, page.Value.CreateView);
            foreach (var size in new[] { new Size(496, 246), new Size(400, 90), new Size(1120, 340) })
            {
                mounted.SetViewport(size.Width, size.Height); mounted.Measure(size); mounted.Arrange(new Rect(size)); mounted.UpdateLayout();
                Check($"external timer mode {mode} fits {size} without scrollbars", !Descendants(mounted).OfType<ScrollViewer>().Any() && host.Faults.Count == 0);
            }
            Button Action(string zh, string en) => Descendants(mounted).OfType<Button>().First(b => AutomationProperties.GetName(b) is var name && (name == zh || name == en));
            Action("开始", "Start").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check($"external timer mode {mode} starts on the existing island without opening controls",
                readout.Active && !activity.Value.State.Active && scheduler.Callbacks.Count == 1 && controls == 0);
            if (mode != 0) focus.Write("focus-island", true);
            Check($"focus setting leaves timer mode {mode} in the original row", readout.Active && !activity.Value.State.Active);
            focus.Write("focus-island", false);
            if (mode == 2)
            {
                Action("计次", "Lap").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var snapshot = new ModuleStorage(Path.Combine(data, "timers")).Read<JsonElement>("session");
                Check("external stopwatch records lap data through scoped storage", snapshot.GetProperty("Laps").GetArrayLength() == 1);
            }
            string session = Path.Combine(data, "timers", "session.json");
            var before = File.GetLastWriteTimeUtc(session); scheduler.Tick();
            Check($"external timer mode {mode} display pulse does not write files", File.GetLastWriteTimeUtc(session) == before);
            using var compact = new ModuleViewHost(host, "timers", new(owner, _ => { }, _ => { }, _ => { })
            {
                DurationClockFactory = (color, digits, scale) => ClockFace.Duration(ClockStyle.Segment, color, digits, scale)
            }, readout.CreateView);
            compact.SetViewport(190, 24);
            Check($"external timer mode {mode} uses the native clock without an extra pulse",
                Descendants(compact).OfType<ClockFace>().Count() == 1 && scheduler.Callbacks.Count == 1 && host.Faults.Count == 0);
            if (mode == 0)
            {
                var face = Descendants(compact).OfType<ClockFace>().Single();
                var compactView = (StackPanel)compact.View!.Element;
                double sideHeight = ((IModuleCompactWidth)compact.View).PreferredHeight ?? 0;
                var column = new Size(26, sideHeight);
                compact.SetViewport(column.Width, column.Height);
                compact.Measure(column); compact.Arrange(new Rect(column)); compact.UpdateLayout();
                Check("the narrow side island puts the timer icon over the entire native readout",
                    sideHeight > 24 && compactView.Orientation == Orientation.Vertical
                    && compactView.Children[1] is Viewbox { ActualWidth: > 0 and <= 26 } clockBox
                    && ReferenceEquals(clockBox.Child, face)
                    && clockBox.TranslatePoint(default, compactView).Y > ((FrameworkElement)compactView.Children[0]).ActualHeight);
                compact.SetViewport(190, 24);
                Check("returning to the horizontal row keeps the same native clock",
                    compactView.Orientation == Orientation.Horizontal && ReferenceEquals(Descendants(compact).OfType<ClockFace>().Single(), face));
            }
            if (mode == 0)
            {
                focus.Write("focus-island", true);
                Check("enabling separate focus island takes the row only for active focus", activity.Value.State.Active && !readout.Active && controls == 0);
                using var expanded = activity.Value.CreateView(viewContext, ActivityViewKind.Expanded);
                expanded.SetViewport(320, 76);
            }
            host.Publish(new ModuleSuspending());
            Check($"external timer mode {mode} pauses on host suspend event", readout.Active && !activity.Value.State.Active && scheduler.Callbacks.Count == 0);
            Action("结束", "End").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check($"external timer mode {mode} ends from its page", !activity.Value.State.Active && !readout.Active);
            focus.Write("focus-island", false);
        }
        var widgets = host.Registry.List<ModuleWidget>().ToArray();
        widgets.Single(w => w.Id == "timers:stopwatch").Value.MoveTo!(0);
        Check("generic widget reorder persists inside the module", widgets.OrderBy(w => w.Value.ReadOrder!()).First().Id == "timers:stopwatch");
        var pomodoro = widgets.Single(w => w.Id == "timers:pomodoro").Value; pomodoro.SetEnabled(false);
        Check("generic widget toggle hides settings and default choice", !host.Registry.List<IModuleSettings>().Single(s => s.Id == "timers:pomodoro").Value.Visible && general.Fields.Single().Options.All(o => o.Value != 0));
        var persisted = new ModuleStorage(Path.Combine(data, "timers")).Read<JsonElement>("preferences");
        Check("timer preferences are independent of the application settings file", !persisted.GetProperty("PomodoroEnabled").GetBoolean() && persisted.GetProperty("Order")[0].GetInt32() == 2);
        host.ReconcileAsync([definition with { Enabled = false }]).GetAwaiter().GetResult();
        Check("disabling external timer removes every contribution and pulse", host.Registry.List<ModulePage>().Count == 0 && host.Registry.List<IModuleSettings>().Count == 0 && scheduler.Callbacks.Count == 0);
        host.ReconcileAsync([catalog.Definition(found, true)]).GetAwaiter().GetResult();
        Check("external timer reload restores widget preferences", !host.Registry.List<ModuleWidget>().Single(w => w.Id == "timers:pomodoro").Value.Enabled());
        Check("external timer lifecycle completes without host faults", host.Faults.Count == 0);
        host.ReconcileAsync([]).GetAwaiter().GetResult();
        string damaged = Path.Combine(data, "timers", "session.json"); File.WriteAllText(damaged, "damaged-session");
        host.ReconcileAsync([catalog.Definition(found, true)]).GetAwaiter().GetResult();
        Check("damaged timer data is diagnosed without preventing module startup", host.Modules.Single().Status == ModuleStatus.Ready && host.Faults.Any(f => f.Operation == "read session"));
        host.ReconcileAsync([]).GetAwaiter().GetResult();
        Check("stopping unused timer does not overwrite a damaged session", File.ReadAllText(damaged) == "damaged-session");
        TimerCompletionChecks(found.Manifest, services, notices);
    }

    private sealed class TimerNotices : IModuleLiveNotifications
    {
        internal List<ModuleLiveNotice> Sent { get; } = [];
        public ModuleLiveNoticeResult Send(ModuleLiveNotice notice) { Sent.Add(notice); return ModuleLiveNoticeResult.Accepted; }
        public ModuleLiveNoticeResult Cancel(string key) => ModuleLiveNoticeResult.NotFound;
        public ModuleLiveNoticeResult Complete(string key) => ModuleLiveNoticeResult.NotFound;
    }

    private sealed class TimerTestClock : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
    }

    private static void TimerCompletionChecks(ModuleManifest manifest, ModuleService[] services, TimerNotices notices)
    {
        var clock = new TimerTestClock();
        var scheduler = new Scheduler();
        using var host = new ModuleHost(Path.Combine(_root, "timer-notices"), scheduler, [], App.ModuleKinds(), services);
        TimerWorkspace? workspace = null;
        var definition = new ModuleDefinition(manifest, "timer-notices", true, () => new TestModule(context =>
        {
            workspace = new TimerWorkspace(context, clock);
            context.Own(workspace);
            return ValueTask.CompletedTask;
        }));
        host.ReconcileAsync([definition]).GetAwaiter().GetResult();
        var active = workspace ?? throw new InvalidOperationException("Timer workspace failed to activate.");
        var timer = active.Timer;
        var readout = new TimerCompactPart(active);
        var activity = new TimerActivity(active);
        var options = active.Options;
        options.CountdownSeconds = 5405;
        options.FocusMinutes = options.ShortBreakMinutes = options.LongBreakMinutes = 1;
        options.Rounds = 2;
        options.FocusIsland = true;
        active.SaveOptions();
        string Label(IModuleView view) => AutomationProperties.GetName(view.Element);
        Color clockColor = default;
        using var context = new ModuleViewContext(new Grid(), _ => { }, _ => { }, _ => { })
        {
            DurationClockFactory = (color, digits, scale) => ClockFace.Duration(ClockStyle.Minimal, clockColor = color, digits, scale)
        };
        Color IconColor(IModuleView view) => ((SolidColorBrush)Descendants(view.Element).OfType<System.Windows.Shapes.Path>().Single().Stroke).Color;
        timer.Start(TimerMode.Countdown, options);
        using var view = readout.CreateView(context);
        Check("long countdown displays total minutes and seconds", Label(view).EndsWith("90:05"));
        var yellow = clockColor;
        clock.Elapsed += TimeSpan.FromSeconds(1); scheduler.Tick();
        Check("compact timer updates its seconds without sending a notice early", Label(view).EndsWith("90:04") && notices.Sent.Count == 0);
        clock.Elapsed += TimeSpan.FromSeconds(5404); scheduler.Tick(); scheduler.Tick();
        Check("countdown sends one completion notice and shows zero", notices.Sent.Count == 1 && Label(view).EndsWith("00:00"));
        timer.Stop();

        timer.Start(TimerMode.Pomodoro, options);
        timer.Pause(); clock.Elapsed += TimeSpan.FromMinutes(3); scheduler.Tick();
        Check("paused focus returns to the row without sending a notice", readout.Active && !activity.State.Active && notices.Sent.Count == 1);
        timer.Resume(); clock.Elapsed += TimeSpan.FromMinutes(1); scheduler.Tick(); scheduler.Tick();
        Check("focus end notifies once and returns to the row during short break", notices.Sent.Count == 2 && timer.Phase == TimerPhase.ShortBreak
            && readout.Active && !activity.State.Active);
        Check("short break turns the compact clock and icon green without remounting the part",
            clockColor == ClockFace.Parse("#54C9B3") && IconColor(view) == clockColor);
        context.SetAppearance(context.Appearance with { Dark = false });
        Check("short break uses the light theme's green", clockColor == ClockFace.Parse("#167D69") && IconColor(view) == clockColor);
        context.SetAppearance(context.Appearance with { Dark = true });
        clock.Elapsed += TimeSpan.FromMinutes(1); scheduler.Tick(); scheduler.Tick();
        Check("short break end notifies once and waits for the next focus", notices.Sent.Count == 3 && timer.Status == TimerStatus.Waiting && readout.Active);
        Check("compact readout returns to yellow in the next-focus state", clockColor == yellow && IconColor(view) == yellow);
        timer.Resume();
        Check("next focus restores the optional island", activity.State.Active && !readout.Active);
        clock.Elapsed += TimeSpan.FromMinutes(1); scheduler.Tick();
        Check("long break start has its own notification", notices.Sent.Count == 4 && timer.Phase == TimerPhase.LongBreak && !activity.State.Active);
        clock.Elapsed += TimeSpan.FromMinutes(1); scheduler.Tick(); scheduler.Tick();
        Check("each completed phase has a separate notice key", notices.Sent.Count == 5 && notices.Sent.Select(n => n.Key).Distinct().Count() == 5);
        timer.Stop(); timer.Start(TimerMode.Stopwatch, options); clock.Elapsed += TimeSpan.FromHours(3); scheduler.Tick();
        Check("stopwatch keeps time in the row without completion notices", readout.Active && !activity.State.Active && notices.Sent.Count == 5);
        timer.Stop();
        timer.Start(TimerMode.Pomodoro, options);
        clock.Elapsed += TimeSpan.FromSeconds(125); scheduler.Tick(); scheduler.Tick();
        var crossed = notices.Sent.Skip(5).ToArray();
        Check("a late tick sends both focus and break notices once in chronological order",
            timer.Phase == TimerPhase.ShortBreak && timer.Status == TimerStatus.Waiting && timer.CompletedFocus == 1
            && crossed is [{ Title: "专注结束" or "Focus complete" }, { Title: "休息结束" or "Break complete" }]
            && crossed[0].Key != crossed[1].Key
            && crossed[0].Body is "随后的休息时段也已结束。" or "The following break has also ended.");

        foreach (var style in Enum.GetValues<ClockStyle>())
        {
            var face = ClockFace.Duration(style, Colors.Goldenrod, 4, 1);
            face.SetSeconds(359999);
            face.Element.Measure(new Size(250, 24));
            face.Element.Arrange(new Rect(0, 0, face.ReservedWidth, 24));
            Check($"native duration style {style} reserves and renders four minutes digits", face.ReservedWidth > 12 && face.ReservedWidth < 160
                && face.Element.DesiredSize.Width <= face.ReservedWidth);
        }
    }
}
