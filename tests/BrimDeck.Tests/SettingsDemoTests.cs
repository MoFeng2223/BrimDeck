using System.Text.RegularExpressions;

// The settings' demonstrations: a row names the one it shows, which is looked up as its dialog opens. A name that is not in the
// list (src/BrimDeck/SettingsDemos.cs) would leave its link doing nothing.
internal static class SettingsDemoTests
{
    public static void Run(Action<string, bool> check)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "BrimDeck.sln"))) root = root.Parent;
        if (root is null) { check("Settings demos: the source tree is found", false); return; }
        string source = Path.Combine(root.FullName, "src", "BrimDeck");
        var known = Regex.Matches(File.ReadAllText(Path.Combine(source, "SettingsDemos.cs")), @"\[""(\w+)""\] = ").Select(match => match.Groups[1].Value).ToHashSet();
        var shown = Directory.EnumerateFiles(source, "Settings*.cs").SelectMany(file => Regex.Matches(File.ReadAllText(file), @"\.Demo\(""(\w+)""").Select(match => match.Groups[1].Value)).ToHashSet();
        shown.ExceptWith(known);
        check($"Settings demos: every demonstration a row shows is in the list ({string.Join(", ", shown)})", known.Count > 0 && shown.Count == 0);
    }
}
