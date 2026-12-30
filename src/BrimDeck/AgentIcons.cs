using System.IO;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

namespace BrimDeck;

// A coding tool's own icon, wherever it shows: the collapsed row's sessions, an approval on the island, the tool's notices on the
// notices page, and the settings. One reference, "agent:<harness>", stands for the tool; NoticeIcons reads it from the first of
// the tool's sources that gives an icon: the Start menu entry of its desktop application ("aumid:<id>", as the Start menu shows it),
// of its IDE (the ids in AgentApps), its installed program ("exe:<path>"), and last the icon built into BrimDeck
// ("brand:agent-<id>", Assets\Agents). Every quota and usage source but the custom one has a built-in icon, so that the settings
// show it whether the application is installed or not (For; SourceIconChecks). NoticeIcons cuts the square ones to rounded corners as
// it reads them; the files keep the corners they came with.
//
// Where the built-in icons come from. All are the makers' own, at most 128 pixels a side and never larger than the original; one
// file serves every source with the same picture.
// 2026-11-28: Claude, Antigravity and Grok Build, their installed applications (Grok Build's resources\app\resources\win32\code.ico, the
//   rounded dark square its program shows; the dark icon of its site draws the cube smaller). Codex, the icon of openai.com (the
//   mark on its white plate: the Codex app's own is a white mark alone, which a light theme's plate would hide, so Codex shows the
//   built-in icon even with its app installed). OpenCode and Command Code, the icons of their official sites. Kimi Code, the logo in
//   its official repository (MoonshotAI/kimi-code).
// 2026-12-11: DeepSeek Harness, its desktop application's resources\icon.png (0.2.2-rc.5).
// 2026-12-29, from the installed programs: Muse (7.19.0, Assets\muse.ico), QwenWork (2.1.0), QwenWork CN (2.8.0), Grok Bot (1.13.1),
//   ZCode (4.2.1; also Z.ai, whose site shows the same mark), GitHub Copilot (1.8.0), CodeAgent (the CLI's codeagentcli.exe),
//   WorkBuddy (5.13.2; also WorkBuddy AI, whose site shows the same mark in a circle), Qoder and Qoder CN (0.6.11).
// 2026-12-29, from the makers' sites, the icon their pages name: CodeBuddy (codebuddy.ai; codebuddy.cn serves the same file), TRAE
//   (trae.ai, 48 pixels; trae.cn serves the same file), Xiaomi MiMo (mimo.mi.com/platform, its name in a black square: neither the
//   site nor the repository XiaomiMiMo/MiMo-Code has one without words), Doubao (doubao.com, 76 pixels), Dola (dola.com), Qianwen
//   (platform.qianwenai.com), QwenCloud (home.qwencloud.com), Zhipu (docs.bigmodel.cn, a blurred enlargement, kept at 64 pixels),
//   DeepSeek (chat.deepseek.com), OpenRouter (openrouter.ai), Volcengine Ark (console.volcengine.com/ark), BytePlus (byteplus.com,
//   the mark of its logo without the name), Pi (pi.dev, a black mark that a dark theme would hide, here on a white plate).
// 2026-12-29, from the official repositories: New API (QuantumNous/new-api, web/public/logo.png), Sub2API (Wei-Shaw/sub2api,
//   assets/logo.svg), Hermes (NousResearch/hermes-agent, apps/desktop/assets/icon.png).
internal static class AgentIcons
{
    private const string Prefix = "agent:", BrandPrefix = "agent-";

    // The Start menu entries of the tool's desktop applications come first (AgentApps), then what is listed here.
    private static readonly Dictionary<string, Func<string[]>> s_sources = new(StringComparer.Ordinal)
    {
        ["claude"] = () => [.. Aumids("claude"), Brand("claude")],
        // Not the desktop application's Start menu entry: Windows gives its white mark on a transparent square, which the light
        // plates hide (checked 2026-11-29).
        ["codex"] = () => [Brand("codex")],
        ["cursor"] = () => [.. Aumids("cursor"), Brand("cursor")],
        ["antigravity"] = () => [.. Aumids("antigravity"), Brand("antigravity")],
        // The program of CodeAgent's CLI, whose Start menu entry runs cmd under an id Windows makes up from the entry's path. Its
        // separate desktop application has another icon.
        ["codeagent"] = () => [Exe(Environment.SpecialFolder.ProgramFiles, "CodeAgentCLI", "bin", "codeagentcli.exe"), Brand("codeagent")],
        // The CLIs carry the Qoder icon themselves.
        ["qoder"] = () => [.. Aumids("qoder"), Home("QODER_CONFIG_DIR", ".qoder", "bin", "qodercli", "qodercli.exe"), Brand("qoder")],
        ["qoder-cn"] = () => [.. Aumids("qoder-cn"), Home("QODERCN_CONFIG_DIR", ".qoder-cn", "bin", "qoderclicn", "qoderclicn.exe"), Brand("qoder-cn")],
        ["kimi"] = () => [.. Aumids("kimi"), Brand("kimi")],
        ["trae"] = () => [.. Aumids("trae"), Brand("trae")],
        ["trae-cn"] = () => [.. Aumids("trae-cn"), Brand("trae")],
        ["opencode"] = () => [.. Aumids("opencode"), Brand("opencode")],
        ["workbuddy"] = () => [.. Aumids("workbuddy"), Brand("workbuddy")],
        ["codebuddy"] = () => [.. Aumids("codebuddy"), Brand("codebuddy")],
        ["workbuddy-ai"] = () => [.. Aumids("workbuddy-ai"), Brand("workbuddy")],
        ["zcode"] = () => [.. Aumids("zcode"), Brand("zcode")],
        ["mimo"] = () => [.. Aumids("mimo"), Brand("mimo")],
        ["commandcode"] = () => [.. Aumids("commandcode"), Brand("commandcode")],
        // Its CLI is run by Node, which carries no icon of its own.
        ["dsh"] = () => [.. Aumids("dsh"), Brand("dsh")],
        // A command line alone, with no desktop application.
        ["pi"] = () => [Brand("pi")],
        // Not the applications' Start menu entries: Copilot also runs in VS Code, whose own icon would stand for it, and a copy of
        // that icon may be kept from before. The built-in icon is the Copilot app's.
        ["copilot"] = () => [Brand("copilot")],
        ["windsurf"] = () => [.. Aumids("windsurf")],
        ["kiro"] = () => [.. Aumids("kiro")],
        ["doubao"] = () => [.. Aumids("doubao"), Brand("doubao")],
        ["doubaowork"] = () => [.. Aumids("doubaowork")],
        ["dola"] = () => [.. Aumids("dola"), Brand("dola")],
        ["qwenworkcn"] = () => [.. Aumids("qwenworkcn"), Brand("qwenworkcn")],
        ["qwenwork"] = () => [.. Aumids("qwenwork"), Brand("qwenwork")],
        ["mimo-desktop"] = () => [.. Aumids("mimo"), Brand("mimo")],
        ["grokbot"] = () => [.. Aumids("grokbot"), Brand("grokbot")],
        ["muse"] = () => [.. Aumids("muse"), Brand("muse")],
    };

    // The built-in icons (Assets\Agents\<id>.png): the tools', then those of the services and tools that are only a source of quotas or usage.
    private static readonly HashSet<string> s_brands = new(StringComparer.Ordinal)
    {
        "claude", "codex", "cursor", "antigravity", "kimi", "opencode", "commandcode", "dsh", "codeagent", "qoder", "qoder-cn", "trae", "workbuddy", "codebuddy",
        "zcode", "mimo", "copilot", "doubao", "dola", "qwenwork", "qwenworkcn", "grokbot", "muse", "pi",
        "zhipu", "deepseek", "openrouter", "newapi", "sub2api", "volcengine", "byteplus", "qianwen", "qwencloud", "hermes"
    };

    private static IEnumerable<string> Aumids(string harness) => AgentApps.Ids(harness).Select(id => "aumid:" + id);

    private static string Exe(Environment.SpecialFolder folder, params string[] parts) => "exe:" + Path.Combine([Environment.GetFolderPath(folder), .. parts]);

    // A program in the tool's folder in the user's home, or in the folder its variable names (AgentPaths.Under).
    private static string Home(string variable, params string[] parts) => "exe:" + AgentPaths.Current().Under(variable, parts);

    private static string Brand(string id) => "brand:" + BrandPrefix + id;

    // Whether a reference is a tool's or a source's icon, whose square corners NoticeIcons rounds.
    public static bool IsRef(string iconRef) => iconRef.StartsWith(Prefix, StringComparison.Ordinal) || iconRef.StartsWith("brand:" + BrandPrefix, StringComparison.Ordinal);

    // Whether "brand:<name>" names a built-in tool icon (AppBrandIcons.Read).
    public static bool IsBrand(string name) => name.StartsWith(BrandPrefix, StringComparison.Ordinal) && s_brands.Contains(name[BrandPrefix.Length..]);

    // The tool's icon reference; null for a tool without a known icon.
    public static string? Ref(string harness) => s_sources.ContainsKey(harness) ? Prefix + harness : null;

    private static string Tool(string harness) => Prefix + harness;

    // The icon of a quota or usage source: its tool's, or for one that is no tool here the built-in icon of its maker. The custom source is
    // no brand and has a glyph in the theme's color.
    public static string For(ProviderId source) => source switch
    {
        ProviderId.Claude => Tool("claude"), ProviderId.Codex => Tool("codex"), ProviderId.Antigravity => Tool("antigravity"), ProviderId.GrokBuild => Tool("cursor"), ProviderId.GrokBot => Tool("grokbot"),
        ProviderId.ZCode => Tool("zcode"), ProviderId.Dsh => Tool("dsh"), ProviderId.Copilot => Tool("copilot"), ProviderId.Kimi or ProviderId.KimiApi or ProviderId.KimiPlatform => Tool("kimi"),
        ProviderId.OpenCode or ProviderId.OpenCodeGo => Tool("opencode"), ProviderId.CodeAgent => Tool("codeagent"), ProviderId.CommandCode or ProviderId.CommandCodeApi => Tool("commandcode"),
        ProviderId.WorkBuddy => Tool("workbuddy"), ProviderId.WorkBuddyAi => Tool("workbuddy-ai"), ProviderId.CodeBuddy or ProviderId.CodeBuddyCn => Tool("codebuddy"),
        ProviderId.MiMo or ProviderId.MiMoLinked or ProviderId.MiMoApi or ProviderId.MiMoTokenPlan => Tool("mimo"), ProviderId.Qoder => Tool("qoder"), ProviderId.QoderCn => Tool("qoder-cn"),
        ProviderId.QwenWorkCn => Tool("qwenworkcn"), ProviderId.QwenWork => Tool("qwenwork"), ProviderId.Trae => Tool("trae"), ProviderId.TraeCn => Tool("trae-cn"), ProviderId.Doubao => Tool("doubao"),
        ProviderId.Dola => Tool("dola"), ProviderId.Pi => Tool("pi"), ProviderId.Muse => Tool("muse"), ProviderId.GlmChina => Brand("zhipu"), ProviderId.GlmGlobal => Brand("zcode"), ProviderId.DeepSeek => Brand("deepseek"),
        ProviderId.OpenRouter => Brand("openrouter"), ProviderId.NewApi => Brand("newapi"), ProviderId.Sub2Api => Brand("sub2api"), ProviderId.VolcengineArk => Brand("volcengine"),
        ProviderId.BytePlusArk => Brand("byteplus"), ProviderId.Qianwen => Brand("qianwen"), ProviderId.QwenCloud => Brand("qwencloud"), ProviderId.Hermes => Brand("hermes"),
        _ => "glyph:code"
    };

    // The icon of a notice an agent's hook sent (AgentKeys.Harness), null for any other notice.
    public static string? ForNotice(string? replaceKey) => AgentKeys.Harness(replaceKey) is { } harness ? Ref(harness) : null;

    // Where an "agent:" reference is read from, in order; null for any other reference.
    public static string[]? Sources(string iconRef)
        => iconRef.StartsWith(Prefix, StringComparison.Ordinal) && s_sources.TryGetValue(iconRef[Prefix.Length..], out var sources) ? sources() : null;
}
