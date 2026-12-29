using System.Text.Json;

namespace BrimDeck.Core;

// Who Claude Code or Codex is signed in as in a configuration folder, from the record written there at the sign-in. Null: not signed in.
public static class LocalAccounts
{
    public static LocalLogin? Read(ProviderId source, string folder, string from) => source == ProviderId.Codex ? Codex(folder, from) : Claude(folder, from);

    public static string FileOf(ProviderId source) => source == ProviderId.Codex ? "auth.json" : ".credentials.json";

    private static LocalLogin? Claude(string folder, string from)
    {
        if (!File.Exists(Path.Combine(folder, FileOf(ProviderId.Claude)))) return null;
        try
        {
            using var record = ClaudeRecord(folder); var root = record?.RootElement ?? default; var account = root.Get("oauthAccount");
            var user = account.Get("emailAddress").Text();
            return new(from, user, PlanParser.ClaudeProfile(root), AccountSignIn.MarkOf(ProviderId.Claude, user, account.Get("organizationUuid").Text()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return new(from, "", ""); }
    }

    private static LocalLogin? Codex(string folder, string from)
    {
        try
        {
            using var file = SharedFile.ReadJson(Path.Combine(folder, FileOf(ProviderId.Codex))); var tokens = file?.RootElement.Get("tokens") ?? default;
            if (tokens.Get("access_token").Text().Length == 0) return null;
            var claims = AccountSignIn.Claims(tokens.Get("id_token").Text()); var user = claims.Get("email").Text();
            return new(from, user, claims.Get("https://api.openai.com/auth").Get("chatgpt_plan_type").Text(), AccountSignIn.MarkOf(ProviderId.Codex, user, tokens.Get("account_id").Text()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // The id of the account a sign-in of Codex in a folder is for, and nothing else of the file.
    public static string CodexAccount(string folder)
    {
        try { using var file = SharedFile.ReadJson(Path.Combine(folder, FileOf(ProviderId.Codex))); return file?.RootElement.Get("tokens").Get("account_id").Text() ?? ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return ""; }
    }

    // Claude Code keeps the record in the home folder beside .claude, and in a folder chosen with CLAUDE_CONFIG_DIR in that folder.
    // The first may stand in both, where the one inside names no account.
    internal static JsonDocument? ClaudeRecord(string folder)
    {
        var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        var record = SharedFile.ReadJson(Path.Combine(full, ".claude.json"));
        if (record?.RootElement.Get("oauthAccount").ValueKind == JsonValueKind.Object || !Path.GetFileName(full).Equals(".claude", StringComparison.OrdinalIgnoreCase)
            || Path.GetDirectoryName(full) is not { } home || SharedFile.ReadJson(Path.Combine(home, ".claude.json")) is not { } beside) return record;
        record?.Dispose();
        return beside;
    }
}
