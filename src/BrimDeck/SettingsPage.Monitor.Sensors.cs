using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// "温度" on the monitor's page: whether the expanded page shows temperatures, and the enhanced sensors, which read the processor's
// temperature and power through the PawnIO driver (Native.SensorSetup): PawnIO, which the user installs (winget in a window of its own,
// or PawnIO's own download), then the sensor service, set up and removed with one administrator prompt each. Their states are looked
// at whenever the page opens or the window comes back to the front, so returning from PawnIO's installer shows it installed. Without
// either, the monitor still reads what Windows gives and a hardware monitor the user runs (MonitorBridges).
public sealed partial class SettingsWindow
{
    // Looks at the sensors again while the monitor's page is open.
    private Action? _refreshSensors;
    // WinGet and the service setup can outlive a settings window. All operations start and finish on the UI dispatcher.
    private enum SensorOperation { None, InstallDriver, RemoveDriver, Service }
    private static SensorOperation _sensorOperation;
    private static string? _installFailure, _uninstallFailure, _sensorsFailure;
    private static event Action? SensorOperationChanged;
    private void RefreshSensorSettings() => _refreshSensors?.Invoke();
    // What the service read when last asked; null until it answers. Read is false for a reason why it reads nothing.
    private static (string Text, bool Read)? _sensorReading;
    private static string? PawnIo => _sensors?.PawnIo;
    private static bool SensorService => _sensors is { Service: true };

    private List<RowSpec> MonitorSensorRows()
    {
        string pawnIo = Loc.T("增强传感器驱动 PawnIO", "Enhanced sensors: PawnIO driver"), service = Loc.T("传感器服务", "Sensor service");
        bool installing() => _sensorOperation == SensorOperation.InstallDriver;
        bool removing() => _sensorOperation == SensorOperation.RemoveDriver;
        bool working() => _sensorOperation == SensorOperation.Service;
        return
        [
            OnMonitorPage(SwitchRow("temps", Loc.T("展开时显示温度", "Show temperatures when expanded"), s => s.MonitorTemperatures, (s, on) => s.MonitorTemperatures = on))
                .Note(Loc.T("少数电脑读取硬盘温度时会卡住，因此默认关闭；出现异常时会自动停止读取。", "A few PCs freeze while a drive's temperature is read, so this is off at first; the reading stops by itself when that happens."))
                .LinkedHelp(Loc.T("CPU、GPU 和硬盘的温度，读不到的不显示。CPU 温度由主板固件提供，许多电脑没有这项数据；有的电脑读到的是主板的温度，不是 CPU 本身的温度。\n收起时的温度在“[收起时|mxOrder]”中选择。",
                    "The CPU's, the GPU's and the drives' temperatures; those that cannot be read are not shown. The CPU temperature comes from the motherboard firmware: many PCs do not provide it, and on some it is the board's rather than the CPU's.\nThe temperatures while collapsed are chosen under [Collapsed|mxOrder]."))
                .Words("CPU 温度", "显卡温度", "硬盘温度", "CPU temperature", "GPU temperature"),
            new RowSpec("tempStops", "").Body(SensorStopLines, follows: true).ShowIf(_ => _sensorStops.Count > 0).Free().NotSearched(),
            CustomRow("pawnio", pawnIo, () => StateControl(pawnIo,
                    () => installing() ? (Step.Off, Loc.T("正在安装…", "Installing…"), null) : removing() ? (Step.Off, Loc.T("正在卸载…", "Uninstalling…"), null)
                        : _sensors is null ? (Step.Off, Loc.T("正在检查…", "Checking…"), null)
                        : PawnIo is null ? (Step.Off, Loc.T("未安装", "Not installed"), new(Loc.T("安装", "Install"), InstallPawnIo))
                        : (Step.Done, Loc.T("已安装", "Installed") + (PawnIo.Length > 0 ? Loc.T(" · 版本 ", " · version ") + PawnIo : ""), new(Loc.T("卸载", "Uninstall"), UninstallPawnIo))))
                .Free()
                .Message(() => installing() || removing() ? null
                    : _installFailure is { } failed ? new(Loc.T("安装没有完成：", "Not installed: ") + failed, MessageKind.Bad, (Loc.T("打开官方下载页", "Open the official download"), () => UI.OpenUrl(Native.SensorSetup.PawnIoDownload)))
                    : _uninstallFailure is { } kept ? new(Loc.T("卸载没有完成：", "Not uninstalled: ") + kept, MessageKind.Bad) : null)
                .Body(SensorGuide)
                .Words("PawnIO", "CPU 温度", "读不到温度", "增强传感器", "功耗", "enhanced sensors", "no temperature"),
            CustomRow("sensorService", service, () => StateControl(service,
                    () => working() ? (Step.Off, Loc.T("正在处理…", "Working…"), null)
                        : _sensors is null ? (Step.Off, Loc.T("正在检查…", "Checking…"), null)
                        : SensorService && PawnIo is null ? (Step.Failed, Loc.T("无法读数", "Not reading"), new(Loc.T("停用", "Turn off"), DisableSensors))
                        : SensorService ? (Step.Done, Loc.T("已启用", "On"), new(Loc.T("停用", "Turn off"), DisableSensors))
                        : (Step.Off, Loc.T("未启用", "Off"), new(Loc.T("启用", "Turn on"), EnableSensors))))
                .Under().Free().Need(_ => _sensors is null || SensorService || PawnIo is not null, "pawnio", Loc.T("需要先安装 [PawnIO]", "Install [PawnIO] first"))
                .Message(() => working() ? null
                    : _sensorsFailure is { } failure ? new((SensorService ? Loc.T("停用失败：", "Could not turn it off: ") : Loc.T("启用失败：", "Could not turn it on: ")) + failure, MessageKind.Bad)
                    : SensorService && PawnIo is null ? new(Loc.T("PawnIO 未安装，服务读不到数据。可以重新安装 PawnIO，或停用服务。", "PawnIO is not installed, so the service reads nothing. Install it again, or turn the service off."), MessageKind.Bad) : null)
                .Body(SensorReadingLine, follows: true)
                .Words("增强传感器", "HWiNFO", "LibreHardwareMonitor", "enhanced sensors"),
        ];
    }

    // What PawnIO is for, with the guide's link in the same line of text.
    private TextBlock SensorGuide()
    {
        var line = TextLine(Loc.T("读不到 CPU 温度和功耗时，安装 PawnIO 并启用传感器服务，可以直接从处理器读取。", "Where the CPU's temperature and power cannot be read, PawnIO and the sensor service read them from the processor itself."), 12, TextSecondary);
        line.TextWrapping = TextWrapping.Wrap; line.LineHeight = 18; line.Margin = new Thickness(0, 0, 0, 3);
        line.Inlines.Add(new Run(" ")); line.Inlines.Add(InlineLink(Loc.T("了解详情", "Learn more"), Updates.GitHubUpdates.RepositoryUrl + Loc.T("/blob/main/docs/zh-CN/enhanced-sensors.md", "/blob/main/docs/en-US/enhanced-sensors.md")));
        return line;
    }
    // What the service reads now; without it, what is read instead.
    private TextBlock SensorReadingLine()
    {
        var line = TextLine("", 12, TextSecondary); line.TextWrapping = TextWrapping.Wrap; line.LineHeight = 18; line.Margin = new Thickness(0, 0, 0, 3);
        _live.Add(() =>
        {
            line.Visibility = SensorService && PawnIo is null ? Visibility.Collapsed : Visibility.Visible;
            line.Text = !SensorService ? Loc.T("未启用时，也会读取正在运行的 HWiNFO（需打开共享内存）或 LibreHardwareMonitor（需打开远程网页服务）。", "While it is off, a running HWiNFO (with shared memory on) or LibreHardwareMonitor (with its remote web server on) is read too.")
                : !Features.IsOn(S, SettingsPage.Monitor) ? Loc.T("系统监控已关闭，当前不读取。", "The system monitor is off, so nothing is read now.")
                : Loc.T("当前读数：", "Reading now: ") + (_sensorReading is { } reading ? reading.Text : Loc.T("读取中…", "reading…"));
            line.Foreground = UI.Brush(SensorService && _sensorReading is { Read: false } ? _palette.Negative : TextSecondary);
        });
        return line;
    }

    // Every reading stopped because its driver did not answer (SensorGuard), each with a link that turns it on again. Shown whatever the
    // switches say, until the reading is turned on again.
    private StackPanel SensorStopLines()
    {
        var lines = new StackPanel(); string shown = "";
        _live.Add(() =>
        {
            var stops = _sensorStops; string key = string.Join("|", stops.Select(SensorStops.Notice));
            if (key == shown) return;
            shown = key; lines.Children.Clear();
            foreach (var stop in stops)
            {
                var line = TextLine(SensorStops.Notice(stop) + "  ", 12, _palette.CautionText); line.TextWrapping = TextWrapping.Wrap; line.LineHeight = 18; line.Margin = new Thickness(0, 1, 0, 1);
                var resume = InlineLink(Loc.T("重新开启", "Turn on again"), () => _ = Task.Run(() => Native.SensorGuard.Resume(stop)));
                resume.ToolTip = Loc.T("重新开启后如果电脑再次卡住，BrimDeck 会再次自动停止读取。", "Should the PC freeze again, BrimDeck stops the reading again by itself.");
                AutomationProperties.SetName(resume, Loc.T("重新开启：", "Turn on again: ") + SensorStops.Notice(stop));
                line.Inlines.Add(resume); lines.Children.Add(line);
            }
        });
        return lines;
    }
    // Raised on the thread that stopped the reading, or turned it on again.
    private void SensorStopsChanged()
    {
        var stops = Native.SensorGuard.Stops;
        if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() => { _sensorStops = stops; if (IsLoaded) RefreshRows(); });
    }

    private enum Step { Off, Done, Caution, Failed }
    // A step's state at the right of its row: a dot and words, then the button that changes it (none while that is under way; dimmed
    // while another step is).
    private (FrameworkElement, Action?) StateControl(string title, Func<(Step Step, string Words, RowButton? Button)> now)
    {
        var dot = new Ellipse { Width = 7, Height = 7 }; var words = TextLine("", 12.5, TextSecondary); RowButton? act = null;
        // The buttons share one width, so the states of both steps end at the same place.
        var button = ActionButton("", () => act?.Do()); button.Style = (Style)FindResource("SettingsOutlineButton"); button.FontSize = 12.5; button.MinHeight = 30; button.MinWidth = Loc.IsEnglish ? 84 : 64; button.Padding = new Thickness(13, 0, 13, 0); button.Margin = new Thickness(14, 0, 0, 0);
        var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(new MarkedLine(dot, words, 6)); line.Children.Add(button);
        return (line, () =>
        {
            var (step, said, change) = now(); act = change; words.Text = said;
            dot.Fill = UI.Brush(step switch { Step.Done => _palette.Positive, Step.Caution => _palette.Caution, Step.Failed => _palette.Negative, _ => TextTertiary });
            button.Visibility = change is null ? Visibility.Collapsed : Visibility.Visible;
            if (change is null) return;
            button.Content = change.Name; button.IsEnabled = _sensorOperation == SensorOperation.None; AutomationProperties.SetName(button, title + " · " + change.Name);
        });
    }

    // What the service reads now, or why it reads nothing; Read is false for the latter.
    private static (string Text, bool Read) ReadingText(SensorReport? report)
    {
        if (report is null) return (Loc.T("服务没有响应", "The service did not answer"), false);
        if (report.Version < SensorReport.CurrentVersion) return (Loc.T("服务版本较旧，请停用后重新启用", "The service is out of date: turn it off and on again"), false);
        return report.Status switch
        {
            SensorStatus.NoDriver => (Loc.T("PawnIO 驱动未运行", "The PawnIO driver is not running"), false),
            SensorStatus.NoModule => (Loc.T("缺少 PawnIO 模块，请停用后重新启用", "PawnIO's modules are missing: turn it off and on again"), false),
            SensorStatus.Unsupported => (Loc.T("不支持此处理器", "This processor is not supported"), false),
            SensorStatus.Failed => (Loc.T("读取失败", "Could not read"), false),
            _ => string.Join(" · ", new[]
            {
                report.Package is { } celsius ? "CPU " + Temperatures.Format(celsius) + "°C" : null,
                report.PackageWatts is { } watts ? PowerFormat.Watts(watts) + " W" : null,
                report.Cores.Count > 0 ? (report.CoresAreCcds ? "CCD " : Loc.T("核心 ", "cores ")) + Temperatures.Format(report.Cores.Min()) + "–" + Temperatures.Format(report.Cores.Max()) + "°C" : null
            }.Where(part => part is not null)) is { Length: > 0 } text ? (text, true) : (Loc.T("处理器没有给出读数", "The processor gave no reading"), false)
        };
    }

    private void InstallPawnIo()
    {
        if (Confirm(Loc.T("安装 PawnIO", "Install PawnIO"),
            Loc.T("PawnIO 是第三方开源内核驱动，用于从处理器读取温度和功耗。将通过 WinGet 安装，Windows 可能请求管理员确认；没有 WinGet 时打开官方下载页。之后可以在这里卸载。",
                "PawnIO is an open-source kernel driver by another developer, used to read the processor's temperature and power. WinGet installs it, and Windows may ask an administrator to confirm; without WinGet, its official download page opens. It can be uninstalled here later."),
            Loc.T("安装", "Install"), danger: false))
            _ = ChangePawnIoAsync(true);
    }

    private static Task ChangePawnIoAsync(bool install)
    {
        return RunSensorSetupAsync(install ? SensorOperation.InstallDriver : SensorOperation.RemoveDriver, async _ =>
        {
            if (!await Native.SensorSetup.RunWingetAsync(install))
                UI.OpenUrl(install ? Native.SensorSetup.PawnIoDownload : "ms-settings:appsfeatures");
        });
    }

    private void UninstallPawnIo()
    {
        if (!Confirm(Loc.T("卸载 PawnIO", "Uninstall PawnIO"),
            Loc.T("FanControl、LibreHardwareMonitor 等软件也可能使用这个驱动，卸载后它们也会受影响。", "Other software such as FanControl or LibreHardwareMonitor may use this driver too, and will be affected."),
            Loc.T("卸载", "Uninstall"))) return;
        _ = ChangePawnIoAsync(false);
    }

    private void EnableSensors()
    {
        if (Confirm(Loc.T("启用传感器服务", "Turn on the sensor service"),
            Loc.T("将下载传感器服务和 PawnIO 模块，并安装为以系统账户运行的 Windows 服务，Windows 会请求管理员确认。服务只读取处理器的温度和功耗，不需要时自行退出。之后可以在这里停用并删除。",
                "Downloads the sensor service and PawnIO's modules and installs them as a Windows service under the system account; Windows asks an administrator to confirm. The service only reads the processor's temperature and power, and stops by itself when it is not needed. It can be turned off and removed here later."),
            Loc.T("启用", "Turn on"), danger: false))
            _ = RunSensorSetupAsync(SensorOperation.Service, Native.SensorSetup.EnableAsync);
    }

    private void DisableSensors()
    {
        if (Confirm(Loc.T("停用传感器服务", "Turn off the sensor service"),
            Loc.T("会删除传感器服务及其文件，Windows 会请求管理员确认。PawnIO 驱动不受影响。", "Removes the sensor service and its files; Windows asks an administrator to confirm. PawnIO is left as it is."),
            Loc.T("停用", "Turn off")))
            _ = RunSensorSetupAsync(SensorOperation.Service, Native.SensorSetup.DisableAsync);
    }

    private static async Task RunSensorSetupAsync(SensorOperation operation, Func<CancellationToken, Task> step)
    {
        if (_sensorOperation != SensorOperation.None) return;
        _sensorOperation = operation;
        _sensorsFailure = _installFailure = _uninstallFailure = null;
        SensorOperationChanged?.Invoke();
        string? failure = null;
        // Files are copied and programs started on the way.
        try { await Task.Run(() => step(CancellationToken.None)); }
        catch (OperationCanceledException) { failure = Loc.T("操作超时", "Timed out"); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.IO.IOException or UnauthorizedAccessException)
        { failure = ex.Message; }
        finally
        {
            if (operation == SensorOperation.Service) _sensorsFailure = failure;
            else if (operation == SensorOperation.InstallDriver) _installFailure = failure;
            else _uninstallFailure = failure;
            _sensorOperation = SensorOperation.None;
            SensorOperationChanged?.Invoke();
        }
    }
}
