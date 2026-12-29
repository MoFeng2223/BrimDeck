using System.IO;
using BrimDeck.Core;
using BrimDeck.Native;

// The sign-ins BrimDeck keeps (AccountLogins), in a temporary folder; no program is started and no page opened.
internal static class AccountLoginChecks
{
    public static string? Run()
    {
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.AccountLogins-" + Guid.NewGuid().ToString("N"));
        try
        {
            string Under(string name) => Path.Combine(folder, "accounts", name); string left = Under("codex-" + new string('0', 32) + ".new"), other = Under("mine.new"); Directory.CreateDirectory(left); Directory.CreateDirectory(other);
            var logins = new AccountLogins(folder); var key = Guid.NewGuid();
            for (int i = 0; i < 300 && Directory.Exists(left); i++) Thread.Sleep(10);
            if (Directory.Exists(left) || !Directory.Exists(other)) return "a sign-in cut short should be cleared away, and nothing else beside it";
            logins.SaveSession(ProviderId.Qoder, key, "one"); logins.RenewSession(ProviderId.Qoder, key, "two"); bool renewed = logins.ReadSession(ProviderId.Qoder, key) == "two";
            // A write that cannot replace the file leaves another beside it.
            var file = Directory.GetFiles(Path.Combine(folder, "accounts"), "*.dat").Single(); using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read)) try { logins.RenewSession(ProviderId.Qoder, key, "lost"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            logins.SignOut(ProviderId.Qoder, key); if (Directory.GetFiles(Path.Combine(folder, "accounts")).Length > 0) return "a deleted sign-in should leave no file";
            logins.RenewSession(ProviderId.Qoder, key, "three");
            if (!renewed || logins.SignedIn(ProviderId.Qoder, key)) return "a renewal should replace a sign-in that stands, and not bring back a deleted one";

            var inside = Path.Combine(folder, "chosen", ".codex"); Directory.CreateDirectory(inside);
            File.WriteAllText(Path.Combine(inside, "auth.json"), """{"tokens":{"access_token":"a","account_id":"team"}}""");
            string?[] found = [.. new[] { inside, Path.GetDirectoryName(inside)!, inside + "\\", folder }.Select(path => logins.InFolder(ProviderId.Codex, path)?.From)];
            return found[0] == LocalLogin.Folder + inside && found[1] == found[0] && found[2] == found[0] && found[3] is null ? null : "a folder chosen should stand for the one that holds the sign-in";
        }
        finally { Directory.Delete(folder, true); }
    }
}
