using System.Text.Json;

namespace BrimDeck.Core.Agents;

// Pi discovers extensions directly under <agent-dir>/extensions. Its separate session directory
// can even be disabled (--no-session). No settings, credentials or session files are needed here.
public static class PiExtension
{
    private const string Marker = "// BrimDeck managed extension for Pi Coding Agent\n";
    public static readonly AgentPlugin Plugin = new(Marker, brim =>
        Marker + Template.Replace("__BRIM__", JsonSerializer.Serialize(brim)).ReplaceLineEndings("\n"));

    private static string? DirectoryOf(AgentPaths paths)
    {
        string? value = paths.Variable("PI_CODING_AGENT_DIR");
        try
        {
            // Pi resolves relative paths against its own working directory. Never install executable
            // code relative to BrimDeck's working directory or fall back to another profile.
            string dir = DataLocations.PiAgentDirectory(paths.Home, value, requireAbsolute: true);
            return dir.Length > 0 ? dir : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UriFormatException) { return null; }
    }

    public static string File(AgentPaths paths) =>
        DirectoryOf(paths) is { } dir ? Path.Combine(dir, "extensions", "brimdeck.ts") : "";

    public static IEnumerable<string> Evidence(AgentPaths paths)
    {
        if (DirectoryOf(paths) is { } dir) yield return dir;
        foreach (string name in new[] { "pi.cmd", "pi.exe", "pi.ps1" })
            foreach (var file in paths.OnPath(name)) yield return file;
    }

    // Pi 1.12.0, docs/extensions.md. Observe only: handlers must not return transformations or
    // decisions. agent_end can be followed by a retry, compaction or queued work in the same turn.
    private const string Template = """
        // Settings > Agent > Pi manages this file. Run /reload in Pi after changing the switch.
        import { spawn } from "node:child_process"

        const brim = __BRIM__
        const args = ["hook", "trae", "--name", "Pi", "--id", "pi"]
        // pi-subagents 0.91 runs foreground children in this process without ambient extensions.
        // A child explicitly loading this extension must not report the same run a second time.
        const foreground = globalThis[Symbol.for("brimdeck.pi.foreground")] ??= new Set()

        function send(json) {
          return new Promise(resolve => {
            const child = spawn(brim, args, { windowsHide: true, stdio: ["pipe", "ignore", "ignore"], timeout: 3000 })
            child.on("error", resolve)
            child.on("close", resolve)
            child.stdin.on("error", () => {})
            child.stdin.end(json)
          })
        }

        export default function (pi) {
          let queue = Promise.resolve()
          let session, prompt, turn, waiting = false
          const children = new Set()
          // Snapshot before queuing: messages and usage can change before the previous process exits.
          function report(hook_event_name, fields = {}) {
            if (!session) return
            const json = JSON.stringify({ ...session, hook_event_name, ...fields })
            queue = queue.then(() => send(json)).catch(() => {})
          }

          pi.on("session_start", (_, ctx) => {
            const file = ctx.sessionManager.getSessionFile()
            if (file?.split(/[\\/]/).some(part => foreground.has(part))) return
            session = { session_id: ctx.sessionManager.getSessionId(), cwd: ctx.cwd }
            report("SessionStart")
          })
          // The official example spawns independent Pi processes, each with its own session ID.
          // Only the in-process foreground lifecycle needs a separate session keyed by run ID.
          function child(id, event, prompt) {
            report(event, { session_id: "subagent-" + id, parent_session_id: session.session_id, prompt })
          }
          pi.events.on("task:subagent:lifecycle", e => {
            if (!session || e?.mode !== "foreground" || typeof e.id !== "string" || !e.id || e.id.length > 128) return
            if (e.status === "started") {
              if (foreground.has(e.id)) return
              foreground.add(e.id)
              children.add(e.id)
              child(e.id, "UserPromptSubmit", typeof e.agent === "string" && e.agent ? e.agent : "Subagent")
              return
            }
            const event = e.status === "completed" ? "Stop" : e.status === "aborted" ? "Interrupt" : e.status === "failed" ? "StopFailure" : null
            if (!event || !children.delete(e.id)) return
            foreground.delete(e.id)
            child(e.id, event)
          })
          pi.on("before_agent_start", event => { prompt = event.prompt?.slice(0, 500) })
          pi.on("agent_start", () => {
            if (!turn) {
              turn = { usage: { output_tokens: 0, gen_ms: 0, responses: 0, input_tokens: 0, cache_read: 0, cache_write: 0 }, models: new Set() }
              report("UserPromptSubmit", { prompt })
            }
            prompt = undefined
          })

          pi.on("message_end", ({ message }) => {
            if (!turn || message.role !== "assistant") return
            turn.reason = message.stopReason
            turn.reply = message.content.filter(b => b.type === "text").map(b => b.text).join("\n").trim().slice(0, 4000)
            const u = message.usage
            if (!u?.output) return
            const duration = message.durationMs ?? (Date.now() - message.timestamp)
            if (!Number.isFinite(duration) || duration < 0) return
            const s = turn.usage
            s.responses++
            s.gen_ms += Math.max(1, Math.round(duration))
            s.output_tokens += u.output
            s.input_tokens += u.input ?? 0
            s.cache_read += u.cacheRead ?? 0
            s.cache_write += u.cacheWrite ?? 0
            if (message.model) turn.models.add(message.model)
            s.model = [...turn.models].join(" / ").slice(0, 256)
            if (typeof u.cost?.total === "number") s.cost_usd = (s.cost_usd ?? 0) + u.cost.total
          })

          // Only Pi knows when another extension's blocking UI is open. Parallel tools may still finish.
          pi.on("ui_prompt_start", event => {
            waiting = true
            report("Notification", { notification_type: event.kind === "confirm" ? "permission_prompt" : "ask_user_question",
              message: event.title?.slice(0, 500) })
          })
          pi.on("ui_prompt_end", () => {
            if (!waiting) return
            waiting = false
            report(turn ? "PermissionResult" : "SessionEnd")
          })
          pi.on("tool_execution_end", event => {
            if (!turn || waiting) return
            report(event.isError ? "PostToolUseFailure" : "PostToolUse", { tool_name: event.toolName,
              turn_speed: turn.usage.responses ? turn.usage : undefined })
          })
          pi.on("agent_before_settle", event => {
            if (turn) turn.reason = event.outcome
          })
          pi.on("agent_settled", event => {
            if (!turn) return
            const speed = { turn_speed: turn.usage.responses ? turn.usage : undefined }
            if (event.aborted || turn.reason === "aborted") report("Interrupt", speed)
            else if (turn.reason === "error") report("StopFailure", speed)
            else report("Stop", { ...speed, last_assistant_message: turn.reply })
            turn = undefined
            waiting = false
          })
          pi.on("session_shutdown", async () => {
            for (const id of children) {
              foreground.delete(id)
              child(id, "SessionEnd")
            }
            children.clear()
            if (turn || waiting) report("SessionEnd")
            session = prompt = turn = undefined
            waiting = false
            await queue
          })
        }
        """;
}
