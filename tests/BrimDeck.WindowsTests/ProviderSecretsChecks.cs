using System.IO;
using System.Text;
using BrimDeck.Native;

// The key file (secrets.dat) in a temporary folder, encrypted for this user as the app does. A file that no longer reads as
// the expected JSON (cut short, overwritten by another program) must not lock the user out: a key saved afresh is kept and
// read back, a provider can still be removed, and the unreadable file is set aside rather than lost.
internal static class ProviderSecretsChecks
{
    public static void Run(Action<string, bool> check)
    {
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeckSecretsCheck-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var store = new ProviderSecrets(folder);
            Guid one = Guid.NewGuid(), two = Guid.NewGuid();
            store.Write(one, "first-key");
            store.Write(two, "second-key");
            check("secrets: saved keys read back", store.Read(one) == "first-key" && store.Read(two) == "second-key");

            // Several changes at once: with the file held open none is made, afterwards all are.
            var file = Path.Combine(folder, "secrets.dat");
            Guid three = Guid.NewGuid(); bool refused = false;
            var changes = new Dictionary<Guid, string> { [one] = "", [two] = "second-again", [three] = "third-key" };
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                try { store.Write(changes); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { refused = true; }
            bool none = store.Read(one) == "first-key" && store.Read(two) == "second-key" && store.Read(three) == "";
            store.Write(changes);
            check("secrets: several changes are saved together, or none of them when the file cannot be replaced",
                refused && none && store.Read(one) == "" && store.Read(two) == "second-again" && store.Read(three) == "third-key");
            var values = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!; values[two.ToString()] = null; File.WriteAllText(file, values.ToJsonString());
            check("secrets: an entry without a value holds no key, and the others stay", Try(() => store.Read(two)) && store.Read(two) == "" && store.Read(three) == "third-key");
            var damaged = Encoding.UTF8.GetBytes("{\"" + one + "\":\"AQAAANCMnd8BFdERjHoAwE");
            File.WriteAllBytes(file, damaged);
            check("secrets: writing over an unreadable file succeeds, reads back, and sets aside the damaged file",
                Try(() => store.Write(one, "new-key")) && Try(() => store.Read(one)) && store.Read(one) == "new-key"
                && Kept(folder) is [var first] && first.AsSpan().SequenceEqual(damaged));

            // Broken again (most likely within the same second): the copy kept the first time stays as it was.
            var damagedAgain = Encoding.UTF8.GetBytes("{\"" + two + "\":");
            File.WriteAllBytes(file, damagedAgain);
            bool deleted = Try(() => store.Delete(two)) && Try(() => store.Read(two)) && store.Read(two) == "";
            var kept = Kept(folder);
            check("secrets: deleting over a second unreadable file recovers and keeps both damaged copies without overwriting",
                deleted && kept.Count == 2 && kept.Any(b => b.AsSpan().SequenceEqual(damaged)) && kept.Any(b => b.AsSpan().SequenceEqual(damagedAgain)));
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static List<byte[]> Kept(string folder) =>
        Directory.GetFiles(folder, "secrets.broken-*.dat").Select(File.ReadAllBytes).ToList();

    private static bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception ex) { Console.WriteLine($"  {ex.GetType().Name}: {ex.Message}"); return false; }
    }
    private static bool Try(Func<string> read) => Try(() => { read(); });
}
