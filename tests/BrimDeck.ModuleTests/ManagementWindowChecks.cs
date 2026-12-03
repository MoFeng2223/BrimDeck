using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Modules;

internal static partial class Program
{
    private static void ManagementWindowProcess(string repository)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string arg in new[] { typeof(Program).Assembly.Location, "--management-window", repository, Path.Combine(_root, "window") }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(20000)) { process.Kill(true); throw new TimeoutException("Isolated management window did not close."); }
        Console.WriteLine(output.GetAwaiter().GetResult()); Console.WriteLine(error.GetAwaiter().GetResult());
        Check("isolated production management window checks", process.ExitCode == 0);
    }
    // Constructing Application queues Startup before the first dispatcher frame; never run the production startup here.
    private sealed class IsolatedManagementApp : App
    {
        protected override void OnStartup(StartupEventArgs e) { }
        protected override void OnExit(ExitEventArgs e) { }
    }
    private sealed class OfflineUpdates : IAppUpdateBackend
    {
        public string CurrentVersion => "1.0.0";
        public bool CanInstall => false;
        public AppRelease? PendingRelease => null;
        public Task<AppRelease?> CheckAsync(CancellationToken cancellation) => throw new InvalidOperationException("Network is forbidden in this fixture.");
        public Task DownloadAsync(AppRelease release, Action<int> progress, CancellationToken cancellation) => throw new InvalidOperationException();
        public void PrepareRestart() => throw new InvalidOperationException();
    }
    private sealed class OpeningActivity : IModuleActivity
    {
        public ActivityState State { get; private set; } = new(false, 0, false, "#3180B8");
        public event Action? Changed;

        public void Start()
        {
            State = State with { Active = true };
            Changed?.Invoke();
        }

        public IModuleView CreateView(ModuleViewContext context, ActivityViewKind kind) => new ProbeView();
    }

    private static void CheckUnifiedPagesWindow(App app, ModuleHost host, SettingsWindow settingsWindow)
    {
        var options = app.Settings; options.Animations = false; options.UsageAutoSync = false;
        // The live foreground is unrelated to this fixture; even another test's maximized window must not hide the deck.
        options.Maximized = options.Borderless = options.Exclusive = WindowBehavior.Normal;
        int mounts = 0; TextBox? editor = null;
        var activity = new OpeningActivity();
        int openingRequests = 0;
        bool cancelOpening = false, replaceOpening = false;
        var definitions = Enumerable.Range(0, 15).Select(n => Def("nav-" + n, c =>
        {
            var page = new ModulePage("页面 " + n, "Page " + n, _ =>
            {
                mounts++; editor = new TextBox { Text = "isolated draft" }; var root = new Grid(); root.Children.Add(editor); return new ProbeView(root);
            });
            var registration = c.Register("page", page);
            if (n == 2)
            {
                c.Register<IModuleActivity>("activity", activity);
                c.Subscribe<ModulePageOpening>(opening =>
                {
                    openingRequests++;
                    if (cancelOpening) opening.Cancel();
                    if (replaceOpening)
                    {
                        registration.Dispose();
                        registration = c.Register("page", page with { });
                    }
                });
            }
            return ValueTask.CompletedTask;
        })).ToArray();
        host.ReconcileAsync(definitions).GetAwaiter().GetResult();
        options.Pages = new() { Version = 1, Order = ["nav-0:page", DeckPageIds.Usage, "nav-1:page", "nav-2:page"] };
        using var notices = new NoticeCenter(app);
        typeof(App).GetProperty("Notices", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(app, notices);
        MainWindow? deck = null;
        try
        {
            // Never show this window: Loaded starts production media and usage acquisition. Render its existing tree only.
            deck = new MainWindow(app);
            typeof(App).GetProperty("Deck", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(app, deck);
            var native = typeof(MainWindow).GetField("_host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(deck) as IDisposable; native!.Dispose();
            deck.OpenModulePageFromSettings("nav-0:page");
            deck.Measure(new Size(1000, 600)); deck.Arrange(new Rect(0, 0, 1000, 600)); deck.UpdateLayout();
            Check("production navigation addresses plugin pages directly", deck.CurrentPageId == "nav-0:page" && mounts == 1);
            editor!.Select(2, 5); var original = editor; deck.ApplySettings(); deck.RenderUsage();
            Check("production refresh keeps the actual editing control and selection", ReferenceEquals(editor, original) && original.Text == "isolated draft" && original.SelectionStart == 2 && original.SelectionLength == 5 && mounts == 1);
            var buttons = Descendants(deck).OfType<Button>().Where(b => AutomationProperties.GetName(b).StartsWith("页面 ", StringComparison.Ordinal)).ToArray();
            Check("production page switch includes mixed ordered plugin tabs and overflow", buttons.Length >= 1 && Descendants(deck).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "更多页面"));
            deck.SelectPage("nav-14:page");
            Check("production navigation opens an overflow page without a second selector", deck.CurrentPageId == "nav-14:page" && !Descendants(deck).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "切换小程序"));
            deck.SelectPage(DeckPage.Usage); deck.SetExpanded(false, true); deck.OpenFromHotkey();
            Check("ordinary reopening keeps the last selected built-in page after visiting a plugin", deck.CurrentPageId == DeckPageIds.Usage && deck.UsageContent.Visibility == Visibility.Visible && deck.MiniAppsContent.Visibility == Visibility.Collapsed);
            options.Pages.DefaultId = DeckPageIds.Monitor;
            deck.SetExpanded(false, true); deck.OpenFromHotkey();
            Check("ordinary reopening follows a fixed built-in default after a plugin visit", deck.CurrentPageId == DeckPageIds.Monitor && deck.MiniAppsContent.Visibility == Visibility.Collapsed);
            deck.SetExpanded(false, true); deck.OpenFromHotkey("nav-1:page");
            Check("a page shortcut can explicitly override the opening default", deck.CurrentPageId == "nav-1:page");
            deck.SetExpanded(false, true); deck.OpenModulePageFromSettings("nav-0:page");
            Check("an explicit plugin page request can override the opening default", deck.CurrentPageId == "nav-0:page" && deck.MiniAppsContent.Visibility == Visibility.Visible);
            options.Pages.DefaultId = null;
            var activeSettings = typeof(App).GetField("_settingsWindow", BindingFlags.Instance | BindingFlags.NonPublic)!;
            activeSettings.SetValue(app, settingsWindow);
            try
            {
                settingsWindow.ShowPage(SettingsWindow.HotkeysPage);
                typeof(MainWindow).GetMethod("Settings_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(deck, [deck, new RoutedEventArgs()]);
                Check("the general gear keeps the settings location when the deck shows a plugin", (int)typeof(SettingsWindow).GetField("_page", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(settingsWindow)! == SettingsWindow.HotkeysPage);
            }
            finally { activeSettings.SetValue(app, null); }
            var image = new System.Windows.Shapes.Rectangle { Fill = new VisualBrush((Visual)deck.Content) { Stretch = Stretch.Fill } }; Render(image, new Size(1000, 600), "unified-pages.png");

            activity.Start();
            deck.SetExpanded(false, true);
            deck.OpenFromHotkey(byKey: false);
            Check("ordinary opening can still show the active plugin controls", deck.ModuleControlHost.Visibility == Visibility.Visible);
            cancelOpening = true;
            app.OpenPageFromHotkey(3);
            Check("number hotkey honors a plugin veto while controls are open", openingRequests == 1
                && deck.ModuleControlHost.Visibility == Visibility.Visible && deck.CurrentPageId == "nav-0:page");
            cancelOpening = false;
            replaceOpening = true;
            app.OpenPageFromHotkey(3);
            Check("number hotkey rejects a replacement contribution with the same ID", openingRequests == 2
                && deck.ModuleControlHost.Visibility == Visibility.Visible && deck.CurrentPageId == "nav-0:page");
            replaceOpening = false;
            app.OpenPageFromHotkey(3);
            Check("accepted number hotkey shows the explicit plugin page instead of activity controls", openingRequests == 3
                && deck.ModuleControlHost.Visibility == Visibility.Collapsed && deck.CurrentPageId == "nav-2:page");
            deck.SetExpanded(false, true);
            deck.SelectPage(DeckPage.Usage);
            var hoverPart = typeof(MainWindow).GetField("_hoverPart", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var hoverConstructor = hoverPart.FieldType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single(c => c.GetParameters().Length == 3);
            cancelOpening = true;
            hoverPart.SetValue(deck, hoverConstructor.Invoke([null, false, "nav-2"]));
            deck.SetExpanded(true, true);
            Check("hover honors the same veto and opens on the previous page", openingRequests == 4 && deck.CurrentPageId == DeckPageIds.Usage);
            deck.SetExpanded(false, true);
            cancelOpening = false;
            hoverPart.SetValue(deck, hoverConstructor.Invoke([null, false, "nav-2"]));
            deck.SetExpanded(true, true);
            Check("hover opens the explicit plugin page without changing the remembered page", openingRequests == 5
                && deck.CurrentPageId == "nav-2:page" && deck.ModuleControlHost.Visibility == Visibility.Collapsed
                && options.Pages.LastId == DeckPageIds.Usage);
            deck.SetExpanded(false, true);
            deck.OpenNoticesPage(byKey: false);
            Check("an explicit notices opening takes priority over the same running activity", deck.CurrentPageId == DeckPageIds.Notices
                && deck.ModuleControlHost.Visibility == Visibility.Collapsed && deck.NoticesContent.Visibility == Visibility.Visible);
        }
        finally { deck?.Close(); }
    }
    private static int ManagementWindowChecks(string repository, string root)
    {
        _root = root; Directory.CreateDirectory(root);
        using var host = Host();
        var app = new IsolatedManagementApp { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string xaml = File.ReadAllText(Path.Combine(repository, "src", "BrimDeck", "App.xaml"));
        int first = xaml.IndexOf("<ResourceDictionary>", StringComparison.Ordinal) + "<ResourceDictionary>".Length;
        string dictionary = "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:ui=\"clr-namespace:BrimDeck;assembly=BrimDeck.UI\" xmlns:sys=\"clr-namespace:System;assembly=System.Runtime\">" + xaml[first..xaml.LastIndexOf("</ResourceDictionary>", StringComparison.Ordinal)] + "</ResourceDictionary>";
        app.Resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(dictionary);
        void Set(string property, object value) => typeof(App).GetProperty(property, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(app, value);
        Set("Exiting", true); Set("Store", new SettingsStore(root)); Set("Modules", host);
        Set("ModuleFiles", new ModuleFiles(root)); Set("ModuleCatalog", new ModuleCatalog(Path.Combine(root, "mods"), Path.Combine(root, "modules-cache"), []));
        using var prices = new Pricing(root); Set("Prices", prices); Set("Updates", new AppUpdates(new OfflineUpdates(), root));
        using var lyrics = new LyricsService(appleCacheRoots: () => []); Set("Lyrics", lyrics);
        // The window builds the clipboard page in its constructor (InitializeShelf), so the service has to be there first.
        var shelf = new ShelfService(root, System.Windows.Threading.Dispatcher.CurrentDispatcher); Set("Shelf", shelf);
        var options = app.Settings; options.Language = Loc.Chinese; options.Theme = SettingsTheme.Dark; Loc.Use(options.Language);
        options.Modules.EnabledModules.AddRange(["window-test", "no-settings"]);
        var settings = new ModuleSettingsStore("Synthetic settings", "Synthetic settings", [new("text", "Text", "Text", ModuleSettingKind.Text) { DefaultValue = "synthetic" }], new ModuleStorage(Path.Combine(root, "modules-data", "window-test")));
        bool widgetEnabled = true;
        int firstOrder = 1, secondOrder = 0;
        options.MiniApps.Enabled = false;
        host.ReconcileAsync([Def("window-test", c =>
        {
            c.Register<IModuleSettings>("settings", settings);
            c.Register<IModuleCommand>("first", new TestCommand("First command"));
            c.Register("first", new ModuleWidget("First", "First", "window-test:settings", () => widgetEnabled, enabled => widgetEnabled = enabled)
            { ReadOrder = () => firstOrder, MoveTo = position => firstOrder = position });
            c.Register("second", new ModuleWidget("Second", "Second", "window-test:settings", () => false, _ => { })
            { ReadOrder = () => secondOrder, MoveTo = position => secondOrder = position });
            return ValueTask.CompletedTask;
        }), Def("no-settings", c => { c.Register<IModuleCommand>("second", new TestCommand("Second command")); return ValueTask.CompletedTask; })]).GetAwaiter().GetResult();
        SettingsWindow? window = null;
        try
        {
            window = new SettingsWindow(app, SettingsWindow.ModulesPage); window.Show(); Pump();
            Check("production management page renders installed plugin search", Descendants(window).OfType<TextBox>().Any(t => AutomationProperties.GetName(t) == "搜索插件"));
            Check("settings navigation omits the retired input switcher",
                !Descendants(window).OfType<Button>().Any(b => AutomationProperties.GetAutomationId(b) == "settings-page-10"));
            window.ShowPage(10); Pump();
            Check("a saved input-switcher settings link opens General",
                (int)typeof(SettingsWindow).GetField("_page", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)! == 0);
            window.ShowPage(SettingsWindow.ModulesPage); Pump();
            Check("settings sidebar omits the retired mini-app entry", !Descendants(window).OfType<Button>().Any(b => AutomationProperties.GetAutomationId(b) == "settings-page-11"));
            window.ShowModuleSettings("window-test"); Pump();
            CheckBox[] ComponentSwitches() => Descendants(window).OfType<CheckBox>()
                .Where(c => AutomationProperties.GetAutomationId(c).StartsWith("widget-enable-", StringComparison.Ordinal)).ToArray();
            var components = ComponentSwitches();
            Check("plugin detail has one switch per component in saved order", components.Select(AutomationProperties.GetAutomationId)
                .SequenceEqual(["widget-enable-window-test:second", "widget-enable-window-test:first"]));
            Check("component settings remain accessible with the legacy mini-app preference off",
                Descendants(window).OfType<TextBox>().Any(t => t.Text == "synthetic"));
            if (components.Length == 2) { components[1].IsChecked = false; Pump(); }
            Check("component switch updates the plugin and hides its group when all linked widgets are off", !widgetEnabled
                && ComponentSwitches().Length == 2 && !Descendants(window).OfType<TextBox>().Any(t => t.Text == "synthetic"));
            if (ComponentSwitches().LastOrDefault() is { } firstSwitch) { firstSwitch.IsChecked = true; Pump(); }
            (firstOrder, secondOrder) = (0, 1);
            window.RefreshModules(); Pump();
            Check("plugin detail reflects component order changed by the plugin", ComponentSwitches().Select(AutomationProperties.GetAutomationId)
                .SequenceEqual(["widget-enable-window-test:first", "widget-enable-window-test:second"]));
            window.ShowPage(11); Pump();
            Check("old mini-app settings route now opens plugin management", Descendants(window).OfType<TextBox>().Any(t => AutomationProperties.GetName(t) == "搜索插件"));
            window.ShowModuleSettings("window-test:settings"); Pump();
            Check("plugin deep link reaches its detail rather than bouncing to management", Descendants(window).OfType<TextBox>().Any(t => t.Text == "synthetic"));
            window.ShowModuleSettings("no-settings"); Pump();
            Check("enabled plugin without settings still has a dedicated detail page", Descendants(window).OfType<TextBlock>().Any(t => t.Text.Contains("没有自定义设置", StringComparison.Ordinal)));
            window.ShowPage(SettingsWindow.HotkeysPage); Pump();
            var groups = Descendants(window).OfType<FrameworkElement>().Where(e => AutomationProperties.GetAutomationId(e).StartsWith("module-hotkeys-", StringComparison.Ordinal)).ToArray();
            Check("shortcut settings group each plugin's commands under its own name", groups.Length == 2 && groups.Any(g => AutomationProperties.GetName(g) == "window-test" && Descendants(g).OfType<TextBlock>().Any(t => t.Text == "First command")) && groups.Any(g => AutomationProperties.GetName(g) == "no-settings" && Descendants(g).OfType<TextBlock>().Any(t => t.Text == "Second command")));
            CheckUnifiedPagesWindow(app, host, window);
            options.Modules.Enabled = false; host.ReconcileAsync([]).GetAwaiter().GetResult(); window.ShowPage(SettingsWindow.ModulesPage); Pump();
            Check("system off hides runtime cards and exposes explicit maintenance", !Descendants(window).OfType<CheckBox>().Any(c => AutomationProperties.GetAutomationId(c).StartsWith("module-enable-", StringComparison.Ordinal)) && Descendants(window).OfType<Expander>().Any());
            CheckModuleLiveNotifications(app, root);
            var picture = new System.Windows.Shapes.Rectangle { Fill = new System.Windows.Media.VisualBrush(window.RootVisual) { Stretch = System.Windows.Media.Stretch.Fill } };
            Render(picture, new Size(960, 780), "management-off.png");
            foreach (string failure in Failures) Console.Error.WriteLine("FAIL: " + failure);
            Console.WriteLine($"Management window checks: {_checks}, failures: {Failures.Count}");
            return Failures.Count == 0 ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { window?.Close(); host.ReconcileAsync([]).GetAwaiter().GetResult(); app.Shutdown(); }
    }
}
