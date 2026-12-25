using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    // An application whose usage source is Qoder (or Qoder CN) offers to switch on the token counts of the Qoder CLI and desktop app,
    // which record none unless the user's environment sets QODER_EXPOSE_TOKEN_USAGE=1 (QoderUsage.TokenSwitch). The variable is set for
    // the current user, so Qoder started afterwards inherits it; Qoder already running keeps the environment it started with
    // (Native.QoderProcesses). The state is read when the row is shown, every few seconds while it stays shown, and after a click:
    // green when on and nothing running lacks it, amber when a running program still has to be opened again.
    private static readonly Dictionary<string, (bool On, List<string> Stale)> _qoderTokens = [];
    private RowSpec QoderRow(Guid id)
    {
        static bool Counts(AppEntry app) => app.UsageSource is ProviderId.Qoder or ProviderId.QoderCn;
        QoderUsage.Edition Edition() => QoderUsage.For(S.Entry(id)?.UsageSource ?? ProviderId.Qoder);
        string title = Loc.T("命令行与桌面版的 Token", "Tokens of the CLI and desktop app"), home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), failure = "";
        // What was read last time stands until the first reading is there.
        var (on, stale) = _qoderTokens.GetValueOrDefault(Edition().Name, (false, [])); bool busy = false;
        async Task Check()
        {
            var edition = Edition();
            var read = await Task.Run(() =>
            {
                bool now = QoderUsage.UserSwitch(edition) == true; List<string> missing;
                try { missing = now ? Native.QoderProcesses.WithoutSwitch(edition, home) : []; }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { missing = []; }
                return (now, missing);
            });
            if (edition != Edition() || read.now == on && read.missing.SequenceEqual(stale)) return;
            (on, stale) = _qoderTokens[edition.Name] = read; RefreshRows();
        }
        async void Switch()
        {
            bool enable = !on; string variable = QoderUsage.TokenSwitch(Edition()); busy = true; failure = ""; RefreshRows();
            try
            {
                // Setting a user variable tells every top-level window about it, which can take a moment.
                await Task.Run(() => Environment.SetEnvironmentVariable(variable, enable ? "1" : null, EnvironmentVariableTarget.User));
                _ = _app.Deck.RefreshAsync();
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or ArgumentException) { failure = Loc.T("无法修改环境变量", "The environment variable cannot be changed"); }
            finally { busy = false; await Check(); RefreshRows(); }
        }
        return new RowSpec(AppRowId(id, "qoder"), title)
        {
            Control = row =>
            {
                var dot = new Ellipse { Width = 7, Height = 7, StrokeThickness = 1.4 }; var state = TextLine("", 12.5, TextSecondary); state.TextWrapping = TextWrapping.NoWrap;
                var toggle = OutlineButton("", Switch); AutomationProperties.SetAutomationId(toggle, "qoder-tokens-" + id.ToString("N"));
                var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(new MarkedLine(dot, state, 6) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }); line.Children.Add(toggle);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                timer.Tick += async (_, _) => { if (!busy && line.IsVisible) await Check(); };
                line.Loaded += (_, _) => { timer.Start(); if (line.IsVisible) _ = Check(); };
                line.Unloaded += (_, _) => timer.Stop();
                line.IsVisibleChanged += (_, e) => { if (e.NewValue is true && line.IsLoaded) _ = Check(); };
                return new(line, () =>
                {
                    bool restart = on && stale.Count > 0; string color = !on ? TextTertiary : restart ? _palette.Caution : _palette.Positive;
                    dot.Stroke = UI.Brush(color); dot.Fill = on ? UI.Brush(color) : null;
                    state.Text = !on ? Loc.T("未开启", "Off") : restart ? Loc.T("已开启，待重新打开", "On, to be opened again") : Loc.T("已开启", "On");
                    toggle.Content = on ? Loc.T("关闭", "Switch off") : Loc.T("开启", "Switch on"); toggle.IsEnabled = !busy; AutomationProperties.SetName(toggle, title + " · " + toggle.Content);
                });
            }
        }.ShowIf(WithApp(id, Counts)).NotSearched()
            .Help(() =>
            {
                var edition = Edition(); string variable = QoderUsage.TokenSwitch(edition);
                return Loc.T($"{edition.Name} CLI 与桌面版默认不记录 Token 数。开启后，BrimDeck 为当前用户设置环境变量 {variable}=1，重新打开 {edition.Name} CLI 与桌面版后，新的对话开始记录。",
                    $"{edition.Name} CLI and the desktop app record no token counts by default. Switching this on sets the user environment variable {variable}=1; conversations after {edition.Name} CLI and the desktop app are opened again are recorded.");
            })
            .Message(() => failure.Length > 0 ? new(failure, MessageKind.Bad) : on && stale.Count > 0
                ? new(Loc.T($"{string.Join("、", stale)} 正在运行，重新打开后开始记录。", $"{string.Join(" and ", stale)} running; recording starts once opened again."), MessageKind.Caution) : null);
    }

    // Turning on the notices of Qoder or Qoder CN (TurnAgents, when its hooks go from off to on) also switches on its token counts,
    // which the speed of its CLI and desktop app is read from (QoderSpeed). Turning the notices off leaves the switch alone: the token
    // statistics use it too. Hooks only brought up to date leave it alone as well, so a switch the user turned off stays off.
    internal Action<IReadOnlyList<string>> SwitchOnQoderTokens = harnesses =>
    {
        var variables = harnesses.Select(id => QoderUsage.TokenSwitch(id == "qoder-cn" ? QoderUsage.China : QoderUsage.Global)).Distinct().ToList();
        _ = Task.Run(() =>
        {
            foreach (var variable in variables)
            {
                try
                {
                    // Setting a user variable tells every top-level window about it, which can take a moment.
                    if (!QoderUsage.SwitchOn(Environment.GetEnvironmentVariable(variable, EnvironmentVariableTarget.User)))
                        Environment.SetEnvironmentVariable(variable, "1", EnvironmentVariableTarget.User);
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or ArgumentException) { }
            }
        });
    };
}
