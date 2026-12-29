using BrimDeck.Core;

namespace BrimDeck;

// What the search finds beyond names and the words listed with them: a setting by the name of its present value, and what the user
// added to a list (a city, a profile, a device) by its own name. The settings on the page of an application, a player or a notice
// source are there once for each of them: found by their name, those of one name stand as one result that opens into its pages;
// so do those found by a value they share; with the page's name typed beside them, each stands alone.
public sealed partial class SettingsWindow
{
    // The names of the rows' present values. Kept from one letter typed to the next; forgotten whenever settings may have changed.
    private readonly Dictionary<string, string[]> _nowWords = new(StringComparer.Ordinal), _choiceWords = new(StringComparer.Ordinal);
    // What there is to find, kept while one word is typed: asking every row whether it is shown takes longer than the search itself.
    private List<Findable>? _things;
    private long _thingsAt;
    // The gathered results that are opened into their pages, by what they are (SearchHit.Same).
    private readonly HashSet<object> _openFound = [];
    // Every name and word of what there is to find, for telling which parts of a text are known (SearchWords.Parts).
    private SearchWords.Known? _known;
    private void ForgetFound() { _nowWords.Clear(); _choiceWords.Clear(); _things = null; _known = null; }
    // Kept for two seconds at most, for what changes without the rows being told (a device connecting, a list read).
    private List<Findable> Things()
    {
        if (_things is null || System.Diagnostics.Stopwatch.GetElapsedTime(_thingsAt).TotalSeconds > 2) { ForgetFound(); _things = [.. Findables()]; _thingsAt = System.Diagnostics.Stopwatch.GetTimestamp(); }
        return _things;
    }

    // The words searched in place of those typed, where those find nothing: a name a letter or two off, else the known words in
    // what was typed (SearchWords.Parts). All of them together; where that finds nothing either, all but one of them, then one
    // alone. Of several ways that find something, the one with more words that are whole names or words of something, then the
    // one that finds the least, which says the most. "Pairing code" typed where only "pair" is known leads to what "pair" finds,
    // and the list says so. A word for what everything here is ("weather settings") counts only where a name has it with the
    // others: in an explanation it is beside any word.
    internal string? Meant(string text)
    {
        var things = Things();
        if (SearchWords.Near(text, things.Select(one => one.Title)) is { } near) return near;
        var known = _known ??= new(things.SelectMany(one => one.All.Prepend(one.Title)));
        if (SearchWords.Parts(text, known) is not { } parts) return null;
        string? best = null; int whole = 0, fewest = 0;
        void Try(IReadOnlyList<string> words)
        {
            string asked = string.Join(' ', words); int found = Find(asked).Count, names = words.Count(known.Is); if (found == 0) return;
            if (best is null || names > whole || names == whole && found < fewest) (best, whole, fewest) = (asked, names, found);
        }
        if (parts.Any(SearchWords.SaysNothing) && !parts.All(SearchWords.SaysNothing))
        {
            if (Find(string.Join(' ', parts)).Any(hit => hit.Match.Named)) return string.Join(' ', parts);
            parts = [.. parts.Where(part => !SearchWords.SaysNothing(part))];
        }
        Try(parts);
        if (best is null && parts.Count > 2) for (int i = 0; i < parts.Count; i++) { int left = i; Try([.. parts.Where((_, at) => at != left)]); }
        if (best is null && parts.Count > 1) foreach (string part in parts.Distinct()) Try([part]);
        return best;
    }

    // The names of a row's choices: those it was described with, or those it has now (RowSpec.Options).
    private string[] ChoicesOf(RowSpec row)
    {
        if (row.OptionsNow is not { } names) return row.OptionWords;
        if (_choiceWords.TryGetValue(row.Id, out var kept)) return kept;
        string[] now;
        try { now = [.. names().Where(name => !string.IsNullOrWhiteSpace(name)).Distinct()]; }
        catch (Exception error) when (error is not OutOfMemoryException) { now = row.OptionWords; }
        return _choiceWords[row.Id] = now;
    }

    // A value is searched where it is a name: one of the row's named choices, or words (a name typed, an address, a shortcut). A
    // switch, an amount, a count and a row that words its value in its own way (RowSpec.Now: "3 apps", "changed") are not. A row
    // whose control keeps the value says its names itself (RowSpec.FoundBy).
    private string[] NowOf(RowSpec row)
    {
        if (_nowWords.TryGetValue(row.Id, out var kept)) return kept;
        string[] now = [];
        // A value kept elsewhere (a service that is not running) may not be readable now: the row is then found by its name alone.
        try
        {
            if (row.FoundNow is { } own) now = [.. own().Where(word => !string.IsNullOrWhiteSpace(word))];
            // Nothing typed is no name; nothing chosen is one where the row has a name for it ("Default color", "Follow Windows").
            else if (row.Value is { } of && !row.IsSwitch && row.ValueNow is null && ValueOf(row) is { } value && (value is not string { Length: 0 } || row.OptionText is not null || of.Text is not null))
            {
                string words = WordsOf(row, value);
                if (words.Length > 0 && (value is string or Enum or Guid || ChoicesOf(row).Contains(words))) now = [words];
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { now = []; }
        return _nowWords[row.Id] = now;
    }

    // What a result was found by beside its name, said as what that is.
    // A word that is listed twice (a button's words among the related ones, written large or small) is said as what it is on the
    // page, and as it is written there.
    private static string FoundBy(Findable thing, string word)
    {
        string plain = SearchWords.Plain(word);
        string? Listed(IReadOnlyList<string> words) => words.FirstOrDefault(one => SearchWords.Plain(one) == plain);
        return thing.Now.Contains(word) ? Loc.T($"当前为“{word}”", $"set to “{word}”")
            : Listed(thing.Buttons) is { } button ? Loc.T($"按钮“{button}”", $"button “{button}”")
            : Listed(thing.Choices) is { } choice ? Loc.T($"选项“{choice}”", $"option “{choice}”")
            : Listed(thing.Earlier) is { } earlier ? Loc.T($"曾用名“{earlier}”", $"formerly “{earlier}”")
            : Loc.T($"相关词“{word}”", $"related to “{word}”");
    }

    // The words typed without those that name the page below a setting stands on: "grok color" is the color on Grok's page. Null
    // where none of them names it, or all do.
    private static SearchWords? Beside(string[] typed, string of)
    {
        if (typed.Length < 2) return null;
        string name = SearchWords.Plain(of);
        var rest = typed.Where(word => SearchWords.Plain(word) is { Length: > 0 } plain && !name.Contains(plain, StringComparison.Ordinal)).ToList();
        return rest.Count == 0 || rest.Count == typed.Length ? null : new(string.Join(' ', rest));
    }

    // Settings of one name on the pages of several applications become one result that holds them all, where the first of them
    // stood: those found by their name, and apart from them those found by one value they all have. Clicked, it opens into them.
    // Those found with their page named beside them stay as they are, and so do two: both can be read at once.
    private const int GatheredFrom = 3;
    private List<SearchHit> Gathered(List<SearchHit> hits)
    {
        static (SettingsPage, FoundKind, string, string, string, string?) Key(SearchHit hit) => (hit.Thing.Page, hit.Thing.Kind, hit.Thing.Title, hit.Thing.Above, hit.Thing.Under, hit.Valued);
        var alike = hits.Where(hit => hit.Thing.Of is not null && !hit.Alone).GroupBy(Key).Where(group => group.Count() >= GatheredFrom).ToDictionary(group => group.Key, group => group.ToList());
        if (alike.Count == 0) return hits;
        var gathered = new List<SearchHit>(hits.Count);
        foreach (var hit in hits)
        {
            if (hit.Thing.Of is null || hit.Alone || !alike.TryGetValue(Key(hit), out var members)) { gathered.Add(hit); continue; }
            if (!ReferenceEquals(members[0], hit)) continue;
            var lead = members.FirstOrDefault(member => member.Thing.Page == _at.Page && member.Thing.OfId == _at.Sub) ?? hit;
            gathered.Add(lead with { Members = [.. members.OrderBy(member => member.Thing.Order)], Number = 0 });
        }
        return gathered;
    }

    // The results as the list shows them: one that is opened is followed by those it holds.
    private List<SearchHit> Laid(List<SearchHit> found)
    {
        if (!found.Any(hit => hit.Members is not null && _openFound.Contains(hit.Same))) return found;
        var laid = new List<SearchHit>(found.Count);
        foreach (var hit in found)
        {
            bool open = hit.Members is not null && _openFound.Contains(hit.Same);
            laid.Add(open ? hit with { Open = true } : hit);
            if (open) laid.AddRange(hit.Members!.Select(member => member with { Inside = true, Related = hit.Related }));
        }
        return laid;
    }
    // Opens a gathered result into its pages, or closes it; the list stays where it is.
    private void OpenFound(SearchHit hit)
    {
        if (hit.Members is null || _hits is not { } hits) return;
        // Clicked in the list of the words before the last change: it opens in the list of the words as they are now.
        bool open = !_openFound.Contains(hit.Same), waited = SearchWaits; SearchNow();
        int at = _found.FindIndex(one => one.Same.Equals(hit.Same)); _searchBox.Focus();
        // Not among what those find.
        if (at < 0) return;
        if (open) _openFound.Add(hit.Same); else _openFound.Remove(hit.Same);
        ShowHits(at, ((System.Windows.Controls.ScrollViewer)hits.Child).VerticalOffset);
        if (waited) PickHit(_hit, show: true);
    }

    // What a row lists that the user added, each a result of its own under the row's name.
    private IEnumerable<Findable> HeldOf(RowSpec row, string place, Func<string?> state)
    {
        foreach (var held in row.HeldNow!())
            if (!string.IsNullOrWhiteSpace(held.Name))
                yield return new(held.Name, row.Page, FoundKind.Thing, place, held.Go ?? (() => Go(new(row.Page, Row: row.Id)))) { Id = row.Id + "/" + (held.Id ?? held.Name), Words = held.Words, State = state };
    }
}
