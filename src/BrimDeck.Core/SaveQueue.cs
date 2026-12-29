using System.Security.Cryptography;
using System.Text.Json;

namespace BrimDeck.Core;

// What is saved besides settings.json (keys, sign-in codes, prices, a whole import), one thing at a time in the order it was asked for.
// A turn covers all that a change consists of, such as a key and the mark in the settings that says it is there, so between turns the
// key file and the settings always agree. Asked for on the UI thread; a turn goes on there and does its file work in the background.
public sealed class SaveQueue(IProviderSecrets secrets, Func<DeckSettings> settings, Action<DeckSettings> use,
    Action<IReadOnlyCollection<Guid>, Exception?> dropped)
{
    // The last turn asked for; once it has ended, so have all before it.
    public Task Last { get; private set; } = Task.CompletedTask;

    public Task<T> Turn<T>(Func<Task<T>> work)
    {
        var turn = After(Last); Last = turn; return turn;
        async Task<T> After(Task before)
        {
            // Never begun before Last names it, so that a turn asked for by the work itself comes after it.
            await Task.Yield(); await Task.WhenAny(before);
            return await work();
        }
    }

    // Saves the key of a row, for the source it was entered for; an empty one is deleted. A row removed or given another source
    // meanwhile takes nothing.
    public Task KeepKey(Guid row, ProviderId source, string key)
        => Turn(async () => { await PutKeys(new Dictionary<Guid, string> { [row] = key }, (now, id) => now.Entry(id)?.QuotaSource == source); return true; });

    // Within a turn: writes the keys that are wanted, then marks them in the settings, all of them or, when that fails, none.
    public async Task PutKeys(IReadOnlyDictionary<Guid, string> keys, Func<DeckSettings, Guid, bool> wanted)
    {
        var written = keys.Where(key => wanted(settings(), key.Key)).ToDictionary();
        if (written.Count == 0) return;
        await Task.Run(() => secrets.Write(written));
        // The settings may have changed while the file was written.
        var next = settings().Copy(); var held = written.Where(key => wanted(next, key.Key)).ToList();
        foreach (var (id, key) in held)
        {
            if (next.Entry(id) is { } row) { row.SecretRevision = key.Length == 0 ? Guid.Empty : Guid.NewGuid(); row.AccountUser = AppEntry.KeyEnd(row.QuotaSource, key); }
            else if (next.MailAccounts.Find(account => account.Id == id) is { } account) account.Secret = Guid.NewGuid();
        }
        if (held.Count > 0) use(next);
        if (held.Count < written.Count) _ = DropKeys([.. written.Keys]);
    }

    // Deletes the keys that no row and no mailbox holds any more. That is decided when its turn comes, so a key saved for the same row
    // in the meantime stays, as does the key of a removed row that was brought back. dropped hears that it is done, or why it failed.
    public Task DropKeys(IReadOnlyCollection<Guid> ids) => Turn(async () =>
    {
        var now = settings(); var gone = ids.Where(id => !Holds(now, id)).ToDictionary(id => id, _ => "");
        Exception? fault = null;
        try { if (gone.Count > 0) await Task.Run(() => secrets.Write(gone)); }
        catch (Exception ex) when (IsFault(ex)) { fault = ex; }
        dropped(ids, fault);
        return true;
    });
    private static bool Holds(DeckSettings now, Guid id) => now.Entry(id) is { } row ? row.SecretRevision != Guid.Empty : now.MailAccounts.Any(account => account.Id == id);

    // Puts a renewed sign-in in place of the one it was made from; another saved meanwhile stays.
    public Task RenewKey(Guid id, string before, string after) => Turn(() => Task.Run(() =>
    {
        if (secrets.Read(id) == before) secrets.Write(id, after);
        return true;
    }));

    // What reading or writing the key file can fail with.
    public static bool IsFault(Exception ex) => ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException or FormatException;
}
