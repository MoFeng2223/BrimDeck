using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

namespace BrimDeck;

// The tools' table of the "Agent" page: one row for each tool found, with its icon, its name and the apps it covers, where
// its approvals and its questions are answered ("审批", "提问"), its status and its switch. A tool whose apps answer differently
// leaves the two columns to a thin row for each app under it. What a tool still needs, or what went wrong, is its status; one
// with more to say opens a card under the row. The table is built when the list of tools changes; a tool turned on or off, or a
// choice made in a cell, brings only its own row up to date.
public sealed partial class SettingsWindow
{
    // The tools whose card is open, kept while the table is built again.
    private readonly HashSet<string> _agentOpen = new(StringComparer.Ordinal);
    // Each tool's element in the table, for a search that leads to it.
    private readonly Dictionary<string, Border> _agentHosts = new(StringComparer.Ordinal);

    // The table's columns: icon, name, approvals, questions, status and switch. Every row's grid takes the widths the table's
    // width gives (FitAgentColumns), so the columns stay the same from row to row.
    private const double AgentIconWidth = 36, AgentSwitchWidth = 38;
    private readonly List<Grid> _agentGrids = [];
    private Grid AgentGrid(double minHeight)
    {
        var grid = new Grid { MinHeight = minHeight, Background = Brushes.Transparent };
        foreach (var width in new[] { new GridLength(AgentIconWidth), new GridLength(1, GridUnitType.Star), new GridLength(110), new GridLength(110), new GridLength(140), new GridLength(AgentSwitchWidth) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        _agentGrids.Add(grid);
        return grid;
    }
    private void FitAgentColumns(double width)
    {
        double answers = Math.Clamp(width * .18, 108, 140), status = Loc.IsEnglish ? Math.Clamp(width * .25, 142, 190) : Math.Clamp(width * .25, 124, 190);
        foreach (var grid in _agentGrids)
            for (int i = 2; i <= 4; i++)
                if (Math.Abs(grid.ColumnDefinitions[i].Width.Value - (i == 4 ? status : answers)) > .01) grid.ColumnDefinitions[i].Width = new GridLength(i == 4 ? status : answers);
    }

    // The rows not made yet, each with its place in the table, which already has about its height: they are made a few at a time, so
    // that a long list does not hold the window up.
    private readonly Queue<(Border Place, Func<FrameworkElement> Make)> _agentsToMake = new();
    private int _agentMaking;
    private void MakeAgentRows(double width, int milliseconds = 8)
    {
        var spent = System.Diagnostics.Stopwatch.StartNew();
        using (OwnFonts())
            while (_agentsToMake.Count > 0 && spent.ElapsedMilliseconds < milliseconds) { var (place, make) = _agentsToMake.Dequeue(); place.Child = make(); place.MinHeight = 0; }
        if (width > 0) FitAgentColumns(width);
    }
    private async void MakeOtherAgentRows(Panel table)
    {
        int making = ++_agentMaking;
        while (_agentsToMake.Count > 0)
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (making != _agentMaking) return;
            MakeAgentRows(table.ActualWidth);
        }
    }

    private static T At<T>(T element, int column) where T : UIElement { Grid.SetColumn(element, column); return element; }

    private FrameworkElement AgentTable()
    {
        var targets = AgentTargets(); var desktop = DesktopTools();
        _agentRows.Clear(); _agentHosts.Clear(); _agentPlaces.Clear(); _agentGrids.Clear(); _agentSeenRows.Clear(); _agentsToMake.Clear();
        if (!_agentFactsFresh) ReadAgents(targets, desktop);
        _agentsUnsettled = [.. targets.Where(target => StateOf(target) is null || s_agentBusy.ContainsKey(target.Key)).Select(target => target.Key), .. desktop.Where(tool => tool.Id == DesktopAgents.Doubao && (s_doubaoState is null || DoubaoBusy || s_agentBusy.ContainsKey(tool.Id))).Select(tool => tool.Id)];
        bool brim = s_agentPlaces?.Brim != false;
        foreach (var target in targets) if (StateOf(target) == HookState.Unreadable || s_agentProblems.ContainsKey(target.Key)) _agentOpen.Add(target.Key);
        var table = new StackPanel();
        void Add(FrameworkElement element, bool line = true)
        {
            if (line && table.Children.Count > 0) table.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            table.Children.Add(element);
        }
        void AddTool(int apps, Func<FrameworkElement> make) { var place = new Border { MinHeight = 52 + (apps > 1 ? apps * 32 + 4 : 0) }; Add(place); _agentsToMake.Enqueue((place, make)); }
        void AddTools(IEnumerable<AgentTarget> tools, bool showUser) { foreach (var target in tools) AddTool(target.Harness.Rows.Count, () => AgentToolRow(target, brim, showUser)); }
        if (!brim)
        {
            var missing = TextLine(Loc.T("BrimDeck 目录中没有 brim.exe，无法开启工具，已开启的工具仍可以关闭。请重新安装 BrimDeck。", "brim.exe is missing from BrimDeck’s folder, so no tool can be turned on; those that are on can still be turned off. Reinstall BrimDeck."), 12.5, _palette.Negative);
            missing.TextWrapping = TextWrapping.Wrap; missing.Margin = new Thickness(0, 4, 0, 8);
            Add(missing);
        }
        bool any = targets.Count > 0 || desktop.Count > 0;
        if (!any) Add(AgentsEmpty());
        if (any || _agentsLooked)
        {
            bool showWslUser = targets.Where(t => t.Wsl is not null).GroupBy(t => (t.Wsl!.Distro, t.Harness.Id)).Any(g => g.Count() > 1);
            var distros = (s_agentPlaces?.Distros ?? []).Concat(targets.Where(t => t.IsWsl).Select(t => t.Wsl!.Distro)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (any) Add(AgentHead(targets, brim, desktop), !brim);
            // The tools by where they are: Windows, then each WSL distribution, so that what is done for a distribution shows by it.
            var windows = targets.Where(t => !t.IsWsl).ToList();
            if (any && distros.Count > 0) Add(AgentPlace("Windows"));
            AddTools(windows, showWslUser);
            // The desktop clients after the tools with hooks, each with its own switch as they have (SettingsAgents.Desktop.cs).
            foreach (var tool in desktop) AddTool(1, () => DesktopToolRow(tool, brim));
            if (any && windows.Count == 0 && desktop.Count == 0) Add(AgentPlaceLine(Loc.T("未找到支持的工具", "No supported tool was found")));
            foreach (var distro in distros)
            {
                var tools = targets.Where(t => t.Wsl is { } wsl && string.Equals(wsl.Distro, distro, StringComparison.OrdinalIgnoreCase)).ToList();
                var place = new Border(); (bool, bool, bool, bool)? shown = null;
                void Show()
                {
                    bool noticesOn = S.NoticeWslDistros.Contains(distro, StringComparer.OrdinalIgnoreCase);
                    bool looking = _agentsLooking && (_agentsLookingDistro is null ? noticesOn : string.Equals(_agentsLookingDistro, distro, StringComparison.OrdinalIgnoreCase));
                    var now = (noticesOn, looking, tools.Any(t => _agentWslStopped.Contains(t.Key)), _agentsLooking);
                    if (shown == now) return;
                    shown = now; place.Child = AgentDistroPlace(distro, noticesOn, looking, now.Item3, tools.Count > 0);
                }
                Show(); Add(place); _agentPlaces[distro] = Show;
                AddTools(tools, showWslUser);
            }
        }
        // Those on screen as the page opens, at once.
        MakeAgentRows(0, 15); MakeOtherAgentRows(table);
        table.SizeChanged += (_, e) => { if (e.WidthChanged) FitAgentColumns(e.NewSize.Width); };
        WatchAgents(table, targets, [.. desktop.Select(tool => tool.Id)]);
        // What another part of the window or the panel changed: a choice restored, a client turned off.
        _live.Add(() => { foreach (var row in _agentRows.Values) row(false); foreach (var place in _agentPlaces.Values) place(); _refreshAgentHead?.Invoke(); });
        return table;
    }

    // No tool to list: what is supported, and the button that looks.
    private FrameworkElement AgentsEmpty()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
        panel.Children.Add(TextLine(_agentsLooked ? Loc.T("没有找到支持的工具", "No supported tool was found") : Loc.T("查找本机安装的 Agent", "Find the agents on this PC"), 14));
        var text = TextLine(Loc.T("目前支持：", "Supported now: ") + SupportedAgents()
            + Loc.T("。其他工具可以按下方“连接没有列出的工具”中的方法连接。", ". Any other tool can be connected as “Connect a tool that is not listed” below describes."), 12.5, TextSecondary);
        text.TextWrapping = TextWrapping.Wrap; text.LineHeight = 19; text.Margin = new Thickness(0, 6, 0, 12);
        panel.Children.Add(text);
        var find = FindButton(primary: !_agentsLooked, out var show); find.HorizontalAlignment = HorizontalAlignment.Left;
        _live.Add(show); panel.Children.Add(find);
        return panel;
    }
    private Button FindButton(bool primary, out Action show)
    {
        var find = ActionButton("", () => FindAgents(), primary); if (!primary) find.Style = (Style)FindResource("SettingsOutlineButton");
        find.FontSize = 12.5; find.MinHeight = 30; find.Padding = new Thickness(13, 0, 13, 0);
        show = () =>
        {
            find.IsEnabled = !_agentsLooking && Features.IsOn(S, SettingsPage.Notices);
            find.Content = _agentsLooking ? Loc.T("正在查找…", "Looking…") : _agentsLooked || HasAgents ? Loc.T("重新查找", "Look again") : Loc.T("查找已安装的工具", "Find installed tools");
        };
        show();
        return find;
    }

    // The title of a place the tools are in; what the place needs, and its button, beside it.
    private Grid AgentPlace(string title, FrameworkElement? state = null, FrameworkElement? action = null)
    {
        var row = new Grid { MinHeight = 32, Margin = new Thickness(0, 8, 0, 2) };
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var name = TextLine(title, 12.5, TextPrimary, FontWeights.SemiBold); name.VerticalAlignment = VerticalAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Children.Add(name);
        if (state is not null) { state.VerticalAlignment = VerticalAlignment.Center; state.Margin = new Thickness(10, 0, 12, 0); row.Children.Add(At(state, 1)); }
        if (action is not null) { action.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(At(action, 3)); }
        // A long name gives way to what is beside it, which keeps its whole width.
        static double Whole(FrameworkElement? element)
        {
            if (element is null) return 0;
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return element.DesiredSize.Width;
        }
        name.ToolTip = title.Length > 40 ? title : null;
        row.SizeChanged += (_, e) => name.MaxWidth = Math.Max(40, e.NewSize.Width - Whole(state) - Whole(action) - 12);
        return row;
    }

    private TextBlock AgentPlaceLine(string words)
    {
        var text = TextLine(words, 12, TextSecondary); text.TextWrapping = TextWrapping.Wrap; text.LineHeight = 18; text.Margin = new Thickness(0, 4, 0, 10);
        return text;
    }

    // A WSL distribution's title. Its notices off: the tools are not looked for in it (reading it starts it, and without its notices
    // no session reaches BrimDeck), and the button turns them on and looks in it. Stopped: its tools were not read, so as not to
    // start it. listed: some of its tools stand under it.
    private StackPanel AgentDistroPlace(string distro, bool noticesOn, bool looking, bool stopped, bool listed)
    {
        var place = new StackPanel(); string title = "WSL · " + distro;
        Button Look(string words, string name, Action act)
        {
            var look = ActionButton(words, act); look.Style = (Style)FindResource("SettingsOutlineButton"); look.FontSize = 12.5; look.MinHeight = 30; look.Padding = new Thickness(13, 0, 13, 0);
            look.IsEnabled = !_agentsLooking; AutomationProperties.SetName(look, name);
            return look;
        }
        TextBlock State(string words) => TextLine(words, 12, TextSecondary);
        if (looking) place.Children.Add(AgentPlace(title, State(Loc.T("正在查找…", "Looking…"))));
        else if (!noticesOn)
        {
            place.Children.Add(AgentPlace(title, State(Loc.T("未开启 WSL 通知", "WSL notices are off")),
                Look(Loc.T("开启通知并查找", "Turn on and look"), Loc.T($"开启 {distro} 的通知并查找", $"Turn on {distro} notices and look"), () => { EnableWslDistro(distro); FindAgents(distro); })));
            if (!listed) place.Children.Add(AgentPlaceLine(Loc.T("开启后，BrimDeck 在该发行版中部署 brim，并查找其中的工具。", "Once on, BrimDeck sets brim up in the distribution and looks for the tools in it.")));
        }
        else if (stopped)
        {
            place.Children.Add(AgentPlace(title, State(Loc.T("未运行", "Not running")), Look(Loc.T("启动并查找", "Start and look"), Loc.T($"启动 {distro} 并查找", $"Start {distro} and look"), () => FindAgents(distro))));
            place.Children.Add(AgentPlaceLine(Loc.T("为免启动该发行版，打开本页时不读取它的设置。", "This page does not read its settings, so that the distribution is not started.")));
        }
        else
        {
            place.Children.Add(AgentPlace(title));
            if (!listed) place.Children.Add(AgentPlaceLine(Loc.T("未找到支持的工具", "No supported tool was found")));
        }
        return place;
    }

    // The head: how many tools, the columns' titles, and what can be done for all of them.
    private FrameworkElement AgentHead(List<AgentTarget> found, bool brim, IReadOnlyList<DesktopAgent> desktop)
    {
        var head = AgentGrid(36);
        TextBlock Title(string words) { var title = TextLine(words, 12, TextSecondary); title.HorizontalAlignment = HorizontalAlignment.Left; title.VerticalAlignment = VerticalAlignment.Center; return title; }
        // The hooks run brim.exe; taking them out again does not need it.
        bool Available(AgentTarget t, bool on) => (t.IsWsl || brim || !on) && StateOf(t) is not null && !s_agentBusy.ContainsKey(t.Key);
        IEnumerable<AgentTarget> Hooks(bool on) => found.Where(t => IsOn(StateOf(t)) != on && Available(t, on));
        List<DesktopAgent> Clients(bool on) => [.. desktop.Where(tool => S.AgentDesktopOn.Contains(tool.Id) != on && DesktopSwitchable(tool, brim || !on))];
        IEnumerable<AgentTarget> Outdated() => found.Where(t => StateOf(t) == HookState.Outdated && Available(t, true) && !s_agentProblems.ContainsKey(t.Key));
        void TurnAll(bool on)
        {
            TurnAgents(Hooks(on), on);
            TurnDesktop(Clients(on), on, all: on);
        }
        bool UpdateDoubao() => brim && S.AgentDesktopOn.Contains(DesktopAgents.Doubao) && s_doubaoState == HookState.Outdated &&
            s_doubaoInstall is not (DoubaoInstall.Installing or DoubaoInstall.Updating);
        Button HeadAction(string words, Action act, double left, double right)
        {
            var button = ActionButton(words, act); button.FontSize = 12; button.Padding = new Thickness(7, 4, 7, 4); button.Margin = new Thickness(left - 8, 0, right - 8, 0); button.VerticalAlignment = VerticalAlignment.Center;
            return button;
        }
        int count = found.Count + desktop.Count;
        var names = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        names.Children.Add(Title(Loc.T($"{count} 个工具", Loc.Count(count, "tool", "tools"))));
        Grid.SetColumnSpan(names, 2); head.Children.Add(names);
        head.Children.Add(At(Title(Loc.T("审批", "Approvals")), 2));
        string questions = Loc.T("提问", "Questions");
        head.Children.Add(At(new HelpHeading(TextLine(questions, 12, TextSecondary), HelpIcon(questions, AnswersHelp, 14))
            { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }, 3));
        var status = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        status.Children.Add(Title(Loc.T("状态", "Status"))); Grid.SetColumnSpan(status, 2); head.Children.Add(At(status, 4));
        var update = HeadAction(Loc.T("全部更新", "Update all"), () =>
        {
            TurnAgents(Outdated(), on: true);
            if (UpdateDoubao()) AskUpdateDoubao();
        }, 10, 0);
        update.SetResourceReference(ForegroundProperty, "SettingsAccentText");
        status.Children.Add(update);
        var disable = HeadAction(Loc.T("全部关闭", "Turn all off"), () => TurnAll(false), 0, 0);
        var enable = HeadAction(Loc.T("全部开启", "Turn all on"), () => TurnAll(true), 12, 0);
        var all = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        all.Children.Add(disable); all.Children.Add(enable);
        Grid.SetColumnSpan(all, 2); head.Children.Add(At(all, 4));
        // "Update all" moves beside the count where the status column has no room for it and the two others.
        void Fit()
        {
            var any = new Size(double.PositiveInfinity, double.PositiveInfinity); status.Measure(any); update.Measure(any); all.Measure(any);
            bool own = update.Parent == status; double alone = status.DesiredSize.Width - (own ? update.DesiredSize.Width : 0), room = head.ColumnDefinitions[4].ActualWidth + AgentSwitchWidth;
            bool fits = room <= AgentSwitchWidth || alone + update.DesiredSize.Width + all.DesiredSize.Width + 8 <= room;
            if (fits == own) return;
            (own ? status : names).Children.Remove(update); (own ? names : status).Children.Add(update);
        }
        head.SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Fit);
        _refreshAgentHead = () =>
        {
            bool known = found.All(t => StateOf(t) is not null), someOn = found.Any(t => IsOn(StateOf(t))) || desktop.Any(tool => S.AgentDesktopOn.Contains(tool.Id));
            bool someOff = found.Any(t => !IsOn(StateOf(t))) || desktop.Any(tool => !S.AgentDesktopOn.Contains(tool.Id));
            enable.Visibility = known && someOff ? Visibility.Visible : Visibility.Collapsed; disable.Visibility = known && someOn ? Visibility.Visible : Visibility.Collapsed;
            enable.IsEnabled = Hooks(true).Any() || Clients(true).Count > 0;
            disable.IsEnabled = Hooks(false).Any() || Clients(false).Count > 0;
            update.Visibility = Outdated().Any() || UpdateDoubao() ? Visibility.Visible : Visibility.Collapsed;
            Fit();
        };
        _refreshAgentHead();
        return head;
    }

    private static bool IsOn(HookState? state) => state is HookState.Installed or HookState.Outdated;

    private static string AnswersHelp() => Loc.T(
        "可在岛上审批、可在岛上回答：岛上与工具内都可以处理，以先作出的决定为准。\n仅在岛上审批、仅在岛上回答：只在岛上处理，工具内不显示确认框。提示离开岛后，可以在通知页继续处理；30 分钟内未处理时，改为在工具内显示。\n仅提醒：岛上只显示提醒，需要回到工具内处理。\n不提醒：该工具不报告这一事件，岛上没有提示。\n带箭头的项目可以选择“仅提醒”或“仅在岛上”。",
        "On the island: Answer on the island or in the tool; the first answer counts.\nIsland only: Answered on the island only; the tool shows no prompt of its own. After the notice leaves the island, answer it on the notices page; if it is not answered within 30 minutes, the tool shows its prompt.\nNotice only: The island only tells you; answer in the tool.\nNo notice: The tool does not report it, so the island shows nothing.\nAn item with an arrow lets you choose between “Notice only” and “Island only”.");

    // One tool: its row, the rows of its apps where they answer differently, and its card while open.
    private FrameworkElement AgentToolRow(AgentTarget target, bool brim, bool showWslUser)
    {
        var harness = target.Harness;
        var forms = harness.Rows;
        // A WSL tool's distribution is its place's title; its Linux user is said where it is root or the tool is there twice.
        string? covers = harness.Components();
        if (target.Wsl is { } wsl)
            covers = wsl.Home == "/root" ? Loc.T("用户 root", "User root")
                : showWslUser ? Loc.T("用户 ", "User ") + System.IO.Path.GetFileName(wsl.Home) : null;
        var row = AgentNameRow(harness.Id, harness.Name, covers);
        var lines = new StackPanel();
        lines.Children.Add(row);
        var answers = new List<Action<bool>>();
        foreach (var form in forms)
        {
            var line = row;
            string label = harness.Name;
            if (form.Name is { } app)
            {
                line = AgentGrid(32);
                var title = TextLine(app(), 12.5, TextSecondary); title.VerticalAlignment = VerticalAlignment.Center; title.TextTrimming = TextTrimming.CharacterEllipsis; title.Margin = new Thickness(0, 0, 10, 0);
                line.Children.Add(At(title, 1));
                lines.Children.Add(line);
                label += " " + app();
            }
            answers.Add(AgentAnswers(line, harness.Id, label, form.Approvals, form.Questions, form.QuestionsNote));
        }
        string toggleLabel = target.Wsl is { } wslLabel ? $"{harness.Name} (WSL · {wslLabel.Distro})" : harness.Name;
        return AgentRow(target.Key, target.SeenKey, harness.Name, toggleLabel, row, lines, answers,
            () => StateOf(target) is { } state ? IsOn(state) : null, () => target.IsWsl || brim || IsOn(StateOf(target)),
            () => StateOf(target) is { } state ? AgentStatus(target, state) : AgentUnread, value => TurnAgents([target], value, one: true));
    }

    // A tool's icon, its name and what it covers.
    private Grid AgentNameRow(string id, string title, string? covers)
    {
        var row = AgentGrid(52);
        var icon = NoticeAppIcon(title, _app.Agents?.ToolIcon(id) ?? AgentIcons.Ref(id), 26, _app.Notices);
        icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 10, 6) };
        var name = TextLine(title, 14); name.TextTrimming = TextTrimming.CharacterEllipsis;
        labels.Children.Add(name);
        if (covers is not null)
        {
            var under = TextLine(covers, 12, TextSecondary); under.TextWrapping = TextWrapping.Wrap; under.Margin = new Thickness(0, 1, 0, 0);
            labels.Children.Add(under);
        }
        row.Children.Add(At(labels, 1));
        return row;
    }

    // Fills a line's two answers; called again, it changes only what differs.
    private Action<bool> AgentAnswers(Grid row, string id, string label, AgentAnswer approvals, AgentAnswer questions, Func<string>? note)
    {
        var approval = new Border(); var question = new Border(); (bool, bool, bool)? shown = null;
        row.Children.Add(At(approval, 2));
        row.Children.Add(At(question, 3));
        return on =>
        {
            var now = (on, S.AgentApprovalsHeld.Contains(id), S.AgentQuestionsHeld.Contains(id));
            if (shown == now) return;
            bool focused = row.IsKeyboardFocusWithin;
            if (shown is not { } was || was.Item1 != on || was.Item2 != now.Item2) approval.Child = AnswerCell(id, approvals, false, on, label + " " + Loc.T("审批", "Approvals"), null);
            if (shown is not { } then || then.Item1 != on || then.Item3 != now.Item3) question.Child = AnswerCell(id, questions, true, on, label + " " + Loc.T("提问", "Questions"), note);
            shown = now;
            if (focused && !row.IsKeyboardFocusWithin) Descendants(row).OfType<Button>().FirstOrDefault()?.Focus();
        };
    }

    // A tool's status, and its card's content (null when it has nothing more to say). No words: nothing is shown.
    private enum AgentDot { None, Good, Caution, Bad }
    private sealed record AgentState(string Words, AgentDot Dot = AgentDot.None, IReadOnlyList<FrameworkElement>? Card = null);

    private static AgentState AgentUnread => new(Loc.T("正在读取…", "Reading…"));

    // The row's switch, status and card. isOn: null until it is read. The switch stays loaded, including when the write finishes before the first frame of its slide.
    private FrameworkElement AgentRow(string key, string seenKey, string tool, string label, Grid row, StackPanel lines,
        List<Action<bool>> answers, Func<bool?> isOn, Func<bool> enabled, Func<AgentState> details, Action<bool> change)
    {
        var host = new Border { Child = lines, Background = Brushes.Transparent, Padding = new Thickness(0, 0, 0, lines.Children.Count > 1 ? 4 : 0) };
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, Loc.T("开启 ", "Turn on ") + label);
        row.Children.Add(At(toggle, 5));
        var status = new Border(); row.Children.Add(At(status, 4));
        var card = new Border { Background = UI.Brush(Inset), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(AgentIconWidth, 2, 0, 10), Visibility = Visibility.Collapsed };
        lines.Children.Add(card);

        bool updating = false, shownOnce = false; bool? shown = null;
        void Refresh(bool again)
        {
            bool? known = isOn(); bool on = known == true, busy = s_agentBusy.ContainsKey(key);
            // A refresh of the whole page: only what the settings changed meanwhile.
            if (!again && shown == on) { foreach (var fill in answers) fill(on); return; }
            updating = true; bool arrived = toggle.Visibility != Visibility.Visible && known is not null;
            toggle.Visibility = known is null && !busy ? Visibility.Hidden : Visibility.Visible;
            toggle.IsChecked = s_agentBusy.GetValueOrDefault(key, on);
            toggle.IsEnabled = enabled();
            toggle.IsHitTestVisible = !busy;
            updating = false;
            if (shown is not null && busy) { card.Visibility = Visibility.Collapsed; return; }
            if (S.AgentHarnessesSeen.Contains(seenKey)) _agentSeenRows.Add(key);
            else _agentSeenRows.Remove(key);
            foreach (var fill in answers) fill(on);
            shown = on;
            bool focused = status.IsKeyboardFocusWithin || card.IsKeyboardFocusWithin;
            var state = details(); bool open = state.Card is not null && _agentOpen.Contains(key);
            if (state.Card is null) _agentOpen.Remove(key);
            Button? opens = null;
            if (state.Words.Length == 0) status.Child = null;
            else if (state.Card is null) status.Child = StateCell(state.Words, state.Dot, false, out _);
            else
            {
                status.Child = StateCell(state.Words, state.Dot, true, out opens, open);
                AutomationProperties.SetName(opens!, tool + " " + state.Words); AutomationProperties.SetItemStatus(opens!, open ? Loc.T("已展开", "Expanded") : Loc.T("已收起", "Collapsed"));
                opens!.Click += (_, _) => { if (!_agentOpen.Remove(key)) _agentOpen.Add(key); using (OwnFonts()) Refresh(true); if (_agentOpen.Contains(key)) Soft.Enter(card); };
            }
            var parts = new StackPanel();
            if (open) foreach (var part in state.Card!) { if (parts.Children.Count > 0) part.Margin = new Thickness(part.Margin.Left, part.Margin.Top + 6, part.Margin.Right, part.Margin.Bottom); parts.Children.Add(part); }
            card.Child = parts; card.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (arrived && shownOnce) { Soft.Enter(toggle, 0); Soft.Enter(status, 0); }
            shownOnce = true;
            if (focused) { if (opens is not null) opens.Focus(); else toggle.Focus(); }
        }
        _agentRows[key] = Refresh; _agentHosts[key] = host;
        Refresh(true);
        void Changed(object sender, RoutedEventArgs e)
        {
            if (updating) return;
            if (s_agentBusy.TryGetValue(key, out bool pending)) { toggle.IsChecked = pending; return; }
            change(toggle.IsChecked == true);
        }
        toggle.Checked += Changed;
        toggle.Unchecked += Changed;
        return host;
    }

    // Where one of a row's approvals or questions is answered: a dot and the words. A choice reads the same, with a small arrow
    // after the words; while the tool is on, the whole is a button that opens the two ways to choose from.
    private FrameworkElement AnswerCell(string tool, AgentAnswer answer, bool question, bool on, string label, Func<string>? note)
    {
        bool held = answer == AgentAnswer.Choice && (question ? S.AgentQuestionsHeld : S.AgentApprovalsHeld).Contains(tool);
        string island = question ? Loc.T("仅在岛上回答", "Island only") : Loc.T("仅在岛上审批", "Island only"), tell = Loc.T("仅提醒", "Notice only");
        var (words, dot) = answer switch
        {
            AgentAnswer.Both => (question ? Loc.T("可在岛上回答", "On the island") : Loc.T("可在岛上审批", "On the island"), AgentDot.Good),
            AgentAnswer.Choice when held => (island, AgentDot.Good),
            AgentAnswer.Notice or AgentAnswer.Choice => (tell, AgentDot.None),
            _ => (Loc.T("不提醒", "No notice"), AgentDot.None)
        };
        var cell = StateCell(words, dot, answer == AgentAnswer.Choice, out var button);
        if (note is not null) (button ?? cell).ToolTip = note();
        if (!on) { cell.Opacity = .5; if (button is not null) { button.IsEnabled = false; button.Focusable = false; } }
        if (button is null) return cell;
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetItemStatus(button, held ? island : tell);
        var menu = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        UIElement Choices()
        {
            var items = new StackPanel { MinWidth = 150 };
            foreach (var (choice, name) in new[] { (false, tell), (true, island) })
            {
                var item = MenuEntry(name, "", true, choice == held);
                AutomationProperties.SetName(item, name);
                item.Click += (_, _) =>
                {
                    menu.IsOpen = false;
                    PopupMotion.AfterClose(() =>
                    {
                        if (choice != held) Change(s =>
                        {
                            var list = question ? s.AgentQuestionsHeld : s.AgentApprovalsHeld;
                            list.Remove(tool);
                            if (choice) list.Add(tool);
                        });
                    });
                };
                items.Children.Add(item);
            }
            return new Border { Child = items, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(5) };
        }
        TogglePopup(button, menu, Choices);
        return cell;
    }

    // A dot and its words in a cell of the table. opens: with a small arrow after the words, over a button that takes the click; up
    // turns the arrow. The dot is on the middle of the letters as drawn (StepLine).
    private FrameworkElement StateCell(string words, AgentDot dot, bool opens, out Button? button, bool up = false)
    {
        var text = TextLine(words, 12, TextSecondary); text.LineHeight = 18; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        var mark = AnswerDot(dot != AgentDot.None, dot switch { AgentDot.Good => _palette.Positive, AgentDot.Caution => _palette.Caution, AgentDot.Bad => _palette.Negative, _ => _palette.InputBorder });
        FrameworkElement? arrow = null;
        if (opens)
        {
            var path = Stroke(up ? "M 1.5,6 L 4.5,3 L 7.5,6" : "M 1.5,3 L 4.5,6 L 7.5,3", 9, 9, TextSecondary); path.StrokeThickness = 1.3;
            // Placed on the dot's middle (AgentMark), not moved to whole pixels again.
            arrow = new Border { Width = 9, Height = 9, Child = path, UseLayoutRounding = false };
        }
        var content = new AgentMark(new StepLine(mark, text, 6), mark, arrow, 5) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        button = null;
        if (!opens) { AutomationProperties.SetName(content, words); return content; }
        // The fill under the pointer reaches 7 DIP before the dot and past the arrow; the margins take that back, so the dots stay in one line down the column.
        button = new Button { Style = (Style)FindResource("SettingsButton") };
        return new InkFill(button, content, new Thickness(7, 3, 18, 3)) { Margin = new Thickness(-7, 0, -18, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    }

    // A status dot of 7 DIP: filled, or a ring of the given color.
    private static Ellipse AnswerDot(bool filled, string color) => filled
        ? new Ellipse { Width = 7, Height = 7, Fill = UI.Brush(color) }
        : new Ellipse { Width = 7, Height = 7, Stroke = UI.Brush(color), StrokeThickness = 1.5, Fill = Brushes.Transparent };

    // A tool's status beside its switch, and the card it opens.
    private AgentState AgentStatus(AgentTarget target, HookState state)
    {
        var harness = target.Harness;
        string FileName()
        {
            string PathOf(AgentHarness tool) => target.Wsl is { } wsl ? WslAgentHarnesses.DisplayFile(wsl, tool) : AgentFilePath(tool);
            return harness.Cli is { } cli ? PathOf(harness) + "\n" + PathOf(cli) : PathOf(harness);
        }
        string turn = Loc.T(harness.Name[^1] < 128 ? $"在 {harness.Name} 中开始一轮对话。收到会话后，此处显示“已连接”。" : $"在{harness.Name}中开始一轮对话。收到会话后，此处显示“已连接”。",
            $"start a turn in {harness.Name}. Once a session arrives, this shows “Connected”.");
        if (s_agentProblems.TryGetValue(target.Key, out var problem))
        {
            bool installs = target.IsWsl || !problem.On || s_agentPlaces?.Brim != false;
            var again = CardButton(Loc.T("重试", "Try again"), () => TurnAgents([target], problem.On, one: true)); again.IsEnabled = installs;
            List<FrameworkElement> said = [Paragraph(problem.Reason), Muted(FileName()), CardButtons(again)];
            if (problem.Partly) said.Insert(1, Paragraph(problem.On ? Loc.T("Hooks 只加入了一部分，该工具的会话可能无法完整显示。请重试，或将其关闭。", "Only some of the hooks were added, so the tool’s sessions may not show in full. Try again, or turn the tool off.")
                : Loc.T("Hooks 只删除了一部分。请重试，或重新开启该工具。", "Only some of the hooks were removed. Try again, or turn the tool on again.")));
            return new(problem.On ? Loc.T("开启失败", "Could not turn on") : Loc.T("关闭失败", "Could not turn off"), AgentDot.Bad, said);
        }
        switch (state)
        {
            case HookState.Unreadable:
                return new(Loc.T("无法读取设置", "Settings unreadable"), AgentDot.Bad,
                    [Paragraph(Loc.T("设置文件无法读取。BrimDeck 没有修改这个文件，请检查文件内容后重新开启。", "The settings file cannot be read. BrimDeck left it as it is; check its contents, then turn the tool on again.")), Muted(FileName())]);
            case HookState.Outdated:
                bool plugin = harness.Plugin is not null && harness.Id != "kiro";
                var renew = CardButton(plugin ? Loc.T("更新插件", "Update plugin") : Loc.T("更新 Hooks", "Update the hooks"), () => TurnAgents([target], on: true, one: true), primary: true);
                renew.IsEnabled = target.IsWsl || s_agentPlaces?.Brim != false;
                return new(Loc.T("需要更新", "Needs update"), AgentDot.Caution,
                    [Paragraph(plugin ? Loc.T($"BrimDeck 的插件或安装位置已变化。更新后，{harness.Name} 将使用新版插件。",
                        $"The plugin or BrimDeck’s location changed. Update the plugin for {harness.Name}.")
                        : Loc.T("BrimDeck 的位置或 Hooks 的内容已变化。", "BrimDeck moved or the hooks changed.")),
                    CardButtons(renew)]);
            // A distribution whose notices are off says so on its title; its tools have nothing more to say.
            case HookState.Installed when target.NeedsWslNotices(S):
                return new("");
            case HookState.Installed when target.Wsl is { } wslTarget
                && WslAgentHarnesses.InstalledStatus(
                    s_agentWslHasBrim.TryGetValue(target.Key, out var present) ? present : null,
                    S.AgentHarnessesSeen.Contains(target.SeenKey)) is var wslStatus
                && wslStatus != WslInstalledState.Ready:
                if (wslStatus == WslInstalledState.MissingRuntime)
                    return new(Loc.T("缺少 brim", "brim missing"), AgentDot.Bad,
                        [Paragraph(Loc.T($"未找到此用户的 brim 运行时。Hooks 指向 {wslTarget.BrimPath}，但该用户目录下缺少完整的 brim / brimdeck-agent 运行时（仅复制包装脚本无法运行）。WSL 通知仅自动部署到发行版的默认用户目录；请改在默认用户下使用该工具，或将该发行版默认用户切换为当前用户后重新开启 WSL 通知。",
                            $"The brim runtime was not found for this WSL user. Hooks invoke {wslTarget.BrimPath}, but this user’s home is missing the brim / brimdeck-agent runtime (copying the wrapper script alone will not run). WSL notices deploy only to the distribution’s default user; use this tool under the default user, or switch the distribution’s default user to this user and re-enable WSL notices.")), Muted(wslTarget.BrimPath + "\n" + wslTarget.AgentPath)]);
                return new(Loc.T("已连接", "Connected"), AgentDot.Good);
            case HookState.Installed when !target.IsWsl && S.AgentHarnessesSeen.Contains(target.SeenKey):
                return new(Loc.T("已连接", "Connected"), AgentDot.Good);
            case HookState.Installed when target.Steps.Count > 0:
                var body = new List<FrameworkElement>();
                if (target.Steps.Count == 1) body.Add(Paragraph(target.Steps[0]()));
                else for (int i = 0; i < target.Steps.Count; i++) body.Add(NumberedStep(i + 1, target.Steps[i]()));
                body.Add(Muted(Loc.T("完成后，" + turn, "Then " + turn)));
                return new(target.Steps.Count == 1 ? Loc.T("还需完成一步", "One more step") : Loc.T("还需完成两步", "Two more steps"), AgentDot.Caution, body);
            case HookState.Installed:
                return new(Loc.T("尚未收到会话", "No session yet"), AgentDot.None, [Muted(Loc.T("请" + turn, "To connect it, " + turn))]);
            default:
                return new(Loc.T("未开启", "Off"));
        }
    }

    // The settings file, with the user's folder written as %USERPROFILE%.
    private static string AgentFilePath(AgentHarness harness)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), file = harness.SettingsFile(AgentPaths.Current());
        return home.Length > 0 && file.StartsWith(home + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? "%USERPROFILE%" + file[home.Length..] : file;
    }

    // ---- What a card holds ----
    private TextBlock Paragraph(string words)
    {
        var text = TextLine(words, 12.5);
        text.TextWrapping = TextWrapping.Wrap; text.LineHeight = 19; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        return text;
    }
    private TextBlock Muted(string words)
    {
        var text = Paragraph(words); text.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextSecondary");
        return text;
    }

    // A step with its number in a small circle, the circle on the middle of the step's first line.
    private FrameworkElement NumberedStep(int number, string words)
    {
        var digit = new BrowserLabel { Text = number.ToString(CultureInfo.InvariantCulture), FontSize = 10.5, FontFamily = SettingsFont(UiFontRole.Panel) };
        digit.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextSecondary");
        var circle = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), BorderBrush = UI.Brush(_palette.InputBorder) };
        return new StepLine(circle, Paragraph(words), 9, digit);
    }

    private Button CardButton(string words, Action action, bool primary = false)
    {
        var button = ActionButton(words, action, primary: primary);
        if (!primary) button.Style = (Style)FindResource("SettingsOutlineButton");
        button.FontSize = 12.5; button.MinHeight = 30; button.Padding = new Thickness(13, 0, 13, 0);
        return button;
    }
    private static WrapPanel CardButtons(params Button[] buttons)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var button in buttons) { button.Margin = new Thickness(0, 0, 8, 0); row.Children.Add(button); }
        return row;
    }
}

// A dot and its words (StepLine) with a small arrow after the words, the arrow's middle on the dot's. The arrow hangs
// outside the panel's width, so that a centered panel centers the dot and the words alone.
internal sealed class AgentMark : Panel
{
    private readonly StepLine _line;
    private readonly FrameworkElement _dot;
    private readonly FrameworkElement? _arrow;
    private readonly double _gap;

    public AgentMark(StepLine line, FrameworkElement dot, FrameworkElement? arrow, double gap)
    {
        _line = line; _dot = dot; _arrow = arrow; _gap = gap;
        Children.Add(line);
        if (arrow is not null) Children.Add(arrow);
    }

    protected override Size MeasureOverride(Size available)
    {
        _line.Measure(new Size(double.PositiveInfinity, available.Height));
        _arrow?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return _line.DesiredSize;
    }

    protected override Size ArrangeOverride(Size final)
    {
        _line.Arrange(new Rect(0, 0, _line.DesiredSize.Width, final.Height));
        if (_arrow is not null)
        {
            double middle = _dot.TranslatePoint(new Point(0, _dot.RenderSize.Height / 2), this).Y;
            _arrow.Arrange(new Rect(_line.DesiredSize.Width + _gap, middle - _arrow.DesiredSize.Height / 2, _arrow.DesiredSize.Width, _arrow.DesiredSize.Height));
        }
        return final;
    }

    // Where the dot starts below the panel's top and its height, the dot's middle being that of the words' letters as drawn
    // (StepLine); known once measured.
    public (double Top, double Height) MarkSpan => _line.MarkSpan;
}

// A choice (AgentMark) over a button that holds no content of its own, the button's fill reaching inset beyond the dot, the
// words and the arrow. The dot and the words stand where they would without the button, in line with the other columns'
// words; the fill is moved up or down so that its middle is on the dot's, the middle of the letters as drawn. Centred on the
// words' line box, the fill sat about 1 DIP high around them, since the panel font draws Chinese low in its line. The fill may
// reach out of the panel by that much. The button is the panel's Tag.
internal sealed class InkFill : Panel
{
    private readonly Button _button;
    private readonly AgentMark _mark;
    private readonly Thickness _inset;

    public InkFill(Button button, AgentMark mark, Thickness inset)
    {
        _button = button; _mark = mark; _inset = inset;
        button.Padding = new Thickness(0);
        mark.IsHitTestVisible = false;
        Tag = button;
        Children.Add(button); Children.Add(mark);
    }

    protected override Size MeasureOverride(Size available)
    {
        _mark.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = new Size(_mark.DesiredSize.Width + _inset.Left + _inset.Right, _mark.DesiredSize.Height + _inset.Top + _inset.Bottom);
        _button.Measure(size);
        return size;
    }

    // In device pixels: the dot stands on whole pixels, its height and the letters' differing by an even number (StepLine); the
    // fill is made one pixel taller where its height and the dot's differ by an odd number, so that the room above the letters
    // and below them is the same.
    protected override Size ArrangeOverride(Size final)
    {
        double pixels = UI.PixelsPerDip(this);
        double top = Math.Round(_inset.Top * pixels) / pixels;
        _mark.Arrange(new Rect(_inset.Left, top, _mark.DesiredSize.Width, _mark.DesiredSize.Height));
        var (dotTop, dotHeight) = _mark.MarkSpan;
        int dot = (int)Math.Round(dotHeight * pixels), fill = (int)Math.Round(final.Height * pixels);
        if ((fill - dot) % 2 != 0) fill++;
        double middle = Math.Round((top + dotTop) * pixels) + dot / 2.0;
        _button.Arrange(new Rect(0, (middle - fill / 2.0) / pixels, final.Width, fill / pixels));
        return final;
    }
}
