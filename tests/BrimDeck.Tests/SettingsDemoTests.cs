using System.Text.Json;
using System.Text.RegularExpressions;

// The settings' demonstrations: a row or a section names the one it shows, which is looked up as its dialog opens, a row's in one
// list and a section's in another (src/BrimDeck/SettingsDemos.cs). A name that is not in its list would leave its button doing nothing.
// Their pictures of the panel (Assets/Demos) are listed for each language, and a missing one would close the dialog with an error.
internal static class SettingsDemoTests
{
    public static void Run(Action<string, bool> check)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "BrimDeck.sln"))) root = root.Parent;
        if (root is null) { check("Settings demos: the source tree is found", false); return; }
        string source = Path.Combine(root.FullName, "src", "BrimDeck");
        // The sections' list follows the rows'.
        string lists = File.ReadAllText(Path.Combine(source, "SettingsDemos.cs")); int sections = lists.IndexOf("SectionDemos =>", StringComparison.Ordinal);
        if (sections < 0) { check("Settings demos: the sections' list is found", false); return; }
        static HashSet<string> Listed(string text) => Regex.Matches(text, @"\[""(\w+)""\] = ").Select(match => match.Groups[1].Value).ToHashSet();
        HashSet<string> Shown(string pattern) => Directory.EnumerateFiles(source, "Settings*.cs").SelectMany(file => Regex.Matches(File.ReadAllText(file), pattern).Select(match => match.Groups[1].Value)).ToHashSet();
        foreach (var (whose, known, shown) in new[] { ("row", Listed(lists[..sections]), Shown(@"\.Demo\(""(\w+)""")), ("section", Listed(lists[sections..]), Shown(@"\bDemo = ""(\w+)""")) })
        {
            int count = shown.Count; shown.ExceptWith(known);
            check($"Settings demos: every demonstration a {whose} shows is in the {whose}s' list ({string.Join(", ", shown)})", known.Count > 0 && count > 0 && shown.Count == 0);
        }

        // The applications on the demonstrations' desktop are no real products, the same for every language: they are drawn there, and none
        // is an application's own icon as BrimDeck carries it for the notices.
        var branded = Directory.EnumerateFiles(source, "SettingsDemo*.cs").Where(file => Regex.IsMatch(File.ReadAllText(file), @"AppBrandIcons|""brand:")).Select(Path.GetFileName).ToList();
        check($"Settings demos: no demonstration shows an application's own icon ({string.Join(", ", branded)})", branded.Count == 0);

        // Every picture that is listed is there with its films, the same ones in both languages, and every one named in the code is listed.
        var listed = new[] { "zh", "en" }.Select(language =>
        {
            string folder = Path.Combine(source, "Assets", "Demos", language); var names = new SortedSet<string>(StringComparer.Ordinal); var missing = new List<string>();
            foreach (var list in Directory.EnumerateFiles(folder, "faces-*.json"))
                foreach (var entry in JsonDocument.Parse(File.ReadAllText(list)).RootElement.EnumerateObject())
                {
                    names.Add(entry.Name);
                    // A part without a rate has no picture of its own.
                    var films = entry.Value.TryGetProperty("films", out var parts) ? parts.EnumerateArray().Select((part, i) => part.GetProperty("rate").GetDouble() > 0 ? i : -1).Where(i => i >= 0) : [];
                    missing.AddRange(films.Select(i => $"{entry.Name}.{i}.png").Prepend($"{entry.Name}.png").Where(file => !File.Exists(Path.Combine(folder, file))));
                }
            check($"Settings demos: every picture listed for {language} is there ({string.Join(", ", missing)})", names.Count > 0 && missing.Count == 0);
            return names;
        }).ToList();
        check("Settings demos: both languages have the same pictures", listed[0].SetEquals(listed[1]));
        var named = Directory.EnumerateFiles(source, "SettingsDemo*.cs").SelectMany(file => Regex.Matches(File.ReadAllText(file), @"\.Picture\(""([^""{]+)""\)").Select(match => match.Groups[1].Value)).ToHashSet();
        int all = named.Count; named.ExceptWith(listed[0]);
        check($"Settings demos: every picture a demonstration names is listed ({string.Join(", ", named)})", all > 0 && named.Count == 0);
        var shared = Directory.EnumerateFiles(source, "SettingsDemo*.cs").SelectMany(file => Regex.Matches(File.ReadAllText(file), @"""(\w+\.jpg)""").Select(match => match.Groups[1].Value)).ToHashSet();
        int photos = shared.Count; shared.RemoveWhere(file => File.Exists(Path.Combine(source, "Assets", "Demos", file)));
        check($"Settings demos: every photo a demonstration names is there ({string.Join(", ", shared)})", photos > 0 && shared.Count == 0);
    }
}
