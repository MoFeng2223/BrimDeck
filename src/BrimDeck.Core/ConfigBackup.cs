using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.Core.Notices;

namespace BrimDeck.Core;

// A settings backup (.brimbackup): a ZIP file that carries the settings with every profile and rule, and, as chosen when it is
// made, the custom themes, the imported sounds the settings use, the model prices added by hand and the API keys entered by hand.
// Sign-ins (WorkBuddy, the Xiaomi account, the mailboxes' codes and Microsoft sign-ins), the clipboard sync's connections, the
// clipboard history, the file transfer, the notices, the planner (agenda.json, exported on its own page) and every cache stay on
// the PC they belong to. Nothing in it is encrypted: the API keys, when chosen, are plain text in keys.json.
//
// manifest.json   format, version and time of export, the PC's name, and whether it is a backup made before an import
// settings.json   the settings as settings.json holds them, without the earlier versions' snapshots
// themes/…        the custom theme files, by their path in the themes folder ("name.json" or "folder/theme.json")
// sounds/…        the imported sound files the settings name, by their path in the sounds folder ("flash/bell.mp3")
// prices.json     the model prices added by hand
// keys.json       { source row id: API key }, when chosen
// secrets.dat     only in the backup made before an import: the key file as it was, encrypted for the Windows account, with the
//                 mailboxes' codes and sign-ins too
public static class ConfigBackup
{
    public const string Extension = ".brimbackup";
    public const int Format = 1;
    private const string ManifestEntry = "manifest.json", SettingsEntry = "settings.json", PricesEntry = "prices.json", KeysEntry = "keys.json",
        ProtectedEntry = "secrets.dat", ThemesFolder = "themes/", SoundsFolder = "sounds/";
    // What a package may hold, so that a damaged or hostile file cannot fill the memory; more than that is not written either (Write). A sound file may be as large as an import
    // allows (NoticeSounds.MaxFileBytes), and the sounds of one package together MaximumSoundBytes.
    private const long MaximumEntryBytes = 16L << 20, MaximumSoundBytes = 128L << 20, MaximumTotalBytes = (64L << 20) + MaximumSoundBytes;
    public const int MaximumThemeBytes = 256 * 1024;
    private const int MaximumEntries = 2000;
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // The settings as a package holds them: settings.json's own form, with neither the snapshots of earlier versions nor the
    // members only another build knows. A store on no folder writes nothing and keeps nothing.
    public static string SettingsText(DeckSettings settings, string? version = null)
    {
        var copy = settings.Copy();
        copy.CopilotAccountId = ""; copy.DroppedKeys = []; copy.EndedLogins = [];
        foreach (var app in copy.Apps) { app.CopilotAccountId = ""; app.LoginRevision = Guid.Empty; app.AccountUser = ""; app.AccountMark = ""; }
        return new SettingsStore(Path.GetTempPath(), version).Serialize(copy);
    }

    // Holds the content to the limits Read has, so that every package written can be read again: beyond them it throws
    // BackupException(TooLarge).
    public static void Write(Stream stream, BackupContent content)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
        int entries = 0; long total = 0, sounds = 0;
        void Add(string name, byte[] bytes, long limit = MaximumEntryBytes)
        {
            if (++entries > MaximumEntries || bytes.Length > limit || (total += bytes.Length) > MaximumTotalBytes) throw new BackupException(BackupProblem.TooLarge, null);
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var target = entry.Open();
            target.Write(bytes);
        }
        void Text(string name, string text) => Add(name, Encoding.UTF8.GetBytes(text));
        Text(ManifestEntry, JsonSerializer.Serialize(content.Manifest, Indented));
        Text(SettingsEntry, content.Settings);
        foreach (var (path, bytes) in content.Themes.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)) Add(ThemesFolder + path, bytes, MaximumThemeBytes);
        foreach (var (path, bytes) in content.Sounds.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if ((sounds += bytes.Length) > MaximumSoundBytes) throw new BackupException(BackupProblem.TooLarge, null);
            Add(SoundsFolder + path, bytes, NoticeSounds.MaxFileBytes);
        }
        if (content.Prices is { Count: > 0 } prices) Text(PricesEntry, JsonSerializer.Serialize(prices, Indented));
        if (content.Keys is { Count: > 0 } keys) Text(KeysEntry, JsonSerializer.Serialize(keys.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value), Indented));
        if (content.ProtectedSecrets is { Length: > 0 } secrets) Add(ProtectedEntry, secrets);
    }

    // Writes a package to a file: all of it, or, when it cannot be written, none of it, and a file already there stays as it was.
    public static void Save(string path, BackupContent content)
    {
        using var package = new MemoryStream();
        Write(package, content);
        WriteWhole(path, package.GetBuffer().AsSpan(0, (int)package.Length));
    }

    // The folder may be the user's own, so the file written first has a name no other file has.
    private static void WriteWhole(string path, ReadOnlySpan<byte> bytes)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try { using (stream) stream.Write(bytes); File.Move(temporary, path, true); }
        catch
        {
            try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    // Reads a package and brings its settings up to the running version (SettingsMigrations). A file that is not a package, or a
    // damaged one, throws BackupException(NotBackup); one from a later version throws BackupException(Newer).
    public static BackupPackage Read(Stream stream, Version running)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, Encoding.UTF8);
            if (zip.Entries.Count > MaximumEntries) throw Damaged();
            long total = 0;
            byte[] Bytes(ZipArchiveEntry entry, long limit)
            {
                if (entry.Length > limit || total + entry.Length > MaximumTotalBytes) throw Damaged();
                using var source = entry.Open();
                using var copy = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = source.Read(buffer)) > 0)
                {
                    // Length is what the file claims; the data itself is held to the same limits.
                    if (copy.Length + read > limit || (total += read) > MaximumTotalBytes) throw Damaged();
                    copy.Write(buffer, 0, read);
                }
                return copy.ToArray();
            }
            string? Text(string name) => zip.GetEntry(name) is { } entry ? Encoding.UTF8.GetString(Bytes(entry, MaximumEntryBytes)) : null;

            var manifest = JsonSerializer.Deserialize<BackupManifest>(Text(ManifestEntry) ?? throw Damaged()) ?? throw Damaged();
            if (manifest.Format < 1) throw Damaged();
            var made = ApplicationVersion.Parse(manifest.Version);
            if (manifest.Format > Format || made > running) throw new BackupException(BackupProblem.Newer, manifest.Version);
            var root = SettingsMigrations.Parse(Text(SettingsEntry) ?? throw Damaged());
            root.Remove("Snapshots");
            if (SettingsMigrations.VersionOf(root) > running) throw new BackupException(BackupProblem.Newer, SettingsMigrations.VersionOf(root).ToString(3));
            var settings = SettingsMigrations.Read(root, running, out _);
            // The other profiles are read only when they come into use: one that cannot be is found here, before anything is replaced.
            foreach (var profile in settings.Profiles) Profiles.With(settings, profile.Values);

            var themes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (!name.StartsWith(ThemesFolder, StringComparison.OrdinalIgnoreCase) || name.EndsWith('/')) continue;
                // Only what the themes folder itself would hold; anything else in the folder is left out.
                if (ThemePath(name[ThemesFolder.Length..]) is { } path && entry.Length <= MaximumThemeBytes) themes[path] = Bytes(entry, MaximumThemeBytes);
            }
            var sounds = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            long soundBytes = 0;
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (!name.StartsWith(SoundsFolder, StringComparison.OrdinalIgnoreCase) || name.EndsWith('/')) continue;
                // Only a file a sound can name; one too large for an import, or beyond the sounds' share, is left out.
                if (SoundPath(name[SoundsFolder.Length..]) is not { } path || entry.Length > NoticeSounds.MaxFileBytes || soundBytes + entry.Length > MaximumSoundBytes) continue;
                var bytes = Bytes(entry, NoticeSounds.MaxFileBytes);
                if ((soundBytes += bytes.Length) <= MaximumSoundBytes) sounds[path] = bytes;
            }
            var prices = Text(PricesEntry) is { } priceText ? JsonSerializer.Deserialize<List<ModelPrice>>(priceText) ?? [] : [];
            var keys = new Dictionary<Guid, string>();
            if (Text(KeysEntry) is { } keyText)
                foreach (var (id, key) in JsonSerializer.Deserialize<Dictionary<string, string>>(keyText) ?? [])
                    if (Guid.TryParse(id, out var guid) && !string.IsNullOrEmpty(key)) keys[guid] = key;
            var secrets = zip.GetEntry(ProtectedEntry) is { } protectedEntry ? Bytes(protectedEntry, MaximumEntryBytes) : null;
            return new BackupPackage(manifest, settings, themes, prices, keys, secrets) { Sounds = sounds };
        }
        // Any other failure too, since a faulty migration step can throw anything: the import then says that the file cannot be used,
        // and nothing has been written yet.
        catch (Exception ex) when (ex is not BackupException and not OutOfMemoryException)
        { throw Damaged(); }
    }

    private static BackupException Damaged() => new(BackupProblem.NotBackup, null);

    // A theme file's path inside the themes folder, as LoadFolder reads it: "name.json", or "folder/theme.json". Anything else,
    // including a path that would leave the folder, is null.
    public static string? ThemePath(string path)
    {
        var parts = path.Replace('\\', '/').Split('/');
        static bool Plain(string part) => part.Length is > 0 and <= 120 && part != "." && part != ".." && part.Trim() == part && !part.EndsWith('.')
            && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && part.IndexOfAny(['/', '\\', ':']) < 0;
        if (parts.Length == 1 && Plain(parts[0]) && parts[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return parts[0];
        if (parts.Length == 2 && Plain(parts[0]) && parts[1].Equals("theme.json", StringComparison.OrdinalIgnoreCase)) return parts[0] + "/theme.json";
        return null;
    }

    private static string InFolder(string folder, string path) => Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));

    // The files that an import is about to write over, those of the paths that are there. Throws when one cannot be read: without it the
    // backup made before the import would not bring everything back.
    private static Dictionary<string, byte[]> ReadReplaced(string folder, IEnumerable<string>? paths, Func<string, string?> safe)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in (paths ?? []).Select(safe).OfType<string>())
            if (InFolder(folder, path) is var full && File.Exists(full)) files[path] = File.ReadAllBytes(full);
        return files;
    }

    // The theme files in the user's themes folder, by their path in it. replaced: the paths an import writes (ReadReplaced).
    public static Dictionary<string, byte[]> ReadThemes(string folder, IEnumerable<string>? replaced = null)
    {
        var themes = ReadReplaced(folder, replaced, ThemePath);
        try
        {
            if (!Directory.Exists(folder)) return themes;
            var files = Directory.EnumerateFiles(folder, "*.json").Select(Path.GetFileName)
                .Concat(Directory.EnumerateDirectories(folder).Where(dir => File.Exists(Path.Combine(dir, "theme.json"))).Select(dir => Path.GetFileName(dir) + "/theme.json"));
            foreach (var file in files)
            {
                if (file is null || ThemePath(file) is not { } path || themes.ContainsKey(path)) continue;
                var full = InFolder(folder, path);
                if (new FileInfo(full).Length <= MaximumThemeBytes) themes[path] = File.ReadAllBytes(full);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return themes;
    }

    // Writes theme files into the themes folder: one with the same path is replaced, the others in the folder stay. Returns the paths
    // of those that could not be written.
    public static IReadOnlyList<string> WriteThemes(string folder, IReadOnlyDictionary<string, byte[]> themes) => WriteFiles(folder, themes, ThemePath);

    private static List<string> WriteFiles(string folder, IReadOnlyDictionary<string, byte[]> files, Func<string, string?> safe)
    {
        var failed = new List<string>();
        foreach (var (given, bytes) in files)
        {
            if (safe(given) is not { } path) continue;
            var full = InFolder(folder, path);
            try { Directory.CreateDirectory(Path.GetDirectoryName(full)!); WriteWhole(full, bytes); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed.Add(path); }
        }
        return failed;
    }

    // An imported sound's path inside the sounds folder, as a sound names it: "flash/bell.mp3" or "stay/alarm.wav". Anything
    // else, including a path that would leave the folder, is null.
    public static string? SoundPath(string path)
        => NoticeSounds.Imported(NoticeSounds.FilePrefix + path.Replace('\\', '/')) is { } file ? NoticeSounds.Group(file.Kind) + "/" + file.Name : null;

    // The imported sound files the settings name anywhere (the notices' levels, the applications' own looks, the coding agents'
    // styles, every profile), by their path in the sounds folder, once each.
    public static IReadOnlyList<string> SoundFiles(DeckSettings settings)
    {
        var found = new List<string>();
        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject item:
                    foreach (var (name, value) in item)
                    {
                        if (name == nameof(NoticeStyle.Sound) && value is System.Text.Json.Nodes.JsonValue text && text.TryGetValue(out string? sound)
                            && sound.StartsWith(NoticeSounds.FilePrefix, StringComparison.Ordinal) && SoundPath(sound[NoticeSounds.FilePrefix.Length..]) is { } path)
                            found.Add(path);
                        else Walk(value);
                    }
                    break;
                case JsonArray list:
                    foreach (var value in list) Walk(value);
                    break;
            }
        }
        Walk(JsonSerializer.SerializeToNode(settings));
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // The sound files of the sounds folder that the settings name and that are there, while they fit in a package: their paths.
    public static IReadOnlyList<string> SoundsToExport(string folder, DeckSettings settings)
    {
        var paths = new List<string>();
        long total = 0;
        foreach (var path in SoundFiles(settings))
        {
            try
            {
                var file = new FileInfo(InFolder(folder, path));
                if (!file.Exists || file.Length > NoticeSounds.MaxFileBytes || total + file.Length > MaximumSoundBytes) continue;
                paths.Add(path);
                total += file.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return paths;
    }

    // Those files, read. replaced: the paths an import writes (ReadReplaced), whether the settings name them or not. They come first;
    // the others, which stay in the folder, only while they fit.
    public static Dictionary<string, byte[]> ReadSounds(string folder, DeckSettings settings, IEnumerable<string>? replaced = null)
    {
        var sounds = ReadReplaced(folder, replaced, SoundPath);
        long total = sounds.Values.Sum(bytes => (long)bytes.Length);
        foreach (var path in SoundsToExport(folder, settings).Where(path => !sounds.ContainsKey(path)))
        {
            try
            {
                var bytes = File.ReadAllBytes(InFolder(folder, path));
                if (bytes.Length > NoticeSounds.MaxFileBytes || total + bytes.Length > MaximumSoundBytes) continue;
                sounds[path] = bytes; total += bytes.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return sounds;
    }

    // Writes sound files into the sounds folder, as WriteThemes does.
    public static IReadOnlyList<string> WriteSounds(string folder, IReadOnlyDictionary<string, byte[]> sounds) => WriteFiles(folder, sounds, SoundPath);

    // The sound files the settings name that the sounds folder does not have: their names, once each.
    public static IReadOnlyList<string> SoundsMissing(string folder, DeckSettings settings)
        => [.. SoundFiles(settings).Where(path => !File.Exists(InFolder(folder, path)))
            .Select(SoundName).Distinct(StringComparer.OrdinalIgnoreCase)];
    private static string SoundName(string path) => path[(path.IndexOf('/') + 1)..];

    // The rows whose "读取消息内容" stays as this PC has it (WeChat's changes the running WeChat, DingTalk's reads its store; both
    // are turned on here only after their own confirmation).
    public static readonly IReadOnlyList<string> ReadContentKeptHere = [WeChatRows.AppKey, DingTalkStore.AppKey];

    // The rows of an imported file whose "读取消息内容" differs from this PC's, which the import leaves as it is here.
    public static IReadOnlyList<NoticeAppRule> ReadContentDiffers(DeckSettings imported, DeckSettings current)
        => [.. ReadContentKeptHere.Select(key => imported.NoticeRule(key)).OfType<NoticeAppRule>()
            .Where(rule => rule.ReadContent != (current.NoticeRule(rule.Key)?.ReadContent ?? false))];

    // The source rows whose API key a package can carry: those that saved one (AppEntry.SecretRevision).
    public static IEnumerable<AppEntry> KeyedRows(DeckSettings settings) => settings.Apps.Where(app => app.SecretRevision != Guid.Empty);

    // The displays an imported file names that this PC does not have: the chosen displays (when the panels show on chosen ones) and
    // those in the rules, once each.
    public static IReadOnlyList<BackupDisplay> DisplaysToMatch(DeckSettings imported, IEnumerable<string> here)
    {
        var known = new HashSet<string>(here, StringComparer.OrdinalIgnoreCase);
        var named = (imported.Display == DisplayPlacement.Chosen ? imported.DisplayMonitors.Select(d => new BackupDisplay(d.Id, d.Name)) : [])
            .Concat(imported.ProfileRules.SelectMany(rule => rule.Displays).Select(d => new BackupDisplay(d.Id, d.Name)));
        return named.Where(d => d.Id.Length > 0 && !known.Contains(d.Id)).DistinctBy(d => d.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // The display of this PC to start each one at: one of the same model that neither the file names nor an earlier one took; none
    // when there is no such display.
    public static IReadOnlyList<string?> GuessDisplays(IReadOnlyList<BackupDisplay> missing, IReadOnlyList<BackupDisplay> here, IEnumerable<string> namedInFile)
    {
        var taken = new HashSet<string>(namedInFile, StringComparer.OrdinalIgnoreCase);
        var guesses = new List<string?>();
        foreach (var old in missing)
        {
            var match = here.FirstOrDefault(d => !taken.Contains(d.Id) && old.Name.Length > 0 && string.Equals(d.Name, old.Name, StringComparison.OrdinalIgnoreCase));
            if (match is not null) taken.Add(match.Id);
            guesses.Add(match?.Id);
        }
        return guesses;
    }

    // The settings an import puts in place of the current ones, before any key of the package is written (SaveQueue.PutKeys marks those that
    // were).
    // map: for a display of the file that this PC does not have, the display here that takes its place (null: none).
    // keptKey: whether this PC keeps the key of a source row that the file has too (the same row, from the same source).
    public static DeckSettings Prepare(BackupPackage package, DeckSettings current, IReadOnlyDictionary<string, BackupDisplay?> map, Func<AppEntry, bool> keptKey)
    {
        var settings = package.Settings.Copy();
        // A rule that held while the file was made has nothing to hold on here yet; its profile goes back as at a start.
        if (settings.ReturnProfile is { } back && Profiles.Find(settings, back) is not null) settings = Profiles.Switch(settings, back);
        settings.ReturnProfile = null;
        // So does pass-through such a rule turned on.
        if (settings.ClickThroughByRule) settings.ClickThrough = settings.ClickThroughByRule = false;
        BackupDisplay? Target(string id) => map.TryGetValue(id, out var target) ? target : null;
        settings.DisplayMonitors = [.. settings.DisplayMonitors.Select(d => Target(d.Id) is { } to ? d with { Id = to.Id, Name = to.Name, HardwareKey = to.HardwareKey } : d)
            .DistinctBy(d => d.Id, StringComparer.OrdinalIgnoreCase)];
        foreach (var rule in settings.ProfileRules)
        {
            foreach (var display in rule.Displays)
                if (Target(display.Id) is { } to) { display.Id = to.Id; display.Name = to.Name; display.HardwareKey = to.HardwareKey; }
            rule.Displays = [.. rule.Displays.DistinctBy(d => d.Id, StringComparer.OrdinalIgnoreCase)];
        }
        foreach (var app in settings.Apps)
        {
            var local = current.Entry(app.InstanceId);
            if (local?.QuotaSource != app.QuotaSource || local.LoginFrom != app.LoginFrom) local = null;
            // Who an account is goes with its sign-in or key, which stay on the PC they are on.
            app.AccountUser = local?.AccountUser ?? ""; app.AccountMark = local?.AccountMark ?? "";
            if (app.HasLogin)
            {
                app.LoginRevision = local?.LoginRevision ?? Guid.NewGuid();
                app.CopilotAccountId = local?.CopilotAccountId ?? "";
            }
            var here = current.Entry(app.InstanceId);
            app.SecretRevision = here is not null && here.QuotaSource == app.QuotaSource && here.SecretRevision != Guid.Empty && keptKey(here) ? here.SecretRevision : Guid.Empty;
        }
        // What belongs to this PC stays as it is here: the coding agents found and heard from (their hooks are in each tool's own
        // files), what Windows does at sign-in until the import has seen to it, what is turned on only after its confirmation here (the command line's reach, some rows' message reading), and a pause
        // of the notices.
        settings.CopilotAccountId = "";
        settings.StartupMode = current.StartupMode;
        settings.AgentDesktopOn = [.. current.AgentDesktopOn];
        settings.AgentHarnessesFound = [.. current.AgentHarnessesFound];
        settings.AgentWslFound = [.. current.AgentWslFound];
        settings.AgentHarnessesSeen = [.. current.AgentHarnessesSeen];
        foreach (var key in ReadContentKeptHere)
            if (settings.NoticeRule(key) is { } rule) rule.ReadContent = current.NoticeRule(key)?.ReadContent ?? false;
        settings.NoticeCommandAccess = current.NoticeCommandAccess;
        settings.DroppedKeys = [.. current.DroppedKeys]; settings.EndedLogins = [.. current.EndedLogins];
        settings.NoticesPausedUntil = null;
        settings.Normalize();
        return settings;
    }

    // The rows of an imported file that had an API key, and have none after the import; with notWritten, those whose key came with the
    // file too, which could not be saved.
    public static IReadOnlyList<AppEntry> KeysToEnter(BackupPackage package, DeckSettings prepared, bool notWritten = false)
        => [.. package.Settings.Apps.Where(app => app.SecretRevision != Guid.Empty && prepared.Entry(app.InstanceId) is { } row
            && (row.SecretRevision == Guid.Empty || notWritten && package.Keys.ContainsKey(app.InstanceId)))];

    // What is left to do after an import, in the order the import window lists it; a list with no names says nothing.
    public static List<ImportNote> Notes(IReadOnlyList<string> unmatchedDisplays, IReadOnlyList<string> absentDevices, IReadOnlyList<string> signIns,
        IReadOnlyList<string> keys, IReadOnlyList<string> mailboxes, IReadOnlyList<string> sync, IReadOnlyList<string> agents,
        IReadOnlyList<string> readContent, IReadOnlyList<string> sounds)
    {
        var notes = new List<ImportNote>();
        if (unmatchedDisplays.Count > 0)
            notes.Add(new(Loc.T("这些显示器没有对应，它们的设置会保留，在“配置方案”中可以删除：",
                "These displays were given no counterpart. Their settings are kept and can be removed in Profiles:"), unmatchedDisplays));
        if (absentDevices.Count > 0)
            notes.Add(new(Loc.T("这些设备现在没有连接，连接后按导入的名称和颜色显示：",
                "These devices are not connected now. Once connected, they show with the imported names and colors:"), absentDevices));
        if (signIns.Count > 0) notes.Add(new(Loc.T("这些来源需要在“AI 用量”中重新登录：", "Sign in again in AI usage for:"), signIns));
        if (keys.Count > 0) notes.Add(new(Loc.T("这些来源需要在“AI 用量”中重新填写 API 密钥：", "Enter the API key again in AI usage for:"), keys));
        if (mailboxes.Count > 0)
            notes.Add(new(Loc.T("这些邮箱需要在“通知 › 邮箱”中重新填写授权码或重新登录：", "Enter the code again, or sign in again, in Notices › Mailboxes for:"), mailboxes));
        if (sync.Count > 0) notes.Add(new(Loc.T("剪贴板同步需要在“中转站 › 多设备同步”中重新连接：", "Connect the clipboard sync again under Shelf › Sync:"), sync));
        if (agents.Count > 0) notes.Add(new(Loc.T("这些工具需要在“Agent”中开启：", "Turn these tools on in Agents:"), agents));
        if (readContent.Count > 0)
            notes.Add(new(Loc.T("这些应用需要在“通知 › 应用”中开启“读取消息内容”：", "Turn on Read message content in Notices › Apps for:"), readContent));
        if (sounds.Count > 0)
            notes.Add(new(Loc.T("这些提示音文件没有导入，提示时改用默认提示音：", "These sound files were not imported; the default sounds play instead:"), sounds));
        return notes;
    }
    public static ImportNote ThemesNotWritten(IEnumerable<string> paths) => new(Loc.T("这些主题文件无法写入主题文件夹，没有导入：", "These theme files could not be written to the themes folder and were not imported:"), [.. paths]);
    // Those of the same name that are here instead; one this PC lacks is told as missing (SoundsMissing).
    public static ImportNote SoundsKept(IEnumerable<string> paths) => new(Loc.T("这些提示音文件无法写入，仍使用这台电脑上的同名文件：", "These sound files could not be written; the files of the same name on this PC are kept:"), [.. paths.Select(SoundName).Distinct(StringComparer.OrdinalIgnoreCase)]);
    public static ImportNote CommandAccessLeft => new(Loc.T("需要让命令行读取和删除所有通知时，请在“通知 › 命令行”中开启。", "To let the command line list and remove all notices, turn that on in Notices › Command line."), []);
    public static ImportNote PricesNotWritten => new(Loc.T("手动添加的模型单价无法写入，单价没有导入。", "The model prices added by hand could not be written; the prices were not imported."), []);

    // The file name an export is given: "BrimDeck-配置-2026-11-17.brimbackup", "…-含密钥" when it carries keys.
    public static string FileName(DateTime day, bool keys) =>
        "BrimDeck-" + Loc.T("配置", "settings") + "-" + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
        + (keys ? Loc.T("-含密钥", "-with-keys") : "") + Extension;

    // The backups made before imports, the newest five kept, the one just made among them whatever the clock says.
    public const int KeptBackups = 5;
    public static string BackupFolder(string dataFolder) => Path.Combine(dataFolder, "backups");
    public static string BackupName(DateTime time) => "before-import-" + time.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + Extension;
    // The path of a new one: two within the same second get "…-2", "…-3".
    public static string NewBackup(string folder, DateTime time)
    {
        string first = Path.Combine(folder, BackupName(time)), path = first;
        for (int i = 2; File.Exists(path); i++) path = first[..^Extension.Length] + "-" + i + Extension;
        return path;
    }
    public static void PruneBackups(string folder, string made)
    {
        try
        {
            foreach (var old in Directory.EnumerateFiles(folder, "before-import-*" + Extension).Where(path => !Path.GetFileName(path).Equals(Path.GetFileName(made), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(Path.GetFileNameWithoutExtension, StringComparer.Ordinal).Skip(KeptBackups - 1).ToList())
                File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

public sealed class BackupManifest
{
    public int Format { get; set; } = ConfigBackup.Format;
    public string Version { get; set; } = "";
    public DateTimeOffset Exported { get; set; }
    public string Computer { get; set; } = "";
    // Made by BrimDeck itself just before an import, to undo it.
    public bool BeforeImport { get; set; }
}

public sealed record BackupContent(BackupManifest Manifest, string Settings, IReadOnlyDictionary<string, byte[]> Themes,
    IReadOnlyList<ModelPrice>? Prices, IReadOnlyDictionary<Guid, string>? Keys, byte[]? ProtectedSecrets = null)
{
    // The imported sound files the settings name, by their path in the sounds folder (ConfigBackup.ReadSounds).
    public IReadOnlyDictionary<string, byte[]> Sounds { get; init; } = new Dictionary<string, byte[]>();
}

public sealed record BackupPackage(BackupManifest Manifest, DeckSettings Settings, IReadOnlyDictionary<string, byte[]> Themes,
    IReadOnlyList<ModelPrice> Prices, IReadOnlyDictionary<Guid, string> Keys, byte[]? ProtectedSecrets)
{
    public IReadOnlyDictionary<string, byte[]> Sounds { get; init; } = new Dictionary<string, byte[]>();

    // The keys it carries, once the encrypted key file of a backup made before an import has been opened (ConfigBackup.Read leaves
    // it as it is).
    public BackupPackage WithKeys(IReadOnlyDictionary<Guid, string> keys) => this with { Keys = keys };
}

// A display as a file names it: its device path and its name at the time.
public sealed record BackupDisplay(string Id, string Name, string? HardwareKey = null);

// Something left to do after an import: what it is, and the names it concerns.
public sealed record ImportNote(string Text, IReadOnlyList<string> Names);

// TooLarge: more than a package may hold, met when one is written.
public enum BackupProblem { NotBackup, Newer, TooLarge }
public sealed class BackupException(BackupProblem problem, string? version) : Exception(problem.ToString())
{
    public BackupProblem Problem { get; } = problem;
    // The version that made the file, for Newer.
    public string? Version { get; } = version;
}
