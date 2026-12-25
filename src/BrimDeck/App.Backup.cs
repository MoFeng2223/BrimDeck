using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace BrimDeck;

// Exporting and importing the settings (ConfigBackup). An import replaces the settings, adds the file's themes, sounds and prices
// to those here, writes its API keys, and first saves what it replaces in a backup of its own, which imports back the same way
// (the mailboxes' codes and sign-ins with it).
public partial class App
{
    // The API keys entered by hand that an export can carry: the rows that saved one and whose key this account can read.
    private Dictionary<Guid, string> ReadKeys(DeckSettings settings)
    {
        var keys = new Dictionary<Guid, string>();
        foreach (var app in ConfigBackup.KeyedRows(settings))
            if (ReadKey(app.InstanceId) is { Length: > 0 } key) keys[app.InstanceId] = key;
        return keys;
    }

    private string? ReadKey(Guid id)
    {
        try { return Secrets.Read(id); }
        catch (Exception ex) when (SaveQueue.IsFault(ex)) { return null; }
    }

    // The folder of the imported sounds (NoticeSounds.Folder), inside the data folder.
    internal string SoundFolder => Path.Combine(Store.DirectoryPath, NoticeSounds.Folder);

    // How much of each part an export of these settings can carry. Reads files, as ExportContent does: for the background, with a copy of
    // the settings (SettingsNow).
    internal (int Themes, int Sounds, int Prices, int Keys) CountExport(DeckSettings settings)
        => (ConfigBackup.ReadThemes(PanelTheme.Folder).Count, ConfigBackup.SoundsToExport(SoundFolder, settings).Count, Prices.ManualModels.Count, ReadKeys(settings).Count);

    private BackupManifest Manifest(bool beforeImport = false)
        => new() { Version = ApplicationVersion.Current, Exported = DateTimeOffset.Now, Computer = Environment.MachineName, BeforeImport = beforeImport };

    private BackupContent ExportContent(DeckSettings settings, bool themes, bool sounds, bool prices, bool keys)
        => new(Manifest(), ConfigBackup.SettingsText(settings), themes ? ConfigBackup.ReadThemes(PanelTheme.Folder) : new Dictionary<string, byte[]>(),
            prices ? Prices.ManualModels : null, keys ? ReadKeys(settings) : null)
            { Sounds = sounds ? ConfigBackup.ReadSounds(SoundFolder, settings) : new Dictionary<string, byte[]>() };

    // The backup made before this package is imported: all of it, with every file the import writes over and the key file as it is, still
    // encrypted for this Windows account. Throws when one of them is there and cannot be read.
    private BackupContent ContentBefore(BackupPackage package, DeckSettings settings)
    {
        byte[]? secrets = null;
        try { secrets = File.ReadAllBytes(Path.Combine(Store.DirectoryPath, "secrets.dat")); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
        return new(Manifest(beforeImport: true), ConfigBackup.SettingsText(settings), ConfigBackup.ReadThemes(PanelTheme.Folder, package.Themes.Keys), Prices.ManualModels, null, secrets)
            { Sounds = ConfigBackup.ReadSounds(SoundFolder, settings, package.Sounds.Keys) };
    }

    // Exports the settings as they are now to a file, one export after another. The settings and the keys are read in one turn (Saves), so
    // that the keys are those of the settings' own sources. Closing the window does not end it, and an exit waits for it (FinishWriting,
    // on the UI thread, which the writing therefore stays away from).
    private Task _exporting = Task.CompletedTask;
    internal Task ExportAsync(string path, bool themes, bool sounds, bool prices, bool keys)
    {
        var content = Saves.Turn(() => { var settings = SettingsNow(); return Task.Run(() => ExportContent(settings, themes, sounds, prices, keys)); });
        return _exporting = Write(_exporting);
        async Task Write(Task before)
        {
            await Task.WhenAny(before).ConfigureAwait(false);
            var whole = await content.ConfigureAwait(false);
            await Task.Run(() => ConfigBackup.Save(path, whole)).ConfigureAwait(false);
        }
    }

    // Reads a package. The keys of a backup made before an import (its source rows' and its mailboxes') are opened with this Windows
    // account; those it cannot open stay out.
    internal static BackupPackage OpenPackage(string path)
    {
        BackupPackage package;
        using (var stream = File.OpenRead(path)) package = ConfigBackup.Read(stream, ApplicationVersion.Parse(ApplicationVersion.Current));
        if (package.ProtectedSecrets is not { Length: > 0 } file || package.Keys.Count > 0) return package;
        var keys = new Dictionary<Guid, string>();
        try
        {
            foreach (var (id, encrypted) in ProviderSecrets.Parse(file))
            {
                if (!Keyed(package.Settings, id)) continue;
                try
                {
                    var plain = ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser);
                    try { keys[id] = Encoding.UTF8.GetString(plain); }
                    finally { CryptographicOperations.ZeroMemory(plain); }
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException) { }
            }
        }
        catch (JsonException) { }
        return package.WithKeys(keys);
    }

    // A source row or a mailbox of the settings: what a key or a code is saved for.
    private static bool Keyed(DeckSettings settings, Guid id) => settings.Entry(id) is not null || settings.MailAccounts.Any(account => account.Id == id);

    // Written: whether the settings reached their file; when they did not, they are in use but gone at the next start.
    internal sealed record ImportOutcome(string BackupPath, IReadOnlyList<ImportNote> Notes, bool Written);

    // Replaces the settings with the package's. map: the display here that takes the place of each display of the file that this
    // PC does not have (ConfigBackup.DisplaysToMatch). Throws (SaveQueue.IsFault, or BackupException for more than a backup can hold)
    // when what is replaced cannot be backed up whole; nothing has changed then. Called on the UI thread; the files are read and written
    // away from it. The whole import is one turn (Saves), so no key changes while it goes on, and an exit waits for it.
    internal Task<ImportOutcome> ImportAsync(BackupPackage package, IReadOnlyDictionary<string, BackupDisplay?> map) => Saves.Turn(async () =>
    {
        // The settings are replaced as soon as a backup holds them as they are: changed while it was written, they are backed up again.
        string folder = ConfigBackup.BackupFolder(DataHome.Folder(DataPart.Backups)), backup = "";
        DeckSettings prepared; int saved;
        do
        {
            (var current, saved) = (SettingsNow(), _edits);
            prepared = await Task.Run(() =>
            {
                var next = ConfigBackup.Prepare(package, current, map, here => ReadKey(here.InstanceId) is { Length: > 0 });
                Directory.CreateDirectory(folder);
                if (backup.Length == 0) backup = ConfigBackup.NewBackup(folder, DateTime.Now);
                ConfigBackup.Save(backup, ContentBefore(package, current));
                return next;
            });
        } while (saved != _edits);
        // What Windows does at sign-in, until WriteImported has seen to it.
        prepared.StartupMode = Settings.StartupMode;
        UpdateSettings(prepared);

        // The rest of the package follows; what cannot be written is told in the notes.
        var (notes, themes, startup) = await Task.Run(() => { ConfigBackup.PruneBackups(folder, backup); return WriteImported(package); });
        if (themes is not null) ThemesRead(themes);
        if (startup is { } mode && mode != Settings.StartupMode) { Settings.StartupMode = mode; QueueSave(); }
        // A key is for the source it has in the file, and is there only once it has been written. The quotas and the mailboxes are then
        // read with it, as after any change of a key (UpdateSettings).
        bool keysLost = false;
        try { await Saves.PutKeys(package.Keys, (now, id) => now.Entry(id) is { } row ? row.QuotaSource == package.Settings.Entry(id)?.QuotaSource : now.MailAccounts.Any(account => account.Id == id)); }
        catch (Exception ex) when (SaveQueue.IsFault(ex)) { NoticeCenter.Log(ex); keysLost = true; }
        bool written = await FlushSettings();
        notes.AddRange(await ImportNotes(package, map, keysLost));
        return new ImportOutcome(backup, notes, written);
    });

    // A copy of the settings as they are, for the background to work with.
    private DeckSettings SettingsNow() { Profiles.Keep(Settings); return Settings.Copy(); }

    // The package's files, prices and way of starting. Themes: the themes folder as read after it, null when the package has none.
    // Startup: the way of starting Windows has now, null when it cannot be read.
    private (List<ImportNote> Notes, IReadOnlyList<PanelThemeInfo>? Themes, StartupMode? Startup) WriteImported(BackupPackage package)
    {
        var notes = new List<ImportNote>();
        IReadOnlyList<PanelThemeInfo>? themes = null;
        if (package.Themes.Count > 0)
        {
            if (ConfigBackup.WriteThemes(PanelTheme.Folder, package.Themes) is { Count: > 0 } failed) notes.Add(ConfigBackup.ThemesNotWritten(failed));
            themes = PanelTheme.ReadFolder();
        }
        var kept = ConfigBackup.WriteSounds(SoundFolder, package.Sounds).Where(path => File.Exists(Path.Combine(SoundFolder, path))).ToList();
        if (kept.Count > 0) notes.Add(ConfigBackup.SoundsKept(kept));
        if (package.Prices.Count > 0 && Prices.MergeManual(package.Prices) < 0)
            notes.Add(ConfigBackup.PricesNotWritten);
        // Starting with Windows is Windows' to say (StartupRegistration); the file's choice between off and on is made there too. High
        // priority, on either side, needs an administrator's approval and is left to the settings page.
        StartupMode? startup = null;
        try
        {
            var wanted = package.Settings.StartupMode; var current = StartupRegistration.Mode();
            if (wanted != current && wanted != StartupMode.HighPriority && current != StartupMode.HighPriority)
                StartupRegistration.SetEnabled(wanted == StartupMode.On);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        try { startup = StartupRegistration.Mode(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return (notes, themes, startup);
    }

    // The coding agents the imported file had heard from that are not turned on here: their hooks are in each tool's own files,
    // which an import does not change.
    internal static IReadOnlyList<string> AgentsToTurnOn(DeckSettings imported)
    {
        var paths = AgentPaths.Current();
        return [.. imported.AgentHarnessesSeen.Select(AgentHarnesses.Find).OfType<AgentHarness>()
            .Where(harness => AgentHookFiles.State(harness, paths, BrimCommand.HookFile) is not (HookState.Installed or HookState.Outdated))
            .Select(harness => harness.Name).Distinct()];
    }

    // What is left to do here after an import: displays given no counterpart, devices not connected, sign-ins, keys, mailboxes, the
    // clipboard sync, coding agents and message reading to turn on, and sound files this PC lacks.
    private async Task<List<ImportNote>> ImportNotes(BackupPackage package, IReadOnlyDictionary<string, BackupDisplay?> map, bool keysLost)
    {
        var prepared = Settings.Copy();
        var here = Displays.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unmatched = ConfigBackup.DisplaysToMatch(package.Settings, here).Where(d => !map.TryGetValue(d.Id, out var to) || to is null)
            .Select(d => d.Name.Length > 0 ? d.Name : Loc.T("显示器", "Display")).ToList();
        // Only while the devices are being read is it known which ones are connected.
        var absent = new List<string>();
        if (Devices is { Settled: true, Demand: DeviceDemand.Watch } devices)
        {
            var connected = devices.All.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
            absent = prepared.DeviceChoices.Where(c => !connected.Contains(c.Key)).Select(c => string.IsNullOrWhiteSpace(c.Label) ? c.Name : c.Label!).Where(n => n.Length > 0).Distinct().ToList();
        }
        var sync = new List<string>();
        if (prepared.WeTypeClipboardSync && !ClipboardSync.Connected(false)) sync.Add(Loc.T("微信输入法", "WeType"));
        if (prepared.DoubaoClipboardSync && !ClipboardSync.Connected(true)) sync.Add(Loc.T("豆包输入法", "Doubao IME"));
        if (prepared.LanClipboardSync && ClipboardSync.Accounts.Lan is null) sync.Add(Loc.T("局域网", "Local network"));
        // The rest looks at files: sign-ins, keys, the coding agents' own settings, sounds.
        return await Task.Run(() =>
        {
            var signIns = new List<string>();
            foreach (var edition in new[] { WorkBuddyUsage.China, WorkBuddyUsage.International, WorkBuddyUsage.CodeBuddy, WorkBuddyUsage.CodeBuddyCn })
                if (prepared.Apps.Any(a => a.Enabled && a.QuotaSource == edition.Id && !Usage.WorkBuddyConnected(edition.Id, a.LoginKey)))
                    signIns.Add(AppPresets.Name(edition.Id));
            if (prepared.Apps.Any(a => a.Enabled && a.QuotaSource == ProviderId.MiMo && !MiMo.SignedIn(a.LoginKey))) signIns.Add(AppPresets.Name(ProviderId.MiMo));
            if (prepared.Apps.Any(a => a.Enabled && a.QuotaSource == ProviderId.Muse && !Muse.SignedIn(a.LoginKey))) signIns.Add(AppPresets.Name(ProviderId.Muse));
            var keys = ConfigBackup.KeysToEnter(package, prepared, keysLost).Select(a => prepared.Entry(a.InstanceId)?.Name ?? a.Name).Distinct().ToList();
            var mailboxes = prepared.MailAccounts.Where(account => account.Enabled && (keysLost && package.Keys.ContainsKey(account.Id) || ReadKey(account.Id) is not { Length: > 0 })).Select(account => account.Address).Distinct().ToList();
            var readContent = ConfigBackup.ReadContentKeptHere.Select(key => package.Settings.NoticeRule(key)).OfType<NoticeAppRule>()
                .Where(rule => rule.ReadContent && prepared.NoticeRule(rule.Key)?.ReadContent != true).Select(rule => rule.Name).ToList();
            var notes = ConfigBackup.Notes(unmatched, absent, signIns, keys, mailboxes, sync, AgentsToTurnOn(package.Settings), readContent,
                ConfigBackup.SoundsMissing(SoundFolder, prepared));
            if (package.Settings.NoticeCommandAccess && !prepared.NoticeCommandAccess) notes.Add(ConfigBackup.CommandAccessLeft);
            return notes;
        });
    }
}
