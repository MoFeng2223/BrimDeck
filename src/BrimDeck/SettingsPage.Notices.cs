using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace BrimDeck;

// "通知": the applications and mailboxes notices come from, how the three kinds of notices look and sound, what shows on the
// collapsed island and on the notices page, the quiet times, and the command line. The tables of sources and the page of a single
// source are in SettingsPage.Notices.Apps.cs, the looks in SettingsPage.Notices.Looks.cs, the mailboxes in SettingsMail.cs.
public sealed partial class SettingsWindow
{
    // The notices as they run; null where the app was started without them (the rendering of the settings for checking).
    private NoticeCenter? Center => _app.Notices;

    private PageSpec NoticePage()
    {
        (NoticePopupStyle, string)[] popups = [(NoticePopupStyle.Off, Loc.T("不弹出", "None")), (NoticePopupStyle.Auto, Loc.T("自动", "Auto")),
            (NoticePopupStyle.Capsule, StyleName(CompactStyle.Capsule)), (NoticePopupStyle.Notch, StyleName(CompactStyle.Notch))];
        _alsoFound.Add(FindableMailboxes);
        return new()
        {
            Id = SettingsPage.Notices, Title = Loc.T("通知", "Notices"), Group = FeaturesGroup,
            Icon = "M2.3 12.3H13.7M3.5 12.3V6A4.5 4.5 0 0 1 12.5 6V12.3M6.4 13A1.6 1.6 0 0 0 9.6 13",
            Words = ["消息", "提醒", "微信", "QQ", "提示音", "免打扰", "邮箱", "messages", "notifications", "sound", "do not disturb"],
            Feature = SettingsPage.Notices, Entered = WatchNoticeSources, Left = LeaveNoticeSources,
            Keeps = Loc.T("恢复默认不会断开邮箱，也不会移除添加的应用。", "Mailboxes stay connected, and the apps you added stay listed."),
            Banner = WindowsAccess, BannerKey = () => Center is { } center ? center.WindowsState + center.WindowsFailure : null,
            MakeSub = NoticeSourceSub, MadeSubs = NoticeSourceSubs, SubIcon = NoticeSourceIcon,
            Sections =
            [
                new()
                {
                    Id = "apps", Title = Loc.T("应用", "Apps"),
                    Words = ["应用列表", "常用应用", "其他应用", "微信", "企业微信", "QQ", "钉钉", "飞书", "Telegram", "回复", "来电", "岛上提示", "接收", "系统横幅", "WeChat", "WeCom", "DingTalk", "Feishu", "calls", "receive", "system banner", "common apps"],
                    Help = () => Loc.T("默认接收所有应用的 Windows 通知。单击一行，可以选择提示方式、来电提示和单独的提示样式。",
                        "The Windows notifications of every app are received by default. Click a row to choose how the app is noticed, whether its calls show, and a style of its own."),
                    Rows =
                    [
                        new RowSpec("noticeApps", "").Body(NoticeAppsTable, () => string.Join('|', ListedApps().Select(app => app.Key + app.Name))),
                        ButtonRow("moreApps", Loc.T("其他应用", "Other apps"), new RowButton(Loc.T("添加应用", "Add app"), PickNoticeApps)).Words("添加应用", "单独设置", "黑名单", "屏蔽某个应用", "add app", "block an app")
                            .Note(Loc.T("其他应用的 Windows 通知都会接收，并按“提示方式”显示。添加后，可以单独关闭或调整。", "The Windows notifications of other apps are all received and show as Notice styles sets. Add an app to turn it off or adjust it on its own."))
                            .Help(Loc.T("不发送 Windows 通知的应用不会在岛上提示。从正在运行的应用添加时，实际发送通知的可能是另一个程序，此时设置不会生效。",
                                "An app that sends no Windows notifications does not show on the island. An app added from the running ones may have its notices sent by another program, and its settings then do not apply."))
                    ]
                },
                MailSection(),
                new()
                {
                    Id = "style", Title = Loc.T("提示方式", "Notice styles"), Words = ["闪动", "常驻", "轻提示", "光效", "提示音", "声音", "提示样式", "通用", "flash", "stay", "subtle", "glow", "sound"],
                    Help = () => Loc.T("轻提示：切歌、剪贴板、配额和设备电量等简短提醒。\n闪动：新消息等普通通知，提示一次后恢复原样。\n常驻：来电、审批等需要处理的通知，处理前持续提示。",
                        "Subtle: brief notices, such as track changes, the clipboard, quotas and device batteries.\nFlash: everyday notices such as new messages, shown once.\nStay: calls, approvals and other notices that need handling, shown until handled."),
                    Action = LevelSwitch, Rows = LevelRows()
                },
                new()
                {
                    Id = "bar", Title = Loc.T("收起时", "Collapsed"), Words = ["收起外观", "刘海", "胶囊", "collapsed view"],
                    Rows =
                    [
                        NeedsBar(SwitchRow("nIcons", Loc.T("显示应用图标", "Show app icons"), s => s.NoticeStripIcons, (s, v) => s.NoticeStripIcons = v), CompactPart.Notices).Words("未读图标", "铃铛", "bell")
                            .Help(Loc.T("在未读数量前显示应用图标，最多 5 个。关闭后显示铃铛。", "Shows up to 5 app icons before the unread count. When off, a bell shows.")),
                        NeedsBar(SwitchRow("nSummary", Loc.T("显示最新一条通知的内容", "Show the newest notice"), s => s.NoticeStripSummary, (s, v) => s.NoticeStripSummary = v), CompactPart.Notices).Words("预览", "摘要", "显示最新一条通知", "preview")
                            .Help(Loc.T("显示最新一条未读通知的发送者和内容。关闭后只显示未读数量。", "Shows the sender and words of the newest unread notice. When off, only the unread count shows."))
                            .Note(Loc.T("消息内容会一直显示在屏幕上，旁边的人也能看到。", "The words stay on the screen, where people near you can read them too.")),
                        NeedsBar(SwitchRow("nAgents", Loc.T("显示 Agent 会话", "Show agent sessions"), s => s.NoticeStripAgents, (s, v) => s.NoticeStripAgents = v), CompactPart.Notices).Refresh(DeckRefresh.AgentStrip).Words("Claude 状态", "AI 运行状态")
                            .Help(Loc.T("显示 Agent 正在运行、等待处理和刚完成的会话。", "Shows the agents' sessions that are working, waiting for you or just finished.")),
                        NeedsBar(SwitchRow("nMerged", Loc.T("与应用图标合并为一组", "Stack with the app icons"), s => s.NoticeAgentsMerged, (s, v) => s.NoticeAgentsMerged = v), CompactPart.Notices).Under().Need(s => s.NoticeStripAgents, "nAgents").Words("合并为一组", "图标叠放", "stack as one group")
                            .Help(Loc.T("Agent 会话与应用图标放在同一组。关闭后分为两组，Agent 在前。", "Puts the agents' sessions and the app icons in one group. When off, they are two groups, the agents first.")),
                        SwitchRow("nDot", Loc.T("指示条上显示未读圆点", "Unread dot on the indicator"), s => s.NoticeLineDot, (s, v) => s.NoticeLineDot = v).Words("红点", "未读标记", "指示条显示未读圆点")
                            .Help(Loc.T("有未读通知时，在指示条末端显示一个小圆点。", "Shows a small dot at the end of the indicator while a notice is unread.")),
                        NeedsPanel(SwitchRow("nOpens", Loc.T("有通知时，展开面板直接打开通知页", "Open the notices page from a notice"), s => s.NoticeOpensPage, (s, v) => s.NoticeOpensPage = v), DeckPage.Notices).Refresh(DeckRefresh.None).Demo("opens").Words("默认页面", "自动跳转", "有通知时打开通知页", "page shown on opening")
                            .LinkedHelp(Loc.T("岛上正在显示通知时展开面板，会打开通知页并显示这条通知。关闭后按“[每次打开时显示|defaultPage]”的选择打开页面。\n通知上的“去回答”等按钮和“打开通知”快捷键始终打开通知页，天气预警和降雨提醒打开天气页；天气页已关闭或预警已失效时，与其他通知相同。",
                                "Opening the panel while a notice shows on the island opens the notices page with that notice. When off, the panel opens on the page chosen under [Page shown on opening|defaultPage].\nThe buttons on a notice, such as Answer, and the notices shortcut always open the notices page. A weather alert or a rain notice opens the weather page; with that page off or the alert over, it acts as other notices do."))
                            .Message(() => S.NoticeOpensPage ? null : new(Loc.T($"有通知时，展开后显示{UsualPage()}。", $"With a notice showing, the panel opens on {UsualPage()}."), MessageKind.Plain, (Loc.T("更改", "Change"), () => Go(new(SettingsPage.Controls, Row: "defaultPage"))))),
                        SwitchRow("nHover", Loc.T("有通知时，鼠标移上去不展开面板", "Hovering does not expand during a notice"), s => s.NoticeHoverStays, (s, v) => s.NoticeHoverStays = v).Refresh(DeckRefresh.None).Demo("hover").Words("直接打开应用", "有通知时悬停不展开", "误展开", "no hover expand")
                            .Need(s => !s.ClickToExpand, "clickExpand", Loc.T("展开方式是“[点击展开]”，鼠标移上去本来就不会展开", "The panel expands on a [click], so hovering does not expand it anyway"))
                            .Help(Loc.T("可以直接点击通知上的“打开”按钮打开应用。通知消失后恢复悬停展开。", "The Open button on the notice can then be clicked to open the app. Hovering expands the panel again once the notice is gone.")),
                        SwitchRow("nPop", Loc.T("指示条或隐藏时，临时显示通知内容", "Show notices from the indicator or while hidden"), s => s.NoticePopupsEnabled, (s, v) => s.NoticePopupsEnabled = v).Demo("popup").Words("全屏", "弹出", "游戏时通知", "指示条或隐藏时弹出通知", "pop up", "full screen")
                            .Help(Loc.T("面板显示为指示条或处于隐藏状态时，收到通知后暂时显示刘海或胶囊，通知结束后恢复原状。指示条上的通知从指示条所在位置弹出。",
                                "While the panel is the indicator or hidden, a notice shows the notch or the capsule for a moment, then the panel goes back. On the indicator, notices appear at its position.")),
                        ChoiceRow("nPopLine", Loc.T("指示条弹出为", "From the indicator"), popups, s => s.IndicatorNoticeStyle, (s, v) => s.IndicatorNoticeStyle = v).Under().Need(s => s.NoticePopupsEnabled, "nPop").Words("指示条弹出样式")
                            .Help(Loc.T("自动：使用变成指示条之前的样式。", "Auto: the style used before it became the indicator.")),
                        ChoiceRow("nPopHide", Loc.T("隐藏时弹出为", "While hidden"), popups, s => s.HiddenNoticeStyle, (s, v) => s.HiddenNoticeStyle = v).Under().Need(s => s.NoticePopupsEnabled, "nPop").Words("隐藏时弹出样式"),
                        SwitchRow("nPopPlain", Loc.T("轻提示也弹出", "Subtle notices too"), s => s.NoticePopupsIncludePlain, (s, v) => s.NoticePopupsIncludePlain = v).Under().Need(s => s.NoticePopupsEnabled, "nPop").Words("允许轻提示弹出")
                            .Help(Loc.T("关闭时，只有闪动和常驻通知会弹出。", "When off, only Flash and Stay notices show."))
                    ]
                },
                new()
                {
                    Id = "page", Title = Loc.T("通知页", "Notices page"), Words = ["展开外观", "通知历史", "验证码", "notice history", "verification codes"],
                    Rows =
                    [
                        NeedsPanel(StatusRow("nList", Loc.T("列表位置", "List position"), () => SideName(S.NoticeListLeft), Bind(s => s.NoticeListLeft, (s, v) => s.NoticeListLeft = v)), DeckPage.Notices).Now(() => SideName(S.NoticeListLeft)).DefaultText(SideName(_defaults.NoticeListLeft)).Words("左右布局", "通知页布局", "左侧", "右侧", "left", "right")
                            .Body(ListSideCards, follows: true),
                        // Set on the page itself, by dragging the line between the columns; listed here only to be restored.
                        Hidden("nListShare", Loc.T("列表宽度", "List width"), Bind(s => s.NoticeListShare, (s, v) => s.NoticeListShare = v), now => $"{now:0.#}%"),
                        Hidden("nListFold", Loc.T("收起列表", "Folded list"), Bind(s => s.NoticeListCollapsed, (s, v) => s.NoticeListCollapsed = v)),
                        // 0: the notices are kept in memory only.
                        ListRow("nHistory", Loc.T("通知保留时间", "Keep notices for"), [(0, Loc.T("退出时清空", "Until exit")), (1, Loc.T("1 小时", "1 hour")), (24, Loc.T("1 天", "1 day")), (72, Loc.T("3 天", "3 days")), (168, Loc.T("7 天", "7 days")), (720, Loc.T("30 天", "30 days"))],
                            s => s.NoticeHistory ? s.NoticeHistoryHours : 0, (s, v) => { s.NoticeHistory = v > 0; if (v > 0) s.NoticeHistoryHours = v; }).Words("历史", "历史记录", "隐私", "保留时间", "history")
                            .Help(Loc.T("最多保留 500 条。缩短保留时间后，超出时间的通知约 30 秒后删除。", "At most 500 are kept. After you choose a shorter time, older notices are deleted about 30 seconds later.")).Message(HistoryTrouble),
                        ButtonRow("nClear", Loc.T("清空通知记录", "Clear the notice history"), new RowButton(Loc.T("清空", "Clear"), ClearNotices, Enabled: () => Kept + KeptSessions > 0, NameNow: () => Loc.T("清空", "Clear") + (KeptSessions == 0 ? Loc.T($"（{Kept} 条）", $" ({Kept})") : Loc.T($"（{KeptWords()}）", $" ({KeptWords()})")))).Under().Words("删除记录", "清空通知历史"),
                        SwitchRow("nCode", Loc.T("识别验证码", "Recognize verification codes"), s => s.NoticeCodeCopy, (s, v) => s.NoticeCodeCopy = v).Refresh(DeckRefresh.Notices).Words("复制验证码", "短信验证码", "copy code")
                            .Help(Loc.T("识别邮件和应用通知里的验证码，在岛上和通知页提供“复制验证码”按钮。", "Recognizes a verification code in mail and app notices and offers a Copy code button on the island and the notices page.")),
                        SwitchRow("nCodeHide", Loc.T("遮住验证码", "Hide verification codes"), s => s.NoticeCodes, (s, v) => s.NoticeCodes = v).Refresh(DeckRefresh.Notices).Under().Need(s => s.NoticeCodeCopy, "nCode").Words("隐藏验证码")
                            .Help(Loc.T("用圆点遮住识别到的验证码，只能用按钮复制。", "Hides a recognized code with dots; it can only be copied with the button."))
                    ]
                },
                new()
                {
                    Id = "focus", Title = Loc.T("免打扰", "Quiet times"), Words = ["专注", "勿扰", "静音", "演示", "do not disturb", "focus"],
                    Rows =
                    [
                        SwitchRow("nFocus", Loc.T("专注或演示时不打扰", "Quiet during focus and presentations"), s => s.NoticeRespectFocus, (s, v) => s.NoticeRespectFocus = v).Refresh(DeckRefresh.None).Words("开会", "专注模式", "专注与演示时不打扰")
                            .Help(Loc.T("Windows 专注会话或演示模式期间不在岛上提示，结束后显示一次数量汇总。", "No notices show during a Windows focus session or presentation mode; afterwards one summary says how many arrived."))
                            .Message(() => Center is not { } center ? null : center.Quiet && !center.Paused ? new(Loc.T("Windows 正处于专注、演示或锁定状态，提示暂不显示。", "Windows is in focus, presentation or locked state, so notices are held back."))
                                : center.FocusSupported ? null : new(Loc.T("此 Windows 版本不提供专注会话接口，只识别演示模式。", "This version of Windows does not report focus sessions; only presentation mode is recognized."))),
                        CustomRow("nPause", Loc.T("暂停提醒", "Pause notices"), PauseControl).Words("暂停通知", "临时关闭", "安静一会儿")
                            .Message(() => Center?.Paused == true ? new(Loc.T("期间的通知只进入通知页。", "Notices meanwhile only go to the notices page.")) : null)
                    ]
                },
                CommandLineSection(),
                PanelSize(DeckPage.Notices),
            ]
        };
        static string SideName(bool left) => left ? Loc.T("左侧", "Left") : Loc.T("右侧", "Right");
        static RowSpec Hidden(string id, string title, RowValue value, Func<object?, string>? text = null) => new RowSpec(id, title) { Value = value, OptionText = text }.ShowIf(_ => false).NotSearched();
    }

    private int Kept => Center?.Hub.Notices.Count ?? 0;
    // The coding agents' sessions kept with the notices; those at work or waiting for the user are not cleared.
    private int KeptSessions => _app.Agents?.RecordCount ?? 0;
    private string KeptWords() => string.Join(Loc.T("、", " and "), new[] { Kept > 0 ? Loc.T($"{Kept} 条通知", Loc.Count(Kept, "notice", "notices")) : "",
        KeptSessions > 0 ? Loc.T($"{KeptSessions} 个 Agent 会话", Loc.Count(KeptSessions, "agent session", "agent sessions")) : "" }.Where(words => words.Length > 0));

    // The page the panel opens on when no notice asks for its own ("每次打开时显示").
    private string UsualPage() => S.DefaultPage switch
    {
        DefaultDeckPage.Hover => Loc.T("鼠标所在的区段", "the part under the pointer"),
        var page when page != DefaultDeckPage.Last && Enum.TryParse<DeckPage>(page.ToString(), out var shown) && DeckPages.Shown(S, shown) && Features.All.FirstOrDefault(feature => feature.Page == shown) is { } feature
            => Loc.T($"“{FeatureName(feature.Part)}”页", $"the {FeatureName(feature.Part)} page"),
        _ => Loc.T("上次停留的页面", "the page viewed last")
    };

    // ---- While the page is open ----
    // The sources' states follow what runs; Windows' own switches are read again whenever the window comes forward, so one changed
    // in Windows Settings meanwhile shows as it is.
    private void WatchNoticeSources()
    {
        LeaveNoticeSources();
        if (Center is { } center) center.Changed += SettingsChanged;
        if (_app.Mail is { } mail) mail.Changed += SettingsChanged;
        _bannerNotes.Clear(); _bannersAsked.Clear(); _brimAdded = false; _brimProblem = ""; WatchNoticeFacts();
    }
    private void LeaveNoticeSources()
    {
        if (Center is { } center) center.Changed -= SettingsChanged;
        if (_app.Mail is { } mail) mail.Changed -= SettingsChanged;
        LeaveNoticeFacts();
    }
    // Also for the coding agents' page, whose sounds can be files of the sounds folder.
    private void WatchNoticeFacts() { Activated -= ReadWindowsAgain; Activated += ReadWindowsAgain; ReadNoticeFacts(); }
    private void LeaveNoticeFacts() { Activated -= ReadWindowsAgain; _factsRound++; _factsAgain = false; }
    private void ReadWindowsAgain(object? sender, EventArgs e) => ReadNoticeFacts();

    // While Windows does not let BrimDeck read notifications: first on the page, as it holds back every Windows application.
    private FrameworkElement? WindowsAccess()
    {
        if (Center is not { } center) return null;
        var (title, detail, action, act) = center.WindowsState switch
        {
            NoticeSourceState.NeedsAccess => (Loc.T("未获准读取 Windows 通知", "Not allowed to read Windows notifications"), Loc.T("允许后，BrimDeck 才能收到各个应用的通知。", "Once allowed, BrimDeck can receive apps' notifications."),
                Loc.T("允许访问", "Allow access"), (Action)(async () => await center.RequestWindowsAccessAsync())),
            NoticeSourceState.Denied => (Loc.T("Windows 拒绝了读取通知", "Windows denies reading notifications"), Loc.T("请在“隐私和安全性 › 通知”中允许应用访问通知。", "Allow apps to access notifications in Privacy & security › Notifications."),
                Loc.T("打开系统设置", "Open Windows Settings"), () => UI.OpenUrl("ms-settings:privacy-notifications")),
            NoticeSourceState.Failed => (Loc.T("读取 Windows 通知失败", "Reading Windows notifications failed"), Loc.T("请稍后重试。", "Try again later.") + (center.WindowsFailure.Length > 0 ? " " + center.WindowsFailure : ""),
                Loc.T("重试", "Retry"), async () => await center.RequestWindowsAccessAsync()),
            _ => ("", "", "", null!)
        };
        if (title.Length == 0) return null;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var heading = TextLine(title, 13, center.WindowsState == NoticeSourceState.NeedsAccess ? TextPrimary : _palette.Negative); heading.TextWrapping = TextWrapping.Wrap; words.Children.Add(heading);
        var about = TextLine(detail, 12, TextSecondary); about.TextWrapping = TextWrapping.Wrap; about.Margin = new Thickness(0, 2, 0, 0); words.Children.Add(about);
        AutomationProperties.SetLiveSetting(heading, AutomationLiveSetting.Polite);
        var button = ActionButton(action, act); button.Style = (Style)FindResource("SettingsOutlineButton"); button.FontSize = 12.5; button.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel(); DockPanel.SetDock(button, Dock.Right); row.Children.Add(button); row.Children.Add(words);
        return row;
    }

    // ---- The notices page ----
    // The side its list stands on, chosen on two cards with a diagram of each. The diagrams stand still, whatever the list's width
    // and folding are set to: they only say where the list goes.
    private FrameworkElement ListSideCards()
    {
        string name = Loc.T("列表位置", "List position"), group = "NoticeListSide"; bool filling = false;
        var cards = new UniformGrid { Columns = 2, Margin = new Thickness(-6, 2, -6, 0), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left }; var buttons = new List<(bool Left, RadioButton Card)>();
        foreach (bool left in new[] { true, false })
        {
            string side = left ? Loc.T("左侧", "Left") : Loc.T("右侧", "Right");
            var card = CardButton(group, side, NoticeLayoutPreview.Create(left, _palette)); card.Margin = new Thickness(6, 3, 6, 0);
            AutomationProperties.SetName(card, name + " · " + side);
            card.Checked += (_, _) => { if (!filling) SetRow(_rows["nList"], left); };
            cards.Children.Add(card); buttons.Add((left, card));
        }
        _live.Add(() => { filling = true; foreach (var (left, card) in buttons) card.IsChecked = S.NoticeListLeft == left; filling = false; });
        return cards;
    }

    // What went wrong with the saved notices, with what can be done about it.
    private RowMessage? HistoryTrouble()
    {
        if (Center is not { } center) return null;
        string reason = center.HistoryState == NoticeHistoryState.Refused && center.HistoryRefusal is { } refusal ? NoticeStorage.Describe(refusal, center.HistoryClosable) : NoticeHistory.Describe(center.HistoryState);
        (string, Action) again = (Loc.T("重试", "Retry"), center.RetryHistory), anew = (Loc.T("清空并重建", "Clear and start again"), () => { center.ResetHistory(); RefreshRows(); });
        return center.HistoryState switch
        {
            NoticeHistoryState.Unreadable => new(reason, MessageKind.Bad, anew),
            NoticeHistoryState.Refused when center.HistoryRefusal is null => new(reason, MessageKind.Bad, anew),
            NoticeHistoryState.Refused when center.HistoryRefusal == NoticeStorage.FolderTrust.Shared && center.HistoryClosable
                => new(reason, MessageKind.Bad, (Loc.T("仅限本人访问", "Make it mine only"), async () => { await center.CloseHistoryFolderAsync(); RefreshRows(); })),
            NoticeHistoryState.Refused => new(reason, MessageKind.Bad),
            NoticeHistoryState.Denied => new(reason, MessageKind.Bad, again, anew),
            NoticeHistoryState.Unavailable => new(reason, MessageKind.Bad, again),
            _ => null
        };
    }

    private void ClearNotices()
    {
        if (Center is not { } center || !Confirm(Loc.T("清空通知记录", "Clear the notice history"), Loc.T($"将删除 BrimDeck 保存的 {KeptWords()}，Windows 通知中心不受影响。", $"This deletes what BrimDeck keeps: {KeptWords()}. Windows' notification center is not affected.")
            + (_app.Agents?.Count > KeptSessions ? Loc.T("正在运行或等待处理的 Agent 会话会保留。", " Agent sessions that are working or waiting for you are kept.") : ""), Loc.T("清空", "Clear"))) return;
        center.Clear(); _app.Agents?.ClearRecords(); RefreshRows(); Toast(Loc.T("已清空", "Cleared"));
    }

    // ---- Quiet times ----
    private (FrameworkElement, Action?) PauseControl()
    {
        var state = TextLine("", 12.5, TextSecondary); state.VerticalAlignment = VerticalAlignment.Center; state.Margin = new Thickness(0, 0, 12, 0);
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        var button = ActionButton("", () => { if (Center is { } center) { center.Pause(center.Paused ? null : TimeSpan.FromHours(1)); RefreshRows(); } });
        button.Style = (Style)FindResource("SettingsOutlineButton"); button.FontSize = 12.5; button.MinHeight = 30; button.Padding = new Thickness(13, 0, 13, 0);
        var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(Inked(state)); line.Children.Add(button);
        return (line, () =>
        {
            bool paused = Center?.Paused == true;
            state.Text = paused && S.NoticesPausedUntil is { } until ? Loc.T($"已暂停至 {until.Here():HH:mm}", $"Paused until {until.Here():HH:mm}") : Loc.T("未暂停", "Not paused");
            string action = paused ? Loc.T("恢复", "Resume") : Loc.T("暂停 1 小时", "Pause for 1 hour");
            button.Content = action; AutomationProperties.SetName(button, Loc.T("暂停提醒", "Pause notices") + " · " + action);
        });
    }
}
