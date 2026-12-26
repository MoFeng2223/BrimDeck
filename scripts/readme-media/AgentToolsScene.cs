using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

namespace ReadmeMedia;

// The top of the "Agent" settings page, its tools' table, in each of its states: every tool found and off; some
// turned on, connected or with steps left; two tools only; the card of two steps and of one; the cards of an update, a settings
// file that cannot be read and a failed install; nothing looked for; nothing found; brim.exe missing. Whether each tool's hooks
// are in place and whether brim.exe is there are made up here, so no file is read or written. Each state in the light and the
// dark theme. For checking, not for the README.
internal sealed partial class Renderer
{
    private volatile bool _reading;
    private async Task AgentToolsScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        string[] all = [.. AgentHarnesses.All.Select(h => h.Id)];

        // states: each tool's hooks (missing where not named); seen: connected; flyout: the card open; problem: a failed install.
        async Task Shot(string name, string[] found, Dictionary<string, HookState> states, string[] seen, double height,
            bool brim = true, bool looked = false, string? flyout = null, (string Id, string Reason)? problem = null, string[]? approvals = null, string[]? questions = null, double width = 960,
            string[]? desktopOn = null, bool plugin = false, bool findable = true, string install = "None")
        {
            _settings.AgentDesktopOn = [.. desktopOn ?? []];
            var installs = typeof(SettingsWindow).GetNestedType("DoubaoInstall", Program.Any)!;
            typeof(SettingsWindow).GetField("s_doubaoInstall", Program.Any)!.SetValue(null, Enum.Parse(installs, install));
            _settings.AgentHarnessesFound = [.. found];
            _settings.AgentHarnessesSeen = [.. seen];
            _settings.AgentApprovalsHeld = [.. approvals ?? []];
            _settings.AgentQuestionsHeld = [.. questions ?? []];
            foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
                await SettingsWindowShot(new(BrimDeck.SettingsPage.Agents), theme, width, height, false, null, $"{name}-{(theme == SettingsTheme.Light ? "light" : "dark")}", window =>
                {
                    typeof(SettingsWindow).GetMethod("ForgetAgents", Program.Any)!.Invoke(null, null);
                    Program.SetField(window, "AgentHookState", (Func<AgentHarness, HookState>)(h => { if (_reading) Thread.Sleep(1500); return states.GetValueOrDefault(h.Id, HookState.Missing); }));
                    Program.SetField(window, "AgentBrimPresent", (Func<bool>)(() => brim));
                    Program.SetField(window, "AgentWslDistros", (Func<IReadOnlyList<string>>)(() => []));
                    Program.SetField(window, "AgentHookChange", (Func<AgentHarness, bool, string?>)((_, _) => null));
                    Program.SetField(window, "_agentsLooked", looked);
                    if (flyout is not null) ((HashSet<string>)Program.Field(window, "_agentOpen")!).Add(flyout);
                    Program.SetField(window, "DoubaoPluginState", (Func<HookState>)(() => plugin ? HookState.Installed : HookState.Missing));
                    Program.SetField(window, "BrimFindable", (Func<bool>)(() => findable));
                    if (problem is { } p) ((Dictionary<string, (bool, string, bool)>)Program.Field(window, "s_agentProblems")!)[p.Id] = (true, p.Reason, false);
                });
        }
        var none = new Dictionary<string, HookState>();
        Dictionary<string, HookState> On(params string[] ids) => ids.ToDictionary(id => id, _ => HookState.Installed);

        await Shot("agent-tools-off", all, none, [], 1500);
        var mixed = On("claude", "codex", "antigravity", "qoder", "opencode", "commandcode", "trae", "zcode");
        await Shot("agent-tools-mixed", all, mixed, ["claude", "antigravity", "qoder", "commandcode", "zcode"], 1500, approvals: ["qoder", "commandcode"], questions: ["commandcode"]);
        // Every tool on, as on a computer with all of them: "Connected", "No session yet" and the steps left side by side, the words of each status ending at the same place.
        await Shot("agent-tools-on", all, On(all), ["claude", "antigravity", "codeagent", "workbuddy"], 1500);
        await Shot("agent-tools-two", ["claude", "cursor"], On("claude", "cursor"), ["claude", "cursor"], 560);
        await Shot("agent-tools-steps-two", ["claude", "trae"], On("claude", "trae"), ["claude"], 640, flyout: "trae");
        await Shot("agent-tools-steps-one", ["claude", "codex"], On("claude", "codex"), ["claude"], 640, flyout: "codex");
        await Shot("agent-tools-outdated", ["claude", "cursor"], new() { ["claude"] = HookState.Outdated }, [], 600, flyout: "claude");
        await Shot("agent-tools-unreadable", ["codex", "cursor"], new() { ["codex"] = HookState.Unreadable }, [], 600, flyout: "codex");
        await Shot("agent-tools-failed", ["kimi", "cursor"], none, [], 600, flyout: "kimi",
            problem: ("kimi", Loc.T("文件正由另一进程使用，无法写入。请关闭占用它的程序后重新开启。", "The file is in use by another process. Close the program that holds it, then install again.")));
        // Opened for the first time, while the tools' files are still being read.
        _reading = true;
        await Shot("agent-tools-reading", ["claude", "cursor", "doubao"], none, [], 600, desktopOn: ["doubao"]);
        _reading = false;
        await Shot("agent-tools-unlooked", [], none, [], 600);
        await Shot("agent-tools-none", [], none, [], 600, looked: true);
        await Shot("agent-tools-nobrim", ["claude", "codex"], none, [], 600, brim: false);
        await Shot("agent-tools-narrow-mixed", all, mixed, ["claude", "antigravity"], 1500, approvals: ["qoder"], width: 840);
        // The desktop clients after the tools with hooks: off; on in each state; Doubao's cards (one step left, the upload by hand,
        // brim not found, turned off with its plugin still in the account) and while it installs.
        string[] desktop = ["claude", "codex", "doubao", "dola", "grokbot", "mimo-desktop"];
        await Shot("agent-desktop-off", desktop, On("claude"), ["claude"], 760);
        await Shot("agent-desktop-on", desktop, On("claude"), ["claude", "dola"], 760, desktopOn: ["doubao", "dola", "grokbot", "mimo-desktop"], plugin: true, flyout: "doubao");
        await Shot("agent-desktop-installing", desktop, On("claude"), ["claude"], 760, desktopOn: ["doubao"], install: "Installing");
        await Shot("agent-desktop-manual", desktop, On("claude"), ["claude"], 900, desktopOn: ["doubao"], install: "Failed", flyout: "doubao");
        await Shot("agent-desktop-new", desktop, On("claude"), ["claude"], 900, desktopOn: ["doubao"], flyout: "doubao");
        await Shot("agent-desktop-nobrim", desktop, On("claude"), ["claude"], 760, desktopOn: ["doubao"], findable: false, flyout: "doubao");
        await Shot("agent-desktop-off-plugin", desktop, On("claude"), ["claude"], 900, plugin: true, flyout: "doubao");
        await Shot("agent-desktop-connected", desktop, On("claude"), ["claude", "doubao", "dola", "mimo-desktop"], 760, desktopOn: ["doubao", "dola", "grokbot", "mimo-desktop"], plugin: true);
        _settings.AgentDesktopOn = [];
        _settings.AgentHarnessesFound = []; _settings.AgentHarnessesSeen = [];
    }
}
