using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;

namespace BrimDeck;

// "关于": the updates (SettingsUpdates), this version and where to find the project.
public sealed partial class SettingsWindow
{
    // The updates keep their choices in a file of their own.
    private static readonly AppUpdateState UpdateDefaults = new();

    private PageSpec AboutPage() => new()
    {
        Id = SettingsPage.About, Title = Loc.T("关于", "About"), Group = OtherGroup,
        Icon = "M8 1A7 7 0 1 1 7.99 1M8 7V12M8 4V4.2",
        Words = ["更新", "版本", "反馈", "update", "version", "feedback"],
        Sections =
        [
            new()
            {
                Id = "update", Title = Loc.T("软件更新", "Software update"), Words = ["升级", "新版本", "upgrade", "new version"], Action = CheckAgain,
                Rows =
                [
                    new RowSpec("updateState", Loc.T("检查更新", "Check for updates")).Bare().Words("升级", "下载", "更新", "download", "upgrade")
                        .Body(() => { var view = CreateUpdateView(false); _live.Add(view.Refresh); return view.Root; }),
                    RouteRow(),
                    SwitchRow("autoCheck", Loc.T("自动检查更新", "Check for updates automatically"), Outside(() => _app.Updates.AutoCheck, on => _app.Updates.AutoCheck = on, UpdateDefaults.AutoCheck)).Message(() => UpdateNotSaved(file => file.AutoCheck != _app.Updates.AutoCheck))
                        .Help(Loc.T("在启动后、每 6 小时以及打开设置时检查一次。", "Checks after BrimDeck starts, every 6 hours and when the settings open.")),
                    SwitchRow("beta", Loc.T("接收测试版更新", "Receive beta updates"), Outside(() => _app.Updates.Beta, on => _app.Updates.Beta = on, UpdateDefaults.Beta)).Message(() => UpdateNotSaved(file => file.Beta != _app.Updates.Beta))
                        .After(() => _ = _app.Updates.CheckAsync(true, _app.Lifetime.Token)).Words("测试版", "beta", "预览版")
                        .Help(Loc.T("接收正式版更新的同时，也接收测试版更新。测试版可能不够稳定。切换后立即检查一次。", "Receives beta updates as well as releases. Betas may be less stable. Changing this checks for updates at once."))
                ]
            },
            new()
            {
                Id = "info", Title = Loc.T("项目信息", "Project"),
                Rows =
                [
                    // What's new sits beside the version number, where someone looking for this version's changes looks first.
                    ButtonRow("version", Loc.T("当前版本", "Current version"), new RowButton(Loc.T("更新内容", "What's new"), ShowReleaseNotes)).Named(() => Loc.T("当前版本 ", "Current version ") + _app.Updates.CurrentVersion)
                        .Words("更新日志", "版本号", "changelog", "release notes"),
                    StatusRow("license", Loc.T("开源许可证", "License"), () => "Apache 2.0").Words("Apache License 2.0", "open source"),
                    WebRow("home", Loc.T("项目主页", "Homepage"), "GitHub", Updates.GitHubUpdates.RepositoryUrl).Words("官网", "源代码", "source code"),
                    WebRow("feedback", Loc.T("反馈", "Feedback"), Loc.T("提交反馈", "Send feedback"), Updates.GitHubUpdates.RepositoryUrl + "/issues").Words("问题与建议", "bug", "Issues and suggestions"),
                    // The README's community section in the interface language, so the ways to reach us can change without a new version.
                    WebRow("community", Loc.T("交流", "Community"), Loc.T("查看交流方式", "Join the community"), Updates.GitHubUpdates.RepositoryUrl + Loc.T("/blob/main/README.zh-CN.md#%E4%BA%A4%E6%B5%81", "/blob/main/README.md#community")).Words("QQ 群", "群")
                ]
            }
        ]
    };

    // Under a choice about updates that could not be written to their file. differs: whether the file holds another choice.
    private RowMessage? UpdateNotSaved(Func<AppUpdateState, bool> differs) => _app.Updates.NotSaved is { } file && differs(file)
        ? new(Loc.T("无法保存这项设置，重新启动 BrimDeck 后会恢复为原来的选择。", "This setting could not be saved. After BrimDeck restarts it goes back to the earlier choice."), MessageKind.Bad,
            (Loc.T("重试", "Try again"), _app.Updates.SaveAgain)) : null;

    // Leads to a page on the web.
    private RowSpec WebRow(string id, string title, string text, string url) => CustomRow(id, title, () => (WebLink(text, url, title + " · " + text), null));
}
