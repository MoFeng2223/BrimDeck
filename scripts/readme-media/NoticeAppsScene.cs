using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The notices' settings in their states, for checking, not for the README; runs only when named (notice-apps): the applications
// receiving, with nothing yet, not installed and off in Windows; none added; the pages of single applications (the steps, the ways
// of the chats, looks of their own); the three kinds of notices; Windows denying access; notices off or paused; the command line
// with brim off PATH; and the windows that choose sources. Windows' notification settings are replaced by a dictionary (Claude's
// notifications off) and PATH by a fixed answer, so the registry is neither read nor written.
internal sealed partial class Renderer
{
    private async Task NoticeAppsScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        foreach (var listed in DeckSettings.DefaultNoticeApps()) if (_settings.NoticeRule(listed.Key) is null) _settings.NoticeApps.Add(listed);
        _settings.NoticeAppsListed = true;
        string edge = "Microsoft.MicrosoftEdge.Stable_8wekyb3d8bbwe!App";
        string adobe = "Adobe Creative Cloud Background Update And Sync Service";
        _settings.NoticeApps.Add(new NoticeAppRule { Key = "windows:Claude", Name = "Claude" });
        _settings.NoticeApps.Add(new NoticeAppRule { Key = "windows:" + edge + "|bilibili.com", Name = "bilibili.com · Microsoft Edge", Enabled = false });
        _settings.NoticeApps.Add(new NoticeAppRule { Key = "windows:" + adobe, Name = adobe, Level = NoticeLevel.Silent });
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        Program.SetField(center, "<BannerRegistry>k__BackingField", new FakeBanners(["Claude"]));
        var hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
        int serial = 0;
        void Add(string appId, string name, string title, int minutesAgo)
            => hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = "windows:" + appId, AppName = name, AppId = appId, InstanceKey = "windows:" + appId + ":" + ++serial, Title = title,
                Body = Loc.T("内容", "Body"), Category = NoticeCategory.Info, CreatedAt = _now.AddMinutes(-minutesAgo)
            }, _now.AddMinutes(-minutesAgo).ToUniversalTime());
        Add("com.squirrel.Discord.Discord", "Discord", Loc.T("#general 有新消息", "New messages in #general"), 60 * 24 * 6);
        Add("com.nvidia.nvapp", "NVIDIA App", Loc.T("有新的驱动程序可以安装", "A new driver is ready to install"), 60 * 24 * 4);
        Add("Microsoft.Windows.SecHealthUI_cw5n1h2txyewy!SecHealthUI", Loc.T("Windows 安全中心", "Windows Security"), Loc.T("病毒和威胁防护：扫描已完成", "Virus & threat protection: scan finished"), 60 * 22);
        Add("BiliBiliPC", Loc.T("哔哩哔哩", "Bilibili"), Loc.T("你关注的 UP 主发布了新视频", "A creator you follow posted a new video"), 60 * 20);
        Add(adobe, adobe, Loc.T("有可用的更新", "Updates are available"), 60 * 30);
        Add("NotifyIconGeneratedAumid_4417", Loc.T("托盘程序", "Tray app"), Loc.T("已连接到代理服务器", "Connected to the proxy server"), 70);
        Add(edge, "Microsoft Edge", Loc.T("下载完成：季度报告-最终版-修订第三稿-给财务部门确认.pdf", "Download finished: quarterly-report-final-revision-three-for-finance-review.pdf"), 26);
        Add("Claude", "Claude", Loc.T("已完成：重构设置页面", "Done: settings page rework"), 18);
        Add("Microsoft.VisualStudioCode", "Visual Studio Code", Loc.T("任务“build”已完成", "Task \"build\" finished"), 10);
        Add("QQ", "QQ", Loc.T("产品群", "Product team"), 3);
        // The command line's sources: scripts of the user's, one from WSL, and two coding agents' hooks, which neither the section
        // nor its menu lists.
        void Cli(string? distro, string name, string title, int minutesAgo, string? agent = null)
            => hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Cli, AppKey = NoticeKeys.Cli(distro, name), AppName = name, Distro = distro, InstanceKey = "cli:" + distro + ":" + name + ":" + ++serial,
                ReplaceKey = agent is null ? null : "agent-done:" + agent + ":s" + serial, Title = title, Body = "", Category = NoticeCategory.Info, CreatedAt = _now.AddMinutes(-minutesAgo)
            }, _now.AddMinutes(-minutesAgo).ToUniversalTime());
        string backup = "nightly-backup-and-sync-to-remote-storage";
        Cli(null, Loc.T("打包脚本", "packaging script"), Loc.T("安装程序已生成", "The installer is ready"), 60 * 16);
        Cli("Ubuntu-24.04", backup, Loc.T("备份完成：已上传 12.4 GB 到远程存储，用时 41 分钟，跳过 3 个正在使用的文件", "Backup finished: 12.4 GB uploaded to remote storage in 41 minutes, 3 files in use skipped"), 60 * 13);
        Cli(null, "BrimDeck-selftest", Loc.T("测试通知", "Test notice"), 60 * 2);
        Cli("Ubuntu-24.04", "build-notifier", Loc.T("编译完成：0 个错误，0 个警告", "Build finished: 0 errors, 0 warnings"), 35);
        Cli(null, Loc.T("服务器监控", "server monitor"), Loc.T("磁盘使用率超过 90%", "Disk usage is over 90%"), 2);
        Cli(null, "Codex", Loc.T("已完成", "Done"), 1, agent: "codex");
        Cli(null, "My agent", Loc.T("已完成", "Done"), 1, agent: "myagent");
        string wechat = WeChatRows.AppKey, dingtalk = DingTalkPopups.AppKey, feishu = FeishuBanners.AppKey, qq = NoticeKeys.Windows("QQ"), clock = NoticeKeys.Windows("Microsoft.WindowsAlarms_8wekyb3d8bbwe!App");
        bool telegram = false, onPath = true; string? pathFailure = null; NoticeLevel level = NoticeLevel.Glow;
        async Task Shot(string name, SettingsPlace place, SettingsTheme theme = SettingsTheme.Light, double width = 1040, double height = 780, bool tall = true)
            => await SettingsWindowShot(place, theme, width, height, tall, called: name, prepare: window =>
            {
                Program.SetField(window, "AppInstalled", (Func<string, bool>)(id => id != TelegramApp.StoreId && (telegram || id != TelegramApp.InstalledId)));
                Program.SetField(window, "BrimOnPath", (Func<bool>)(() => onPath)); Program.SetField(window, "BrimAddToPath", (Func<string?>)(() => pathFailure));
                Program.SetField(window, "_levelShown", level);
            });
        SettingsPlace page = new(BrimDeck.SettingsPage.Notices); SettingsPlace App(string key) => new(BrimDeck.SettingsPage.Notices, Sub: "na_" + key);
        var windows = Program.Field(center, "_windows")!; Program.SetField(center, "_enabled", true);
        void State(string state) { var property = windows.GetType().GetProperty("State")!; property.SetValue(windows, Enum.Parse(property.PropertyType, state)); }
        State("EventLog");

        await Shot("notices", page);
        await Shot("notices-dark", page, SettingsTheme.Dark);
        await Shot("notices-narrow", page, SettingsTheme.Dark, 840);
        level = NoticeLevel.Persistent; await Shot("notices-stay", new(BrimDeck.SettingsPage.Notices, "style"), tall: false);
        level = NoticeLevel.Plain; await Shot("notices-subtle", new(BrimDeck.SettingsPage.Notices, "style"), tall: false);
        level = NoticeLevel.Glow;
        State("Denied"); await Shot("notices-denied", page, tall: false);
        State("NeedsAccess"); await Shot("notices-ask", page, SettingsTheme.Dark, 840, tall: false);
        State("EventLog");
        _settings.NoticesPage = false; await Shot("notices-off", page); _settings.NoticesPage = true;
        _settings.NoticesPausedUntil = DateTimeOffset.Now.AddMinutes(40); await Shot("notices-paused", new(BrimDeck.SettingsPage.Notices, "focus"), tall: false); _settings.NoticesPausedUntil = null;

        // Single applications: receiving by the taskbar's flash, reading, with looks of their own, off in Windows, not received.
        telegram = true;
        foreach (var (name, key) in new[] { ("wechat", wechat), ("wecom", WeComApp.AppKey), ("dingtalk", dingtalk), ("feishu", feishu), ("telegram", NoticeKeys.Windows(TelegramApp.InstalledId)), ("off-in-windows", "windows:Claude"), ("long-name", "windows:" + adobe) })
            await Shot("notice-app-" + name, App(key));
        NoticeAppRule Rule(string key, string name)
        {
            if (_settings.NoticeRule(key) is { } known) return known;
            var made = new NoticeAppRule { Key = key, Name = name }; _settings.NoticeApps.Add(made); return made;
        }
        foreach (var key in new[] { wechat, dingtalk, feishu }) Rule(key, "").ReadContent = true;
        Rule(wechat, "").Styles = new() { Flash = new() { Color = "#EC7B7B", Liquid = true, Seconds = 3 }, Call = new() { Liquid = true, Color = "#E68AC8" } };
        Rule(dingtalk, "").Styles = new(); Rule(dingtalk, "").Calls = false; Rule(clock, Loc.T("时钟", "Clock")).Styles = new() { Stay = new() { Color = NoticeStyle.AppColor } };
        Rule(qq, "QQ").Enabled = false;
        foreach (var (name, key) in new[] { ("wechat-own", wechat), ("dingtalk-own", dingtalk), ("feishu-read", feishu), ("clock-own", clock), ("qq-off", qq) }) await Shot("notice-app-" + name, App(key));
        await Shot("notice-app-wechat-own-narrow", App(wechat), SettingsTheme.Dark, 840);
        await Shot("notices-apps-changed", page, tall: false);

        foreach (var (method, called, filters) in new[] { ("AppPicker", "notice-apps-picker", new[] { "", Loc.T("企业微信", "WeCom"), "o" }), ("ProgramPicker", "notice-programs-picker", new[] { "", "backup-weekly" }) })
            foreach (var (filter, index) in filters.Select((filter, index) => (filter, index)))
                await Picker(called + (index == 0 ? "" : "-" + index), method, filter, index == 0 ? SettingsTheme.Light : SettingsTheme.Dark);

        // Command-line sources chosen: one as it is, one not received, one off the island; a rule kept for a coding agent's hook is
        // not listed. No other application is.
        _settings.NoticeApps.RemoveAll(rule => rule.Key.StartsWith("windows:", StringComparison.Ordinal));
        _settings.NoticeApps.Add(new NoticeAppRule { Key = NoticeKeys.Cli("Ubuntu-24.04", "build-notifier"), Name = "build-notifier" });
        _settings.NoticeApps.Add(new NoticeAppRule { Key = "cli:BrimDeck-selftest", Name = "BrimDeck-selftest", Enabled = false });
        _settings.NoticeApps.Add(new NoticeAppRule { Key = NoticeKeys.Cli("Ubuntu-24.04", backup), Name = backup, Level = NoticeLevel.Silent, Styles = new() });
        _settings.NoticeApps.Add(new NoticeAppRule { Key = "cli:My agent", Name = "My agent", Enabled = false });
        // The message about PATH shows only where there is a brim.exe beside the program.
        string brim = Path.Combine(AppContext.BaseDirectory, "brim.exe"); bool made = !File.Exists(brim);
        if (made) File.WriteAllBytes(brim, []);
        try
        {
            var dev = new SettingsPlace(BrimDeck.SettingsPage.Notices, "dev"); onPath = false;
            await Shot("notices-cli", dev, tall: false); await Shot("notices-cli-narrow", dev, SettingsTheme.Dark, 840, tall: false);
        }
        finally { if (made) File.Delete(brim); }
        await Shot("notice-program", App("cli:BrimDeck-selftest")); await Shot("notice-program-own", App(NoticeKeys.Cli("Ubuntu-24.04", backup)));
    }

    // The content of the window of "添加应用" (AppPicker) or "管理来源" (ProgramPicker), with words in its search field.
    private async Task Picker(string name, string method, string filter, SettingsTheme theme)
    {
        const double scale = 1.5, width = 480;
        _settings.Theme = theme;
        var window = new SettingsWindow(app);
        // The running programs are invented, so that the picture does not depend on what runs here.
        Program.SetField(window, "RunningSenders", (Func<IReadOnlyList<(string, string, string)>>)(() =>
        [
            ("Microsoft.Office.OUTLOOK.EXE.15", "Outlook", @"C:\Program Files\Microsoft Office\root\Office16\OUTLOOK.EXE"),
            ("md.obsidian", "Obsidian", @"C:\Users\Public\Obsidian\Obsidian.exe")
        ]));
        var body = new StackPanel();
        var frame = (FrameworkElement)Program.Call(window, "SyncDialogFrame", [typeof(string), typeof(StackPanel), typeof(Action), typeof(FrameworkElement)], method == "AppPicker" ? Loc.T("添加应用", "Add apps") : Loc.T("管理来源", "Manage sources"), body, (Action)(() => { }), null)!;
        var search = (TextBox)Program.Call(window, method, [typeof(StackPanel), typeof(Window)], body, null)!;
        search.Text = filter;
        var root = new Border { Child = frame, Width = width, Resources = window.Resources };
        System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily); TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        for (int i = 0; i < 2; i++) { root.Measure(new Size(width, double.PositiveInfinity)); root.Arrange(new Rect(root.DesiredSize)); root.UpdateLayout(); await Settle(); }
        // The icons are read in the background.
        var loading = (HashSet<string>)Program.Field(Program.GetProperty(Program.GetProperty(app, "Notices")!, "Icons")!, "_loading")!;
        for (int i = 0; i < 200 && loading.Count > 0; i++) await Task.Delay(15);
        await Settle(); root.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)Math.Ceiling(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, name + (Loc.IsEnglish ? "-en" : "") + ".png"));
        Console.WriteLine(name);
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    // Windows' per-application notification settings, as a dictionary: the listed applications have their notifications off.
    private sealed class FakeBanners(string[] off) : IBannerRegistry
    {
        public BannerReading Read(string appId) => off.Contains(appId, StringComparer.OrdinalIgnoreCase) ? new(true, null, 0) : new(false, null, null);
        public void Write(string appId, int? showBanner) { }
        public void WriteValue(string appId, BannerValue value) { }
        public void DeleteKeyIfEmpty(string appId) { }
    }
}
