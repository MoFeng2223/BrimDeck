using BrimDeck.Core;
using BrimDeck.Core.Mail;

// The order in which keys are saved and deleted, and what the settings say of them.
internal static class SaveQueueTests
{
    private sealed class Store : IProviderSecrets
    {
        public readonly Dictionary<Guid, string> Keys = [];
        public bool Refuses;
        // Runs in the middle of the next write, while the settings can still change.
        public Action? During;
        public string Read(Guid id) { lock (Keys) return Keys.GetValueOrDefault(id, ""); }
        public void Write(Guid id, string key)
        {
            if (Refuses) throw new IOException("held open");
            var during = During; During = null; during?.Invoke();
            lock (Keys) Keys[id] = key;
        }
        public void Delete(Guid id) { if (Refuses) throw new IOException("held open"); lock (Keys) Keys.Remove(id); }
    }

    public static async Task RunAsync(Action<string, bool> check)
    {
        var store = new Store(); var settings = new DeckSettings(); var drops = new List<Exception?>();
        var queue = new SaveQueue(store, () => settings, next => settings = next, (_, fault) => drops.Add(fault));
        var row = new AppEntry { QuotaSource = ProviderId.DeepSeek }; var id = row.InstanceId;
        settings.Apps = [row];
        void Choose(ProviderId source) { var next = settings.Copy(); next.Entry(id)!.QuotaSource = source; next.Entry(id)!.SecretRevision = Guid.Empty; settings = next; }
        bool Marked() => settings.Entry(id)!.SecretRevision != Guid.Empty;

        // The source changes while the key for the one before is being written, and a key for the new one is saved behind it.
        Task behind = Task.CompletedTask;
        store.During = () => { Choose(ProviderId.OpenRouter); behind = queue.KeepKey(id, ProviderId.OpenRouter, "new"); };
        await queue.KeepKey(id, ProviderId.DeepSeek, "old"); await behind; await queue.Last;
        bool latest = store.Read(id) == "new" && Marked();
        // Without a key for the new source, nothing of the old one stays; a key asked for the old source later is not written at all.
        store.During = () => Choose(ProviderId.DeepSeek);
        await queue.KeepKey(id, ProviderId.OpenRouter, "late"); await queue.Last;
        bool gone = store.Read(id) == "" && !Marked();
        await queue.KeepKey(id, ProviderId.OpenRouter, "stray"); await queue.Last;
        check("A key follows the source it was entered for, whatever changes while it is written", latest && gone && store.Read(id) == "" && !Marked());

        await queue.KeepKey(id, ProviderId.DeepSeek, "kept"); var revision = settings.Entry(id)!.SecretRevision;
        store.Refuses = true; bool failed = false;
        try { await queue.KeepKey(id, ProviderId.DeepSeek, "refused"); } catch (IOException) { failed = true; }
        store.Refuses = false;
        check("A key that could not be written leaves the one before and its mark, and the queue goes on",
            failed && settings.Entry(id)!.SecretRevision == revision && store.Read(id) == "kept");

        // Removed and brought back before its key was due; then removed for good, first while the file cannot be written.
        drops.Clear();
        await queue.DropKeys([id]); bool stayed = store.Read(id) == "kept";
        settings = settings.Copy(); settings.Apps = [];
        store.Refuses = true; await queue.DropKeys([id]); store.Refuses = false;
        bool told = drops is [null, IOException] && store.Read(id) == "kept";
        await queue.DropKeys([id]);
        check("The key of a removed row is deleted only while no row holds it, and a failure is told", stayed && told && store.Read(id) == "");

        var mailbox = new MailAccount { Provider = "outlook", Address = "someone@outlook.com" }; settings.MailAccounts = [mailbox];
        store.Keys[mailbox.Id] = "signed in again";
        await queue.RenewKey(mailbox.Id, "earlier", "renewed"); bool newer = store.Read(mailbox.Id) == "signed in again";
        await queue.RenewKey(mailbox.Id, "signed in again", "renewed");
        check("A renewed sign-in replaces only the one it was made from", newer && store.Read(mailbox.Id) == "renewed");

        // Work that asks for a turn of its own while it goes on gets the next one.
        var order = new List<int>(); Task inner = Task.CompletedTask;
        var outer = queue.Turn(async () => { inner = queue.Turn(() => { order.Add(2); return Task.FromResult(true); }); await Task.Delay(20); order.Add(1); return true; });
        await outer; await inner;
        check("One turn at a time, in the order asked for", order.SequenceEqual([1, 2]));
    }
}
