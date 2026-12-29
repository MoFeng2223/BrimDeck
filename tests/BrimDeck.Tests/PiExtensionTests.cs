using System.Text.Json;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;
using Jint;

internal static class PiExtensionTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        var pi = AgentHarnesses.Find("pi")!;
        string home = Path.Combine(root, "pi profile"), agent = Path.Combine(home, "配置 A");
        AgentPaths Paths(string? path) => new(home, "", "", name => name switch
        {
            "PI_CODING_AGENT_DIR" => path, "PI_CODING_AGENT_SESSION_DIR" => Path.Combine(home, "logs"), "PATH" => home, _ => null
        });
        var paths = Paths("~/配置 A");
        string folder = Directory.CreateDirectory(Path.Combine(agent, "extensions")).FullName;
        string file = Path.Combine(folder, "brimdeck.ts"), brim = Path.Combine(home, "brim.exe");
        check("Pi discovers npm and custom profiles independently of session storage",
            pi.SettingsFile(Paths(null)) == Path.Combine(home, ".pi", "agent", "extensions", "brimdeck.ts")
            && pi.SettingsFile(paths) == file && pi.SettingsFile(Paths(new Uri(agent).AbsoluteUri)) == file
            && AgentHarnesses.Detected(pi, Paths(null), f => f == Path.Combine(home, "pi.cmd"))
            && AgentHarnesses.Detected(pi, paths, Directory.Exists)
            && pi.Rows is [{ Approvals: AgentAnswer.Notice, Questions: AgentAnswer.Notice }]);
        check("Pi never writes a relative or malformed profile into BrimDeck's folder or the default profile",
            new[] { "relative", "file://[", "bad\0path" }.All(path =>
                AgentHookFiles.State(pi, Paths(path), brim) == HookState.Unreadable
                && AgentHookFiles.Install(pi, Paths(path), brim) != null && AgentHookFiles.Uninstall(pi, Paths(path)) != null));
        string settings = Path.Combine(agent, "settings.json"), other = Path.Combine(folder, "other.ts");
        const string config = """{"extensions":["./other.ts"],"sessionDir":"logs","packages":["npm:some-package"]}""";
        File.WriteAllText(settings, config);
        File.WriteAllText(other, "user");
        File.WriteAllText(file, "user");
        check("Pi leaves an unrelated extension of the same name in place",
            AgentHookFiles.Install(pi, paths, brim) != null && AgentHookFiles.Uninstall(pi, paths) != null && File.ReadAllText(file) == "user");
        File.Delete(file);
        check("Pi installs once, updates and removes only its own extension",
            AgentHookFiles.Install(pi, paths, brim) == null && AgentHookFiles.Install(pi, paths, brim) == null
            && AgentHookFiles.State(pi, paths, brim) == HookState.Installed
            && AgentHookFiles.State(pi, paths, "changed") == HookState.Outdated
            && AgentHookFiles.Install(pi, paths, "changed") == null && AgentHookFiles.Uninstall(pi, paths) == null
            && AgentHookFiles.Uninstall(pi, paths) == null && !File.Exists(file)
            && File.ReadAllText(settings) == config && File.ReadAllText(other) == "user" && Directory.GetFiles(folder).Length == 1);

        // Run the actual generated extension with only the Pi event source and child process replaced.
        using var js = new Engine();
        var plans = new List<AgentHookPlan>();
        js.SetValue("receive", (string json) =>
        {
            using var input = JsonDocument.Parse(json);
            plans.Add(AgentHook.Plan(pi.Format, pi.Id, pi.Name, input.RootElement, false));
        });
        js.Modules.Add("node:child_process", """
            export function spawn(command, args) {
              if (args.join(" ") !== "hook trae --name Pi --id pi") throw Error("wrong hook")
              let close
              return { on(type, f) { if (type === "close") close = f },
                stdin: { on() {}, end(json) { receive(json); close() } } }
            }
            """);
        js.Modules.Add("extension", pi.Plugin!.Text(brim));
        js.Modules.Add("test", """
            import extension from "extension"
            const handlers = {}
            const on = (name, handler) => { handlers[name] = handler }
            extension({ on, events: {on} })
            const event = (name, value = {}) => handlers[name]?.(value)
            const start = (id, file) => handlers.session_start({}, {
              sessionManager: {getSessionId: () => id, getSessionFile: () => file}, cwd: "D:/w/project" })
            start("abc")
            event("before_agent_start", {prompt:"test"})
            event("agent_start")
            event("ui_prompt_start", {kind:"confirm", title:"Allow?"})
            event("tool_execution_end", {toolName:"parallel"})
            event("ui_prompt_end")
            event("ui_prompt_start", {kind:"select", title:"Which?"})
            event("ui_prompt_end")
            const message = {role:"assistant", content:[], stopReason:"error", durationMs:500, usage:{output:2}}
            event("message_end", {message})
            event("agent_end")
            event("agent_start")
            event("tool_execution_end", {toolName:"read"})
            event("message_end", {message:{...message, stopReason:"stop",
              content:[{type:"thinking",thinking:"private"},{type:"text",text:"ok"}]}})
            event("agent_settled")
            event("agent_start")
            event("agent_settled", {aborted:true})
            event("agent_start")
            event("message_end", {message})
            event("agent_settled")
            event("session_shutdown")
            start("parent")
            event("before_agent_start", {prompt:"parent task"})
            event("agent_start")
            const child = (id, status) => event("task:subagent:lifecycle", {id, agent:"worker", mode:"foreground", status})
            child("a", "started")
            child("a", "started")
            child("b", "started")
            child("a", "completed")
            child("a", "completed")
            child("b", "failed")
            event("agent_settled")
            event("session_shutdown")
            """);
        js.Modules.Import("test");
        js.Advanced.ProcessTasks();
        check("Pi waits for the prompt owner, keeps retries together, and distinguishes a stop from failure",
            plans.Take(12).Select(p => p.Report?.State).SequenceEqual(["started", "working", "approval", "working", "question", "working",
                "working", "done", "working", "interrupted", "working", "failed"])
            && plans.Take(12).All(p => p.Ask == null && p.Report is { AppId: "pi", Session: "abc" })
            && plans[2].Notice is { Body: "Allow?", Level: "persistent" } && plans[4].Notice?.Body == "Which?"
            && plans[6].Report is { ActiveTool: "read", TurnSpeed.Output: 2 } && plans[9].Notice == null
            && plans[7].Report is { Body: "ok", TurnSpeed: { Responses: 2, Output: 4, Ms: 1000 } } && plans[11].Notice?.Category == "error");
        var sessions = new AgentSessions();
        var reports = plans.Skip(12).Select(p => p.Report!).ToArray();
        var now = DateTimeOffset.UtcNow;
        foreach (var report in reports.Take(5)) sessions.Apply(report, now = now.AddSeconds(1));
        check("Pi foreground runs have independent sessions, even for the same agent and repeated events",
            reports.Length == 7 && sessions.All.Count == 3
            && sessions.Find("pi", "parent") is { State: AgentState.Working, Prompt: "parent task" }
            && sessions.Find("pi", "subagent-a") is { State: AgentState.Done, ParentSessionKey: not null }
            && sessions.Find("pi", "subagent-b") is { State: AgentState.Working });
        foreach (var report in reports.Skip(5)) sessions.Apply(report, now = now.AddSeconds(1));
        check("Pi child failure does not end the parent turn",
            sessions.Find("pi", "subagent-b")?.State == AgentState.Failed
            && sessions.Find("pi", "parent") is { State: AgentState.Done, Turns.Count: 1 });
    }
}
