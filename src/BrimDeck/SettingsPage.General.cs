using BrimDeck.Core;

namespace BrimDeck;

// "常规": starting BrimDeck, what it may use, this window, language and time zone, backups and where the data is kept.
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
                            .Help(Loc.T("高优先级：开机启动速度比选择“开”更快。\n需要安装“BrimDeck 启动服务”，开启和关闭时 Windows 会请求管理员确认。\n选择高优先级后，任务管理器的“启动应用”中不再列出 BrimDeck。",
                                "High priority: starts faster than On.\nIt needs the “BrimDeck Startup Service” installed, and Windows asks for administrator approval when you turn it on or off.\nWith high priority, BrimDeck no longer appears in Task Manager › Startup apps.")),
                        SwitchRow("tray", Loc.T("显示托盘图标", "Show tray icon"), s => s.ShowTrayIcon, (s, v) => s.ShowTrayIcon = v).Refresh(DeckRefresh.None).Words("任务栏图标", "右下角", "通知区域", "system tray")
                            .Help(Loc.T("在任务栏右侧显示 BrimDeck 图标。双击图标可打开设置，右键单击可隐藏面板或退出。\n如果面板已隐藏，又没有托盘图标，再次点击桌面或“开始”菜单中的 BrimDeck 图标，即可重新显示面板并打开设置。", "Shows the BrimDeck icon at the right of the taskbar. Double-click it to open the settings, or right-click it to hide the panel or exit.\nIf the panel is hidden and there is no tray icon, click BrimDeck on the desktop or in the Start menu again to bring the panel back and open the settings.")),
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
                            .Help(Loc.T("省资源：占用最少，动画流畅度较低。\n平衡：兼顾流畅度和资源占用。\n流畅：动画最流畅，占用最多。",
                                "Saver: lowest resource use, with less smooth animations.\nBalanced: a balance of smoothness and resource use.\nSmooth: the smoothest animations, with the highest resource use.")),
                        SwitchRow("fullSpeed", Loc.T("提高运行优先级", "Higher run priority"), s => s.FullSpeed, (s, v) => s.FullSpeed = v).Refresh(DeckRefresh.None).Words("卡顿", "掉帧", "能效模式", "efficiency mode")
                            .Help(Loc.T("避免 Windows 为了省电而降低 BrimDeck 的运行速度，使动画更流畅，但会增加耗电。",
                                "Keeps Windows from slowing BrimDeck down to save power, for smoother animations at the cost of more power."))
                    ]
                },
                new()
                {
                    Id = "window", Title = Loc.T("主题", "Theme"), Words = ["设置窗口", "外观与语言", "settings window"],
                    Rows =
                    [
                        ChoiceRow("theme", Loc.T("设置窗口主题", "Settings window theme"), [(SettingsTheme.System, Loc.T("跟随系统", "System")), (SettingsTheme.Light, Loc.T("浅色", "Light")), (SettingsTheme.Dark, Loc.T("深色", "Dark"))], s => s.Theme, (s, v) => s.Theme = v)
                            .After(RebuildTheme).Words("颜色", "深色模式", "浅色模式", "夜间", "colors", "dark mode")
                            .Message(() => new(Loc.T("刘海、胶囊和展开后面板的主题在这里设置：", "The theme of the notch, the capsule and the expanded panel is set here:"), MessageKind.Plain,
                                (Loc.T("面板主题", "Panel theme"), () => Go(new(SettingsPage.Look, Row: "panelTheme")))))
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
                    Id = "data", Title = Loc.T("存储", "Storage"), Words = ["C 盘", "文件夹", "数据存储", "迁移", "Data storage", "disk", "migrate"],
                    Rows =
                    [
                        DataRow("dataHome", Loc.T("数据位置", "Data folder"), null, moved).Words("C 盘", "移动数据", "迁移", "数据文件夹", "move the data", "migrate"),
                        OpenRow("dataParts", Loc.T("单独存放部分数据", "Keep some data elsewhere"), () => new(SettingsPage.General, "data", "places"), () => DataHome.Places.Parts.Count is > 0 and var apart
                                ? Loc.T($"{apart} 项单独存放", $"{apart} kept elsewhere") : Loc.T("全部跟随数据位置", "All in the data folder")).Words("各项位置", "单独设置各项的位置", "分别设置各类数据")
                            .LinkedHelp(Loc.T("以下数据可以存放到其他文件夹：日程、待办和便签，剪贴板与文件中转，通知历史，已下载的更新包，自定义主题，配置备份。\n其余数据始终保存在“[数据位置|dataHome]”中。",
                                "These can be kept in other folders: events, to-dos and notes; the clipboard and file transfer; the notice history; downloaded updates; custom themes; settings backups.\nEverything else always stays in the [data folder|dataHome]."))
                            .Message(DataPartsMessage)
                    ]
                }
            ],
            Subs =
            [
                new()
                {
                    Id = "places", Title = Loc.T("单独存放部分数据", "Keep some data elsewhere"), Section = "data",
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
