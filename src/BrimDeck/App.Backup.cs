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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException or FormatException) { return null; }
    }

    // The folder of the imported sounds (NoticeSounds.Folder), inside the data folder.
    internal string SoundFolder => Path.Combine(Store.DirectoryPath, NoticeSounds.Folder);

    // How much of each part an export of these settings can carry. Reads files, as ExportContent does: for the background, with a copy of
    // the settings (SettingsNow).
    internal (int Themes, int Sounds, int Prices, int Keys) CountExport(DeckSettings settings)
        => (ConfigBackup.ReadThemes(PanelTheme.Folder).Count, ConfigBackup.SoundsToExport(SoundFolder, settings).Count, Prices.ManualModels.Count, ReadKeys(settings).Count);

    private BackupContent ExportContent(DeckSettings settings, bool themes, bool sounds, bool prices, bool keys, bool beforeImport = false)
    {
        var manifest = new BackupManifest { Version = ApplicationVersion.Current, Exported = DateTimeOffset.Now, Computer = Environment.MachineName, BeforeImport = beforeImport };
        byte[]? secrets = null;
        // The backup made before an import keeps the key file as it is, still encrypted for this Windows account.
        if (beforeImport)
        {
            var file = Path.Combine(Store.DirectoryPath, "secrets.dat");
            try { if (File.Exists(file)) secrets = File.ReadAllBytes(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return new BackupContent(manifest, ConfigBackup.SettingsText(settings),
            themes ? ConfigBackup.ReadThemes(PanelTheme.Folder) : new Dictionary<string, byte[]>(),
            prices ? Prices.ManualModels : null, keys ? ReadKeys(settings) : null, secrets)
            { Sounds = sounds ? ConfigBackup.ReadSounds(SoundFolder, settings) : new Dictionary<string, byte[]>() };
    }

    // Exports the settings as they are now to a file, away from the UI thread it is called on, one export after another. Closing the
    // window does not end it, and an exit waits for it (FinishWriting).
    private Task _exporting = Task.CompletedTask;
    internal Task ExportAsync(string path, bool themes, bool sounds, bool prices, bool keys)
    {
        var settings = SettingsNow();
        return _exporting = _exporting.ContinueWith(_ => ConfigBackup.Save(path, ExportContent(settings, themes, sounds, prices, keys)),
            CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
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
            foreach (var (id, encrypted) in JsonSerializer.Deserialize<Dictionary<Guid, string>>(file) ?? [])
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

    internal sealed record ImportOutcome(string BackupPath, IReadOnlyList<ImportNote> Notes);

    // The import under way, if any. BrimDeck does not exit in the middle of one: its files would be here without the settings they belong
    // to. While there is one, act waits for its end (on the UI thread) and this is true.
    private Task _importing = Task.CompletedTask;
    private bool AfterImport(Action act)
    {
        if (_importing.IsCompleted) return false;
        _importing.ContinueWith(_ => Dispatcher.BeginInvoke(act), TaskScheduler.Default);
        return true;
    }

    // Replaces the settings with the package's. map: the display here that takes the place of each display of the file that this
    // PC does not have (ConfigBackup.DisplaysToMatch). Throws (IsSecretFault) when the backup of what is replaced or the key file
    // cannot be written, before anything changes. Called on the UI thread; the files are read and written away from it, and the
    // settings are replaced on it, in one go.
    internal Task<ImportOutcome> ImportAsync(BackupPackage package, IReadOnlyDictionary<string, BackupDisplay?> map)
    {
        var import = ImportAfter(_importing, package, map);
        _importing = import;
        return import;
    }

    private async Task<ImportOutcome> ImportAfter(Task before, BackupPackage package, IReadOnlyDictionary<string, BackupDisplay?> map)
    {
        await Task.WhenAny(before);
        // Nothing changes until the backup holds the settings as they are: changed while it was written, they are backed up again.
        string folder = ConfigBackup.BackupFolder(DataHome.Folder(DataPart.Backups)), backup = Path.Combine(folder, ConfigBackup.BackupName(DateTime.Now));
        BackupContent replaced; DeckSettings current; int saved;
        do
        {
            // The deletion of a removed mailbox's code comes before the key file is read, and before the import writes to it.
            await Task.WhenAny(_keepingSecrets);
            (current, saved) = (SettingsNow(), _edits);
            replaced = await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                var content = ExportContent(current, themes: true, sounds: true, prices: true, keys: false, beforeImport: true);
                ConfigBackup.Save(backup, content);
                return content;
            });
        } while (saved != _edits);
        var (keyed, secrets) = await Task.Run(() =>
        {
            ConfigBackup.PruneBackups(folder);
            return (KeyedHere(current), SecretsBefore(package, current));
        });
        // A mailbox's code is in place before the settings start its connection (Mail.ApplySettings in UpdateSettings), which reads
        // it at once. Its id is in the new settings, so UpdateSettings does not delete it.
        if (secrets.Count > 0) await KeepSecrets(secrets);
        var (notes, themes, startup) = await Task.Run(() => WriteImported(package));
        // Settings changed while the files were written are replaced too, so the backup takes them in; what it already holds besides them
        // was read before the import. When this fails, the backup stays as first written, without that last change.
        while (saved != _edits)
        {
            (current, saved) = (SettingsNow(), _edits);
            try
            {
                keyed = await Task.Run(() =>
                {
                    ConfigBackup.Save(backup, replaced with { Settings = ConfigBackup.SettingsText(current) });
                    return KeyedHere(current);
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { break; }
        }

        // From here to the end of FlushSettings nothing waits, so no change can come between.
        var prepared = ConfigBackup.Prepare(package, Settings, map, here => keyed.Contains(here.InstanceId));
        if (startup is { } mode) prepared.StartupMode = mode;
        if (themes is not null) ThemesRead(themes);
        UpdateSettings(prepared);
        FlushSettings();

        // A source row's key is written after: UpdateSettings deletes the key of a row whose source changed, and the row's source before
        // must not be asked with it. The quotas are then read again with the keys.
        var rowKeys = package.Keys.Where(key => Settings.Entry(key.Key) is not null).ToDictionary();
        if (rowKeys.Count > 0)
        {
            try { await KeepSecrets(rowKeys); _ = Deck.RefreshAutomaticallyAsync(queueIfBusy: true); }
            catch (Exception ex) when (IsSecretFault(ex)) { }
        }
        notes.AddRange(await ImportNotes(package, map));
        return new(backup, notes);
    }

    // A copy of the settings as they are, for the background to work with.
    private DeckSettings SettingsNow() { Profiles.Keep(Settings); return Settings.Copy(); }
    private HashSet<Guid> KeyedHere(DeckSettings settings) => [.. ReadKeys(settings).Keys];

    // What the key file takes before the settings change: the imported mailboxes' codes, and nothing any more (empty) for the rows here
    // that the import removes or gives another source, so that UpdateSettings finds no key to delete.
    private static Dictionary<Guid, string> SecretsBefore(BackupPackage package, DeckSettings current)
    {
        var secrets = ConfigBackup.KeyedRows(current).Where(row => package.Settings.Entry(row.InstanceId)?.QuotaSource != row.QuotaSource).ToDictionary(row => row.InstanceId, _ => "");
        foreach (var account in package.Settings.MailAccounts)
            if (package.Keys.TryGetValue(account.Id, out var code)) secrets[account.Id] = code;
        return secrets;
    }

    // The package's files, prices and way of starting, in place before the settings that use them. Themes: the themes folder as read
    // after it, null when the package has none. Startup: the way of starting Windows has now, null when it cannot be read.
    private (List<ImportNote> Notes, IReadOnlyList<PanelThemeInfo>? Themes, StartupMode? Startup) WriteImported(BackupPackage package)
    {
        var notes = new List<ImportNote>();
        IReadOnlyList<PanelThemeInfo>? themes = null;
        if (package.Themes.Count > 0)
        {
            try { ConfigBackup.WriteThemes(PanelTheme.Folder, package.Themes); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { notes.Add(ConfigBackup.ThemesNotWritten); }
            themes = PanelTheme.ReadFolder();
        }
        // A sound file that cannot be written is told among those the settings name and this PC lacks (ImportNotes).
        if (package.Sounds.Count > 0)
        {
            try { ConfigBackup.WriteSounds(SoundFolder, package.Sounds); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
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
    private async Task<List<ImportNote>> ImportNotes(BackupPackage package, IReadOnlyDictionary<string, BackupDisplay?> map)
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
            var keys = ConfigBackup.KeysToEnter(package, prepared).Select(a => prepared.Entry(a.InstanceId)?.Name ?? a.Name).Distinct().ToList();
            var mailboxes = prepared.MailAccounts.Where(account => account.Enabled && ReadKey(account.Id) is not { Length: > 0 }).Select(account => account.Address).Distinct().ToList();
            var readContent = ConfigBackup.ReadContentKeptHere.Select(key => package.Settings.NoticeRule(key)).OfType<NoticeAppRule>()
                .Where(rule => rule.ReadContent && prepared.NoticeRule(rule.Key)?.ReadContent != true).Select(rule => rule.Name).ToList();
            return ConfigBackup.Notes(unmatched, absent, signIns, keys, mailboxes, sync, AgentsToTurnOn(package.Settings), readContent,
                ConfigBackup.SoundsMissing(SoundFolder, prepared));
        });
    }
}
