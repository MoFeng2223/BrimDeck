using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;
using Microsoft.Win32;

namespace BrimDeck.Native;

// The makers' own command line programs, started without a window to sign in to another account and to read its quota (AccountLogins).
// Each is given a configuration folder, and none of the settings the user's own session of it has in the environment.
internal static class AccountPrograms
{
    // One still running when BrimDeck ends, such as a sign-in waiting for the browser, ends with it.
    private static readonly ProcessJob Running = new(alone: true);
    public static void EndWithBrimDeck(Process process) { try { Running.Add(process); } catch (InvalidOperationException) { } }

    public sealed record Ended(int Code, string Out, string Error) { public string All => Out + "\n" + Error; }

    // The program's file, from where its own installer puts it, the PATH (also as it stands in the registry, for a program installed since
    // BrimDeck started) or npm's folder; null when it is not installed.
    public static string? Find(ProviderId source)
    {
        string Local(params string[] parts) => Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), .. parts]);
        var (name, own) = source switch
        {
            ProviderId.Claude => ("claude", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin")),
            ProviderId.Codex => ("codex", Local("Programs", "OpenAI", "Codex", "bin")),
            _ => ("agy", Local("agy", "bin"))
        };
        var folders = new List<string> { own };
        foreach (var path in new[] { Environment.GetEnvironmentVariable("PATH"), Registered(Registry.CurrentUser, "Environment"), Registered(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment") })
            folders.AddRange((path ?? "").Split(Path.PathSeparator).Select(folder => folder.Trim().Trim('"')).Where(Path.IsPathFullyQualified));
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
        // The Claude desktop app's file is called claude.exe too.
        if (source == ProviderId.Claude) folders.RemoveAll(folder => folder.Contains("AnthropicClaude", StringComparison.OrdinalIgnoreCase) || folder.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase));
        return folders.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(folder => new[] { Path.Combine(folder, name + ".exe"), Path.Combine(folder, name + ".cmd") }).FirstOrDefault(File.Exists);
    }
    private static string? Registered(RegistryKey root, string key)
    {
        try { using var item = root.OpenSubKey(key); return item?.GetValue("Path") as string; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    // args: fixed words of BrimDeck's own, so a batch file's command line needs no more than quotes.
    public static ProcessStartInfo Start(ProviderId source, string program, string home, params string[] args)
    {
        bool batch = program.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
        var start = Hidden(batch ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : program);
        if (batch) start.Arguments = $"/d /s /c \"\"{program}\" {string.Join(' ', args.Select(arg => arg.Length == 0 || arg.Contains(' ') ? $"\"{arg}\"" : arg))}\"";
        else foreach (var arg in args) start.ArgumentList.Add(arg);
        // Where Claude Code finds Git Bash is a place on this PC, not a choice of one session.
        string[] own = source switch { ProviderId.Claude => ["CLAUDE", "ANTHROPIC_"], ProviderId.Codex => ["CODEX_", "OPENAI_"], _ => ["GEMINI_", "GOOGLE_", "AGY_", "ANTIGRAVITY_"] };
        foreach (var name in start.Environment.Keys.Where(key => own.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) && key != "CLAUDE_CODE_GIT_BASH_PATH").ToList()) start.Environment.Remove(name);
        switch (source)
        {
            case ProviderId.Claude:
                // Its usual folder is not named: Claude Code would then look for the record beside that folder inside it, and begin a new one.
                if (!DataHome.Same(home, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"))) start.Environment["CLAUDE_CONFIG_DIR"] = home;
                start.Environment["DISABLE_AUTOUPDATER"] = "1"; break;
            case ProviderId.Codex:
                start.Environment["CODEX_HOME"] = home; break;
            default:
                start.Environment["HOME"] = start.Environment["USERPROFILE"] = home; start.Environment["GEMINI_HOME"] = Path.Combine(home, ".gemini");
                start.Environment["AGY_CLI_FORCE_FILE_TOKEN_STORAGE"] = "1"; start.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true"; break;
        }
        Proxy(start, source switch { ProviderId.Claude => "https://api.anthropic.com", ProviderId.Codex => "https://chatgpt.com", _ => "https://www.googleapis.com" });
        return start;
    }

    // The programs take a proxy from the environment alone, or from settings that stand in the folder of the user's own sign-in; the one
    // Windows uses is handed on where the environment names none.
    private static void Proxy(ProcessStartInfo start, string site)
    {
        if (new[] { "HTTPS_PROXY", "ALL_PROXY" }.Any(name => start.Environment.TryGetValue(name, out var set) && !string.IsNullOrEmpty(set))) return;
        var uri = new Uri(site);
        if (HttpClient.DefaultProxy.IsBypassed(uri) || HttpClient.DefaultProxy.GetProxy(uri) is not { } proxy || proxy == uri) return;
        start.Environment["HTTPS_PROXY"] = start.Environment["HTTP_PROXY"] = proxy.ToString().TrimEnd('/');
        if (!start.Environment.TryGetValue("NO_PROXY", out var none) || string.IsNullOrEmpty(none)) start.Environment["NO_PROXY"] = "localhost,127.0.0.1,::1";
    }

    public static ProcessStartInfo Hidden(string file) => new(file)
    {
        UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(), RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false)
    };

    // Runs a program to its end; called off, it is ended with all it started. heard: everything written so far, each time there is more,
    // with what writes a line to the program; without it the program finds its input closed.
    public static async Task<Ended> RunAsync(ProcessStartInfo start, CancellationToken ct, Action<string, Func<string, Task>>? heard = null)
    {
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException();
        try
        {
            EndWithBrimDeck(process);
            if (heard is null) process.StandardInput.Close();
            var all = new StringBuilder(); var output = new StringBuilder(); var error = new StringBuilder();
            await Task.WhenAll(ReadAsync(process.StandardOutput, output), ReadAsync(process.StandardError, error), process.WaitForExitAsync(ct)).ConfigureAwait(false);
            return new(process.ExitCode, output.ToString(), error.ToString());

            async Task ReadAsync(StreamReader reader, StringBuilder kept)
            {
                const int most = 1 << 20; var part = new char[4096]; int count;
                while ((count = await reader.ReadAsync(part, ct).ConfigureAwait(false)) > 0)
                {
                    if (kept.Length < most) kept.Append(part, 0, count);
                    if (heard is null) continue;
                    string now; lock (all) { if (all.Length < most) all.Append(part, 0, count); now = all.ToString(); }
                    heard(now, async line => { await process.StandardInput.WriteLineAsync(line).ConfigureAwait(false); await process.StandardInput.FlushAsync(CancellationToken.None).ConfigureAwait(false); });
                }
            }
        }
        finally { await EndAsync(process).ConfigureAwait(false); }
    }

    public static async Task EndAsync(Process process)
    {
        try
        {
            if (process.HasExited) return;
            process.Kill(true);
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await process.WaitForExitAsync(patience.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException or OperationCanceledException) { }
    }
}

// Codex's app server, asked over its standard input and output, one question at a time.
internal sealed class CodexServer : IAsyncDisposable
{
    public sealed class RefusedException(string message) : InvalidOperationException(message);
    private readonly Process _process;
    private readonly List<JsonElement> _notices = [];
    private int _asked;
    private CodexServer(Process process) => _process = process;

    public static async Task<CodexServer> OpenAsync(ProcessStartInfo start, CancellationToken ct)
    {
        var process = Process.Start(start) ?? throw new InvalidOperationException(); var server = new CodexServer(process);
        try
        {
            AccountPrograms.EndWithBrimDeck(process);
            process.ErrorDataReceived += static (_, _) => { }; process.BeginErrorReadLine();
            await server.AskAsync("initialize", new { clientInfo = new { name = "BrimDeck", title = "BrimDeck", version = typeof(CodexServer).Assembly.GetName().Version?.ToString(3) ?? "1" } }, ct).ConfigureAwait(false);
            await server.SendAsync(new { method = "initialized" }, ct).ConfigureAwait(false);
            return server;
        }
        catch { await server.DisposeAsync().ConfigureAwait(false); throw; }
    }

    // RefusedException: the server's own error.
    public async Task<JsonElement> AskAsync(string method, object? details, CancellationToken ct)
    {
        int id = ++_asked;
        await SendAsync(details is null ? new { id, method } : new { id, method, @params = details }, ct).ConfigureAwait(false);
        while (true)
        {
            var said = await NextAsync(ct).ConfigureAwait(false);
            if (said.Get("id").Number() != id || said.Get("method").Text().Length > 0) { if (said.Get("method").Text().Length > 0) _notices.Add(said); continue; }
            return said.Get("error").ValueKind == JsonValueKind.Object ? throw new RefusedException(said.Get("error").Get("message").Text()) : said.Get("result");
        }
    }
    // The details of the next notice of this name.
    public async Task<JsonElement> NoticeAsync(string method, CancellationToken ct)
    {
        while (true)
        {
            int at = _notices.FindIndex(notice => notice.Get("method").Text() == method);
            if (at >= 0) { var notice = _notices[at]; _notices.RemoveAt(at); return notice.Get("params"); }
            _notices.Clear(); _notices.Add(await NextAsync(ct).ConfigureAwait(false));
        }
    }

    private async Task SendAsync(object said, CancellationToken ct)
    {
        await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(said).AsMemory(), ct).ConfigureAwait(false);
        await _process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
    }
    private async Task<JsonElement> NextAsync(CancellationToken ct)
    {
        while (true)
        {
            var line = await _process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) ?? throw new IOException("Codex ended.");
            if (!line.StartsWith('{')) continue;
            using var doc = JsonDocument.Parse(line); return doc.RootElement.Clone();
        }
    }
    public async ValueTask DisposeAsync() { await AccountPrograms.EndAsync(_process).ConfigureAwait(false); _process.Dispose(); }
}
