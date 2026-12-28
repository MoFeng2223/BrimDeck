namespace BrimDeck.Core;

// How what is typed in the settings' search field is found in a name, in the words listed with it and in its explanation. Letters
// and digits count alone, so "grokbuild" finds "Grok Build". Every word typed has to be found somewhere.
public sealed class SearchWords
{
    // Score: 60 and more for a name; less for the words with it, and least for its explanation. By: the word beside the name it was
    // found by, if any; InHelp: only the explanation has some of it.
    public readonly record struct Match(double Score, string? By, bool InHelp)
    {
        public bool Named => By is null && !InHelp;
    }

    private readonly string _whole;
    private readonly string[] _words;
    public SearchWords(string typed)
    {
        _whole = Plain(typed);
        _words = [.. typed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Plain).Where(word => word.Length > 0)];
    }
    public bool IsEmpty => _words.Length == 0;

    // The letters and digits of a text, in lower case. The case is changed for all of them at once: asked for one at a time, every
    // character that is not ASCII was a call of its own to the system, and a search goes over thousands of names, words and
    // explanations at every letter typed.
    public static string Plain(string text)
    {
        int kept = 0;
        foreach (char c in text) if (char.IsLetterOrDigit(c)) kept++;
        string letters = kept == text.Length ? text : string.Create(kept, text, static (to, from) => { int at = 0; foreach (char c in from) if (char.IsLetterOrDigit(c)) to[at++] = c; });
        return letters.ToLowerInvariant();
    }

    private static int Rank(string name, string word) => name == word ? 100 : name.StartsWith(word, StringComparison.Ordinal) ? 80 : name.Contains(word, StringComparison.Ordinal) ? 60 : 0;

    public Match? Find(string title, IReadOnlyList<string> words, string help = "")
    {
        if (IsEmpty) return null;
        string name = Plain(title);
        if (Rank(name, _whole) is > 0 and var whole) return new(whole, null, false);
        double score = 0; string? by = null, explained = null; bool inHelp = false;
        foreach (var word in _words)
        {
            if (Rank(name, word) is > 0 and var rank) { score += rank; continue; }
            // The first of the words that is the one typed, else the first that has it.
            string? found = null; bool same = false;
            for (int i = 0; i < words.Count && !same; i++)
            {
                string plain = Plain(words[i]);
                if (plain == word) { found = words[i]; same = true; }
                else if (found is null && plain.Contains(word, StringComparison.Ordinal)) found = words[i];
            }
            if (found is not null) { score += same ? 40 : 20; by ??= found; continue; }
            if (!(explained ??= Plain(help)).Contains(word, StringComparison.Ordinal)) return null;
            score += 10; inHelp = true;
        }
        return new(score / _words.Length, by, inHelp && by is null);
    }

    // Where a name has what was typed: the whole of it, else each of its words.
    public IReadOnlyList<(int Start, int Length)> Marks(string title)
    {
        var at = new List<int>(); var letters = new System.Text.StringBuilder();
        for (int i = 0; i < title.Length; i++) if (char.IsLetterOrDigit(title[i])) { at.Add(i); letters.Append(char.ToLowerInvariant(title[i])); }
        string name = letters.ToString(); var marks = new List<(int Start, int End)>();
        foreach (var word in name.Contains(_whole, StringComparison.Ordinal) ? [_whole] : _words)
            if (word.Length > 0 && name.IndexOf(word, StringComparison.Ordinal) is >= 0 and var found) marks.Add((at[found], at[found + word.Length - 1] + 1));
        var joined = new List<(int Start, int Length)>(); int end = 0;
        foreach (var mark in marks.OrderBy(mark => mark.Start))
        {
            int start = Math.Max(mark.Start, end); if (mark.End <= start) continue;
            joined.Add((start, mark.End - start)); end = mark.End;
        }
        return joined;
    }

    // The name a word typed was most likely meant to be, for when nothing is found: one letter wrong, left out or too many from four
    // letters on, two from eight. Only for Latin letters and digits: a Chinese name one character off is another name.
    public static string? Near(string typed, IEnumerable<string> names)
    {
        string word = Plain(typed);
        if (word.Length < 4 || !word.All(char.IsAsciiLetterOrDigit)) return null;
        string? nearest = null; int best = word.Length < 8 ? 2 : 3;
        foreach (var name in names)
        {
            string plain = Plain(name); if (Math.Abs(plain.Length - word.Length) >= best) continue;
            if (Distance(word, plain) is var off && off < best) (nearest, best) = (name, off);
        }
        return nearest;
    }
    // Every name and word there is to find, for telling which parts of a text are known (Parts).
    public sealed class Known
    {
        private readonly string _all;
        private readonly HashSet<string> _words = new(StringComparer.Ordinal);
        public Known(IEnumerable<string> names)
        {
            var all = new System.Text.StringBuilder();
            foreach (string name in names)
            {
                string plain = Plain(name);
                if (plain.Length > 0 && _words.Add(plain)) all.Append(plain).Append('\n');
                // Its words alone as well: "pair" of "pair devices".
                for (int i = 0, from = 0; i <= name.Length; i++)
                    if (i == name.Length || !char.IsLetterOrDigit(name[i])) { if (i > from) _words.Add(name[from..i].ToLowerInvariant()); from = i + 1; }
            }
            _all = all.ToString();
        }
        // Some name or word has it, as a word typed has to be had to be found.
        public bool Has(ReadOnlySpan<char> part) => _all.AsSpan().Contains(part, StringComparison.Ordinal);
        // It is a name, or a word of one.
        public bool Is(string word) => _words.Contains(word);
    }

    // The known words a text is made of, for when nothing is found for it as it stands. A word typed that no name or word has
    // ("pairing" where "pair" is known, two words typed as one, a name with a word added) is taken apart into the known ones it
    // has: as much of it as they cover, in as few as possible, whole names and words before parts of them, and the rest of it is
    // left out. Of Chinese, any two characters and more that a name or a word has. Of Latin letters and digits, whole names and
    // words of four and more, the first where the word typed begins: letters within another word are no word ("load" in
    // "reload", "rate" in "migrate"). Null where less than half of what was typed is known, or it is one known word as it stands.
    public static IReadOnlyList<string>? Parts(string typed, Known known)
    {
        var parts = new List<string>(); int letters = 0, covered = 0;
        foreach (string word in typed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            string plain = Plain(word); int length = plain.Length; if (length == 0) continue;
            letters += length;
            if (known.Has(plain)) { parts.Add(plain); covered += length; continue; }
            bool latin = plain.All(char.IsAscii); int least = latin ? 4 : 2;
            // From each place on: how much is covered, in how many pieces, how many of them whole words, and how long the piece
            // there is (0: none starts there). Of two ways that agree in the rest, the one with the earlier and the longer piece.
            var best = new (int Covered, int Pieces, int Whole, int Take)[length + 1];
            for (int i = length - 1; i >= 0; i--)
            {
                best[i] = i == 0 && latin ? default : best[i + 1] with { Take = 0 };
                for (int take = least; i + take <= length; take++)
                {
                    string piece = plain.Substring(i, take); bool whole = known.Is(piece);
                    if (latin ? !whole : !known.Has(piece)) { if (latin) continue; break; }
                    var rest = best[i + take]; (int Covered, int Pieces, int Whole) now = (take + rest.Covered, 1 + rest.Pieces, (whole ? 1 : 0) + rest.Whole), was = (best[i].Covered, best[i].Pieces, best[i].Whole);
                    if (now.Covered > was.Covered || now.Covered == was.Covered && (now.Pieces < was.Pieces || now.Pieces == was.Pieces && now.Whole >= was.Whole)) best[i] = (now.Covered, now.Pieces, now.Whole, take);
                }
            }
            for (int i = 0; i < length; i += Math.Max(1, best[i].Take)) if (best[i].Take > 0) parts.Add(plain.Substring(i, best[i].Take));
            covered += best[0].Covered;
        }
        return parts.Count == 0 || covered * 2 < letters || parts.Count == 1 && covered == letters ? null : parts;
    }
    // A word for what everything here is: beside another it tells nothing of what is looked for.
    public static bool SaysNothing(string word) => Empty.Contains(word);
    private static readonly HashSet<string> Empty = new(StringComparer.Ordinal) { "设置", "设定", "选项", "setting", "settings", "option", "options" };
    private static int Distance(string a, string b)
    {
        int[] above = [.. Enumerable.Range(0, b.Length + 1)];
        for (int i = 1; i <= a.Length; i++)
        {
            var line = new int[b.Length + 1]; line[0] = i;
            for (int j = 1; j <= b.Length; j++) line[j] = Math.Min(Math.Min(above[j], line[j - 1]) + 1, above[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            above = line;
        }
        return above[b.Length];
    }
}
