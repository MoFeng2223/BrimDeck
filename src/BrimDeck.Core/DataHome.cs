using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;

namespace BrimDeck.Core;

// The parts of BrimDeck's data that can be kept in a folder of their own (General › 存储). Each keeps its usual names in
// that folder (Names), so a part that follows the data folder and one kept elsewhere hold the same files.
public enum DataPart { Agenda, Shelf, Notices, Updates, Themes, Backups }

// A file still where the data used to be, and why (DataMove.Reason). Length and Written are what it was when it was copied to
// the new place; null when it was not copied as it is now, or when an earlier version recorded it, which kept neither.
public sealed record DataLeftoverFile(string Path, string Reason)
{
    public long? Length { get; init; }
    public DateTime? Written { get; init; }
}

// What a move left behind: the folder it moved from and the files still there.
public sealed record DataLeftover(string Folder, IReadOnlyList<DataLeftoverFile> Files);

// A place chosen for data that meets data in use: that of a part kept apart, or the data folder (Part null).
public enum DataMeeting { Same, Inside, Holds }
public sealed record DataConflict(DataPart? Part, string Folder, DataMeeting How);

// Where the data is: the data folder (null: the default one) and the parts kept elsewhere. The data folder is one that was
// empty, new or BrimDeck's own when chosen (CanHoldData); a part kept elsewhere only ever has its own names in its folder.
public sealed record DataPlaces
{
    public string? Root { get; init; }
    public IReadOnlyDictionary<DataPart, string> Parts { get; init; } = new Dictionary<DataPart, string>();
    public DataLeftover? Leftover { get; init; }

    public static DataPlaces Defaults { get; } = new();
    public DataPlaces WithPart(DataPart part, string? folder)
    {
        var parts = new Dictionary<DataPart, string>(Parts);
        if (folder is null) parts.Remove(part); else parts[part] = folder;
        return this with { Parts = parts };
    }
}

// The data folder of this Windows user. By default %LOCALAPPDATA%\BrimDeck; the user may move it, and parts of it, elsewhere.
// The default folder always keeps data-location.json, which says where everything is, so it is read before anything else, and
// the ledger of the Windows banners earlier versions turned off (the uninstaller reads it there).
public static class DataHome
{
    public const string FolderName = "BrimDeck", PlaceFile = "data-location.json";
    // The request a move is started with and what it came to (DataMover), both kept in the default folder.
    public const string MoveRequestFile = "data-move.json", MoveResultFile = "data-move-result.json";

    public static string Default { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);
    public static DataPlaces Places { get; private set; } = DataPlaces.Defaults;
    public static string Root => Places.Root ?? Default;
    public static bool Moved => Places.Root is not null;

    // The folder a part's files are in.
    public static string Folder(DataPart part) => Places.Parts.TryGetValue(part, out var folder) ? folder : Root;
    public static bool KeptApart(DataPart part) => Places.Parts.ContainsKey(part);

    // A folder that is offline or cannot be listed must never be treated as an empty source.
    public static Exception? FolderError(string folder)
    {
        try
        {
            using var items = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            items.MoveNext();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex; }
    }

    // The names a part keeps in its folder.
    public static IReadOnlyList<string> Names(DataPart part) => part switch
    {
        DataPart.Agenda => ["agenda"],
        DataPart.Shelf => ["shelf.dat", "shelf"],
        DataPart.Notices => ["notices"],
        DataPart.Updates => ["updates"],
        DataPart.Themes => ["themes"],
        _ => ["backups"],
    };

    // What never leaves the default folder.
    public static readonly IReadOnlySet<string> StaysHome = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { PlaceFile, PlaceFile + ".tmp", MoveRequestFile, MoveResultFile, MoveResultFile + ".tmp", "notice-banners.json", "notice-banners.json.bak" };

    // Tests point the default folder elsewhere.
    public static void UseDefault(string folder) { Default = folder; Places = DataPlaces.Defaults; }

    public static string PlacePath => Path.Combine(Default, PlaceFile);

    // Only a missing file means defaults. Leave the last good locations intact on any read error.
    public static DataPlaces Load()
    {
        Places = Read(PlacePath);
        return Places;
    }

    public static DataPlaces Read(string path)
    {
        PlaceFileData file;
        try
        {
            // File.Exists also returns false on access errors.
            file = JsonSerializer.Deserialize<PlaceFileData>(File.ReadAllText(path), Json) ?? throw new InvalidDataException();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return DataPlaces.Defaults; }
        catch (JsonException ex) { throw new InvalidDataException(PlaceFile, ex); }

        if (file.Root is not null && !Usable(file.Root)) throw new InvalidDataException(PlaceFile);
        var parts = new Dictionary<DataPart, string>();
        foreach (var (name, folder) in file.Parts ?? [])
        {
            if (!Enum.TryParse<DataPart>(name, true, out var part) || !Enum.IsDefined(part)) continue;
            if (!Usable(folder)) throw new InvalidDataException(PlaceFile);
            parts[part] = folder;
        }
        DataLeftover? leftover = null;
        if (file.Leftover is { } left)
        {
            if (!Usable(left.Folder) || left.Files is not { Count: > 0 } files || files.Any(f => f?.Path is not { Length: > 0 }))
                throw new InvalidDataException(PlaceFile);
            string Relative(string at) => Path.IsPathFullyQualified(at) && Within(at, left.Folder!) ? Path.GetRelativePath(left.Folder!, at) : at;
            leftover = new(left.Folder!, files.Select(f => new DataLeftoverFile(Relative(f.Path!), f.Reason ?? "") { Length = f.Length, Written = f.Written }).ToList());
        }
        if (file.Root is null && file.Parts is not { Count: > 0 } && leftover is null) throw new InvalidDataException(PlaceFile);
        return new DataPlaces { Root = file.Root, Parts = parts, Leftover = leftover };
    }

    public static bool TryLoad([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out Exception? error)
    {
        try { Load(); error = null; return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { error = ex; return false; }
    }

    // Writes where the data is, through a temporary file; the default places leave no file behind. A file left behind by an
    // earlier move that is data in use at these places is no longer a leftover.
    public static void Save(DataPlaces places)
    {
        if (places.Leftover is { } recorded)
        {
            var used = InUse(recorded.Folder, places);
            var files = recorded.Files.Where(f => !used(f.Path)).ToList();
            if (files.Count < recorded.Files.Count) places = places with { Leftover = files.Count > 0 ? recorded with { Files = files } : null };
        }
        Directory.CreateDirectory(Default);
        string path = PlacePath;
        if (places.Root is null && places.Parts.Count == 0 && places.Leftover is null)
        {
            File.Delete(path);
            Places = places;
            return;
        }
        var file = new PlaceFileData
        {
            Root = places.Root,
            Parts = places.Parts.ToDictionary(pair => pair.Key.ToString().ToLowerInvariant(), pair => pair.Value),
            Leftover = places.Leftover is { } left ? new() { Folder = left.Folder, Files = [.. left.Files.Select(f => new LeftoverFileData { Path = Written(left.Folder, f), Reason = f.Reason, Length = f.Length, Written = f.Written })] } : null,
        };
        // A file not known to be copied is written with its full path: versions that delete every listed file without checking
        // refuse those (DataRemoval.SafeEntry).
        static string Written(string folder, DataLeftoverFile file) =>
            file.Length is null && Path.Combine(folder, file.Path) is var full && Within(full, folder) ? full : file.Path;
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(file, Json));
        File.Move(temp, path, true);
        Places = places;
    }

    private static bool Usable(string? folder) => folder is { Length: > 0 } && FullPath(folder) is not null && Path.IsPathFullyQualified(folder);

    // The folder the user chose or typed, as a full path; null when the text is not a full path. Quotes around it are dropped.
    public static string? FullPath(string text)
    {
        text = text.Trim().Trim('"').Trim();
        if (text.Length == 0 || !Path.IsPathFullyQualified(text)) return null;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(text)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    // Whether a folder can become the data folder: not there yet, empty, or holding BrimDeck's settings. Everything in the data
    // folder is taken as BrimDeck's (it moves with the data, and uninstalling with the data deleted removes it), so a folder of
    // the user's own files is refused. What stays in the default folder (StaysHome) does not count.
    public static bool CanHoldData(string folder)
    {
        try
        {
            if (!Directory.Exists(folder) || File.Exists(Path.Combine(folder, "settings.json"))) return true;
            return DataMove.Entries(folder, null, StaysHome).Count == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    // Whether inner is folder itself or inside it.
    public static bool Within(string inner, string folder)
    {
        string a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(inner)) + Path.DirectorySeparatorChar;
        string b = Path.GetFullPath(folder);
        if (!Path.EndsInDirectorySeparator(b)) b += Path.DirectorySeparatorChar;
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    }

    // Where a file of the data is now, from its path under the folder the data was in.
    public static string Current(string relative)
    {
        string top = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        foreach (var part in Places.Parts.Keys)
            if (Names(part).Contains(top, StringComparer.OrdinalIgnoreCase)) return Path.Combine(Folder(part), relative);
        return Path.Combine(Root, relative);
    }

    // Tells which paths under a folder are data in use at the given places (or what stays in the default folder): everything in
    // the data folder but the names of parts kept apart, and those names in the parts' own folders.
    public static Func<string, bool> InUse(string folder, DataPlaces places)
    {
        string at = Real(folder), root = Real(places.Root ?? Default), home = Real(Default);
        var apart = places.Parts.SelectMany(pair => Areas(Real(pair.Value), Names(pair.Key))).ToList();
        var unused = Areas(root, places.Parts.Keys.SelectMany(Names));
        var stays = Areas(home, StaysHome);
        return relative =>
        {
            string path = Path.Combine(at, relative);
            bool In(List<string> areas) => areas.Any(area => Within(path, area));
            return In(apart) || In(stays) || Within(path, root) && !In(unused);
        };
    }
    private static List<string> Areas(string folder, IEnumerable<string> names) => [.. names.Select(name => Path.Combine(folder, name))];

    // What keeps the data folder (part null) or a part from going to a folder; null when nothing does. Checked by the settings
    // and again by the move itself. The data folder takes everything in it along, so it can be neither inside another place nor
    // hold one; a part's folder can be shared, so only what is under the parts' own names must not meet.
    public static DataConflict? Conflict(DataPlaces places, DataPart? part, string to)
    {
        string root = places.Root ?? Default, target = Real(to);
        DataConflict? Meets(DataPart? with, string folder, string mine, string theirs) =>
            Same(mine, theirs) ? new(with, folder, DataMeeting.Same) : Within(mine, theirs) ? new(with, folder, DataMeeting.Inside)
            : Within(theirs, mine) ? new(with, folder, DataMeeting.Holds) : null;
        if (part is not { } moving)
            return Meets(null, root, target, Real(root)) ?? places.Parts.Select(pair => Meets(pair.Key, pair.Value, target, Real(pair.Value))).FirstOrDefault(met => met is not null);

        bool follows = !places.Parts.TryGetValue(moving, out var own);
        if (own is not null && Same(target, Real(own))) return new(moving, own, DataMeeting.Same);
        // Back in the data folder is where a part kept apart may go.
        if ((follows || !Same(target, Real(root))) && Meets(null, root, target, Real(root)) is { } inRoot) return inRoot;
        foreach (var (other, folder) in places.Parts)
            foreach (string theirs in Areas(Real(folder), Names(other)))
                foreach (string mine in Areas(target, Names(moving)))
                    if (Meets(other, folder, mine, theirs) is { } met) return met;
        return null;
    }

    // The folder a path leads to: links, substituted drives and short names resolved, as far as the path exists.
    private static string Real(string path)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        for (string? at = path; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
        {
            using var folder = CreateFileW(at, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, 0x02000000 /* FILE_FLAG_BACKUP_SEMANTICS */, IntPtr.Zero);
            if (folder.IsInvalid) continue;
            var name = new char[32768];
            uint length = GetFinalPathNameByHandleW(folder, name, (uint)name.Length, 0);
            if (length == 0 || length >= name.Length) continue;
            string real = new(name, 0, (int)length);
            real = real.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + real[8..] : real.StartsWith(@"\\?\", StringComparison.Ordinal) ? real[4..] : real;
            return Path.Combine(real, path[at.Length..].TrimStart(Path.DirectorySeparatorChar));
        }
        return path;
    }
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private sealed class PlaceFileData
    {
        [JsonPropertyName("root")] public string? Root { get; set; }
        [JsonPropertyName("parts")] public Dictionary<string, string>? Parts { get; set; }
        [JsonPropertyName("leftover")] public LeftoverData? Leftover { get; set; }
    }
    private sealed class LeftoverData
    {
        [JsonPropertyName("folder")] public string? Folder { get; set; }
        [JsonPropertyName("files")] public List<LeftoverFileData>? Files { get; set; }
    }
    private sealed class LeftoverFileData
    {
        [JsonPropertyName("path")] public string? Path { get; set; }
        [JsonPropertyName("reason")] public string? Reason { get; set; }
        [JsonPropertyName("length")] public long? Length { get; set; }
        [JsonPropertyName("written")] public DateTime? Written { get; set; }
    }
}
