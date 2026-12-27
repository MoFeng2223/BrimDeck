using BrimDeck.Core;

// What is typed in the settings' search (SearchWords): what it finds and how well, where a name shows it, and which name a misspelt one
// was meant to be.
static class SearchWordsTests
{
    public static void Run(Action<string, bool> check)
    {
        static SearchWords.Match? Of(string typed, string title, string help = "", params string[] words) => new SearchWords(typed).Find(title, words, help);
        check("A name found whole stands before one that begins with it, and that before one that has it",
            Of("WorkBuddy", "WorkBuddy")?.Score == 100 && Of("work", "WorkBuddy")?.Score == 80 && Of("buddy", "WorkBuddy")?.Score == 60 && Of("work", "Codex") is null);
        check("Spaces, punctuation and case do not count, in what is typed or in the name",
            Of("grokbuild", "Grok Build")?.Named == true && Of("Work Buddy", "WorkBuddy")?.Score == 100 && Of("天气收起", "天气：收起时显示")?.Named == true && Of("Build Grok", "Grok Build")?.Named == true);
        check("Words beside a name and its explanation find it less well, and say so",
            Of("gpt", "Codex", "", "ChatGPT", "GPT") is { Score: 40, By: "GPT", Named: false } && Of("chat", "Codex", "", "ChatGPT") is { Score: 20, By: "ChatGPT" }
            && Of("wsl", "统计用量", "读取 WSL 中的记录") is { InHelp: true, By: null, Named: false } help && help.Score < 20 && Of("codex gpt", "Codex", "", "GPT") is { By: "GPT", Named: false });
        check("Every word typed has to be found, and nothing typed finds nothing",
            Of("codex zzz", "Codex", "", "GPT") is null && Of("", "Codex") is null && Of(" ：", "Codex") is null && new SearchWords(" - ").IsEmpty);

        static string Marked(string typed, string title) => string.Join('|', new SearchWords(typed).Marks(title).Select(mark => title.Substring(mark.Start, mark.Length)));
        check("A name shows what was typed as it is written there",
            Marked("grokbuild", "Grok Build") == "Grok Build" && Marked("buddy work", "WorkBuddy AI") == "Work|Buddy" && Marked("work workb", "WorkBuddy") == "Work|B" && Marked("zzz", "Codex") == "" && Marked("", "Codex") == "");

        string[] names = ["Claude", "WorkBuddy", "Codex", "Windsurf", "微信"];
        check("A misspelt name is recognized: one letter off from four letters on, two from eight, none in shorter or Chinese words",
            SearchWords.Near("workbody", names) == "WorkBuddy" && SearchWords.Near("cloude", names) == "Claude" && SearchWords.Near("codx", names) == "Codex"
            && SearchWords.Near("cod", names) is null && SearchWords.Near("clouda", names) is null && SearchWords.Near("wxrkbxdy", names) is null && SearchWords.Near("微星", names) is null && SearchWords.Near("photoshop", names) is null);

        check("Every quota source is added with a usage source, its own where it has one",
            ProviderCatalog.Sources.All(source => ProviderCatalog.IsUsageSource(ProviderCatalog.UsageBeside(source))) && ProviderCatalog.UsageBeside(ProviderId.WorkBuddy) == ProviderId.WorkBuddy
            && ProviderCatalog.UsageBeside(ProviderId.CodeBuddyCn) == ProviderId.CodeBuddy && ProviderCatalog.UsageBeside(ProviderId.Muse) == ProviderId.Claude);
    }
}
