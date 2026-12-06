using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Modules;
using BrimDeck.WaterReminder;

internal static partial class Program
{
    private sealed class WaterClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("test UTC+8", TimeSpan.FromHours(8), "test", "test");
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class WaterNotices : IModuleLiveNotifications
    {
        public List<ModuleLiveNotice> Sent { get; } = [];
        public ModuleLiveNoticeResult Result { get; set; } = ModuleLiveNoticeResult.Accepted;
        public ModuleLiveNoticeResult Send(ModuleLiveNotice notice) { Sent.Add(notice); return Result; }
        public ModuleLiveNoticeResult Cancel(string key) => ModuleLiveNoticeResult.Updated;
        public ModuleLiveNoticeResult Complete(string key) => ModuleLiveNoticeResult.Updated;
    }

    private static void WaterReminderChecks(string repository)
    {
        var manifest = JsonSerializer.Deserialize<ModuleManifest>(File.ReadAllText(Path.Combine(repository, "mods/water-reminder/module.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var clock = new WaterClock();
        var scheduler = new Scheduler();
        var notices = new WaterNotices();
        ModuleHost? fixture = null;
        using var host = fixture = new ModuleHost(Path.Combine(_root, "water"), scheduler, [], App.ModuleKinds(),
        [
            ModuleService.Of<IModulePresentation>(ModuleApi.UiPresentation, scope => new TestPresentation(scope)),
            ModuleService.Of<IModuleCommands>(ModuleApi.CommandsInvoke, scope => new ReadingCommands(scope, () => fixture!, () => { })),
            ModuleService.Of<IModuleLiveNotifications>(ModuleApi.NotificationsLive, ModuleApi.NotificationsShow, _ => notices)
        ]);
        var definition = new ModuleDefinition(manifest, "water-test", true, () => new WaterReminderModule(clock));
        void Reconcile(bool enabled = true) => host.ReconcileAsync([definition with { Enabled = enabled }]).GetAwaiter().GetResult();
        Reconcile();
        Check("water activates with the declared notification grant and one timer", host.Modules.Single().Status == ModuleStatus.Ready && scheduler.Callbacks.Count == 1);
        if (host.Modules.Single().Status != ModuleStatus.Ready) throw new InvalidOperationException(host.Modules.Single().Error);
        IModuleSettings Settings() => host.Registry.List<IModuleSettings>().Single().Value;
        IModuleCommand Command(string id) => host.Registry.List<IModuleCommand>().Single(entry => entry.Id == WaterReminderModule.Id + ":" + id).Value;
        ModuleCommandResult Run(string id) => Command(id).ExecuteAsync(null, CancellationToken.None).GetAwaiter().GetResult();

        using var viewContext = new ModuleViewContext(new Grid(), _ => { }, _ => { }, _ => { });
        using var compact = host.Registry.List<IModuleCompactPart>().Single().Value.CreateView(viewContext);
        using var page = host.Registry.List<ModulePage>().Single().Value.CreateView(viewContext);
        void Layout(IModuleView view, double width, double height)
        {
            view.SetViewport(width, height);
            view.Refresh();
            view.Element.Measure(new Size(width, height));
            view.Element.Arrange(new Rect(0, 0, width, height));
            view.Element.UpdateLayout();
        }
        string CompactText() => string.Join(" ", Descendants(compact.Element).OfType<TextBlock>().Select(t => t.Text));
        Layout(compact, 72, 24); Layout(page, 480, 248);
        var compactWidth = compact as IModuleCompactWidth ?? throw new InvalidOperationException("The water part lost its width contract.");
        Check("the initial water reading reserves room for its text rather than a fixed wide slot", compactWidth.PreferredWidth is > 27 and < 50);
        var drop = Descendants(compact.Element).OfType<System.Windows.Shapes.Path>().Single(p => AutomationProperties.GetAutomationId(p) == "water-drop");
        Check("the compact drop is smaller and sits slightly above the ring center",
            drop.Width < 6 && drop.RenderTransform is System.Windows.Media.TranslateTransform { Y: < 0 });
        Check("drinking count and the drop appear together in the row", CompactText().Contains("0", StringComparison.Ordinal)
            && Descendants(compact.Element).OfType<FrameworkElement>().Any(e => AutomationProperties.GetAutomationId(e) == "water-drop"));
        Check("water page preserves host wheel navigation and has no nested scroll box", !Descendants(page.Element).OfType<ScrollViewer>().Any());
        Check("reminders wait for the first drink", notices.Sent.Count == 0 && !Command("undo-drink").CanExecute);
        Check("the two recording commands can be bound by the host", host.Registry.List<IModuleCommand>().Any(e => e.Id.EndsWith(":record-drink"))
            && host.Registry.List<IModuleCommand>().Any(e => e.Id.EndsWith(":undo-drink")));

        Check("command logs one cup and refreshes the compact readout", Run("record-drink").Kind == ModuleCommandResultKind.Completed
            && CompactText().Contains("1", StringComparison.Ordinal));
        Settings().Write("unit", 2); Settings().Write("amount", 125d);
        Check("changing the unit keeps the already recorded volume", CompactText().Contains("250 mL", StringComparison.Ordinal));
        Check("a wider unit label requests more room only for its displayed text", compactWidth.PreferredWidth is > 45 and < 64);
        Run("record-drink");
        Check("custom amount is added to the existing total", CompactText().Contains("375 mL", StringComparison.Ordinal));
        Run("undo-drink");
        Check("undo subtracts the exact entry recorded in the previous unit", CompactText().Contains("250 mL", StringComparison.Ordinal));

        Settings().Write("interval", 10d);
        clock.Now = clock.Now.AddMinutes(9); scheduler.Tick();
        Check("an interval reminder does not fire early", notices.Sent.Count == 0);
        clock.Now = clock.Now.AddMinutes(1); scheduler.Tick(); scheduler.Tick();
        Check("interval sends one actionable BrimDeck notice", notices.Sent.Count == 1 && notices.Sent[0] is { Key: "reminder", Buttons.Count: 1 }
            && notices.Sent[0].Buttons[0].CommandId == "record-drink");
        Reconcile(false); Reconcile(); scheduler.Tick();
        Check("restart retains delivered interval state", notices.Sent.Count == 1);
        Run("record-drink");
        clock.Now = clock.Now.AddMinutes(10); scheduler.Tick();
        Check("logging a drink starts a new reminder interval", notices.Sent.Count == 2);
        Run("undo-drink"); scheduler.Tick();
        Check("undo does not repeat the prior delivered interval", notices.Sent.Count == 2);

        Settings().Write("mode", 2);
        Settings().Write("times", "08:21，08:23");
        Throws("fixed times reject invalid wall-clock time", () => Settings().Write("times", "25:00"));
        clock.Now = clock.Now.AddMinutes(1);
        notices.Result = ModuleLiveNoticeResult.RateLimited; scheduler.Tick();
        notices.Result = ModuleLiveNoticeResult.Accepted; scheduler.Tick(); scheduler.Tick();
        Check("fixed reminder retries a rejected delivery and deduplicates success", notices.Sent.Count == 4);
        Reconcile(false); Reconcile(); scheduler.Tick();
        Check("fixed time is remembered across restart", notices.Sent.Count == 4);
        clock.Now = clock.Now.AddMinutes(2); scheduler.Tick();
        Check("another fixed time on the same day gets a fresh reminder", notices.Sent.Count == 5);
        Run("test-reminder");
        Check("test reminder has a separate notice key", notices.Sent.Count == 6 && notices.Sent[^1].Key == "test");

        Settings().Write("reset-time", "08:24");
        clock.Now = clock.Now.AddMinutes(1); scheduler.Tick();
        Check("scheduled local reset clears the current day's entries", !Command("undo-drink").CanExecute);
        Settings().Write("auto-reset", false);
        Run("record-drink");
        clock.Now = clock.Now.AddDays(1); scheduler.Tick();
        Check("manual-only mode keeps intake overnight", Command("undo-drink").CanExecute);
        Run("reset-today");
        Check("manual reset clears intake and undo history", !Command("undo-drink").CanExecute);
        Settings().Reset();
        Run("record-drink");
        clock.Now = clock.Now.AddDays(1); scheduler.Tick();
        Check("default automatic reset clears intake on the next local day", !Command("undo-drink").CanExecute);

        var midnight = new DateTimeOffset(2026, 12, 6, 16, 0, 0, TimeSpan.Zero);
        int beforeMidnight = notices.Sent.Count;
        clock.Now = midnight.AddMinutes(-10);
        Run("record-drink");
        clock.Now = midnight;
        scheduler.Tick();
        Check("midnight clears only the tally and leaves the interval pending",
            !Command("undo-drink").CanExecute && notices.Sent.Count == beforeMidnight);
        Reconcile(false); Reconcile();
        clock.Now = midnight.AddMinutes(5);
        Run("record-drink");
        Run("undo-drink");
        clock.Now = midnight.AddMinutes(49); scheduler.Tick();
        Check("the restored previous-day interval does not fire early after restart or undo",
            notices.Sent.Count == beforeMidnight && !Command("undo-drink").CanExecute);
        clock.Now = midnight.AddMinutes(50); scheduler.Tick(); scheduler.Tick();
        Check("the 23:50 drink reminds exactly once at 00:50 with a new daily total",
            notices.Sent.Count == beforeMidnight + 1 && notices.Sent[^1].Key == "reminder"
            && (notices.Sent[^1].Body.Contains("已喝 0 杯") || notices.Sent[^1].Body.Contains("Today: 0 cups")));
        Reconcile(false); Reconcile(); scheduler.Tick();
        Check("restarting again does not repeat the delivered previous-day reminder", notices.Sent.Count == beforeMidnight + 1);

        Settings().Write("reset-time", "04:00");
        var nextReset = midnight.AddDays(1).AddHours(4);
        clock.Now = nextReset.AddMinutes(-10);
        Run("record-drink");
        Reconcile(false);
        clock.Now = nextReset.AddMinutes(51);
        Reconcile(); scheduler.Tick(); scheduler.Tick();
        Check("starting after a custom reset still delivers the pending interval once",
            notices.Sent.Count == beforeMidnight + 2 && !Command("undo-drink").CanExecute);

        using var previewContext = new ModuleViewContext(new Grid(), _ => { }, _ => { }, _ => { });
        previewContext.SetAppearance(new(1, true, false, "zh-CN", 1, 1, true, false));
        using var previewPage = host.Registry.List<ModulePage>().Single().Value.CreateView(previewContext);
        using var previewCompact = host.Registry.List<IModuleCompactPart>().Single().Value.CreateView(previewContext);
        foreach (var view in new[] { previewPage, previewCompact })
        {
            view.Element.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck.UI;component/PanelControls.xaml", UriKind.Relative) });
            view.Element.Resources.MergedDictionaries.Add(PanelTheme.CreateResources(PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!)));
        }
        Run("record-drink");
        SaveReadingPreview(previewPage, Path.Combine(_root, "water-page.png"), 480, 248);
        SaveReadingPreview(previewCompact, Path.Combine(_root, "water-compact.png"), 72, 24);
    }
}
