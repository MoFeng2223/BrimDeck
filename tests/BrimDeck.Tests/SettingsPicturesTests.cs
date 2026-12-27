using System.Text.RegularExpressions;

// The panels on the settings' cards (src/BrimDeck/Assets/Previews, DesktopPreview): a card whose picture is missing in one language would
// raise an error as its page opens.
internal static class SettingsPicturesTests
{
    public static void Run(Action<string, bool> check)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "BrimDeck.sln"))) root = root.Parent;
        if (root is null) { check("Settings pictures: the source tree is found", false); return; }
        string source = Path.Combine(root.FullName, "src", "BrimDeck");
        // Every choice of the rows that show cards, and the pictures the code names itself.
        string[] backdrops = ["none", "cover", "glow"], styles = ["notch", "capsule", "line"];
        var named = Directory.EnumerateFiles(source, "Settings*.cs").SelectMany(file => Regex.Matches(File.ReadAllText(file), @"""previews\.(\w+)""").Select(match => match.Groups[1].Value));
        var wanted = new SortedSet<string>([.. backdrops.SelectMany(name => new[] { "closed-" + name, "open-" + name }), .. styles.Select(name => "style-" + name), .. named], StringComparer.Ordinal);
        foreach (var language in new[] { "zh", "en" })
        {
            var there = new SortedSet<string>(Directory.EnumerateFiles(Path.Combine(source, "Assets", "Previews", language), "*.png").Select(file => Path.GetFileNameWithoutExtension(file)), StringComparer.Ordinal);
            check($"Settings pictures: the cards' pictures for {language} are all there, and no others ({string.Join(", ", wanted.Except(there).Concat(there.Except(wanted)))})", wanted.SetEquals(there));
        }
    }
}
