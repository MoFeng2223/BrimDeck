using System.IO;
using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Native;

namespace BrimDeck;

// The coding agents on this PC (the "Agent" page's table, SettingsAgents.Tools.cs): finds those installed and turns each on or
// off, which adds BrimDeck's hooks to its settings or takes them out again. Files are read and written away from the UI thread,
// and only the tools changed are read again.
public sealed partial class SettingsWindow
{
    // Why the last turning on (On) or off of a tool failed, by the tool's id, until the tool is turned on or off again or the tools
    // are looked for again. Partly: some of its files were changed all the same.
    private static readonly Dictionary<string, (bool On, string Reason, bool Partly)> s_agentProblems = new(StringComparer.Ordinal);
    // Set once the user looked for the tools while this window is open: the page then says what was found. The version counts the
    // lookups, as each builds the table again.
    private bool _agentsLooked;
    private int _agentsVersion;
    // Set while a background lookup runs (so WSL distros never block the UI thread); the one distribution looked in alone, if so.
    private bool _agentsLooking;
    private string? _agentsLookingDistro;
    // Process-level cache of last-known WSL hook states and brim-runtime presence (keyed by WslAgentEntry.Key),
    // so reopening Settings shows the last result without waking stopped WSL distributions.
    private static readonly Dictionary<string, HookState> s_agentWslStates = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, bool> s_agentWslHasBrim = new(StringComparer.Ordinal);
    // Per-window keys already probed (or confirmed stopped) so rebuilding the page never loops on stopped distros.
    private readonly HashSet<string> _agentWslChecked = new(StringComparer.Ordinal);
    private readonly HashSet<string> _agentWslStopped = new(StringComparer.Ordinal);
    // Per-target mutation versions and in-flight keys so stale background reads never overwrite user toggles and I/O stays off the UI thread.
    // Kept for the whole of BrimDeck: a change goes on after the window that started it is closed, and the next window shows it.
    private static readonly Dictionary<string, int> s_agentVersions = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, bool> s_agentBusy = new(StringComparer.Ordinal);
    // What is known of these tools changed: told to the window that has the page open too, where another one started the work.
    private static event Action<SettingsWindow, IReadOnlyList<string>>? AgentsChanged;
    // The tools whose row was made while a change or a reading of them was under way.
    private List<string> _agentsUnsettled = [];
    private readonly Dictionary<string, Action<bool>> _agentRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action> _agentPlaces = new(StringComparer.OrdinalIgnoreCase);
    private Action? _refreshAgentHead, _refreshAgentStyles;
    private readonly HashSet<string> _agentSeenRows = new(StringComparer.Ordinal);
    private int _agentOperation;

    private void WatchAgentChanges()
    {
        AgentsChanged -= ToldOfAgents; AgentsChanged += ToldOfAgents;
        // Settled since, before the page listened.
        var settled = AgentTargets().Where(target => StateOf(target) is not null).Select(target => target.Key).Append(DesktopAgents.Doubao);
        AgentsKnown([.. _agentsUnsettled.Intersect(settled).Where(key => !s_agentBusy.ContainsKey(key))]); _agentsUnsettled = [];
    }
    private void ToldOfAgents(SettingsWindow from, IReadOnlyList<string> keys) { if (from != this) AgentsKnown(keys); }
    private void TellAgents(IReadOnlyList<string> keys) { AgentsKnown(keys); AgentsChanged?.Invoke(this, keys); }
    private void AgentsKnown(IReadOnlyList<string> keys)
    {
        // What went wrong shows with its card open.
        foreach (string key in keys) if (s_agentProblems.ContainsKey(key) || s_agentHooks.TryGetValue(key, out var state) && state == HookState.Unreadable) _agentOpen.Add(key);
        if (keys.Count > 0) RefreshAgentRows(keys);
    }

    // The page is left: a result that comes later changes what is known of the tool and nothing on screen.
    private void ClearAgentRows()
    {
        AgentsChanged -= ToldOfAgents;
        _agentOperation++; _agentMaking++; _agentsToMake.Clear();
        _agentRows.Clear(); _agentHosts.Clear(); _agentPlaces.Clear(); _agentSeenRows.Clear(); _agentGrids.Clear(); _agentOpen.Clear();
        _refreshAgentHead = _refreshAgentStyles = null;
    }

    private void RefreshAgentRows(IEnumerable<string> keys)
    {
        if (_at.Page != SettingsPage.Agents) return;
        using (OwnFonts())
        {
            foreach (string key in keys)
                if (_agentRows.TryGetValue(key, out var refresh)) refresh(true);
            foreach (var place in _agentPlaces.Values) place();
            _refreshAgentHead?.Invoke();
            _refreshAgentStyles?.Invoke();
        }
    }
    private bool _agentWslStatesLoading;

    // A Windows or WSL tool row in the "Agent" table.
    private sealed record AgentTarget(AgentHarness Harness, WslAgentEntry? Wsl)
    {
        public string Key => Wsl is null ? Harness.Id : Wsl.Key;
        public string SeenKey => Wsl is null ? Harness.Id : WslAgentHarnesses.SeenKey(Wsl.Distro, Harness.Id);
        public bool IsWsl => Wsl is not null;
        // Qoder's step is for the token switch, a Windows user variable that Qoder in WSL never sees (SwitchOnQoderTokens).
        public IReadOnlyList<Func<string>> Steps => Wsl is not null && Harness.Id is "qoder" or "qoder-cn" ? [] : Harness.Steps;
        public bool NeedsWslNotices(DeckSettings settings)
            => Wsl is not null && !settings.NoticeWslDistros.Contains(Wsl.Distro, StringComparer.OrdinalIgnoreCase);
    }

    // brim.exe beside BrimDeck (or the development router BRIMDECK_HOOK_BRIM names), as the hooks run it; the hooks need it, so
    // without it nothing can be turned on.
    private static string BrimFile => BrimCommand.HookFile;

    // Whether each tool's hooks are in place, whether brim.exe is there, and the change of a tool's hooks (on: install; null when
    // done, else why not). The rendering of this page for checking puts its own in their place, so that no file is read or written.
    internal Func<AgentHarness, HookState> AgentHookState = harness => AgentHookFiles.State(harness, AgentPaths.Current(), BrimFile);
    internal Func<bool> AgentBrimPresent = () => File.Exists(BrimFile);
    internal Func<AgentHarness, bool, string?> AgentHookChange = (harness, on)
        => on ? AgentHookFiles.Install(harness, AgentPaths.Current(), BrimFile) : AgentHookFiles.Uninstall(harness, AgentPaths.Current());
    internal Func<IReadOnlyList<string>> AgentWslDistros = WslLocations.Distributions;
    internal Func<Task<HashSet<string>>> AgentWslRunningDistros = () => WslNoticeBridge.RunningDistributionsAsync(CancellationToken.None, anyWsl1: true);
    internal Func<IReadOnlyList<string>, List<WslAgentEntry>> AgentWslDiscover = distros => WslAgentHarnesses.Discover(distros);
    internal Func<WslAgentEntry, AgentHarness, HookState> AgentWslHookState = (entry, harness) => WslAgentHarnesses.State(entry, harness);
    internal Func<WslAgentEntry, bool> AgentWslBrimPresent = entry => entry.HasBrimRuntime();
    internal Func<WslAgentEntry, AgentHarness, bool, string?> AgentWslHookChange = (entry, harness, on)
        => on ? WslAgentHarnesses.Install(entry, harness) : WslAgentHarnesses.Uninstall(entry, harness);

    // What the tools' files, the registry and brim's folder say, read away from the UI thread each time the page is built, and kept
    // while BrimDeck runs: the page opens at once with what was known last, and a tool not read yet says so in its row.
    private sealed record AgentPlaces(bool Brim, string Program, bool Findable, IReadOnlyList<string> Distros);
    private sealed record AgentFacts(Dictionary<string, HookState> Hooks, HookState? Doubao, AgentPlaces Places);
    private static readonly Dictionary<string, HookState> s_agentHooks = new(StringComparer.Ordinal);
    private static HookState? s_doubaoState;
    private static AgentPlaces? s_agentPlaces;
    private int _agentReading;
    // Set while the table is built again for what was just read.
    private bool _agentFactsFresh;
    internal static void ForgetAgents() { s_agentHooks.Clear(); s_agentWslStates.Clear(); s_agentWslHasBrim.Clear(); s_doubaoState = null; s_agentPlaces = null; s_agentProblems.Clear(); s_agentVersions.Clear(); s_agentBusy.Clear(); }

    // null: not read yet.
    private HookState? StateOf(AgentTarget target) => target.IsWsl
        ? s_agentWslStates.TryGetValue(target.Key, out var known) ? known : _agentWslChecked.Contains(target.Key) ? HookState.Missing : null
        : s_agentHooks.TryGetValue(target.Key, out var state) ? state : null;

    private AgentFacts ReadFacts(IReadOnlyList<AgentHarness> tools, bool doubao)
    {
        HookState Try(Func<HookState> read)
        {
            try { return read(); }
            catch (Exception) { return HookState.Unreadable; }
        }
        var states = new Dictionary<string, HookState>(StringComparer.Ordinal);
        foreach (var tool in tools) states[tool.Id] = Try(() => AgentHookState(tool));
        bool brim = AgentBrimPresent();
        return new(states, doubao ? Try(DoubaoPluginState) : null, new(brim, brim ? BrimFile : "brim.exe", BrimFindable(), AgentWslDistros()));
    }
    private static bool DoubaoBusy => s_doubaoInstall is DoubaoInstall.Installing or DoubaoInstall.Updating;

    // Reads the listed tools in Windows and, where their distribution runs, those in WSL.
    private async void ReadAgents(List<AgentTarget> targets, IReadOnlyList<DesktopAgent> desktop)
    {
        int reading = ++_agentReading; var versions = new Dictionary<string, int>(s_agentVersions, StringComparer.Ordinal);
        var unread = targets.Where(target => target.IsWsl && !_agentWslChecked.Contains(target.Key) && !s_agentBusy.ContainsKey(target.Key)).ToList();
        if (unread.Count > 0 && !_agentWslStatesLoading) LoadWslAgentStates(unread);
        AgentHarness[] tools = [.. targets.Where(target => !target.IsWsl && !s_agentBusy.ContainsKey(target.Key)).Select(target => target.Harness)];
        bool doubao = desktop.Any(tool => tool.Id == DesktopAgents.Doubao) && !DoubaoBusy;
        var facts = await Task.Run(() => ReadFacts(tools, doubao));
        if (reading == _agentReading) TakeFacts(facts, versions);
    }

    // Keeps what was read of the tools not changed meanwhile, and brings their rows up to date.
    private void TakeFacts(AgentFacts facts, Dictionary<string, int> versions)
    {
        bool Untouched(string key) => !s_agentBusy.ContainsKey(key) && s_agentVersions.GetValueOrDefault(key) == versions.GetValueOrDefault(key);
        var changed = new List<string>();
        foreach (var (key, state) in facts.Hooks)
        {
            if (!Untouched(key)) continue;
            // Put right meanwhile, by hand or by the tool itself.
            bool mended = s_agentProblems.TryGetValue(key, out var problem) && state == (problem.On ? HookState.Installed : HookState.Missing) && s_agentProblems.Remove(key);
            if (!mended && s_agentHooks.TryGetValue(key, out var before) && before == state) continue;
            s_agentHooks[key] = state; changed.Add(key);
        }
        if (s_agentPlaces?.Findable != facts.Places.Findable) changed.Add(DesktopAgents.Doubao);
        s_agentPlaces = facts.Places;
        if (facts.Doubao is { } plugin && !DoubaoBusy && Untouched(DesktopAgents.Doubao) && s_doubaoState != plugin) { s_doubaoState = plugin; changed.Add(DesktopAgents.Doubao); }
        TellAgents(changed);
        if (_at.Page != SettingsPage.Agents || _agentRows.Count == 0 && HasAgents) return;
        _agentFactsFresh = true;
        try { RefreshRows(); } finally { _agentFactsFresh = false; }
    }

    private bool HasAgents => S.AgentHarnessesFound.Count > 0 || S.AgentWslFound.Count > 0;
    // The tools found, in Windows and in WSL, and the desktop clients.
    private List<AgentTarget> AgentTargets() =>
    [
        .. S.AgentHarnessesFound.Select(AgentHarnesses.Find).OfType<AgentHarness>().Select(harness => new AgentTarget(harness, null)),
        .. S.AgentWslFound.Select(entry => (Entry: entry, Harness: AgentHarnesses.Find(entry.HarnessId))).Where(found => found.Harness is not null).Select(found => new AgentTarget(found.Harness!, found.Entry))
    ];
    private List<DesktopAgent> DesktopTools() => [.. S.AgentHarnessesFound.Select(DesktopAgents.Find).OfType<DesktopAgent>()];
    // Those turned on, each once, in the catalog's order.
    private List<IAgentTool> ActiveAgents() =>
    [
        .. AgentTargets().Where(target => IsOn(StateOf(target))).Select(target => (IAgentTool)target.Harness).DistinctBy(tool => tool.Id),
        .. DesktopTools().Where(tool => S.AgentDesktopOn.Contains(tool.Id))
    ];

    // What the table is built for: it is built again when this changes, not when a tool is turned on or off. A list the user is
    // choosing from stays until it closes (WatchAgents).
    private string _agentTableKey = "";
    private object AgentTableKey()
    {
        if (_shownPopups.Count > 0 && _agentRows.Count > 0) return _agentTableKey;
        return _agentTableKey = string.Join('|', [_agentsVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), s_agentPlaces?.Brim == false ? "none" : "", .. s_agentPlaces?.Distros ?? [], "tools", .. S.AgentHarnessesFound, "wsl", .. S.AgentWslFound.Select(entry => entry.Key)]);
    }

    // Probes only currently running WSL distributions on page open so stopped distributions are never woken by
    // \\wsl.localhost access; stopped distributions keep their last cached state until the user clicks Look again or toggles them.
    private void LoadWslAgentStates(List<AgentTarget> targets)
    {
        _agentWslStatesLoading = true;
        var getRunning = AgentWslRunningDistros;
        var checkState = AgentWslHookState;
        var checkBrim = AgentWslBrimPresent;
        var versions = targets.ToDictionary(t => t.Key, t => s_agentVersions.GetValueOrDefault(t.Key), StringComparer.Ordinal);
        Task.Run(async () =>
        {
            var running = await getRunning();
            var runningKeys = WslAgentHarnesses.RunningEntries(targets.Select(t => t.Wsl!), running)
                .Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
            var results = new List<(string Key, bool Running, HookState State, bool HasBrim)>(targets.Count);
            foreach (var t in targets)
            {
                if (!runningKeys.Contains(t.Key))
                {
                    results.Add((t.Key, false, default, default));
                    continue;
                }
                results.Add((t.Key, true, checkState(t.Wsl!, t.Harness), checkBrim(t.Wsl!)));
            }
            return results;
        })
            .ContinueWith(task => Dispatcher.BeginInvoke(() =>
            {
                _agentWslStatesLoading = false;
                if (!task.IsCompletedSuccessfully) { foreach (var target in targets) _agentWslChecked.Add(target.Key); RefreshAgentRows(targets.Select(target => target.Key)); return; }
                var changed = new List<string>();
                foreach (var (key, isRunning, state, hasBrim) in task.Result)
                {
                    if (_agentWslChecked.Add(key)) changed.Add(key);
                    if (s_agentBusy.ContainsKey(key) || s_agentVersions.GetValueOrDefault(key) != versions[key]) continue;
                    if (!isRunning)
                    {
                        if (_agentWslStopped.Add(key)) changed.Add(key);
                        continue;
                    }
                    if (_agentWslStopped.Remove(key) || !s_agentWslStates.TryGetValue(key, out var prev) || prev != state ||
                        !s_agentWslHasBrim.TryGetValue(key, out var prevBrim) || prevBrim != hasBrim) changed.Add(key);
                    s_agentWslStates[key] = state;
                    s_agentWslHasBrim[key] = hasBrim;
                }
                if (changed.Count > 0) RefreshAgentRows(changed.Distinct());
            }), TaskScheduler.Default);
    }

    // Each name kept on one line where the list wraps ("TRAE CN" broke after "TRAE").
    private static string SupportedAgents() => AgentNames(AgentHarnesses.All.Select(h => h.Name).Concat(DesktopAgents.All.Select(tool => tool.Name)));

    // The tools found but not supported: they are not listed, and are named here. Why each is not is in docs/agents.md.
    private static string UnsupportedAgents() => Loc.T("QwenWork 国际版", "QwenWork (international)");

    private static string AgentNames(IEnumerable<string> names) => string.Join(Loc.T("、", ", "), names.Select(name => name.Replace(' ', ' ')));

    // Looks for the tools by their settings folders and program locations, and lists those found: in Windows and in each WSL
    // distribution whose notices are on (reading one starts it, and only those can pass a session on), or in the one distribution
    // only, whose list alone is then replaced.
    private void FindAgents(string? only = null)
    {
        if (_agentsLooking) return;
        _agentsLooking = true;
        _agentsLookingDistro = only;
        IReadOnlyList<string> enabledDistros = only is null ? [.. S.NoticeWslDistros] : [only];
        var listDistros = AgentWslDistros;
        var discoverWsl = AgentWslDiscover;
        var checkWslState = AgentWslHookState;
        var checkWslBrim = AgentWslBrimPresent;
        var startVersions = new Dictionary<string, int>(s_agentVersions, StringComparer.Ordinal);
        if (_at.Page == SettingsPage.Agents) RefreshRows();

        Task.Run(() =>
        {
            var running = new DesktopDataDirectories();
            var paths = AgentPaths.Current() with { AppData = running.Find };
            var winFound = only is not null ? null
                : AgentHarnesses.All.Where(h => AgentHarnesses.Detected(h, paths, p => File.Exists(p) || Directory.Exists(p), running.Find)).Select(h => h.Id)
                    .Concat(DesktopAgents.All.Where(tool => DesktopAgents.Detected(tool, paths)).Select(tool => tool.Id)).ToList();
            var targetDistros = WslAgentHarnesses.TargetDistributions(listDistros(), enabledDistros);
            var wslFound = targetDistros.Count > 0 ? discoverWsl(targetDistros) : [];
            var wslStates = new Dictionary<string, HookState>(StringComparer.Ordinal);
            var wslBrims = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var entry in wslFound)
                if (AgentHarnesses.Find(entry.HarnessId) is { } h)
                {
                    wslStates[entry.Key] = checkWslState(entry, h);
                    wslBrims[entry.Key] = checkWslBrim(entry);
                }
            var read = winFound is null ? null : ReadFacts([.. winFound.Select(AgentHarnesses.Find).OfType<AgentHarness>()], winFound.Contains(DesktopAgents.Doubao));
            return (winFound, wslFound, wslStates, wslBrims, read);
        }).ContinueWith(task => Dispatcher.BeginInvoke(() =>
        {
            _agentsLooking = false;
            _agentsLookingDistro = null;
            if (!task.IsCompletedSuccessfully)
            {
                if (_at.Page == SettingsPage.Agents) { RefreshRows(); Toast(Loc.T("查找没有完成，请重试", "The lookup did not finish; try again")); }
                return;
            }
            var (winFound, wslFound, wslStates, wslBrims, read) = task.Result;
            _agentsLooked = true; _agentsVersion++;
            bool Untouched(string key) => !s_agentBusy.ContainsKey(key) && s_agentVersions.GetValueOrDefault(key) == startVersions.GetValueOrDefault(key);
            // Looking in one distribution keeps what the others had.
            bool Kept(string distro) => only is not null && !string.Equals(distro, only, StringComparison.OrdinalIgnoreCase);
            wslFound = [.. S.AgentWslFound.Where(e => Kept(e.Distro)), .. wslFound];
            var keptKeys = wslFound.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var oldKey in s_agentWslStates.Keys.Where(k => !keptKeys.Contains(k)).ToList())
            { s_agentWslStates.Remove(oldKey); s_agentWslHasBrim.Remove(oldKey); }
            bool Redone(string key) => S.AgentWslFound.FirstOrDefault(e => e.Key == key) is not { } entry || !Kept(entry.Distro);
            _agentWslChecked.RemoveWhere(Redone);
            _agentWslStopped.RemoveWhere(Redone);
            foreach (var (key, state) in wslStates)
            {
                _agentWslChecked.Add(key);
                if (!Untouched(key)) continue;
                s_agentWslStates[key] = state;
                s_agentWslHasBrim[key] = wslBrims.GetValueOrDefault(key);
                s_agentProblems.Remove(key);
            }
            winFound ??= [.. S.AgentHarnessesFound];
            foreach (var winId in winFound) s_agentProblems.Remove(winId);
            _agentOpen.Clear();
            bool here = _at.Page == SettingsPage.Agents; int before = S.AgentHarnessesFound.Count + S.AgentWslFound.Count;
            int added = winFound.Except(S.AgentHarnessesFound).Count() + wslFound.Select(entry => entry.Key).Except(S.AgentWslFound.Select(entry => entry.Key)).Count();
            _agentFactsFresh = true;
            try
            {
                Change(s => { s.AgentHarnessesFound = winFound; s.AgentWslFound = wslFound; });
                if (read is not null) { _agentReading++; TakeFacts(read, startVersions); }
            }
            finally { _agentFactsFresh = false; }
            if (!here) return;
            int count = winFound.Count + wslFound.Count;
            Toast(added > 0 ? before == 0 ? Loc.T($"找到 {count} 个工具", Loc.Count(count, "tool found", "tools found")) : Loc.T($"发现 {added} 个新的工具", Loc.Count(added, "new tool found", "new tools found"))
                : count == 0 ? Loc.T("没有找到支持的工具", "No supported tool was found") : Loc.T("已重新查找，没有发现新的工具", "Looked again; no new tool was found"));
        }), TaskScheduler.Default);
    }

    // Separate Windows and WSL work so a sleeping distribution cannot delay a local tool.
    // Only the affected tools are read back. The switch stays in its row while the file is written.
    private void TurnAgents(IEnumerable<AgentTarget> targets, bool on, bool one = false)
    {
        var list = targets.Where(t => s_agentBusy.TryAdd(t.Key, on)).ToList();
        if (list.Count == 0) return;
        int operation = ++_agentOperation;
        foreach (var target in list)
        {
            s_agentProblems.Remove(target.Key);
            _agentOpen.Remove(target.Key);
            s_agentVersions[target.Key] = s_agentVersions.GetValueOrDefault(target.Key) + 1;
        }
        RefreshAgentRows(list.Select(t => t.Key));
        foreach (var batch in list.GroupBy(t => t.IsWsl)) ChangeHooks([.. batch], on, one, operation);
    }

    // State: what the files say afterwards, whether or not all of them could be changed; null when they could not be read either.
    private sealed record HookResult(AgentTarget Target, HookState? State, bool HasBrim, bool StartTokens, string? Error);

    private HookResult ChangeHook(AgentTarget target, bool on)
    {
        var harness = target.Harness; var entry = target.Wsl; string? failed; bool tokens = false;
        try
        {
            tokens = on && entry is null && (harness.Id is "qoder" or "qoder-cn") && !IsOn(AgentHookState(harness));
            failed = entry is null ? AgentHookChange(harness, on) : AgentWslHookChange(entry, harness, on);
        }
        catch (Exception ex) { failed = ex.Message; }
        // A tool's files are changed one after another: those before the one that failed stay changed.
        try
        {
            var state = entry is null ? AgentHookState(harness) : AgentWslHookState(entry, harness);
            // Files held by another program or a distribution that does not answer say nothing new.
            if (failed is not null && state == HookState.Unreadable) return new(target, null, false, false, failed);
            return new(target, state, entry is not null && AgentWslBrimPresent(entry), tokens, failed);
        }
        catch (Exception ex) { return new(target, null, false, false, failed ?? ex.Message); }
    }

    private async void ChangeHooks(List<AgentTarget> batch, bool on, bool one, int operation)
    {
        var results = await Task.Run(() => batch.Select(t => ChangeHook(t, on)).ToList());
        var tokens = new List<string>();
        foreach (var result in results)
        {
            var target = result.Target;
            string key = target.Key;
            s_agentBusy.Remove(key);
            s_agentVersions[key] = s_agentVersions.GetValueOrDefault(key) + 1;
            var before = StateOf(target);
            if (result.State is { } state)
            {
                if (target.IsWsl)
                {
                    s_agentWslStates[key] = state;
                    s_agentWslHasBrim[key] = result.HasBrim;
                    _agentWslChecked.Add(key);
                    _agentWslStopped.Remove(key);
                }
                else s_agentHooks[key] = state;
            }
            if (result.Error is { } reason) { s_agentProblems[key] = (on, reason, result.State == HookState.Outdated && before != HookState.Outdated); continue; }
            if (result.StartTokens) tokens.Add(target.Harness.Id);
            if (S.AgentHarnessesSeen.Contains(target.SeenKey)) _app.ForgetAgentReport(target.SeenKey);
            if (one && on && operation == _agentOperation &&
                (target.Steps.Count > 0 || target.IsWsl && !result.HasBrim && !target.NeedsWslNotices(S)))
                _agentOpen.Add(key);
        }
        if (tokens.Count > 0) SwitchOnQoderTokens(tokens);
        TellAgents([.. batch.Select(t => t.Key)]);
    }

    private void EnableWslDistro(string distro)
    {
        foreach (var entry in S.AgentWslFound.Where(e => string.Equals(e.Distro, distro, StringComparison.OrdinalIgnoreCase)))
        {
            s_agentWslHasBrim.Remove(entry.Key);
            _agentWslChecked.Remove(entry.Key);
        }
        Change(s =>
        {
            if (!s.NoticeWslDistros.Contains(distro, StringComparer.OrdinalIgnoreCase))
                s.NoticeWslDistros.Add(distro);
        });
    }

    // The first report from a listed tool changes its status to "Connected". A list the user is choosing from
    // keeps its place until it closes, then the table can show what is new.
    private void WatchAgents(Panel table, IReadOnlyList<AgentTarget> targets, IReadOnlyList<string> desktop)
    {
        if (targets.Count == 0 && desktop.Count == 0) return;
        HashSet<string> Seen() => targets.Where(t => S.AgentHarnessesSeen.Contains(t.SeenKey)).Select(t => t.Key)
            .Concat(desktop.Where(S.AgentHarnessesSeen.Contains)).ToHashSet(StringComparer.Ordinal);
        var watcher = new Border();
        var retry = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        bool waited = false;
        // Something came while a list was open: the page is brought up to date once it closes.
        _live.Add(() => { if (_shownPopups.Count > 0 && !retry.IsEnabled) { waited = true; retry.Start(); } });
        void Check()
        {
            retry.Stop();
            if (!watcher.IsLoaded || _at.Page != SettingsPage.Agents) return;
            if (_shownPopups.Count > 0) { retry.Start(); return; }
            if (waited) { waited = false; RefreshRows(); if (!watcher.IsLoaded) return; }
            var seen = Seen();
            seen.SymmetricExceptWith(_agentSeenRows);
            if (seen.Count > 0) RefreshAgentRows(seen);
        }
        void Reported() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, Check);
        retry.Tick += (_, _) => Check();
        watcher.Loaded += (_, _) => { _app.AgentSeen += Reported; Check(); };
        watcher.Unloaded += (_, _) => { _app.AgentSeen -= Reported; retry.Stop(); };
        table.Children.Add(watcher);
    }
}
