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
        _alsoFound.Add(FindableAgents); _alsoFound.Add(FindableStyles);
        return new()
        {
            Id = SettingsPage.Agents, Title = Loc.T("Agent", "Agents"), Group = FeaturesGroup,
            Icon = "M8 4.5V1.8H5.3M3.8 4.5H12.2A1.8 1.8 0 0 1 14 6.3V12.2A1.8 1.8 0 0 1 12.2 14H3.8A1.8 1.8 0 0 1 2 12.2V6.3A1.8 1.8 0 0 1 3.8 4.5ZM.9 9.5H2M14 9.5H15.1M6 8.3V10.3M10 8.3V10.3",
            Feature = SettingsPage.Notices, Words = [.. names, "Hooks", "审批", "AI 编程", "AI 编程工具", "approvals", "coding tools"],
            Keeps = Loc.T("恢复默认不会关闭已开启的工具，也不会删除新建的样式。", "The tools turned on stay on, and the styles you made are kept."),
            Entered = WatchNoticeFacts, Left = () => { LeaveNoticeFacts(); ClearAgentRows(); LeaveMoments(); },
            MakeSub = AgentStyleSub, MadeSubs = AgentStyleSubs, SubsOpen = false,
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
                        }.Named(() => answers).KnownAs(Loc.T("本机的工具", "Tools on this PC")).Body(AgentTable, AgentTableKey, follows: true)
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
        "开启后，岛上显示工具的会话状态，并在每轮对话完成时发出通知。\n开启时，多数工具在设置文件中加入 Hooks，关闭时删除；豆包在你的账号中安装插件；Cline、Roo Code、Kilo Code、Continue、Dola、Grok Bot、小米 MiMo 桌面版只读取本机记录，不修改工具。",
        "Once a tool is on, the island shows its sessions and tells you when a turn finishes.\nMost tools get hooks in their settings file, taken out again when turned off. Doubao gets a plugin in your account. Cline, Roo Code, Kilo Code, Continue, Dola, Grok Bot and the Xiaomi MiMo desktop app are only read from their records on this PC.")
        + "\n" + Loc.T("支持：", "Supported: ") + SupportedAgents() + Loc.T("。\n不支持：", ".\nNot supported: ") + UnsupportedAgents() + Loc.T("。", ".");

    // The guide, and the button that looks for the tools again; before the first lookup the button stands in the empty table.
    private FrameworkElement AgentToolsAction()
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(GuideLink("agents.md", Loc.T("Agent 使用说明", "How agents work")));
        var find = FindButton(primary: false, out var show); find.Margin = new Thickness(16, 0, 0, 0); line.Children.Add(find);
        _live.Add(() => { show(); find.Visibility = HasAgents ? Visibility.Visible : Visibility.Collapsed; });
        return line;
    }

    // What the search finds of the tools: those on this PC, then those BrimDeck supports that were not found here.
    private IEnumerable<Findable> FindableAgents()
    {
        string place = Loc.T("本机的工具", "Tools on this PC"); string? unused = Features.IsOn(S, SettingsPage.Notices) ? null : OffWords(SettingsPage.Notices);
        FoundSwitch Switch(string key, string name, Func<bool?> on, Func<bool> usable, Action<bool> turn) => new(Loc.T("开启 ", "Turn on ") + name,
            () => s_agentBusy.TryGetValue(key, out bool pending) ? pending : on(), turn, () => unused is null && !s_agentBusy.ContainsKey(key) && usable());
        var targets = AgentTargets(); bool twice = SeveralWslUsers(targets);
        foreach (var target in targets)
        {
            string name = target.Harness.Name + (target.Wsl is { } wsl ? " (WSL · " + wsl.Distro + ")" : ""); string? user = WslUser(target, twice);
            yield return new(name, SettingsPage.Agents, FoundKind.Thing, user is null ? place : place + " · " + user, () => RevealAgent(target.Key))
            {
                Id = target.Key, Words = [target.Harness.Components() ?? "", "Agent", "Hooks"], Icon = () => ToolIcon(target.Harness.Id, target.Harness.Name, 24), More = 2,
                State = () => unused ?? (StateOf(target) is not { } state ? AgentUnread.Words : IsOn(state) || state == HookState.Unreadable || s_agentProblems.ContainsKey(target.Key) ? AgentStatus(target, state).Words
                    : CanTurn(target, on: true) ? null : Loc.T("缺少 brim.exe，无法开启", "brim.exe is missing, so it cannot be turned on")),
                Switch = Switch(target.Key, user is null ? name : name + Loc.T("，", ", ") + user, () => StateOf(target) is { } state ? IsOn(state) : null, () => CanTurn(target, !IsOn(StateOf(target))), on => TurnAgents([target], on, one: true))
            };
        }
        foreach (var tool in DesktopTools())
            yield return new(tool.Name, SettingsPage.Agents, FoundKind.Thing, place, () => RevealAgent(tool.Id))
            {
                Words = [tool.Components ?? "", "Agent", "Hooks"], Icon = () => ToolIcon(tool.Id, tool.Name, 24), More = 2,
                State = () => unused ?? (S.AgentDesktopOn.Contains(tool.Id) ? DesktopStatus(tool, on: true).Words : null),
                Switch = Switch(tool.Id, tool.Name, () => S.AgentDesktopOn.Contains(tool.Id), () => DesktopSwitchable(tool, !S.AgentDesktopOn.Contains(tool.Id)), on =>
                {
                    // A plugin may have to be installed first, which is asked beside the tool.
                    if (on && tool.Kind == DesktopAgentKind.AccountPlugin) { CloseHits(); RevealAgent(tool.Id); }
                    TurnDesktop([tool], on, one: true);
                })
            };
        foreach (var (id, name) in MissingAgents())
            yield return new(name, SettingsPage.Agents, FoundKind.Thing, place, () => Go(new(SettingsPage.Agents, "tools")))
            {
                Icon = () => ToolIcon(id, name, 24), State = () => _agentsLooking ? Loc.T("正在查找…", "Looking…") : Loc.T("在这台电脑上没有找到", "Not found on this PC"),
                Button = (Loc.T("重新查找", "Look again"), () => { Go(new(SettingsPage.Agents, "tools")); FindAgents(asked: (id, name)); })
            };
    }
    private IEnumerable<(string Id, string Name)> MissingAgents()
    {
        var here = AgentTargets().Select(target => target.Harness.Id).Concat(DesktopTools().Select(tool => tool.Id)).ToHashSet(StringComparer.Ordinal);
        return AgentHarnesses.All.Select(tool => (tool.Id, tool.Name)).Concat(DesktopAgents.All.Select(tool => (tool.Id, tool.Name))).Where(tool => !here.Contains(tool.Id));
    }
    // How a tool is is known once its files were read, which the page does as it opens. Each is asked for once: one in a stopped
    // distribution stays unknown.
    private readonly HashSet<string> _agentsAsked = new(StringComparer.Ordinal);
    private void ReadUnreadAgents()
    {
        var unread = AgentTargets().Where(target => StateOf(target) is null).Select(target => target.Key).ToList();
        if (s_doubaoState is null && DesktopTools().Any(tool => tool.Id == DesktopAgents.Doubao)) unread.Add(DesktopAgents.Doubao);
        if (unread.Count(_agentsAsked.Add) > 0) ReadAgents(AgentTargets(), DesktopTools());
    }
    // A tool's first session, heard for the search on any page; the page's own table hears of it itself.
    private void AgentReported() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, RefreshHits);

    // Leads a search to one tool of the table.
    private void RevealAgent(string key)
    {
        if (_at.Page != SettingsPage.Agents) Go(new(SettingsPage.Agents));
        Reach("agentTools", () => ShowAgent(key));
    }
    private void ShowAgent(string key)
    {
        _scroll.UpdateLayout(); using (OwnFonts()) while (MakeAgentRow()) { } _scroll.UpdateLayout();
        if (!_agentHosts.TryGetValue(key, out var host)) return;
        StopScroll();
        _scroll.ScrollToVerticalOffset(Math.Max(0, host.TranslatePoint(new Point(), _content).Y + _content.Margin.Top - _scroll.ViewportHeight / 3));
        _pinnedAt = _scroll.VerticalOffset; FlashRow(host); Land(host);
    }
}
