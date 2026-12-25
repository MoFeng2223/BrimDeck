using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// "提示方式" of the "Agent" settings page in its states: only the default style; three styles with the tools spread over them, one of
// which has a staying look of its own and one flashing looks, their rows open; a style no tool uses; no tool turned on; a name of
// 40 characters. The tools turned on are made up here, so nothing is read from this PC. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task AgentStylesScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        string[] two = ["claude", "cursor"], many = ["claude", "codex", "antigravity", "qoder", "opencode", "commandcode", "trae", "zcode"];
        var quiet = new AgentStyle
        {
            Id = "quiet", Name = Loc.T("安静", "Quiet"),
            Approval = new() { Show = AgentShow.Stay, Own = true, Look = new() { Color = "#EDA067", Sound = NoticeSounds.None }, StaySeconds = 300 }
        };
        var claude = new AgentStyle
        {
            Id = "claude", Name = Loc.T("Claude 专用", "For Claude"),
            Start = new() { Show = AgentShow.Flash, Own = true, Look = new() { Liquid = true, Light = false, Color = NoticeStyle.AppColor, Sound = "knock", Seconds = 1 } },
            Done = new() { Show = AgentShow.Flash, Own = true, Look = new() { Liquid = true, Light = true, Color = "#5FC4D0", Sound = "chord", Seconds = 5 } }
        };
        string longName = Loc.T("夜间长时间运行任务专用样式，只在需要审批或回答时提醒，完成时保持安静不打扰你", "Overnight runs: tell me of approvals only");
        AgentStyle[] none = [AgentStyle.Default()], three = [AgentStyle.Default(), quiet, claude];
        AgentStyle[] named = [AgentStyle.Default(), new() { Id = "long", Name = longName[..Math.Min(longName.Length, AgentStyle.MaxName)] }, new() { Id = "english", Name = "Pairing" }, quiet];

        foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
        {
            async Task Shot(string name, AgentStyle[] styles, string[] on, string? shown = null, AgentMoment[]? open = null, Dictionary<string, string>? of = null, double width = 1040)
            {
                _settings.AgentStyles = [.. styles.Select(style => style.Copy())]; _settings.AgentStyleOf = of ?? new(StringComparer.Ordinal); _settings.AgentHarnessesFound = [.. on];
                await SettingsWindowShot(new(BrimDeck.SettingsPage.Agents), theme, width, 780, true, null, $"agent-styles-{name}{(theme == SettingsTheme.Dark ? "-dark" : "")}", window =>
                {
                    typeof(SettingsWindow).GetMethod("ForgetAgents", Program.Any)!.Invoke(null, null);
                    Program.SetField(window, "AgentHookState", (Func<AgentHarness, HookState>)(_ => HookState.Installed));
                    Program.SetField(window, "AgentBrimPresent", (Func<bool>)(() => true));
                    Program.SetField(window, "AgentWslDistros", (Func<IReadOnlyList<string>>)(() => []));
                    Program.SetField(window, "_agentStyleShown", shown);
                    foreach (var moment in open ?? []) ((HashSet<AgentMoment>)Program.Field(window, "_momentsOpen")!).Add(moment);
                });
            }
            var spread = new Dictionary<string, string>(StringComparer.Ordinal) { ["claude"] = "claude", ["codex"] = "quiet", ["trae"] = "quiet" };
            await Shot("default", none, two);
            await Shot("three", three, many, of: spread);
            await Shot("quiet", three, many, "quiet", [AgentMoment.Approval], spread);
            await Shot("claude", three, many, "claude", [AgentMoment.Start, AgentMoment.Done], spread);
            await Shot("claude-narrow", three, many, "claude", [AgentMoment.Start, AgentMoment.Done], spread, width: 840);
            await Shot("unused", three, two, "quiet");
            await Shot("none", three, [], "quiet");
            await Shot("long", named, many, "long", of: new(StringComparer.Ordinal) { ["codex"] = "long" }, width: 840);
            _settings.NoticesPage = _settings.NotchNotices = _settings.CapsuleNotices = false;
            await Shot("notices-off", three, two, "quiet", [AgentMoment.Approval]);
            _settings.NoticesPage = true;
        }
        _settings.AgentStyles = [AgentStyle.Default()]; _settings.AgentStyleOf = new(StringComparer.Ordinal); _settings.AgentHarnessesFound = [];
    }
}
