using System.Text.Json;
using System.Text.Json.Nodes;
using NodeValue = System.Text.Json.Nodes.JsonValue;

namespace BrimDeck.Core;

// A column of the AI usage in one profile: the accounts it shows (AppEntry.InstanceId), one after the other as it is clicked, how many of
// an account's quotas stand on one page at most, and whether it shows now. The columns stand in the panel's order and are the profile's
// own (DeckSettings.UsageColumns); the accounts, with their keys, sign-ins and sources, are shared by every profile (DeckSettings.Apps).
// An account may stand in several columns.
public sealed class UsageColumn
{
    public const int LeastPageSize = 2, MostPageSize = 6, MaximumAccounts = 6;
    public Guid Id { get; set; } = Guid.NewGuid();
    public List<Guid> Accounts { get; set; } = [];
    public int PageSize { get; set; } = LeastPageSize;
    public bool Enabled { get; set; } = true;
    public UsageColumn Copy() { var copy = (UsageColumn)MemberwiseClone(); copy.Accounts = [.. Accounts ?? []]; return copy; }

    // An account's column has the account's id, so that one made for it is the same each time.
    private static UsageColumn Of(Guid account, bool shown) => new() { Id = account, Accounts = [account], Enabled = shown };

    // A column for each account, all shown: a list of accounts that came with no columns.
    public static List<UsageColumn> Each(IEnumerable<AppEntry> apps) => [.. apps.OfType<AppEntry>().Select(app => Of(app.InstanceId, true))];

    // What a new user sees: the first Claude and the first Codex. The other accounts are listed after them, hidden.
    private static readonly ProviderId[] AtFirst = [ProviderId.Claude, ProviderId.Codex];
    public static List<UsageColumn> ForNewUser(IReadOnlyList<AppEntry> apps)
        => Fit(apps, Each(AtFirst.Select(source => apps.FirstOrDefault(app => app.QuotaSource == source)).OfType<AppEntry>()));

    // The columns brought in line with the accounts there are: accounts since removed are left out, and columns with none. An account read
    // automatically that has no column, such as one added in another profile, is listed last, hidden; one that BrimDeck keeps stands on
    // the accounts page without one.
    public static List<UsageColumn> Fit(IReadOnlyList<AppEntry> apps, IEnumerable<UsageColumn> columns)
    {
        var known = apps.OfType<AppEntry>().Select(app => app.InstanceId).ToHashSet(); var ids = new HashSet<Guid>();
        var fit = new List<UsageColumn>();
        foreach (var column in columns.OfType<UsageColumn>())
        {
            var next = column.Copy(); next.Accounts = [.. next.Accounts.Where(known.Contains).Distinct().Take(MaximumAccounts)]; next.PageSize = Math.Clamp(next.PageSize, LeastPageSize, MostPageSize);
            if (next.Accounts.Count > 0) Add(next);
        }
        var listed = fit.SelectMany(column => column.Accounts).ToHashSet();
        foreach (var app in apps.OfType<AppEntry>()) if (!app.Kept && listed.Add(app.InstanceId)) Add(Of(app.InstanceId, false));
        foreach (var column in fit.Where(column => column.Enabled).Skip(AppPresets.MaximumColumns)) column.Enabled = false;
        return fit;
        void Add(UsageColumn column)
        {
            while (column.Id == Guid.Empty || !ids.Add(column.Id)) column.Id = Guid.NewGuid();
            fit.Add(column);
        }
    }

    // Columns as they were saved; null for none, or none that can be read.
    internal static List<UsageColumn>? Read(JsonNode? saved)
    {
        try { return (saved as JsonArray)?.Deserialize<List<UsageColumn>>(); }
        catch (JsonException) { return null; }
    }

    // The versions before the columns had one list of applications: its order was the panel's, and each application said whether it
    // showed (Enabled). settings.json still says so of the profile in use, so that those versions show the same. Of a column they are
    // told the first account.
    private const string Shows = "Enabled";
    private static List<(Guid App, bool Shown)> Listed(IReadOnlyList<UsageColumn> columns, IEnumerable<Guid> apps)
    {
        var shown = columns.Where(column => column.Enabled).Select(column => column.Accounts[0]).ToHashSet();
        return [.. columns.Select(column => column.Accounts[0]).Concat(apps).Distinct().Select(app => (app, shown.Contains(app)))];
    }

    public static void ToFile(JsonObject root, DeckSettings settings)
    {
        if (root[nameof(DeckSettings.Apps)] is not JsonArray apps) return;
        var written = apps.OfType<JsonObject>().ToDictionary(app => app[nameof(AppEntry.InstanceId)]!.GetValue<Guid>());
        apps.Clear();
        foreach (var (id, shown) in Listed(settings.UsageColumns, settings.Apps.Select(app => app.InstanceId))) { written[id][Shows] = shown; apps.Add(written[id]); }
    }

    // A file of a version before the columns gets one for each application. One whose list says something else than its columns was
    // changed by such a version since: what it moved, showed, hid or added there is taken over.
    public static void FromFile(JsonObject root)
    {
        const string name = nameof(DeckSettings.UsageColumns);
        var columns = Read(root[name]);
        root.Remove(name);
        if (root[nameof(DeckSettings.Apps)] is not JsonArray apps) return;
        var list = new List<(Guid App, bool Shown)>(); var seen = new HashSet<Guid>();
        foreach (var app in apps.OfType<JsonObject>())
        {
            // The columns name the account, so one saved without an id of its own gets it here.
            if (app[nameof(AppEntry.InstanceId)] is not NodeValue saved || !saved.TryGetValue(out Guid id) || id == Guid.Empty || !seen.Add(id))
            {
                seen.Add(id = Guid.NewGuid());
                app[nameof(AppEntry.InstanceId)] = id;
            }
            list.Add((id, app[Shows] is not NodeValue value || !value.TryGetValue(out bool on) || on));
            app.Remove(Shows);
        }
        if (columns is null) columns = [.. list.Select(app => Of(app.App, app.Shown))];
        else
        {
            columns = [.. columns.OfType<UsageColumn>()];
            foreach (var column in columns) column.Accounts = [.. (column.Accounts ?? []).Where(seen.Contains)];
            columns.RemoveAll(column => column.Accounts.Count == 0);
            var before = Listed(columns, list.Select(app => app.App));
            if (!before.SequenceEqual(list))
            {
                var had = columns.SelectMany(column => column.Accounts).ToHashSet(); var shown = before.ToDictionary(app => app.App, app => app.Shown);
                foreach (var (app, on) in list)
                    if (!had.Contains(app)) { if (on) columns.Add(Of(app, on)); }
                    else if (shown[app] != on) foreach (var column in columns.Where(column => on ? column.Accounts.Contains(app) : column.Accounts[0] == app)) column.Enabled = on;
                var place = list.Select((app, at) => (app.App, at)).ToDictionary(app => app.App, app => app.at);
                columns = [.. columns.OrderBy(column => place[column.Accounts[0]])];
            }
        }
        // After the accounts, whose list starts with columns of its own (DeckSettings.Apps).
        root.Add(name, JsonSerializer.SerializeToNode(columns));
    }
}

// The sign-ins of Claude and Codex an account can be told to use (AppEntry.LoginFrom), and one found on this PC, as the settings list it.
public sealed record LocalLogin(string From, string User, string Plan, string Mark = "")
{
    public const string Cli = "cli", App = "app", Wsl = "wsl:", Folder = "folder:", Own = "own";

    public static string Normalize(ProviderId source, string? from)
    {
        from = from?.Trim() ?? "";
        if (from == Own) return ProviderCatalog.SignInWay(source) == SignInWay.None ? "" : from;
        bool known = source switch
        {
            ProviderId.Claude => from is Cli or App || Named(Wsl) || Named(Folder),
            ProviderId.Codex => from is Cli || Named(Wsl) || Named(Folder),
            _ => false
        };
        return known ? from : "";
        bool Named(string kind) => from.Length > kind.Length && from.Length <= 1024 && from.StartsWith(kind, StringComparison.Ordinal);
    }

    // The client whose sign-in was chosen, in place of the application's name; null where the application's own name stands.
    public static string? Client(ProviderId source, string from)
    {
        if (from.Length == 0 || from == Own) return null;
        string cli = source == ProviderId.Codex ? "Codex" : "Claude Code";
        if (from == Cli) return cli;
        if (from == App) return Loc.T("Claude 桌面版", "Claude desktop app");
        if (from.StartsWith(Wsl, StringComparison.Ordinal)) return Loc.T($"{cli}（WSL · {from[Wsl.Length..]}）", $"{cli} (WSL · {from[Wsl.Length..]})");
        string folder = from[Folder.Length..].TrimEnd('\\', '/');
        return Loc.T($"{cli}（{Path.GetFileName(folder)}）", $"{cli} ({Path.GetFileName(folder)})");
    }
}

// A sign-in kept by BrimDeck that no account uses any more (AppEntry.LoginKey).
public sealed record EndedLogin(ProviderId Source, Guid Key);

// What a quota source asks of the user, the groups its menu lists it under.
public enum QuotaAccess { Automatic, SignIn, Details }

// How another account of a source that is read automatically is signed in to: not at all, by the maker's own program in the background,
// or in the browser with the sign-in kept by BrimDeck.
public enum SignInWay { None, Program, Browser }
