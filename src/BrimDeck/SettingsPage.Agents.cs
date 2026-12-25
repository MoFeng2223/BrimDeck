using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

namespace BrimDeck;

// "Agent": the coding tools on this PC (SettingsAgents*.cs), how each moment of a session shows (SettingsPage.Agents.Moments.cs)
// and the figures of a session on the notices page (SettingsAgentFigures.cs).
public sealed partial class SettingsWindow
{
    // The tools that hold their approvals and their questions until they are answered on the island.
    private sealed record HeldAnswers(List<string> Approvals, List<string> Questions);

    private PageSpec AgentsPage()
    {
        string[] names = [.. AgentHarnesses.All.Select(tool => tool.Name).Concat(DesktopAgents.All.Select(tool => tool.Name)).Distinct()];
        string answers = Loc.T("工具的审批与提问", "The tools’ approvals and questions");
        _alsoFound.Add(() => AgentTargets().Select(target => (target.Key, Name: target.Harness.Name + (target.Wsl is { } wsl ? " (WSL · " + wsl.Distro + ")" : ""), Covers: (string?)target.Harness.Components()))
            .Concat(DesktopTools().Select(tool => (Key: tool.Id, tool.Name, Covers: (string?)tool.Components)))
            .Select(tool => (tool.Name, new[] { tool.Covers ?? "", "Agent", "Hooks" }, Loc.T("Agent › 本机的工具", "Agents › Tools on this PC"), (Action)(() => RevealAgent(tool.Key)))));
        return new()
        {
            Id = SettingsPage.Agents, Title = Loc.T("Agent", "Agents"), Group = FeaturesGroup,
            Icon = "M8 4.5V1.8H5.3M3.8 4.5H12.2A1.8 1.8 0 0 1 14 6.3V12.2A1.8 1.8 0 0 1 12.2 14H3.8A1.8 1.8 0 0 1 2 12.2V6.3A1.8 1.8 0 0 1 3.8 4.5ZM.9 9.5H2M14 9.5H15.1M6 8.3V10.3M10 8.3V10.3",
            Feature = SettingsPage.Notices, Words = [.. names, "Hooks", "审批", "AI 编程", "AI 编程工具", "approvals", "coding tools"],
            Keeps = Loc.T("恢复默认不会关闭已开启的工具，也不会删除新建的样式。", "The tools turned on stay on, and the styles you made are kept."),
            Left = () => { ClearAgentRows(); LeaveMoments(); },
            Sections =
            [
                new()
                {
                    Id = "tools", Title = Loc.T("本机的工具", "Tools on this PC"), Help = AgentToolsHelp, Action = AgentToolsAction,
                    Words = [.. names, "审批", "提问", "Hooks", "WSL", "查找已安装的工具", "重新查找", "全部开启", "approvals", "questions", "find installed tools"],
                    Rows =
                    [
                        new RowSpec("agentTools", "")
                        {
                            Value = Bind<HeldAnswers>(s => new([.. s.AgentApprovalsHeld], [.. s.AgentQuestionsHeld]), (s, held) => { s.AgentApprovalsHeld = [.. held.Approvals]; s.AgentQuestionsHeld = [.. held.Questions]; })
                        }.Named(() => answers).Body(AgentTable, AgentTableKey, follows: true)
                            .Now(() => S.AgentApprovalsHeld.Union(S.AgentQuestionsHeld).Count() is var count ? Loc.T($"{count} 个工具仅在岛上处理", Loc.Count(count, "tool", "tools") + " answered on the island only") : "")
                            .DefaultText(Loc.T("仅提醒", "Notice only")),
                        ButtonRow("agentConnect", Loc.T("连接没有列出的工具", "Connect a tool that is not listed"), new RowButton(Loc.T("查看连接方法", "How to connect"), () => ConnectToolDialog().ShowModal()))
                            .Note(Loc.T("使用 brim 命令行将其 Hooks 接入 BrimDeck，或在脚本中报告会话状态。", "Point its hooks at BrimDeck with the brim command line, or report its sessions from a script."))
                            .Words("Hooks", "自定义工具", "其他工具", "未列出的工具", "other tools", "custom tool")
                    ]
                },
                AgentMomentsSection(),
                AgentFiguresSection()
            ]
        };
    }

    private static string AgentToolsHelp() => Loc.T(
        "开启后，岛上显示工具的会话状态，并在每轮对话完成时发出通知。\n开启时，多数工具在设置文件中加入 Hooks，关闭时删除；豆包在你的账号中安装插件；Dola、Grok Bot、小米 MiMo 桌面版只读取本机记录，不修改工具。",
        "Once a tool is on, the island shows its sessions and tells you when a turn finishes.\nMost tools get hooks in their settings file, taken out again when turned off. Doubao gets a plugin in your account. Dola, Grok Bot and the Xiaomi MiMo desktop app are only read from their records on this PC.")
        + "\n" + Loc.T("支持：", "Supported: ") + SupportedAgents() + Loc.T("。\n不支持：", ".\nNot supported: ") + UnsupportedAgents() + Loc.T("。", ".");

    // The guide, and the button that looks for the tools again; before the first lookup the button stands in the empty table.
    private FrameworkElement AgentToolsAction()
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        string guide = Loc.T("使用说明", "How it works");
        var open = ActionButton(guide + " ↗", () => UI.OpenUrl(Updates.GitHubUpdates.RepositoryUrl + Loc.T("/blob/main/docs/zh-CN/agents.md", "/blob/main/docs/en-US/agents.md")));
        open.FontSize = 12.5; open.MinHeight = 30; open.Padding = new Thickness(11, 0, 11, 0); AutomationProperties.SetName(open, guide); line.Children.Add(open);
        var find = FindButton(primary: false, out var show); find.Margin = new Thickness(6, 0, 0, 0); line.Children.Add(find);
        _live.Add(() => { show(); find.Visibility = HasAgents ? Visibility.Visible : Visibility.Collapsed; });
        return line;
    }

    // Leads a search to one tool of the table.
    private void RevealAgent(string key)
    {
        if (_at.Page != SettingsPage.Agents) Go(new(SettingsPage.Agents));
        _scroll.UpdateLayout(); MakeAgentRows(0, int.MaxValue); _scroll.UpdateLayout();
        if (!_agentHosts.TryGetValue(key, out var host)) return;
        StopScroll();
        _scroll.ScrollToVerticalOffset(Math.Max(0, host.TranslatePoint(new Point(), _content).Y + _content.Margin.Top - _scroll.ViewportHeight / 3));
        FlashRow(host);
    }
}
