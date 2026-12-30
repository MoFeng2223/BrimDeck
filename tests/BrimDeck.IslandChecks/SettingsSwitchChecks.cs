using System.Diagnostics;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

// A real settings window with in-memory tools. A slow or failed write must leave the
// original switch, the other tools and the current page in place.
internal static partial class SettingsSwitchChecks
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(object owner, string key, object value) =>
        owner.GetType().GetField($"<{key}>k__BackingField", Fields)!.SetValue(owner, value);

    // lists: only the long lists (CheckLists), which are the last of the checks otherwise.
    public static int Run(bool lists = false)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var app = (App)RuntimeHelpers.GetUninitializedObject(typeof(App));
        var settings = new DeckSettings { AgentHarnessesFound = [.. AgentHarnesses.All.Select(h => h.Id)] };
        Set(app, "Settings", settings);
        Set(app, "Exiting", true);
        Set(app, "Displays", Array.Empty<BrimDeck.Native.DisplayInfo>());
        using var prices = new Pricing(System.IO.Path.Combine(AppContext.BaseDirectory, "empty-settings"));
        Set(app, "Prices", prices);
        Set(app, "Updates", new AppUpdates(new ThemeInteractionChecks.NoUpdates(), System.IO.Path.Combine(AppContext.BaseDirectory, "empty-settings")));
        var notices = (NoticeCenter)RuntimeHelpers.GetUninitializedObject(typeof(NoticeCenter));
        Set(app, "Store", new SettingsStore(System.IO.Path.Combine(AppContext.BaseDirectory, "empty-settings")));
        typeof(NoticeCenter).GetField("_app", Fields)!.SetValue(notices, app);
        Set(notices, "Icons", new NoticeIcons(Dispatcher.CurrentDispatcher, _ => Task.FromResult<byte[]?>(null), _ => false));
        Set(notices, "Hub", new BrimDeck.Core.Notices.NoticeHub());
        var banners = new NoBanners();
        Set(notices, "BannerRegistry", banners);
        Set(app, "Notices", notices);
        var window = new SettingsWindow(app)
        {
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -16000, Top = -16000, AgentBrimPresent = () => true, AgentWslDistros = () => [],
            SwitchOnQoderTokens = _ => { }, AppInstalled = _ => false, BrimOnPath = () => true
        };
        var states = new Dictionary<string, HookState>();
        int reads = 0, writes = 0;
        bool fail = false, partly = false, onUiThread = false;
        using var release = new ManualResetEventSlim();
        window.AgentHookState = h => { Interlocked.Increment(ref reads); return states.GetValueOrDefault(h.Id); };
        window.AgentHookChange = (h, on) =>
        {
            Interlocked.Increment(ref writes);
            onUiThread |= window.Dispatcher.CheckAccess();
            if (!onUiThread && !release.Wait(TimeSpan.FromSeconds(5))) return "timeout";
            // The first of two files was written, the second could not be.
            if (partly) { states[h.Id] = HookState.Outdated; return "test failure"; }
            if (fail) return "test failure";
            states[h.Id] = on ? HookState.Installed : HookState.Missing;
            return null;
        };
        // Leaves the page and opens it again, which reads the tools again.
        // The page before stays on screen, whole, until the new one has rows enough to take its place; the rows to wait for are the
        // new page's, so the page is complete first and the one before is gone.
        void Built(SettingsWindow of) => Until(() => !(bool)typeof(SettingsWindow).GetProperty("Building", Fields)!.GetValue(of)!);
        void Reopen() { window.Go(new(SettingsPage.General)); window.Go(new(SettingsPage.Agents)); Built(window); Made(); Pump(150); }
        // The table makes its rows a few at a time.
        string turnOn = Loc.T("开启 ", "Turn on ");
        void Made() => Until(() => Tree(window).OfType<CheckBox>().Count(b => b.IsVisible && AutomationProperties.GetName(b).StartsWith(turnOn, StringComparison.Ordinal)) == settings.AgentHarnessesFound.Count + settings.AgentWslFound.Count);
        try
        {
            if (lists) { window.Show(); CheckLists(app, window, banners); Console.WriteLine("PASS settings lists"); return 0; }
            window.Go(new(SettingsPage.Agents));
            window.Show();
            Made();
            Pump(250);
            var original = Tree(window).OfType<CheckBox>().ToArray();
            var toggle = original.Single(b => AutomationProperties.GetName(b).EndsWith(AgentHarnesses.Find("claude")!.Name, StringComparison.Ordinal));
            var shift = (TranslateTransform)toggle.Template.FindName("KnobShift", toggle);
            var samples = new HashSet<double>();
            shift.Changed += (_, _) => samples.Add(shift.X);
            // With the display off Windows draws only a few frames a second, too few to see a slide in.
            int frames = 0; EventHandler counted = (_, _) => frames++; CompositionTarget.Rendering += counted;
            int before = reads;
            var watch = Stopwatch.StartNew();
            toggle.IsChecked = true;
            watch.Stop();
            bool fast = FramePump.Every(1000d / 165) == 1;
            Pump(270); Until(() => shift.X == 16); CompositionTarget.Rendering -= counted;
            Console.WriteLine($"Tools {settings.AgentHarnessesFound.Count}, handler {watch.Elapsed.TotalMilliseconds:F2} ms, positions {samples.Count} in {frames} frames, other reads {reads - before}");
            Check(!onUiThread && writes == 1 && reads == before, "The write blocked input or reread the tools.");
            Check(shift.X == 16 && (!Soft.Enabled || frames < 8 || fast && samples.Count > 3), "The switch did not slide while the write was pending.");
            Check(FramePump.Every(1000d / 165) == 2, "The faster cadence did not end.");
            release.Set();
            Until(() => toggle.IsHitTestVisible);
            Check(reads == before + 1 && toggle.IsChecked == true, "Only the changed tool should be checked again.");
            Check(original.SequenceEqual(Tree(window).OfType<CheckBox>()), "The page replaced its switches.");
            fail = true;
            toggle.IsChecked = false;
            Until(() => toggle.IsHitTestVisible);
            Check(toggle.IsChecked == true && writes == 2, "Failure must restore the switch without a second write.");
            fail = false; partly = true;
            toggle.IsChecked = false;
            Until(() => toggle.IsHitTestVisible);
            Check(toggle.IsChecked == true && Tree(window).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == Loc.T("Hooks 只删除了一部分。请重试，或重新开启该工具。", "Only some of the hooks were removed. Try again, or turn the tool on again.")), "A tool changed in part does not say so.");
            partly = false; writes--;
            toggle.IsChecked = false;
            Until(() => toggle.IsHitTestVisible);
            Check(toggle.IsChecked == false && writes == 3 && toggle.IsLoaded, "Turn off did not keep the switch.");

            Button Action(string name) => Tree(window).OfType<Button>().Single(b => b.Content as string == name);
            void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            string updateAll = Loc.T("全部更新", "Update all");
            states["dsh"] = HookState.Outdated;
            Reopen();
            Click(Tree(window).OfType<Button>().Single(b => AutomationProperties.GetName(b) ==
                "DeepSeek Harness " + Loc.T("需要更新", "Needs update")));
            Pump(50);
            Click(Action(Loc.T("更新插件", "Update plugin")));
            Until(() => states["dsh"] == HookState.Installed && Tree(window).OfType<CheckBox>().All(b => b.IsHitTestVisible));
            Check(writes == 4, "The DeepSeek Harness update must only update its plugin.");
            states["opencode"] = states["commandcode"] = states["mimo"] = states["dsh"] = HookState.Outdated;
            settings.AgentHarnessesFound.Add(DesktopAgents.Doubao);
            window.DoubaoPluginState = () => HookState.Outdated;
            window.BrimFindable = () => true;
            Reopen();
            Click(Action(updateAll));
            Until(() => Tree(window).OfType<CheckBox>().All(b => b.IsHitTestVisible));
            Check(writes == 8 && Action(updateAll).Visibility == Visibility.Collapsed, $"Update all left {writes} writes, {Action(updateAll).Visibility}, {string.Join(", ",states.Where(s=>s.Value == HookState.Outdated).Select(s=>s.Key))}");
            Check(states.Values.All(s => s != HookState.Outdated) && !settings.AgentDesktopOn.Contains(DesktopAgents.Doubao),
                "Update all must refresh each outdated plugin once and leave disabled Doubao alone.");
            settings.AgentDesktopOn.Add(DesktopAgents.Doubao);
            settings.AgentHarnessesSeen.Add(DesktopAgents.Doubao);
            Reopen();
            Check(Action(updateAll).Visibility == Visibility.Visible && Tree(window).OfType<Button>().Any(b =>
                AutomationProperties.GetName(b) == DesktopAgents.Find(DesktopAgents.Doubao)!.Name + " " + Loc.T("需要更新", "Needs update")),
                "A previously connected but outdated Doubao plugin must offer both update actions.");
            window.DoubaoPluginState = () => HookState.Installed;
            Reopen();
            Check(Action(updateAll).Visibility == Visibility.Collapsed, "An up-to-date plugin still asks for an update.");

            settings.AgentWslFound = [new WslAgentEntry("claude", "TestDistro", "/home/test")];
            settings.NoticeWslDistros = ["TestDistro"];
            bool installed = false;
            window.AgentWslRunningDistros = () => Task.FromResult(new HashSet<string>());
            window.AgentWslBrimPresent = _ => true;
            window.AgentWslHookState = (_, _) => installed ? HookState.Installed : HookState.Missing;
            window.AgentWslHookChange = (_, _, on) => { installed = on; return null; };
            Reopen();
            var wsl = Tree(window).OfType<CheckBox>().Single(b => AutomationProperties.GetName(b).Contains("TestDistro"));
            int afterOpen = reads;
            wsl.IsChecked = true;
            Until(() => wsl.IsHitTestVisible);
            Check(wsl.IsLoaded && wsl.IsChecked == true && installed && reads == afterOpen, "WSL rebuilt the table or reread Windows tools.");
            wsl.IsChecked = false;
            Until(() => wsl.IsHitTestVisible);
            Check(wsl.IsLoaded && wsl.IsChecked == false && !installed, "WSL turn off did not keep the switch.");

            // Completion must not navigate back after the user has left the page.
            var pending = Tree(window).OfType<CheckBox>().First(b => AutomationProperties.GetName(b).EndsWith(AgentHarnesses.Find("claude")!.Name, StringComparison.Ordinal));
            release.Reset();
            pending.IsChecked = true;
            window.Go(new(SettingsPage.General));
            release.Set();
            Until(() => reads > afterOpen && !pending.IsLoaded);
            Pump(100);
            Check(!pending.IsLoaded && window.Place.Page == SettingsPage.General, "A late result reopened Agent settings.");

            // A change started in a window closed since shows in the next one, and what comes of it too.
            states["claude"] = HookState.Missing;
            Reopen(); release.Reset();
            CheckBox Claude(SettingsWindow of) => Tree(of).OfType<CheckBox>().First(b => AutomationProperties.GetName(b).EndsWith(AgentHarnesses.Find("claude")!.Name, StringComparison.Ordinal));
            Claude(window).IsChecked = true;
            var next = new SettingsWindow(app)
            {
                ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000,
                AgentBrimPresent = window.AgentBrimPresent, AgentWslDistros = window.AgentWslDistros, AgentHookState = window.AgentHookState, AgentHookChange = window.AgentHookChange,
                AgentWslRunningDistros = window.AgentWslRunningDistros, AppInstalled = window.AppInstalled, BrimOnPath = window.BrimOnPath, DoubaoPluginState = window.DoubaoPluginState, BrimFindable = window.BrimFindable
            };
            try
            {
                window.Go(new(SettingsPage.General)); next.Go(new(SettingsPage.Agents)); next.Show();
                Until(() => Tree(next).OfType<CheckBox>().Count(b => b.IsVisible && AutomationProperties.GetName(b).StartsWith(turnOn, StringComparison.Ordinal)) == settings.AgentHarnessesFound.Count + settings.AgentWslFound.Count); Pump(100);
                Check(Claude(next) is { IsChecked: true, IsHitTestVisible: false }, "A change under way does not show in the next window.");
                release.Set();
                Until(() => Claude(next).IsHitTestVisible);
                Check(Claude(next).IsChecked == true && states["claude"] == HookState.Installed, "The next window was not told of the change.");
                // Without brim.exe a tool can only be turned off.
                next.AgentBrimPresent = () => false;
                next.Go(new(SettingsPage.General)); next.Go(new(SettingsPage.Agents)); Built(next);
                Until(() => Tree(next).OfType<CheckBox>().Any(b => b.IsVisible && AutomationProperties.GetName(b).StartsWith(turnOn, StringComparison.Ordinal) && !b.IsEnabled));
                Check(Claude(next).IsEnabled && Tree(next).OfType<Button>().Single(b => b.Content as string == Loc.T("全部关闭", "Turn all off")).IsEnabled, "Without brim.exe the tools that are on cannot be turned off.");
                int written = writes;
                Claude(next).IsChecked = false;
                Until(() => writes > written && states["claude"] == HookState.Missing);
            }
            finally { release.Set(); next.Close(); }
            window.Go(new(SettingsPage.Agents)); Built(window); Pump(150);

            // With the feature off every device remembered is listed, whether or not it is connected.
            var read = (settings.DevicesPage, settings.NotchDevices, settings.CapsuleDevices); settings.DevicesPage = settings.NotchDevices = settings.CapsuleDevices = false;
            var rows = new StackPanel();
            var fill = typeof(SettingsWindow).GetMethod("FillDeviceRows", Fields)!;
            settings.DeviceChoices = [new DeviceChoice { Key = "test", Name = "Test" }];
            fill.Invoke(window, [rows]);
            var switches = Tree(rows).OfType<CheckBox>().ToArray();
            settings.DeviceChoices[0].Collapsed = false;
            fill.Invoke(window, [rows]);
            Check(switches.Length >= 2 && switches[0].IsChecked == false && switches.SequenceEqual(Tree(rows).OfType<CheckBox>()),
                "Updating a device switch replaced its row or missed the new value.");
            CheckManyDevices(window, settings);
            (settings.DevicesPage, settings.NotchDevices, settings.CapsuleDevices) = read;
            CheckPaceErase();
            CheckSyncNotSaved(app, settings);
            CheckNavigation(window);
            CheckMoments(window, settings);
            CheckSourcePick(app, window, settings);
            CheckStyles(window, settings);
            CheckBannerNotes(window);
            CheckPaused(app, notices, prices);
            CheckRestores(window);
            CheckRules();
            CheckFeatureOff(app, window, settings);
            CheckPlannerOff();
            CheckPlayers(window, settings);
            CheckDisplays(app, window, settings);
            CheckAddCity(window);
            CheckPlaces(window);
            CheckPriceSearch(window, prices);
            CheckCloudyError(app, window);
            // Last: it closes the window.
            CheckLists(app, window, banners);
            Console.WriteLine("PASS settings switches");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { release.Set(); window.Close(); }
    }

    // As many devices as can be remembered: made a few at a time, in order, and only a changed one is made again.
    private static void CheckManyDevices(SettingsWindow window, DeckSettings settings)
    {
        var fill = typeof(SettingsWindow).GetMethod("FillDeviceRows", Fields)!.CreateDelegate<Action<StackPanel>>(window);
        settings.DeviceChoices = [.. Enumerable.Range(0, DeviceLists.MaximumRemembered).Select(i => new DeviceChoice { Key = "d" + i, Name = "Device " + i })];
        var rows = new StackPanel();
        fill(rows);
        int first = rows.Children.Count;
        Check(first is > 0 and < DeviceLists.MaximumRemembered && rows.MinHeight > 0, $"The devices were not made a few at a time ({first}).");
        Until(() => rows.Children.Count == DeviceLists.MaximumRemembered);
        var before = rows.Children.OfType<Border>().ToArray();
        Check(before.Select(row => (string)row.Tag).SequenceEqual(settings.DeviceChoices.Select(device => device.Key)) && rows.MinHeight == 0, "The devices made later are out of order.");
        settings.DeviceChoices[3].Label = "Mine";
        (settings.DeviceChoices[0], settings.DeviceChoices[1]) = (settings.DeviceChoices[1], settings.DeviceChoices[0]);
        var watch = Stopwatch.StartNew(); fill(rows); watch.Stop();
        var after = rows.Children.OfType<Border>().ToArray();
        Check(after.Length == before.Length && after[0] == before[1] && after[1] == before[0] && after[3] != before[3] && after.Skip(4).SequenceEqual(before.Skip(4)), "Renaming a device made other rows again.");
        Console.WriteLine($"Devices: {first} at first, a change took {watch.Elapsed.TotalMilliseconds:F1} ms");
        settings.DeviceChoices = [];
        fill(rows);
        Check(rows.Children is [TextBlock], "Devices no longer remembered stayed listed.");
    }

    // The readings go only once their file is deleted.
    private static void CheckPaceErase()
    {
        string folder = System.IO.Directory.CreateTempSubdirectory("brim-pace-").FullName, file = System.IO.Path.Combine(folder, "device-battery-pace.json");
        try
        {
            var pace = new DeviceBatteryPace(); var now = DateTimeOffset.UtcNow;
            BrimDeck.Native.DeviceBatteryPaceStore.Start(folder);
            pace.Observe([new DeviceBattery("m", "Mouse", DeviceKind.Mouse, DeviceSource.Hid, 50)], now);
            BrimDeck.Native.DeviceBatteryPaceStore.Save(pace);
            string kept = System.IO.File.ReadAllText(file);
            bool erased;
            using (System.IO.File.Open(file, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read)) erased = BrimDeck.Native.DeviceBatteryPaceStore.Erase(pace);
            Check(!erased && System.IO.File.Exists(file) && pace.Serialize() == kept, "Readings whose file could not be deleted were reported as cleared.");
            Check(BrimDeck.Native.DeviceBatteryPaceStore.Erase(pace) && !System.IO.File.Exists(file) && pace.Serialize() != kept, "The readings were not cleared.");
        }
        finally { System.IO.Directory.Delete(folder, true); }
    }

    // A sign-out that cannot be written to the accounts file leaves the account listed, as it would be after a restart.
    private static void CheckSyncNotSaved(App app, DeckSettings settings)
    {
        string folder = System.IO.Directory.CreateTempSubdirectory("brim-sync-").FullName, blocker = System.IO.Path.Combine(folder, "clipboard-sync", "accounts.dat.tmp");
        // With the shelf and syncing off, a linked WeType asks its server for nothing.
        bool shelf = settings.ClipboardPage;
        settings.ClipboardPage = settings.WeTypeClipboardSync = settings.DoubaoClipboardSync = settings.LanClipboardSync = false;
        if (app.Lifetime is null) Set(app, "Lifetime", new CancellationTokenSource());
        using var service = new ClipboardSyncService(app, folder);
        try
        {
            service.Accounts.Doubao = new() { DeviceId = "1", DeviceName = "Test" };
            service.Accounts.WeType.Paired = true;
            service.Save();
            System.IO.Directory.CreateDirectory(blocker);
            foreach (bool doubao in new[] { true, false })
            {
                bool failed = false;
                var ending = service.DisconnectAsync(doubao);
                Until(() => ending.IsCompleted);
                try { ending.GetAwaiter().GetResult(); } catch (ClipboardSyncSaveException) { failed = true; }
                using var again = new ClipboardSyncService(app, folder);
                Check(failed && service.Connected(doubao) && again.Connected(doubao), "A connection whose end was not saved looks ended.");
            }
            var peer = new BrimDeck.Core.ClipboardSync.LanClipboardPeer("192.0.2.1", 1, [1], [2], null);
            var pairing = service.SetLanPeerAsync(peer); Until(() => pairing.IsCompleted);
            Check(pairing.Exception?.InnerException is ClipboardSyncSaveException && service.Accounts.Lan is null, "A pairing that was not saved holds until the next start.");
            System.IO.Directory.Delete(blocker);
            // Two changes at once: neither writes the file without the other's.
            var ended = service.DisconnectAsync(true); pairing = service.SetLanPeerAsync(peer);
            Until(() => ended.IsCompleted && pairing.IsCompleted);
            using var saved = new ClipboardSyncService(app, folder);
            Check(!service.Connected(true) && !saved.Connected(true) && saved.Connected(false), "Ending a connection again did not end it.");
            Check(service.Accounts.Lan == peer && saved.Accounts.Lan?.Address == peer.Address, "A change made while another was saved is lost.");
        }
        finally { settings.ClipboardPage = shelf; Pump(100); try { System.IO.Directory.Delete(folder, true); } catch (System.IO.IOException) { } }
    }

    // A Cloudy whose protocol BrimDeck does not know: its row tells why, and the music page, which shows MediaSessions.Error in
    // the lyrics' place, is told nothing. The socket stands in a folder of its own, away from a Cloudy that runs here.
    private static void CheckCloudyError(App app, SettingsWindow window)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("brim-cloudy-").FullName;
        var temp = Environment.GetEnvironmentVariable("TMP");
        MediaSessions media;
        Environment.SetEnvironmentVariable("TMP", folder);
        try { media = new MediaSessions(Dispatcher.CurrentDispatcher); }
        finally { Environment.SetEnvironmentVariable("TMP", temp); }
        using var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        server.Bind(new UnixDomainSocketEndPoint(System.IO.Path.Combine(folder, "cloudy-automation.sock")));
        server.Listen();
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await server.AcceptAsync();
                    using var reader = new System.IO.StreamReader(new NetworkStream(client));
                    if (await reader.ReadLineAsync() is not null)
                        await client.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":6,\"error\":\"unsupported protocol\"}\n"));
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
        });
        var raise = typeof(App).GetMethod("RaiseMediaChanged", Fields)!.CreateDelegate<Action>(app);
        media.Changed += raise;
        Set(app, "Media", media);
        try
        {
            // The row alone, followed as the page follows its players but without reading the files of those installed here.
            var followed = typeof(SettingsWindow).GetMethod("PlayersChanged", Fields)!.CreateDelegate<Action>(window);
            typeof(SettingsWindow).GetField("_playersWatched", Fields)!.SetValue(window, true); app.MediaChanged += followed;
            var row = (FrameworkElement)typeof(SettingsWindow).GetMethod("PlayerRow", Fields)!.Invoke(window, [MusicPlayerKind.Cloudy])!;
            ((Panel)typeof(SettingsWindow).GetField("_content", Fields)!.GetValue(window)!).Children.Add(row);
            Pump(50);
            TextBlock[] Notes() => [.. Tree(window).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0 && t.Text == media.CloudyError)];
            Check(media.CloudyError is null, "Cloudy reported an error with full control off.");
            media.CloudyFullControl = true;
            Until(() => Notes().Length == 1);
            Check(media.CloudyError!.Contains("BrimDeck") && media.Error is null, "Cloudy's error must be told in the settings alone.");
            string error = media.CloudyError!;
            media.CloudyFullControl = false;
            Until(() => !Tree(row).OfType<TextBlock>().Any(t => t.Text == error));
        }
        finally
        {
            media.Changed -= raise;
            typeof(App).GetField("<Media>k__BackingField", Fields)!.SetValue(app, null);
            media.Dispose(); server.Dispose();
            System.IO.Directory.Delete(folder, true);
        }
    }

    private static void CheckPriceSearch(SettingsWindow window, Pricing prices)
    {
        window.Go(new(SettingsPage.Usage, Sub: "prices"));
        // The rows are read off the UI thread and drawn a few at a time.
        Until(() => Tree(window).OfType<DataGrid>().SingleOrDefault() is { } shown && shown.Items.Count == prices.ModelCount);
        window.UpdateLayout();
        var table = Tree(window).OfType<DataGrid>().Single();
        var search = Tree(window).OfType<TextBox>().Single(b => AutomationProperties.GetName(b) == Loc.T("搜索模型", "Search models"));
        var first = table.ItemContainerGenerator.ContainerFromIndex(0);
        var model = prices.Models[^1].Model;
        void Flush() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        search.Text = "no match";
        search.Text = $"  {model.ToUpperInvariant()}  ";
        Check(table.Items.Count == prices.ModelCount, "Typing synchronously changed the price table.");
        Flush();
        Check(table.Items.Count == 1 && first is DataGridRow row && row == table.ItemContainerGenerator.ContainerFromIndex(0)
            && Tree(table.Columns[0].GetCellContent(row)!).OfType<TextBlock>().First().Text == model,
            "Price search rebuilt the row or did not show the last query.");
        search.Text = "no match";
        Flush();
        Check(table.Items.Count == 0, "A search without matches kept stale prices.");
        search.Clear();
        Flush();
        Check(table.Items.Count == prices.ModelCount, "Clearing the search did not restore all prices.");
    }

    // The list of pages: a page is opened once, only while it is still wanted, and what it reads never holds up the window.
    private static void CheckNavigation(SettingsWindow window)
    {
        var nav = (Panel)typeof(SettingsWindow).GetField("_navigation", Fields)!.GetValue(window)!;
        // Every page has a panel of its own.
        Panel Content() => (Panel)typeof(SettingsWindow).GetField("_content", Fields)!.GetValue(window)!;
        var buttons = Tree(nav).OfType<Button>().ToArray();
        Button Named(string name) => buttons.Single(b => AutomationProperties.GetName(b) == name);
        Button agents = Named(Loc.T("Agent", "Agents")), rules = Named(Loc.T("窗口行为", "Window behavior")), general = Named(Loc.T("常规", "General"));
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        int reads = 0;
        bool blocked = false;
        using var release = new ManualResetEventSlim();
        window.AgentHookState = _ =>
        {
            if (window.Dispatcher.CheckAccess()) blocked = true;
            Interlocked.Increment(ref reads);
            if (!blocked) release.Wait(TimeSpan.FromSeconds(5));
            return HookState.Missing;
        };
        try
        {
            Click(agents);
            Click(rules);
            Until(() => window.Place.Page == SettingsPage.Window);
            Check(reads == 0, "A superseded click built the Agent page.");
            Click(general);
            Until(() => window.Place.Page == SettingsPage.General);
            var initial = Content().Children[0];
            Click(general);
            Pump(50);
            Check(Content().Children[0] == initial, "The open page was rebuilt.");
            // The page opens while its reads are still under way.
            SettingsWindow.ForgetAgents();
            Click(agents);
            Until(() => window.Place.Page == SettingsPage.Agents && Volatile.Read(ref reads) > 0);
            string reading = Loc.T("正在读取…", "Reading…");
            // The rows come a few at a time after the page.
            Until(() => Tree(Content()).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == reading));
            Click(rules);
            Until(() => window.Place.Page == SettingsPage.Window);
            release.Set();
            Pump(150);
            Check(!blocked && window.Place.Page == SettingsPage.Window && buttons.Single(b => b.Tag is "Selected") == rules,
                "Agent reads blocked navigation or selected a page after leaving.");
            initial = Content().Children[0];
            window.Rebuild();
            // The new page's rows are made in a turn of their own, after the call.
            Until(() => !(bool)typeof(SettingsWindow).GetProperty("Building", Fields)!.GetValue(window)!);
            Check(Content().Children[0] != initial, "The old page survived settings invalidation.");
        }
        finally { release.Set(); window.AgentHookState = _ => HookState.Missing; }
    }

    // A moment's own look: its rows show once opened, their controls made then. Its value holds the whole look, so that restoring it,
    // and undoing that, brings back what its other rows set; a look that stays never ends up without an effect.
    // Another quota source chosen from the list: its name shows on the button at once and stays there while the page is made again, and
    // full garbage collections, held off meanwhile, are back afterwards.
    private static void CheckSourcePick(App app, SettingsWindow window, DeckSettings settings)
    {
        var latency = System.Runtime.GCSettings.LatencyMode; var change = window.SettingsChange; var place = window.Place;
        var held = settings.Copy(); var entry = new AppEntry { InstanceId = Guid.NewGuid(), QuotaSource = ProviderId.Codex, UsageSource = ProviderId.Codex };
        var column = held.AddColumn(entry); held.UsagePage = true; Set(app, "Settings", held);
        window.SettingsChange = (changed, _) => Set(app, "Settings", changed);
        try
        {
            bool Is(string name) => (bool)typeof(SettingsWindow).GetProperty(name, Fields)!.GetValue(window)!;
            Guid Account() => app.Settings.Column(column.Id)!.Accounts[0];
            Button Selector(string kind) => Tree(window).OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == kind + Account().ToString("N"));
            static string Shown(Button button) => Tree(button).OfType<TextBlock>().First(words => words.Text.Length > 0).Text;
            Button Pick(Button button, string name)
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
                var item = Tree(window).OfType<Button>().Single(b => AutomationProperties.GetName(b) == Loc.T("选择 ", "Select ") + name); item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); return item;
            }
            window.Go(new(SettingsPage.Usage, "apps", column.Id.ToString("N"))); Until(() => !Is("Building")); Pump(100);

            string claude = AppPresets.Name(ProviderId.Claude); var before = Selector("quota-"); var first = Account();
            // The page before, but for the button, stays as it was until the new one is in its place.
            var host = (PageHost)typeof(SettingsWindow).GetField("_host", Fields)!.GetValue(window)!; var old = host.Shown!;
            string Look() => string.Join('|', Tree(old).OfType<TextBlock>().Where(words => words.IsVisible && !before.IsAncestorOf(words)).Select(words => words.Text + "@" + words.TranslatePoint(new Point(), old).Y.ToString("0")));
            string stood = Look();
            var picked = Pick(before, claude);
            Check(Shown(before) == claude && Account() == first, "The source chosen does not show before the settings take it.");
            // Its surface lies in the layer over the page.
            DependencyObject list = picked; while (list is not null && VisualTreeHelper.GetParent(list) is not Canvas) list = VisualTreeHelper.GetParent(list);
            if (Soft.Enabled) Check(list is UIElement { Opacity: > 0 }, "The list went at once.");
            while (Account() == first) Pump(1);
            Check(list is null || !picked.IsLoaded || ((UIElement)list).Opacity == 0, "The settings changed while the list was still in view.");
            Until(() => Account() != first, 3000, 1);
            while (Is("Coming")) { window.UpdateLayout(); Check(Look() == stood, "The page before changed under the new settings before it went."); Check(Shown(before) == claude, "The button went back to the source before while the page was made again."); Pump(1); }
            Until(() => !Is("Building"));
            Check(!before.IsLoaded && Shown(Selector("quota-")) == claude && app.Settings.Entry(Account())!.QuotaSource == ProviderId.Claude, "The page does not show the source chosen.");

            // The usage source changes in place, and what changes it afterwards shows as well.
            string kimi = ProviderCatalog.UsageName(ProviderId.Kimi); var usage = Selector("usage-");
            Pick(usage, kimi); Check(Shown(usage) == kimi, "The usage source chosen does not show at once.");
            Until(() => app.Settings.Entry(Account())!.UsageSource == ProviderId.Kimi); Pump(50);
            var next = app.Settings.Copy(); next.Entry(Account())!.UsageSource = ProviderId.Codex; Set(app, "Settings", next); window.RefreshRows();
            Check(usage.IsLoaded && Shown(usage) == ProviderCatalog.UsageName(ProviderId.Codex), "The usage source keeps a choice that was changed since.");
            Until(() => System.Runtime.GCSettings.LatencyMode == latency);

            // Another page opened right after a choice: the choice counts, and that page stays.
            first = Account(); Pick(Selector("quota-"), AppPresets.Name(ProviderId.Codex)); window.Go(new(SettingsPage.General));
            Check(Account() != first && app.Settings.Entry(Account())!.QuotaSource == ProviderId.Codex, "A choice was lost as another page opened.");
            Until(() => !Is("Building")); Pump(300);
            Check(window.Place.Page == SettingsPage.General, "A choice led back from the page opened after it.");
        }
        finally { window.SettingsChange = change; Set(app, "Settings", settings); window.Go(place); Until(() => !(bool)typeof(SettingsWindow).GetProperty("Building", Fields)!.GetValue(window)!); Pump(100); }
    }

    private static void CheckMoments(SettingsWindow window, DeckSettings settings)
    {
        // A row out of sight is made when it first shows.
        FrameworkElement? Row(string id) => Tree(window).OfType<Border>().SingleOrDefault(b => AutomationProperties.GetAutomationId(b) == "row-" + id);
        bool Seen(string id) => Row(id)?.IsVisible == true;
        bool Made(string id) => Row(id) is { } row && Tree(row).OfType<RadioButton>().Any();
        window.Go(new(SettingsPage.Agents, "moments"));
        Until(() => Seen("mo.done.more") && Row("mo.question") is not null); Pump(100);
        Check(!Seen("mo.done.motion") && !Made("mo.done.motion"), "Closed rows built their controls.");
        var arrow = Tree(Row("mo.done.more")!).OfType<Button>().Single(b => b.IsVisible);
        arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(50);
        Check(Seen("mo.done.motion") && Made("mo.done.motion") && Seen("mo.done.sec") && !Seen("mo.done.stay") && !Made("mo.approval.motion"),
            "Opening a moment did not create its controls, or created another's.");
        arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(50);
        Check(!Seen("mo.done.motion"), "Closing a moment left its rows.");
        // An imported sound with a long name leaves the row's own name and the arrow their room.
        var look = settings.AgentStyles[0].Done.Look; string? sound = look.Sound;
        look.Sound = NoticeSounds.ForFile(NoticeSoundKind.Short, new string('W', 80) + ".mp3");
        window.RefreshRows(); window.UpdateLayout();
        var more = Row("mo.done.more")!; var title = Tree(more).OfType<TextBlock>().First(t => t.Text == Loc.T("效果", "Effect"));
        Check(title.ActualWidth >= title.DesiredSize.Width - 1 && title.ActualWidth > 0 && arrow.TranslatePoint(new Point(arrow.ActualWidth, 0), more).X <= more.ActualWidth && (arrow.ToolTip as string)?.Contains("WWW.mp3") == true,
            $"A long sound name pushed out the row's name or its arrow: {title.ActualWidth:0.#} of {title.DesiredSize.Width:0.#}, {arrow.TranslatePoint(new Point(arrow.ActualWidth, 0), more).X:0.#} of {more.ActualWidth:0.#}, {arrow.ToolTip}.");
        look.Sound = sound; window.RefreshRows(); window.UpdateLayout();
        Check(arrow.ToolTip is null, "A name that fits is told twice.");

        var rows = (Dictionary<string, RowSpec>)typeof(SettingsWindow).GetField("_rows", Fields)!.GetValue(window)!;
        var now = settings.Copy();
        AgentMomentLook Done() => now.AgentStyles[0].Done;
        object? Get(string id) => rows[id].Value!.Get(now);
        void Set(string id, object? value) => rows[id].Value!.Set(now, value);
        var standard = Get("mo.done");
        Set("mo.done.color", "#A88DEE");
        Set("mo.done", new SettingsWindow.MomentChoice(5, null));
        Check(Done() is { Show: AgentShow.Stay, Own: true, Look: { Sound: null, Color: "#A88DEE" } } && Equals(Get("mo.done.sound"), NoticeSounds.DefaultLoop), "Staying did not start from its own effect and sound, or lost the color.");
        Set("mo.done.light", false);
        Set("mo.done.motion", NoticeShapeMotion.None);
        Check(Done().Look.Light, "A staying look was left without an effect.");
        Set("mo.done.light", false);
        Check(Done().Look.EffectiveMotion == NoticeShapeMotion.Liquid, "A staying look was left without an effect.");
        var before = Get("mo.done");
        Check(!Equals(before, standard), "Another way of showing counts as the default.");
        // Turned from flashing with the rebound to staying, a look starts with that kind's own motion; told nothing of, it has none to set.
        Set("mo.done", standard); Set("mo.done.motion", NoticeShapeMotion.Rebound); Set("mo.done", new SettingsWindow.MomentChoice(5, null));
        Check(Done().Look.EffectiveMotion == NoticeShapeMotion.Liquid && rows["mo.done.more"].Shown!(now), "Staying kept the motion of the flash.");
        Set("mo.done", new SettingsWindow.MomentChoice(0, null));
        Check(!rows["mo.done.more"].Shown!(now), "A moment that does not show offers its effect.");
        Set("mo.done", standard);
        Check(Done() is { Show: AgentShow.Flash, Look: { Sound: "finish", Color: "#6CC892", Light: true } }, "The restore did not put the whole look back.");
        Set("mo.done", before);
        Check(Done() is { Show: AgentShow.Stay, Look: { Color: "#A88DEE", Light: false } }, "The restore was not undone.");
    }

    // Restoring covers every style of the agents' notices, whichever is shown, and a source's own looks put aside by it.
    private static void CheckStyles(SettingsWindow window, DeckSettings settings)
    {
        object? Call(string name, params object?[] args) => typeof(SettingsWindow).GetMethods(Fields).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(window, args);
        var styles = settings.AgentStyles; var apps = settings.NoticeApps;
        try
        {
            var other = AgentStyle.Default(); other.Id = "x"; other.Name = "Other"; other.Start.Show = AgentShow.None; other.Done.Look.Seconds = 8;
            settings.AgentStyles = [AgentStyle.Default(), other];
            var changed = ((IEnumerable<RowSpec>)Call("ChangedRows")!).ToList();
            Check(changed.Select(row => row.Id).Order().SequenceEqual(["mo.x.done.sec", "mo.x.start"]) && ((List<SettingsWindow.ResetLine>)Call("LinesOf", window.Plan(settings, changed, []), true)!).All(line => line.What.StartsWith("Other", StringComparison.Ordinal)),
                "Restoring the page leaves out a style that is not shown: " + string.Join(", ", changed.Select(row => row.Id)));
            foreach (var row in changed) row.Value!.Set(settings, window.DefaultIn(row, settings));
            Check(other is { Name: "Other", Start.Show: AgentShow.Text, Done.Look.Seconds: 3 } && !((IEnumerable<RowSpec>)Call("ChangedRows")!).Any(), "A style that is not shown was not restored.");

            settings.NoticeApps = [new() { Key = "windows:QQ", Name = "QQ", Styles = new DeckSettings().NoticeStyles.CopyForApp() }]; settings.Normalize();
            var rows = ((IEnumerable<RowSpec>)Call("Everything")!).Where(row => row.Id.StartsWith("na.windows:QQ.", StringComparison.Ordinal)).ToDictionary(row => row.Id["na.windows:QQ.".Length..]);
            rows["msg.Sec"].Value!.Set(settings, 8d);
            foreach (var row in rows.Values.Where(row => !RowValue.Same(row.Value!.Get(settings), window.DefaultIn(row, settings))).ToList()) row.Value!.Set(settings, window.DefaultIn(row, settings));
            Check(settings.NoticeRule("windows:QQ") is { Styles: null, SavedStyles: null }, "A restored source kept its own looks aside.");
            rows["own"].Value!.Set(settings, new SettingsWindow.OwnLooks(true)); rows["msg.Sec"].Value!.Set(settings, 8d); rows["own"].Value!.Set(settings, new SettingsWindow.OwnLooks(false));
            Check(settings.NoticeRule("windows:QQ")!.SavedStyles?.Flash.Seconds == 8, "Going back to the general looks lost the source's own.");
        }
        finally { settings.AgentStyles = styles; settings.NoticeApps = apps; }
    }

    // Two applications' banners changed one after the other: each says that Windows did not keep it.
    private static void CheckBannerNotes(SettingsWindow window)
    {
        var set = typeof(SettingsWindow).GetMethod("SetBanner", Fields)!;
        var notes = (Dictionary<string, string>)typeof(SettingsWindow).GetField("_bannerNotes", Fields)!.GetValue(window)!;
        set.Invoke(window, ["QQ", false]); set.Invoke(window, ["Other", false]);
        Until(() => notes.Count == 2);
        set.Invoke(window, ["QQ", true]);
        Until(() => !notes.ContainsKey("QQ")); Pump(100);
        Check(notes.Keys.SequenceEqual(["Other"]), "A later change left what came of the one before.");
    }

    // The agents' sessions go on and off with the notices.
    private static void CheckPaused(App app, NoticeCenter notices, Pricing prices)
    {
        var settings = app.Settings; bool page = settings.NoticesPage; var found = settings.AgentDesktopOn; settings.AgentDesktopOn = [];
        var agents = new AgentCenter(notices, prices);
        try
        {
            string Report(string id) => agents.Report(new() { Type = BrimDeck.Protocol.NoticeTypes.Agent, AppId = "test-tool", Session = id, State = "working", Title = "go" }).Result!;
            Check(Report("a") == BrimDeck.Protocol.NoticeResults.Accepted && agents.All.Single().State == AgentState.Working, "A session was not taken in.");
            settings.NoticesPage = false; agents.ApplyDesktopSettings();
            Check(!settings.NoticesEnabled && agents.All.Single().State == AgentState.Idle && Report("b") == BrimDeck.Protocol.NoticeResults.Rejected && agents.Count == 1, "Sessions are followed with the notices off.");
            settings.NoticesPage = true; agents.ApplyDesktopSettings();
            Check(Report("a") == BrimDeck.Protocol.NoticeResults.Accepted && agents.All.Single().State == AgentState.Working, "Sessions are not followed again with the notices back on.");
        }
        finally { settings.NoticesPage = page; settings.AgentDesktopOn = found; agents.Clear(); }
    }

    // A restore reaches every row's default, whatever the settings require of each other, and taking it back leaves nothing changed.
    private static void CheckRestores(SettingsWindow window)
    {
        var rows = ((Dictionary<string, RowSpec>)typeof(SettingsWindow).GetField("_rows", Fields)!.GetValue(window)!).Values.Where(row => row.Value is { Outside: false } && row.KeepReason is null && row.Id != "language").ToList();
        string[] Changed(DeckSettings s) => [.. rows.Where(row => !RowValue.Same(row.Value!.Get(s), window.DefaultIn(row, s))).Select(row => row.Id)];
        foreach (var ring in new[] { QuotaRingStyle.Single, QuotaRingStyle.None })
        {
            var full = new DeckSettings { Apps = [.. Enumerable.Range(0, 6).Select(_ => new AppEntry())], QuotaRingStyle = ring }; full.Normalize();
            var words = rows.Single(row => row.Id == "ringWords"); words.Value!.Set(full, window.DefaultIn(words, full));
            Check(!Changed(full).Except(["ringStyle"]).Any(), "Rows count as changed in new settings: " + string.Join(", ", Changed(full)));
        }

        // The clock changed under the dark theme, then another theme with a clock of its own.
        var before = new DeckSettings { ClockStyle = ClockStyle.Neon, ClockColor = ClockColor.Amber, Display = DisplayPlacement.Chosen, DisplayMonitors = [new("second", "Second")] };
        before.Normalize();
        PanelThemes.SwitchTheme(before, before.PanelTheme, null, "one-dark-pro", PanelThemes.Resolve(PanelThemes.BuiltIn("one-dark-pro")!));
        Check(!Changed(before).Contains("clockStyle") && !Changed(before).Contains("clockColor"), "The clock of the theme counts as changed.");
        before.ClockStyle = ClockStyle.Pixel;
        SettingsWindow.ResetPlan Restored(DeckSettings from, bool everything) => window.Plan(from, [.. rows.Where(row => Changed(from).Contains(row.Id))], rows, everything);
        string[] Differ(DeckSettings one, DeckSettings other) => [.. System.Text.Json.JsonSerializer.SerializeToNode(one)!.AsObject().Where(pair => !System.Text.Json.Nodes.JsonNode.DeepEquals(pair.Value, System.Text.Json.JsonSerializer.SerializeToNode(other)![pair.Key])).Select(pair => pair.Key)];
        var plan = Restored(before, everything: true); var after = plan.After;
        Check(plan.Themes, "What another theme keeps was not listed.");
        Check(after.PanelTheme == PanelThemes.Dark && after.ClockStyle == new DeckSettings().ClockStyle && Changed(after).Length == 0, "Restoring everything left changes: " + string.Join(", ", Changed(after)));
        string[] left = Differ(before, SettingsUndo.TakeBack(after, before, after, true));
        Check(left.Length == 0, "Taking a restore back left changes: " + string.Join(", ", left));

        // The words beside the quota rings are at their default without rings, and not at the one of the rings that come back.
        var bare = new DeckSettings { QuotaRingStyle = QuotaRingStyle.None, QuotaRingNames = true, QuotaRingFigures = true }; bare.Normalize();
        plan = Restored(bare, everything: false);
        Check(plan.Rows.Select(row => row.Id).SequenceEqual(["ringStyle", "ringWords"]) && Changed(plan.After).Length == 0, "The words beside the rings were left as they were without rings.");
        // Restoring one battery level moves the other, and both come back.
        var worn = new DeckSettings { DeviceLowPercent = 5, DeviceWarningPercent = 10 }; worn.Normalize();
        plan = window.Plan(worn, [rows.Single(row => row.Id == "devLow")], []);
        Check(plan.After.DeviceWarningPercent > plan.After.DeviceLowPercent && Differ(worn, SettingsUndo.TakeBack(plan.After, worn, plan.After, true)).Length == 0, "The warning level the critical one had moved did not come back.");
    }

    // Links, the way back and the tabs, used while a page is still being built; what the window said before its page was up; a new language.
    private static void CheckPlaces(SettingsWindow window)
    {
        T Field<T>(string name) => (T)typeof(SettingsWindow).GetField(name, Fields)!.GetValue(window)!;
        object? Call(string name, params object?[] args) => typeof(SettingsWindow).GetMethods(Fields).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(window, args);
        bool Building() => (bool)typeof(SettingsWindow).GetProperty("Building", Fields)!.GetValue(window)!;
        bool Coming() => (bool)typeof(SettingsWindow).GetProperty("Coming", Fields)!.GetValue(window)!;
        var settings = Field<App>("_app").Settings;
        void Settled() { Until(() => !Building()); Pump(60); }
        void Open(SettingsPlace place) { window.Go(place); Settled(); }
        double Top() => Field<ScrollViewer>("_scroll").VerticalOffset;
        bool InView(FrameworkElement element) { var scroll = Field<ScrollViewer>("_scroll"); double y = element.TranslatePoint(new Point(), scroll).Y; return y >= 0 && y < scroll.ViewportHeight; }

        Open(new(SettingsPage.Agents));
        var tools = Field<Dictionary<string, Border>>("_agentHosts");
        string last = tools.MaxBy(tool => tool.Value.TranslatePoint(new Point(), Field<ScrollViewer>("_scroll")).Y).Key;
        Open(new(SettingsPage.General));
        Call("RevealAgent", last); Settled();
        Check(InView(tools[last]) && Top() > 0, "A search for a tool did not reach it from another page.");
        Open(new(SettingsPage.Controls, Row: "hk.ClickThrough"));
        Check(InView((FrameworkElement)Tree(window).OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "row-hk.ClickThrough")), "A link to a row did not reach it.");

        // Back twice before the page in between is up: that page is still where it was left.
        Open(new(SettingsPage.General)); Open(new(SettingsPage.Window)); Open(new(SettingsPage.Controls));
        Field<ScrollViewer>("_scroll").ScrollToVerticalOffset(400); Pump(30);
        Call("Travel", -1); Call("Travel", -1); Settled(); Call("Travel", 1); Settled();
        Check(window.Place.Page == SettingsPage.Window && Top() == 0, "A page passed on the way back took the place of the one before it.");
        Call("Travel", 1); Settled();
        Check(window.Place.Page == SettingsPage.Controls && Math.Abs(Top() - 400) < 1, "The way forward did not lead back to where the page was left.");

        // A tab whose section is not made yet does not follow to the next page.
        string Last(SettingsPage page) => Field<Dictionary<SettingsPage, PageSpec>>("_pages")[page].Sections[^1].Id;
        window.Go(new(SettingsPage.Notices)); Until(() => !Coming()); Call("TabChosen", Last(SettingsPage.Notices));
        Open(new(SettingsPage.Controls, "gone")); Pump(500);
        Check(Top() == 0, "A tab chosen on the page before moved the next one.");

        // The last of several requests counts: a row and then a section of the page under way, and a tab further down and then the first.
        Open(new(SettingsPage.General)); window.Go(new(SettingsPage.Controls, Row: "hk.ReleaseMemory")); window.Go(new(SettingsPage.Controls, "mouse")); Settled();
        Check(window.Place.Section == "mouse", "An earlier link took the page away from the later one: " + window.Place);
        window.Go(new(SettingsPage.General)); window.Go(new(SettingsPage.Controls)); Until(() => !Coming()); Call("TabChosen", Last(SettingsPage.Controls));
        Call("TabChosen", Field<Dictionary<SettingsPage, PageSpec>>("_pages")[SettingsPage.Controls].Sections[0].Id); Settled(); Pump(500);
        Check(Top() == 0, "A tab chosen before the last one took the page along.");
        window.Go(new(SettingsPage.General)); window.Go(new(SettingsPage.Agents)); Until(() => !Coming()); Call("RevealAgent", last);
        Call("TabChosen", Field<Dictionary<SettingsPage, PageSpec>>("_pages")[SettingsPage.Agents].Sections[0].Id); Settled(); Pump(500);
        Check(Top() == 0, "A tool searched for before a tab was chosen took the page along.");
        // Built again before it has come up, the page still goes to the row asked for.
        Open(new(SettingsPage.General)); window.Go(new(SettingsPage.Controls, Row: "hk.ReleaseMemory")); Call("Rebuild"); Settled();
        Check(Top() > 0, "A page built again on its way up forgot the row it was opened for.");

        // Back from another place on the same page, and past a page below that is gone.
        Open(new(SettingsPage.General)); Open(new(SettingsPage.Window)); Open(new(SettingsPage.Window, Row: "window-capture"));
        Call("Travel", -1); Settled();
        Check(window.Place.Page == SettingsPage.Window && Top() == 0, "Going to a row of the same page left no way back.");
        settings.Apps = [new AppEntry()]; settings.Normalize(); string gone = settings.UsageColumns[0].Id.ToString("N");
        Open(new(SettingsPage.General)); Open(new(SettingsPage.Usage)); Open(new(SettingsPage.Usage, Sub: gone)); settings.Apps = []; settings.Normalize(); Open(new(SettingsPage.Usage)); Call("Travel", -1); Settled();
        Check(window.Place.Page == SettingsPage.General, "A removed page stayed on the way back: " + window.Place);
        Call("Travel", 1); Settled();
        Check(window.Place is { Page: SettingsPage.Usage, Sub: null }, "The way forward was lost with a removed page.");

        // A row that cannot be made leaves the others.
        var section = Field<Dictionary<SettingsPage, PageSpec>>("_pages")[SettingsPage.Controls].Sections[0]; int thrown = 0;
        section.Rows.Insert(0, new RowSpec("broken", "Broken") { Control = _ => throw new InvalidOperationException("broken") });
        void Caught(object sender, DispatcherUnhandledExceptionEventArgs e) { if (e.Exception.Message == "broken") { thrown++; e.Handled = true; } }
        window.Dispatcher.UnhandledException += Caught;
        try { Open(new(SettingsPage.Controls)); Pump(50); } finally { window.Dispatcher.UnhandledException -= Caught; section.Rows.RemoveAt(0); }
        Check(thrown == 1 && Field<System.Collections.IDictionary>("_drawn").Contains("hk.ReleaseMemory"), "A row that failed took the rest of the page along, or was not reported.");

        window.SaveStatus("test", true); window.Rebuild(); Settled();
        var status = Field<TextBlock>("_status");
        Check(status.Text == "test", "Building the page again cleared what the window said.");
        Open(new(SettingsPage.General));
        Check(status.Text.Length == 0, "What the window said over a page stayed after it was left.");

        bool english = Loc.IsEnglish; string id = ((IEnumerable<(string Id, string Title)>)Call("NoticeSourceSubs")!).First().Id;
        try
        {
            Loc.Use("zh-CN"); window.RebuildTheme(); Settled(); Open(new(SettingsPage.Notices, Sub: id));
            Loc.Use("en-US"); window.RebuildTheme(); Settled();
            var left = Tree(Field<StackPanel>("_content")).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Any(c => c is >= '\u4e00' and < '\ua000')).Select(t => t.Text).ToList();
            Check(window.Place.Sub == id && left.Count == 0, "A source's page kept the language before: " + string.Join(" / ", left));
        }
        finally { Loc.Use(english ? "en-US" : "zh-CN"); window.RebuildTheme(); Settled(); }
    }

    // When two values are the same, and when a feature counts as on.
    private static void CheckRules()
    {
        Check(RowValue.Same(new List<int> { 1, 2 }, new List<int> { 1, 2 }) && !RowValue.Same(new List<int> { 1, 2 }, new List<int> { 2, 1 }) && !RowValue.Same(null, new List<int>()), "Lists are not compared by what is in them.");
        Check(RowValue.Same((1, "a"), (1, "a")) && !RowValue.Same((1, "a"), (2, "a")), "Tuples are not compared by their fields.");
        // The features with their page on, or with only the parts given on the collapsed island.
        static bool On(SettingsPage page, bool panel, CompactPart? part = null, CompactStyle style = CompactStyle.Notch, IndicatorOpens opens = IndicatorOpens.Panel)
        {
            var s = new DeckSettings { Style = style, LineOpens = opens };
            foreach (var feature in Features.All) { feature.SetPart(s, feature.Part == part); feature.SetPanel?.Invoke(s, panel); }
            return Features.IsOn(s, page);
        }
        Check(On(SettingsPage.Monitor, true) && On(SettingsPage.Monitor, false, CompactPart.Monitor) && !On(SettingsPage.Monitor, false) && On(SettingsPage.Music, false, CompactPart.Equalizer), "A feature does not follow its switches.");
        Check(!On(SettingsPage.Planner, false, CompactPart.Agenda) && !On(SettingsPage.Shelf, false, CompactPart.Transfer), "A collapsed part that needs its page keeps the feature on without it.");
        Check(On(SettingsPage.Notices, false, CompactPart.Notices, CompactStyle.Line, IndicatorOpens.Notch) && !On(SettingsPage.Notices, false, CompactPart.Notices, CompactStyle.Line), "Notices count as on where nothing shows them.");
    }

    private static object? Call(SettingsWindow window, string name, params object?[] args) => typeof(SettingsWindow).GetMethod(name, Fields | BindingFlags.Static)!.Invoke(window, args);
    private static RowSpec Row(SettingsWindow window, string id) => ((Dictionary<string, RowSpec>)typeof(SettingsWindow).GetField("_rows", Fields)!.GetValue(window)!)[id];
    private static string? NeedOf(SettingsWindow window, string row) => ((RowNeed?)Call(window, "Blocked", Row(window, row), 0))?.Row;

    // The weather is located while it is on in a panel or in the profile in use, and what is under way ends once it is off.
    private static void CheckFeatureOff(App app, SettingsWindow window, DeckSettings settings)
    {
        var deck = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow)); typeof(MainWindow).GetField("_app", Fields)!.SetValue(deck, app); Set(app, "Deck", deck);
        typeof(App).GetField("_otherDecks", Fields)!.SetValue(app, new Dictionary<string, MainWindow>());
        bool Locates() => (bool)typeof(SettingsWindow).GetProperty("LocatesWeather", Fields)!.GetValue(window)!;
        var under = typeof(SettingsWindow).GetField("_weatherLocate", Fields)!; var weather = Features.All.Single(feature => feature.Part == CompactPart.Weather);
        using var stop = new CancellationTokenSource(); under.SetValue(window, stop);
        settings.WeatherPage = false; weather.SetPart(settings, true); Call(window, "FollowLocating");
        Check(Locates() && !stop.IsCancellationRequested, "The weather shown only while collapsed is not located.");
        weather.SetPart(settings, false); Call(window, "FollowLocating");
        Check(!Locates() && stop.IsCancellationRequested && under.GetValue(window) is null, "The weather is located although it is off.");
        settings.WeatherPage = true;
    }

    // To-dos of earlier days stay on their days while the planner is off, and move once it is on again.
    private static void CheckPlannerOff()
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("brim-planner-").FullName; var habits = AgendaCenter.Habits; var before = habits.AgendaLeftTodos;
        var today = new DateTime(2026, 12, 25, 9, 0, 0); bool on = false;
        using var center = new AgendaCenter(folder, Dispatcher.CurrentDispatcher) { Clock = () => today, Wanted = () => on };
        try
        {
            Until(() => center.ReadState is not null);
            DateOnly Day(int day) => new(2026, 12, day);
            string id = center.Book.AddTodo("寄合同", Day(25), today)!.Id; DateOnly? At() => center.Book.Todos.Single(todo => todo.Id == id).Day;
            habits.AgendaLeftTodos = AgendaLeftTodos.Move;
            today = today.AddDays(1); center.ApplySettings();
            Check(At() == Day(25), "A to-do was moved while the planner is off.");
            habits.AgendaLeftTodos = AgendaLeftTodos.Stay; on = true; center.ApplySettings();
            Check(At() == Day(25), "A to-do was moved although it is to stay.");
            habits.AgendaLeftTodos = AgendaLeftTodos.Move; on = false; today = today.AddDays(1); center.ApplySettings(); on = true; center.ApplySettings();
            Check(At() == Day(27), "A to-do was not moved once the planner was on again.");
        }
        finally { habits.AgendaLeftTodos = before; center.Dispose(); System.IO.Directory.Delete(folder, true); }
    }

    // Full control counts as changed once it is on, and the timing of the lyrics needs lyrics that show.
    private static void CheckPlayers(SettingsWindow window, DeckSettings settings)
    {
        settings.AppleMusicFullControl = settings.CloudyFullControl = settings.BodianFullControl = settings.NeteaseFullControl = settings.KugouFullControl = true;
        foreach (var player in new[] { "netease", "kugou", "applemusic", "cloudy", "bodian" })
            Check(Row(window, "fc.pl_" + player) is var row && row.Value!.Get(settings) is true && window.DefaultIn(row, settings) is false, "Full control has no default for " + player);
        settings.AppleMusicFullControl = settings.CloudyFullControl = settings.BodianFullControl = settings.NeteaseFullControl = settings.KugouFullControl = false;
        var was = (settings.MusicPage, settings.LyricsEnabled, settings.MusicText);
        (settings.MusicPage, settings.LyricsEnabled, settings.MusicText) = (true, false, CompactMusicText.Title);
        Check(NeedOf(window, "lead.pl_qqmusic") == "mpLyrics", "The timing of lyrics that do not show leads to " + NeedOf(window, "lead.pl_qqmusic"));
        settings.MusicPage = false; Check(NeedOf(window, "lead.pl_qqmusic") == "page.Music", "With the music page off, the timing leads elsewhere.");
        settings.MusicText = CompactMusicText.Lyrics; Check(Call(window, "Blocked", Row(window, "lead.pl_qqmusic"), 0) is null, "The timing of lyrics that show while collapsed cannot be changed.");
        (settings.MusicPage, settings.LyricsEnabled, settings.MusicText) = was;
    }

    // What the displays' rows say is where the panels are (DisplayLayout), with a chosen display gone too; and a profile fixed to the
    // only display left can be undone.
    private static void CheckDisplays(App app, SettingsWindow window, DeckSettings settings)
    {
        DisplayInfo a = new("a", "A", "", default, true, default), b = new("b", "B", "", default, false, default); var displays = app.Displays;
        try
        {
            string Says(string id) => (string)((SectionSpec)Call(window, "DisplaySection")!).Rows.Single(row => row.Id == "screen." + id).Value!.Get(settings)!;
            bool Told(string id) => ((SectionSpec)Call(window, "DisplaySection")!).Rows.Single(row => row.Id == "screen." + id).MessageNow!() is not null;
            settings.Display = DisplayPlacement.Chosen; Set(app, "Displays", new[] { a, b });
            settings.DisplayMonitors = [new("b", "B")];
            Check(Says("a") == "none" && Says("b") == "" && !Told("a"), "The chosen display's row is wrong.");
            settings.DisplayMonitors = [new("gone", "Gone")];
            Check(Says("a") == "" && Says("b") == "none" && Told("a") && !Told("b"), "With the chosen display gone, the primary one's row does not tell that the panel is there.");
            Set(app, "Displays", new[] { a });
            settings.DisplayMonitors = [new("a", "A")];
            Check(Call(window, "DisplaySection") is null, "One display with nothing set has a section.");
            var own = new DeckProfile { Name = "Own" }; settings.Profiles.Add(own); settings.DisplayMonitors = [new("a", "A") { Profile = own.Id }];
            Check(Says("a") == own.Id.ToString(), "The only display's own profile cannot be undone.");
        }
        finally { Set(app, "Displays", displays); settings.Profiles.Clear(); settings.Display = DisplayPlacement.Primary; settings.DisplayMonitors = []; }
    }

    // Places found for the words before cannot be chosen once the box says something else.
    private static void CheckAddCity(SettingsWindow window)
    {
        using var stop = new CancellationTokenSource(); var body = new StackPanel();
        var found = new PlaceAnswer(new PlaceResults([new Place("杭州市", ["浙江省"], "中国", PlaceKind.City, 30.27, 120.16, "101210101")], []), false);
        var box = (TextBox)Call(window, "FillAddCity", body, (Action)(() => { }), stop.Token, "杭州", found)!;
        try
        {
            var list = (StackPanel)body.Children.OfType<ScrollViewer>().Single().Content;
            bool Chosen() => list.IsHitTestVisible && ((Border)list.Children[0]).Background != Brushes.Transparent;
            bool first = Chosen(); box.Text = "杭州湾"; bool other = Chosen(); box.Text = "杭州"; bool back = Chosen();
            Check(first && !other && back, $"The place of the words before: chosen {first}, with other words {other}, with the same again {back}.");
        }
        // Before the search that follows the typing begins.
        finally { stop.Cancel(); }
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var item in Tree(VisualTreeHelper.GetChild(root, i))) yield return item;
    }

    private static void Check(bool ok, string error) { if (!ok) throw new InvalidOperationException(error); }
    // Windows' notification settings of a PC where nothing was changed.
    private sealed class NoBanners : BrimDeck.Core.Notices.IBannerRegistry
    {
        // How many times each application was asked about.
        public System.Collections.Concurrent.ConcurrentDictionary<string, int> Reads { get; } = new();
        public BrimDeck.Core.Notices.BannerReading Read(string appId) { Reads.AddOrUpdate(appId, 1, (_, count) => count + 1); return default; }
        public void Write(string appId, int? showBanner) { }
        public void WriteValue(string appId, BrimDeck.Core.Notices.BannerValue value) { }
        public void DeleteKeyIfEmpty(string appId) { }
    }

    private static void Until(Func<bool> done) => Until(done, 3000);
    private static void Until(Func<bool> done, int milliseconds, int every = 10)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.ElapsedMilliseconds < milliseconds) Pump(every);
        Check(done(), "Timed out waiting for the switch.");
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
