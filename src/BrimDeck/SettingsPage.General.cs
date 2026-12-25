using BrimDeck.Core;

namespace BrimDeck;

// "常规": starting BrimDeck, what it may use, language and time zone, this window, backups and where the data is kept.
public sealed partial class SettingsWindow
{
    private PageSpec GeneralPage()
    {
        string moved = Loc.T("数据的存放位置不会改变：恢复时需要迁移文件，请在“常规 › 存储”中逐项恢复。", "Where the data is kept stays as it is, as restoring it moves files. Restore each place in General › Storage.");
        return new()
        {
            Id = SettingsPage.General, Title = Loc.T("常规", "General"), Group = BasicsGroup,
            Icon = "M1 4H15M1 12H15M5 1.5V6.5M11 9.5V14.5",
            Words = ["启动", "语言", "备份", "startup", "language", "backup"],
            Entered = () => _ = ReadDataAsync(),
            Sections =
            [
                new()
                {
                    Id = "start", Title = Loc.T("启动", "Startup"), Words = ["启动与资源占用", "Startup and resources"],
                    Rows =
                    [
                        ChoiceRow("startup", Loc.T("开机自启动", "Start with Windows"),
                                [(StartupMode.Off, Loc.T("关", "Off")), (StartupMode.On, Loc.T("开", "On")), (StartupMode.HighPriority, Loc.T("高优先级", "High priority"))],
                                new RowValue { Get = s => ReferenceEquals(s, S) && _startupAsked is { } asked ? asked : s.StartupMode, Set = (settings, mode) => _ = SetStartupAsync((StartupMode)mode!), Outside = true })
                            .Need(_ => _startupAsked is null).Words("开机", "自动启动", "登录", "启动项", "自启", "启动服务")
                            .Keeps(Loc.T("“高优先级”的开机自启动不会改变：更改时需要管理员确认，请单独恢复这一项。", "Starting at high priority stays as it is, as leaving it needs an administrator’s approval. Restore that row on its own."), () => S.StartupMode == StartupMode.HighPriority)
                            .ResetBy(async () =>
                            {
                                var before = S.StartupMode;
                                if (await SetStartupAsync(_defaults.StartupMode)) Toast(Loc.T("已恢复“开机自启动”", "Start with Windows restored"), () => _ = SetStartupAsync(before));
                            })
                            .Help(Loc.T("高优先级：在电脑上安装“BrimDeck 启动服务”。这个服务在开机时运行，登录后立即启动 BrimDeck。\n开启和关闭高优先级时，Windows 会请求管理员确认。选择高优先级后，任务管理器的“启动应用”中不再列出 BrimDeck。",
                                "High priority: installs the “BrimDeck Startup Service” on this PC. The service runs when the PC starts and starts BrimDeck as soon as you sign in.\nWindows asks for administrator approval when you turn high priority on or off. With high priority, BrimDeck no longer appears in Task Manager › Startup apps.")),
                        SwitchRow("tray", Loc.T("显示托盘图标", "Show tray icon"), s => s.ShowTrayIcon, (s, v) => s.ShowTrayIcon = v).Refresh(DeckRefresh.None).Words("任务栏图标", "右下角", "通知区域", "system tray")
                            .Help(Loc.T("关闭后，再次打开 BrimDeck 即可显示隐藏的面板并打开设置。", "When off, open BrimDeck again to show hidden panels and open the settings.")),
                        ButtonRow("exit", Loc.T("退出 BrimDeck", "Exit BrimDeck"), new RowButton(Loc.T("退出", "Exit"), () =>
                        {
                            if (Confirm(Loc.T("退出 BrimDeck", "Exit BrimDeck"), Loc.T("退出后，面板不再显示，通知和提醒也会停止。", "The panel is no longer shown, and notices and reminders stop."), Loc.T("退出", "Exit"), danger: false)) _app.ExitApplication();
                        })).Words("关闭软件", "结束", "quit", "close")
                    ]
                },
                new()
                {
                    Id = "perf", Title = Loc.T("性能", "Performance"), Words = ["内存", "卡顿", "流畅", "启动与资源占用", "memory"],
                    Rows =
                    [
                        // From the least kept to the most.
                        ChoiceRow("memory", Loc.T("资源占用", "Resource use"), [(MemoryMode.Saver, Loc.T("省资源", "Saver")), (MemoryMode.Balanced, Loc.T("平衡", "Balanced")), (MemoryMode.Smooth, Loc.T("流畅", "Smooth"))], s => s.MemoryMode, (s, v) => s.MemoryMode = v)
                            .Words("内存", "省电", "帧率", "不流畅", "卡顿", "占用高", "memory", "battery", "frame rate")
                            .Help(Loc.T("省资源：占用内存最少，收起时动画每秒 15 帧，系统数据每 2 秒读取一次；再次展开时可能稍慢。\n平衡：收起时动画每秒 30 帧，系统数据每秒读取一次。\n流畅：动画最高每秒 60 帧，展开和切换页面最快，占用的内存和处理器时间最多。\n熄屏或锁屏时，三种模式都会释放内存并暂停后台工作。",
                                "Saver: uses the least memory; while collapsed, animations draw 15 frames a second and the system is read every 2 seconds. Opening the panel again may be slightly slower.\nBalanced: while collapsed, animations draw 30 frames a second and the system is read every second.\nSmooth: animations draw up to 60 frames a second, and opening the panel and switching pages are quickest, using the most memory and processor time.\nIn every mode, memory is released and background work pauses while the display is off or the PC is locked.")),
                        SwitchRow("fullSpeed", Loc.T("提高运行优先级", "Higher run priority"), s => s.FullSpeed, (s, v) => s.FullSpeed = v).Refresh(DeckRefresh.None).Words("卡顿", "掉帧", "能效模式", "efficiency mode")
                            .Help(Loc.T("打开后，Windows 不会再给 BrimDeck 降速，电脑繁忙时面板和动画更流畅，但耗电会增加。",
                                "When on, Windows no longer slows BrimDeck down, so the panel and animations stay smoother on a busy PC, at the cost of more power."))
                    ]
                },
                new()
                {
                    Id = "lang", Title = Loc.T("地区", "Region"), Words = ["外观与语言", "语言", "时区", "Appearance and language"],
                    Rows =
                    [
                        // Each language is named in itself. Choosing one builds the window again in it, as a change of colors does.
                        ListRow("language", Loc.T("语言", "Language"), [(Loc.Chinese, "简体中文"), (Loc.English, "English")], s => Loc.Normalize(s.Language), (s, v) => s.Language = v)
                            .Default(_ => Loc.SystemLanguage()).DefaultText(Loc.T("与 Windows 的显示语言相同", "Same as Windows")).After(RebuildTheme).Words("中文", "英文", "Chinese", "language"),
                        TimeZoneRow()
                    ]
                },
                new()
                {
                    Id = "window", Title = Loc.T("设置窗口", "Settings window"), Words = ["外观与语言"],
                    Help = () => Loc.T("窗口可以自由调整大小，最小为 840 × 640。再次打开时，恢复上次的大小和最大化状态。", "The window can be resized, down to 840 × 640. It opens again at the size it was closed at, maximized if it was."),
                    Rows =
                    [
                        ChoiceRow("theme", Loc.T("颜色", "Colors"), [(SettingsTheme.System, Loc.T("跟随系统", "System")), (SettingsTheme.Light, Loc.T("浅色", "Light")), (SettingsTheme.Dark, Loc.T("深色", "Dark"))], s => s.Theme, (s, v) => s.Theme = v)
                            .After(RebuildTheme).Words("主题", "深色模式", "浅色模式", "夜间", "theme", "dark mode")
                            .Help(Loc.T("只改变这个设置窗口。面板的颜色在“外观 › 主题”中选择。", "Changes this window only. The panel’s colors are chosen in Appearance › Theme."))
                    ]
                },
                new()
                {
                    Id = "backup", Title = Loc.T("备份", "Backup"), Words = ["导出", "导入", "迁移", "换电脑", "export", "import"],
                    Rows =
                    [
                        ButtonRow("export", ExportTitle, new RowButton(Loc.T("导出…", "Export…"), ExportBackup)).Words("备份", "换电脑", "导出配置", "backup"),
                        ButtonRow("import", ImportTitle, new RowButton(Loc.T("导入…", "Import…"), ImportBackup)).Words("恢复", "还原", "导入配置", "restore"),
                        ButtonRow("resetAll", Loc.T("全部恢复默认", "Restore all defaults"), new RowButton(Loc.T("恢复默认…", "Restore…"), () => ResetEverything(
                            Loc.T("登录状态、日程、剪贴板记录和已导入的文件不受影响。", "Sign-ins, events, the clipboard history and imported files are not affected.")))).Words("重置", "还原", "初始化", "reset")
                    ]
                },
                new()
                {
                    Id = "data", Title = Loc.T("存储", "Storage"), Words = ["C 盘", "文件夹", "数据存储", "Data storage", "disk"],
                    Rows =
                    [
                        DataRow("dataHome", Loc.T("数据位置", "Data folder"), null, moved).Words("C 盘", "移动数据", "数据文件夹", "move the data"),
                        OpenRow("dataParts", Loc.T("分别设置各类数据", "Where each kind of data is kept"), () => new(SettingsPage.General, "data", "places"), () => DataHome.Places.Parts.Count is > 0 and var apart
                                ? Loc.T($"{apart} 项单独存放", $"{apart} kept elsewhere") : Loc.T("全部跟随数据位置", "All in the data folder")).Words("各项位置", "单独设置各项的位置")
                            .Message(DataPartsMessage)
                    ]
                }
            ],
            Subs =
            [
                new()
                {
                    Id = "places", Title = Loc.T("各类数据的位置", "Where the data is kept"), Section = "data",
                    Sections = [new() { Rows = [.. Enum.GetValues<DataPart>().Select(part => DataRow("place." + part.ToString().ToLowerInvariant(), PartName(part), part, moved).Words(PartWords(part)))] }]
                }
            ]
        };
    }

    // ---- Starting with Windows ----
    // The way of starting being changed to, until Windows is done: taking or leaving high priority waits for an administrator's answer.
    private StartupMode? _startupAsked;
    private bool _startupFailed;
    // What Windows holds is what counts, so a change that failed or was refused shows the mode Windows still has. True when it was made.
    private async Task<bool> SetStartupAsync(StartupMode mode)
    {
        if (_startupAsked is not null) return false;
        _startupAsked = mode;
        if (_startupFailed) { _startupFailed = false; SaveStatus(""); }
        RefreshRows();
        try
        {
            await Task.Run(() => Native.StartupRegistration.SetModeAsync(mode));
            Change(s => s.StartupMode = mode, DeckRefresh.None);
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException)
        {
            var now = await Task.Run(Native.StartupRegistration.Mode);
            Change(s => s.StartupMode = now, DeckRefresh.None);
            _startupFailed = true; SaveStatus(Loc.T("无法设置自启动：", "Could not change the startup setting: ") + ex.Message, true);
            return false;
        }
        finally { _startupAsked = null; RefreshRows(); }
    }
}
