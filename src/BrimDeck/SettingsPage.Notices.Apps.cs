using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.IO.Path;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace BrimDeck;

// Where notices come from: the table of applications, that of the programs that send through brim, and the page of a single source.
// The common applications are always listed, received or not, so that what BrimDeck supports shows at a glance. Any other source is
// received without a row; one is listed to be set apart, chosen from those that have sent notices or from the running programs.
public sealed partial class SettingsWindow
{
    // ---- The sources listed ----
    // A common app. AppId: the id its notifications carry and its Start menu entry is registered under; those noticed another way have none.
    private sealed record CommonApp(string Key, string Name, string? AppId);
    private CommonApp[]? _commonApps;
    // Which Telegram is listed: the one that has sent notices, else the one installed (NoticeFacts).
    private CommonApp[] CommonApps()
    {
        if (_commonApps is { } known) return known;
        string telegram = TelegramApp.Listed(KnownSources.OrderByDescending(app => app.LastSeen).Select(app => app.Key), id => s_noticeFacts?.Installed.Contains(id) == true);
        return _commonApps =
        [
            new(WeChatRows.AppKey, Loc.T("微信", "WeChat"), null), new(WeComApp.AppKey, Loc.T("企业微信", "WeCom"), null), new(NoticeKeys.Windows("QQ"), "QQ", "QQ"),
            new(DingTalkPopups.AppKey, Loc.T("钉钉", "DingTalk"), null), new(FeishuBanners.AppKey, Loc.T("飞书", "Feishu"), null), new(NoticeKeys.Windows(telegram), "Telegram", telegram)
        ];
    }
    private bool IsCommonApp(string key) => CommonApps().Any(app => app.Key == key);
    private IEnumerable<NoticeKnownApp> KnownSources => Center?.Hub.KnownApps ?? [];
    private NoticeKnownApp? KnownSource(string key) => Center?.Hub.KnownApp(key);
    private static bool ProgramSource(string key) => NoticeSourceRules.ProgramSource(key);
    // A source a coding agent's hook sends under is set on the agents' page, not here.
    private bool AgentSource(string key) => NoticeSourceRules.AgentSource(KnownSource(key) is { } known ? [known] : [], key);

    private sealed record ListedSource(string Key, string Name, bool Common = false);
    private List<ListedSource> ListedApps() => [.. CommonApps().Select(app => new ListedSource(app.Key, app.Name, true)), .. S.NoticeApps.Where(rule => NoticeKeys.OnAppList(rule.Key) && !IsCommonApp(rule.Key)).Select(rule => new ListedSource(rule.Key, RuleName(rule)))];
    private List<ListedSource> ListedPrograms() => [.. S.NoticeApps.Where(rule => ProgramSource(rule.Key) && !AgentSource(rule.Key)).Select(rule => new ListedSource(rule.Key, ProgramName(rule.Key, RuleName(rule))))];
    // The name a source was listed under, else the one its notices carry, else its key.
    private string RuleName(NoticeAppRule rule) => rule.Name.Length > 0 ? rule.Name : KnownSource(rule.Key)?.Name is { Length: > 0 } name ? name : rule.Key;
    // A WSL source is named with its distribution, as the same name may send from Windows and from each distribution.
    private static string ProgramName(string key, string name)
    {
        string rest = key.StartsWith("cli:", StringComparison.Ordinal) || key.StartsWith("wsl:", StringComparison.Ordinal) ? key[4..] : "";
        int colon = rest.IndexOf(':');
        return colon > 0 && rest[(colon + 1)..] == name ? name + " · " + rest[..colon] : name;
    }

    // ---- Windows' own banner switch ----
    private static string? WindowsId(string key) => key.StartsWith("windows:", StringComparison.Ordinal) ? key["windows:".Length..] : null;
    private bool HasBanner(string key) => Center is not null && WindowsId(key) is { } appId && NoticeBanners.Usable(appId) && appId != WindowsNoticeSource.OwnAppId;
    private static string BannerHelp => Loc.T("与 Windows 设置中这个应用的“显示通知横幅”是同一个开关，在这里切换会直接修改 Windows 设置，退出 BrimDeck 后仍然保持，也不受“恢复默认”影响。关闭后，通知不再从屏幕右下角弹出，仍会进入 Windows 通知中心，Windows 的通知提示音照常播放。",
        "The same switch as this app's “Show notification banners” in Windows Settings. Switching it here changes Windows Settings; it stays after BrimDeck exits, and restoring defaults leaves it alone. When off, notices no longer pop up in the corner of the screen; they still go to Windows' notification center, and Windows still plays their sound.");
    private static void OpenWindowsNotifications() => UI.OpenUrl("ms-settings:notifications");

    // ---- How a source goes ----
    private enum NoteDot { Waiting, Good, Caution, Problem }

    private bool ReadsContent(string key) => S.NoticeRule(key)?.ReadContent == true;
    private string LastNotice(string key) => KnownSource(key) is { } known ? " · " + Loc.T("最近收到：", "Last notice: ") + NoticeText.Relative(known.LastSeen, DateTimeOffset.UtcNow) : "";

    private (NoteDot Dot, string Text) SourceState(string key)
    {
        if (!S.NoticeReceives(key)) return (NoteDot.Waiting, Loc.T("已关闭接收", "Receiving is off"));
        string last = LastNotice(key), how = " · " + Loc.T("查看开启方法", "How to turn it on"), none = Loc.T("还没有收到通知", "No notice yet");
        if (ProgramSource(key)) return last.Length > 0 ? (NoteDot.Good, last[3..]) : (NoteDot.Waiting, none);
        if (WindowsId(key) is { } appId)
        {
            if (OffInWindows(key)) return (NoteDot.Problem, Loc.T("Windows 中已关闭这个应用的通知", "This app's notifications are off in Windows"));
            if (_bannerNotes.TryGetValue(appId, out var problem)) return (NoteDot.Problem, problem);
            if (NoticeTimeSources.ForApp(appId) is { Role: NoticeTimeRole.Clock }) return (last.Length > 0 ? NoteDot.Good : NoteDot.Waiting, Loc.T("闹钟响铃、计时器结束时提示", "Alarms and finished timers") + last);
            if (last.Length > 0) return (NoteDot.Good, Loc.T("正在接收", "Receiving") + last);
            return (NoteDot.Waiting, !IsCommonApp(key) ? none : (s_noticeFacts?.Installed.Contains(appId) != false ? none : Loc.T("未安装", "Not installed")) + how);
        }
        if (Center?.ChatFlashError is { } error) return (NoteDot.Problem, Loc.T("无法监视任务栏：", "Could not watch the taskbar: ") + error);
        if (!ReadsContent(key)) return last.Length > 0 || key is WeChatRows.AppKey or WeComApp.AppKey ? (NoteDot.Good, Loc.T("按任务栏闪烁提示", "Noticed by its taskbar flash") + last) : (NoteDot.Waiting, none + how);
        if (ReadingTrouble(key) is { } trouble) return (NoteDot.Caution, trouble);
        return last.Length > 0 || key == WeChatRows.AppKey ? (NoteDot.Good, Loc.T("正在读取消息内容", "Reading message content") + last) : (NoteDot.Waiting, none + (key == FeishuBanners.AppKey ? how : ""));
    }

    // What stands in the way of reading a chat's messages; null while nothing does. Its taskbar flash is told of meanwhile.
    private string? ReadingTrouble(string key)
    {
        if (Center is not { } center) return null;
        string mode = Loc.T("读取消息内容 · ", "Read message content · ");
        if (key == WeChatRows.AppKey) return center.WeChatState switch
        {
            WeChatState.NoWeChat => mode + Loc.T("微信未运行", "WeChat is not running"),
            WeChatState.InTray => mode + Loc.T("微信已关到托盘", "WeChat is in the tray"),
            WeChatState.NoList => mode + Loc.T("不在聊天页", "not on the chats page"),
            WeChatState.Refused => mode + center.WeChatRefusal switch
            {
                WeChatGateResult.Unsupported => Loc.T("不支持此版本", "this version is not supported"),
                WeChatGateResult.Denied => Loc.T("无法访问微信", "WeChat cannot be reached"),
                _ => Loc.T("未能开放界面信息", "the interface was not exposed")
            },
            _ => null
        };
        if (key == DingTalkPopups.AppKey) return center.DingTalkState switch
        {
            DingTalkState.NoDingTalk => mode + Loc.T("钉钉未安装或未登录", "DingTalk is not installed or not signed in"),
            DingTalkState.NoKey => mode + Loc.T("读不到钉钉的账号信息，仍按任务栏闪烁提示", "DingTalk's account cannot be read; the taskbar flash is used"),
            DingTalkState.Unreadable => mode + Loc.T("读不到钉钉的消息，可能是钉钉更新了，仍按任务栏闪烁提示", "DingTalk's messages cannot be read, perhaps after a DingTalk update; the taskbar flash is used"),
            _ => center.DingTalkCalls ? null : mode + Loc.T("读不到来电窗口", "call windows cannot be read")
        };
        return key == FeishuBanners.AppKey && center.FeishuReading == false ? Loc.T("无法读取飞书的横幅，仍按任务栏闪烁提示", "Feishu's banners cannot be read; the taskbar flash is used") : null;
    }

    // A dot and a line of words that follow the sources while the page shows.
    private FrameworkElement StateLine(Func<(NoteDot Dot, string Text)> read)
    {
        var dot = new Ellipse { Width = 7, Height = 7 }; var text = TextLine("", 12, TextSecondary); text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.None;
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        var line = new StepLine(dot, text, 6);
        _live.Add(() =>
        {
            var (kind, words) = read(); text.Text = words; line.Visibility = words.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            dot.Fill = kind switch { NoteDot.Good => UI.Brush(_palette.Positive), NoteDot.Caution => UI.Brush(_palette.Caution), NoteDot.Problem => UI.Brush(_palette.Negative), _ => Brushes.Transparent };
            dot.Stroke = kind == NoteDot.Waiting ? UI.Brush(TextTertiary) : null; dot.StrokeThickness = kind == NoteDot.Waiting ? 1.4 : 0;
        });
        return line;
    }

    // ---- The table ----
    private FrameworkElement NoticeAppsTable() => SourceTable(ListedApps(), banners: true);

    // One line for each source: its icon, name and state, which lead to its page, then its switches, and for one set apart the cross
    // that takes it off the list.
    private FrameworkElement SourceTable(IReadOnlyList<ListedSource> sources, bool banners)
    {
        var table = new StackPanel(); var lines = new List<Grid>();
        Grid Line(double height)
        {
            var line = new Grid { MinHeight = height }; line.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = banners ? 4 : 3; i > 0; i--) line.ColumnDefinitions.Add(new ColumnDefinition());
            lines.Add(line); return line;
        }
        // The columns are the same width in every line, and closer together in a narrow window.
        void Fit(double width)
        {
            double[] wide = banners ? [104, 100, 152, 28] : [104, 100, 28], narrow = banners ? [80, 64, 112, 26] : [80, 64, 26]; var chosen = width >= 640 ? wide : narrow;
            foreach (var line in lines) for (int i = 0; i < chosen.Length; i++) line.ColumnDefinitions[i + 1].Width = new GridLength(chosen[i]);
        }
        Fit(800); table.SizeChanged += (_, e) => { if (e.WidthChanged) Fit(e.NewSize.Width); };
        void Put(Grid line, int column, FrameworkElement element) { Grid.SetColumn(element, column); line.Children.Add(element); }

        var head = Line(30);
        FrameworkElement Heading(string title, string? help = null)
        {
            var words = TextLine(title, 12, TextSecondary); words.HorizontalAlignment = HorizontalAlignment.Center; words.VerticalAlignment = VerticalAlignment.Center;
            return help is null ? words : new HelpHeading(words, HelpIcon(title, () => help, 13)) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        Put(head, 1, Heading(Loc.T("岛上提示", "Island"))); Put(head, 2, Heading(Loc.T("接收", "Receive")));
        if (banners) Put(head, 3, Heading(Loc.T("系统横幅", "System banner"), BannerHelp));
        table.Children.Add(new Border { Child = head, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 4) });

        // Each line's place stands from the start, so that nothing below moves while the later ones are filled.
        var places = sources.Select(source => new Border { MinHeight = 55, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, source == sources[^1] ? 0 : 1) }).ToList();
        foreach (var place in places) table.Children.Add(place);
        Gradually([.. sources.Zip(places)], 8, made =>
        {
            var (source, place) = made; string key = source.Key, name = source.Name; var line = Line(54);
            line.Children.Add(SourceEntry(source));
            Put(line, 1, TableSwitch(name + " · " + Loc.T("岛上提示", "On the island"), () => NoticeSourceRules.OnIsland(S, key), () => S.NoticeReceives(key), on => ChangeRule(key, s => NoticeSourceRules.SetOnIsland(s, key, name, on))));
            Put(line, 2, TableSwitch(name + " · " + Loc.T("接收", "Receive"), () => S.NoticeReceives(key), null, on => ChangeRule(key, s => NoticeSourceRules.SetReceives(s, key, name, on))));
            if (banners)
            {
                if (HasBanner(key)) { string appId = WindowsId(key)!; Put(line, 3, TableSwitch(name + " · " + Loc.T("系统横幅", "System banner"), () => BannerOn(appId), () => !OffInWindows(key), on => SetBanner(appId, on), () => BannerKnown(appId))); }
                else { var dash = TextLine("—", 12.5, TextTertiary); dash.HorizontalAlignment = HorizontalAlignment.Center; dash.VerticalAlignment = VerticalAlignment.Center; Put(line, 3, dash); }
            }
            if (!source.Common) { var cross = RemoveButton(name, () => Unlist(key, name)); cross.HorizontalAlignment = HorizontalAlignment.Right; cross.Margin = new Thickness(0, 0, -7, 0); Put(line, banners ? 4 : 3, cross); }
            place.Child = line; Fit(table.ActualWidth > 0 ? table.ActualWidth : 800);
        });
        return table;
    }

    private Button SourceEntry(ListedSource source)
    {
        string key = source.Key;
        var icon = SourceIcon(key, source.Name, 24); icon.Margin = new Thickness(0, 0, 11, 0); icon.VerticalAlignment = VerticalAlignment.Center;
        var name = TextLine(source.Name, 14); name.TextTrimming = TextTrimming.CharacterEllipsis; name.ToolTip = source.Name;
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; labels.Children.Add(name);
        var state = StateLine(() =>
        {
            var (dot, text) = SourceState(key); var rule = S.NoticeRule(key);
            if (S.NoticeReceives(key)) text += !NoticeSourceRules.OnIsland(S, key) ? Loc.T(" · 不在岛上提示", " · not on the island") : rule?.Styles is not null ? Loc.T(" · 已自定义样式", " · custom style") : "";
            return (dot, text);
        });
        state.Margin = new Thickness(0, 1, 0, 0); labels.Children.Add(state);
        var arrow = Stroke("M 1,1 L 5,5 L 1,9", 6, 10, TextSecondary); arrow.Margin = new Thickness(10, 0, 0, 0);
        var line = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(arrow, Dock.Right); line.Children.Add(icon); line.Children.Add(arrow); line.Children.Add(labels);
        // The fill under the pointer reaches past the words into the card's own padding.
        var button = ActionButton("", () => Go(NoticeSourcePlace(key))); button.Content = line; button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.Padding = new Thickness(8, 5, 8, 5); button.Margin = new Thickness(-9, 3, 4, 3);
        AutomationProperties.SetName(button, source.Name); return button;
    }

    private FrameworkElement SourceIcon(string key, string name, double size)
    {
        string? icon = KnownSource(key)?.IconRef ?? AppBrandIcons.Fallback(key);
        return Center is { } center ? NoticeAppIcon(name, icon, size, center) : NoticeLetter.Plate(name, size, (Color)ColorConverter.ConvertFromString(_palette.Accent), iconRef: icon);
    }

    // A switch in the middle of a table's column.
    // known: the switch appears once its state is read.
    private CheckBox TableSwitch(string name, Func<bool> get, Func<bool>? usable, Action<bool> set, Func<bool>? known = null)
    {
        bool filling = false; var toggle = NoticeToggle(name, false, on => { if (!filling) set(on); }); CenterInColumn(toggle);
        _live.Add(() => { filling = true; toggle.IsChecked = get(); toggle.IsEnabled = usable?.Invoke() ?? true; filling = false; ShowKnown(toggle, known); });
        return toggle;
    }
    private static void ShowKnown(UIElement element, Func<bool>? known)
    {
        var shown = known?.Invoke() == false ? Visibility.Hidden : Visibility.Visible; if (element.Visibility == shown) return;
        element.Visibility = shown; if (shown == Visibility.Visible) Soft.Enter(element, 0);
    }

    // Changes a source's rule. A source that has none cannot be given one while the list is full, which is said.
    private void ChangeRule(string key, Action<DeckSettings> edit) { if (RuleFits(key)) Change(edit, DeckRefresh.Notices); }
    private bool RuleFits(string key)
    {
        if (!NoticeSourceRules.Full(S, key)) return true;
        RefreshRows(); Toast(NoticeSourceRules.FullText); return false;
    }

    // Takes a source off the list, which gives it back the default settings.
    private void Unlist(string key, string name)
    {
        int at = S.NoticeApps.FindIndex(rule => rule.Key == key); if (at < 0) return;
        var was = S.NoticeApps[at].Copy(); Change(s => s.NoticeApps.RemoveAll(rule => rule.Key == key));
        Toast(Loc.T($"已移除“{name}”，恢复默认设置", $"{name} removed; it has the default settings again"), () => Change(s => { if (s.NoticeRule(key) is null) s.NoticeApps.Insert(Math.Min(at, s.NoticeApps.Count), was); }));
    }

    // ---- The page of a single source ----
    private const string SourceSubs = "na_";
    // The settings of a source a notice came from (its menu on the notices page): its own page, or the list of mailboxes.
    internal static SettingsPlace NoticeSourcePlace(string key, bool mail = false) => mail ? new(SettingsPage.Notices, "mail") : new(SettingsPage.Notices, ProgramSource(key) ? "dev" : "apps", SourceSubs + key);
    private IEnumerable<(string Id, string Title)> NoticeSourceSubs() => ListedApps().Concat(ListedPrograms()).Select(source => (SourceSubs + source.Key, source.Name));

    // Described once: every refresh asks which rows differ from their defaults, those of the sources' pages included.
    private readonly Dictionary<string, SubSpec> _sourceSubs = new(StringComparer.Ordinal);
    private SubSpec? NoticeSourceSub(string id)
    {
        if (!id.StartsWith(SourceSubs, StringComparison.Ordinal)) return null;
        string key = id[SourceSubs.Length..]; bool program = ProgramSource(key);
        if (CommonApps().FirstOrDefault(app => app.Key == key)?.Name is not { } name)
        {
            if (S.NoticeRule(key) is not { } rule || !program && !NoticeKeys.OnAppList(key) || AgentSource(key)) return null;
            name = program ? ProgramName(key, RuleName(rule)) : RuleName(rule);
        }
        if (_sourceSubs.TryGetValue(id, out var described) && described.Title == name) return described;
        string prefix = "na." + key + "."; bool chat = key is WeChatRows.AppKey or DingTalkPopups.AppKey or FeishuBanners.AppKey;
        Action<Action> fits = write => { if (RuleFits(key)) write(); };
        RowValue Of(Func<DeckSettings, bool> get, Action<DeckSettings, bool> set, bool standard) { var value = Bind(get, set); value.Default = _ => standard; value.Refresh = DeckRefresh.Notices; value.Around = fits; return value; }
        RowValue Rule(Func<NoticeAppRule?, bool> get, Action<NoticeAppRule, bool> set, bool standard) => Of(s => get(s.NoticeRule(key)), (s, on) => NoticeSourceRules.Edit(s, key, name, rule => set(rule, on)), standard);
        RowSpec Received(RowSpec row) => row.Need(s => s.NoticeReceives(key), prefix + "recv");
        RowSpec OnIsland(RowSpec row) => Received(row).Need(s => NoticeSourceRules.OnIsland(s, key), prefix + "isl");
        List<RowSpec> main =
        [
            SwitchRow(prefix + "recv", Loc.T("接收", "Receive"), Of(s => s.NoticeReceives(key), (s, on) => NoticeSourceRules.SetReceives(s, key, name, on), true)).Message(() => SourceTrouble(key))
                .Help(program ? Loc.T("关闭后，BrimDeck 不再显示这个来源的提示。", "When off, BrimDeck no longer shows this source's notices.")
                    : Loc.T("关闭后，BrimDeck 不再显示这个应用的通知。Windows 自己的通知不受影响。", "When off, BrimDeck no longer shows this app's notices. Windows' own notifications are not affected.")),
            Received(SwitchRow(prefix + "isl", Loc.T("岛上提示", "On the island"), Of(s => NoticeSourceRules.OnIsland(s, key), (s, on) => NoticeSourceRules.SetOnIsland(s, key, name, on), true)))
                .Help(Loc.T("关闭后，通知只进入通知页，不在岛上提示。", "When off, notices only go to the notices page and do not show on the island."))
        ];
        if (HasBanner(key))
        {
            string appId = WindowsId(key)!, title = Loc.T("系统横幅", "System banner"); bool filling = false;
            main.Add(CustomRow(prefix + "ban", title, () =>
            {
                var toggle = NoticeToggle(title, false, on => { if (!filling) SetBanner(appId, on); }); toggle.Padding = new Thickness(0);
                return (toggle, () => { filling = true; toggle.IsChecked = BannerOn(appId); filling = false; ShowKnown(toggle, () => BannerKnown(appId)); });
            }).Free().Need(_ => !OffInWindows(key), reason: Loc.T("Windows 中已关闭这个应用的通知", "This app's notifications are off in Windows")).Help(BannerHelp)
                .Message(() => _bannerNotes.TryGetValue(appId, out var problem) ? new(problem + Loc.T("。", "."), MessageKind.Bad, (Loc.T("打开 Windows 设置", "Open Windows Settings"), OpenWindowsNotifications)) : null));
        }
        if (chat)
        {
            main.Add(Received(ChoiceRow(prefix + "read", Loc.T("消息的来源", "Messages from"), [(false, Loc.T("任务栏闪烁", "Taskbar flash")), (true, Loc.T("读取消息内容", "Read message content"))],
                Rule(rule => rule?.ReadContent == true, (rule, on) => rule.ReadContent = on, false), on => !on || AskToRead(key))).Help(ReadHelp(key)));
            main.Add(OnIsland(SwitchRow(prefix + "call", Loc.T("提示来电", "Show calls"), Rule(rule => rule?.Calls != false, (rule, on) => rule.Calls = on, true))).Under()
                .Need(s => s.NoticeRule(key)?.ReadContent == true, prefix + "read", Loc.T("需要先选择“读取消息内容”", "Choose Read message content first"))
                .Help(key == DingTalkPopups.AppKey ? Loc.T("语音、视频来电和会议邀请留在岛上，直到接听、挂断或展开面板。", "Voice and video calls and meeting invitations stay on the island until answered, declined or the panel is opened.")
                    : Loc.T("语音和视频来电留在岛上，直到接听、挂断或展开面板。", "Voice and video calls stay on the island until answered, declined or the panel is opened.")));
        }
        // Its own looks start as the general ones the first time. Going back puts them aside, and choosing them again brings them back.
        main.Add(OnIsland(ChoiceRow(prefix + "own", Loc.T("提示样式", "Notice style"), [(false, Loc.T("通用样式", "General")), (true, Loc.T("自定义", "Custom"))],
            Of(s => s.NoticeRule(key)?.Styles is not null, (s, own) => NoticeSourceRules.Edit(s, key, name, rule =>
            {
                if (own) { rule.Styles ??= rule.SavedStyles ?? s.NoticeStyles.CopyForApp(); rule.SavedStyles = null; }
                else { rule.SavedStyles = rule.Styles ?? rule.SavedStyles; rule.Styles = null; }
            }), false))).Help(Loc.T("通用样式：按“通知 › 提示方式”中的闪动、常驻显示。\n自定义：只用于这个应用。第一次选择时，从当前的通用样式开始；改回通用样式后，自定义的内容仍会保留。",
                "General: as Flash and Stay are set in Notices › Notice styles.\nCustom: for this app only. It starts as the general style the first time, and is kept when you go back to General.")));
        foreach (var row in main) row.NotSearched();

        List<SectionSpec> sections = [new() { Id = "main", Rows = main }];
        foreach (var kind in LookKinds(key, name))
        {
            var rows = LookRows(new(prefix + kind.Id + ".", kind.Level, s => kind.Shown(s) && s.NoticeRule(key)?.Styles is { } styles ? kind.Look(styles) : null,
                (s, edit) => EditLook(s, styles => edit(kind.Pick(styles))), DeckRefresh.Notices), under: false);
            foreach (var row in rows) OnIsland(row).NotSearched();
            sections.Add(new()
            {
                Id = kind.Id, Title = kind.Name, Help = () => kind.About, Rows = rows, Shown = s => kind.Shown(s) && s.NoticeRule(key)?.Styles is not null,
                Action = () =>
                {
                    var send = ActionButton(Loc.T("发送示例", "Send a sample"), () => { if (S.NoticeRule(key)?.Styles is { } styles) Center?.SendLookSample(name, KnownSource(key)?.IconRef ?? AppBrandIcons.Fallback(key), kind.Name, kind.Level, kind.Look(styles)); });
                    send.Style = (Style)FindResource("SettingsOutlineButton"); send.FontSize = 12.5; AutomationProperties.SetName(send, Loc.T("发送示例", "Send a sample") + " · " + kind.Name);
                    _live.Add(() => send.IsEnabled = Features.IsOn(S, SettingsPage.Notices) && S.NoticeReceives(key) && NoticeSourceRules.OnIsland(S, key));
                    return send;
                }
            });
        }
        // Restoring the page goes back to the general looks first, which puts the source's own aside: what it restores of them is
        // written there, so that choosing them again does not bring the old values back.
        void EditLook(DeckSettings s, Action<NoticeLevelStyles> edit)
        {
            if (s.NoticeRule(key) is not { } rule || (rule.Styles ?? rule.SavedStyles) is not { } styles) return;
            edit(styles);
            // All of them restored: the next choice starts from the general looks again.
            if (rule.Styles is null && RowValue.Same(styles, _defaults.NoticeStyles.CopyForApp())) rule.SavedStyles = null;
        }
        int step = 0;
        foreach (var (title, steps, shown) in TurnOnSteps(key))
            sections.Add(new()
            {
                Id = "steps" + ++step, Title = title, Shown = _ => shown(),
                Top = () => { var list = SyncSteps(steps); list.Margin = new Thickness(RowSide, 13, RowSide, 14); return CardFrame(list); }
            });
        return _sourceSubs[id] = new() { Id = id, Title = name, Section = program ? "dev" : "apps", Sections = sections };
    }

    // Under "接收": what is wrong with the source and what can be done about it, and what WeCom's one way can show.
    private RowMessage? SourceTrouble(string key)
    {
        if (OffInWindows(key)) return new(Loc.T("Windows 中已关闭这个应用的通知。在 Windows 设置的“系统 › 通知”中打开后，BrimDeck 才能收到。", "This app's notifications are off in Windows. Turn it on under System › Notifications in Windows Settings for BrimDeck to receive them."),
            MessageKind.Bad, (Loc.T("打开 Windows 设置", "Open Windows Settings"), OpenWindowsNotifications));
        if (!S.NoticeReceives(key) || WindowsId(key) is not null || ProgramSource(key)) return null;
        var (dot, text) = SourceState(key);
        if (dot is NoteDot.Caution or NoteDot.Problem) return new(text.TrimEnd('。', '.') + Loc.T("。", "."), dot == NoteDot.Problem ? MessageKind.Bad : MessageKind.Caution);
        return key == WeComApp.AppKey ? new(Loc.T("企业微信图标闪烁时提示“有新消息”，无法显示具体消息内容。", "“New message” shows when WeCom's taskbar button flashes. The message's content cannot be shown.")) : null;
    }

    // Asks before a chat's messages are read, saying what is done to it; reading Feishu's banners needs no question.
    private bool AskToRead(string key)
    {
        if (key == FeishuBanners.AppKey) return true;
        var ask = key == WeChatRows.AppKey ? ChatReadWindow.WeChat(S.Theme) : ChatReadWindow.DingTalk(S.Theme); ask.Owner = this;
        return ask.ShowModal() == true;
    }

    private static string ReadHelp(string key) => key switch
    {
        WeChatRows.AppKey => Loc.T("任务栏闪烁：微信图标闪烁时提示“有新消息”，不读取消息内容。\n读取消息内容：显示会话名和消息，同一会话合并，可以在通知页直接回复。微信窗口可以最小化，但不能关到托盘；聊天列表要停在顶部。",
            "Taskbar flash: “New message” when WeChat's taskbar button flashes; no message content is read.\nRead message content: shows the chat's name and the message, keeps a chat's messages together, and lets you reply on the notices page. WeChat's window may be minimized but not closed to the tray, and its chat list must stay scrolled to the top."),
        DingTalkPopups.AppKey => Loc.T("任务栏闪烁：钉钉图标闪烁时提示“有新消息”，不显示具体内容。\n读取消息内容：显示会话名、发送人和消息内容。同一会话在极短时间内连发多条时，只显示最新一条。钉钉更新后可能无法读取，届时改为任务栏闪烁。",
            "Taskbar flash: “New message” when DingTalk's taskbar button flashes, without the message's content.\nRead message content: shows the chat's name, the sender and the message. When one chat receives several messages in quick succession, only the newest shows. A DingTalk update may stop this working; the taskbar flash is then used."),
        _ => Loc.T("任务栏闪烁：飞书图标闪烁时提示“有新消息”，不显示具体内容。\n读取消息内容：读取飞书弹出的消息横幅，显示会话名和消息，并隐藏飞书自己的横幅。",
            "Taskbar flash: “New message” when Feishu's taskbar button flashes, without the message's content.\nRead message content: reads the message banners Feishu shows, for the chat's name and the message, and hides Feishu's own banner.")
    };

    // One kind of a source's notices that its own looks set apart: what it is, the level it shows at, whether it shows at all, and its
    // look in NoticeLevelStyles. Pick makes the calls' own look on its first change.
    private sealed record LookKind(string Id, string Name, string About, NoticeLevel Level, Func<DeckSettings, bool> Shown, Func<NoticeLevelStyles, NoticeStyle> Look, Func<NoticeLevelStyles, NoticeStyle> Pick);

    // A program's two levels (its messages ask for either); else an application's notices or messages, a chat's calls while they are
    // read and shown, and a clock's, a calendar's or a to-do list's notices that stay until handled.
    private static List<LookKind> LookKinds(string key, string name)
    {
        static LookKind Flash(string kind, string title, string about) => new(kind, title, about, NoticeLevel.Glow, _ => true, s => s.Flash, s => s.Flash);
        static LookKind Stay(string kind, string title, string about) => new(kind, title, about, NoticeLevel.Persistent, _ => true, s => s.Stay, s => s.Stay);
        if (ProgramSource(key))
            return [Flash("flash", Loc.T("闪动", "Flash"), Loc.T("用 --level flash 或不指定等级发送时，提示一次。", "Sent with --level flash or no level; shown once.")),
                Stay("stay", Loc.T("常驻", "Stay"), Loc.T("用 --level persistent 发送，或请求审批、回答时，留在岛上直到处理。", "Sent with --level persistent, or asking for an approval or an answer; stays until handled."))];
        bool chat = key.StartsWith("flash:", StringComparison.Ordinal) || NoticeGlyphs.App(key, name) is NoticeGlyph.Chat;
        List<LookKind> kinds = [chat ? Flash("msg", Loc.T("消息", "Messages"), Loc.T("收到新消息时，提示一次后恢复原样。", "When a new message arrives; shown once."))
            : Flash("note", Loc.T("通知", "Notices"), Loc.T("收到通知时，提示一次后恢复原样。", "When a notice arrives; shown once."))];
        // QQ's calls are not read.
        if (key is WeChatRows.AppKey or DingTalkPopups.AppKey or FeishuBanners.AppKey)
            kinds.Add(new("call", Loc.T("来电", "Calls"), Loc.T("来电时，留在岛上直到接听、挂断或展开面板。", "When a call comes in; stays until answered, declined or the panel is opened."),
                NoticeLevel.Persistent, s => s.NoticeRule(key) is { ReadContent: true, Calls: true }, s => s.ForCall(), s => s.Call ??= s.Stay.Copy()));
        if (WindowsId(key) is { } appId && NoticeTimeSources.ForApp(appId) is { } source)
            kinds.Add(source.Role switch
            {
                NoticeTimeRole.Clock => Stay("alarm", Loc.T("闹钟与计时器", "Alarms and timers"), Loc.T("闹钟响铃或计时器结束时，留在岛上直到处理。", "When an alarm rings or a timer ends; stays until handled.")),
                NoticeTimeRole.Reminders => Stay("remind", Loc.T("提醒", "Reminders"), Loc.T("提醒到时，留在岛上直到处理。", "When a reminder is due; stays until handled.")),
                _ => Stay("remind", Loc.T("日程提醒", "Event reminders"), Loc.T("日程开始前，留在岛上直到处理。", "Before an event starts; stays until handled."))
            });
        return kinds;
    }

    // What to turn on in a common app, in the words of its own settings: QQ and Telegram until their first notice arrives, DingTalk
    // while its flash is what tells of a message, Feishu for the way chosen.
    private IEnumerable<(string Title, string[] Steps, Func<bool> Shown)> TurnOnSteps(string key)
    {
        if (key == NoticeKeys.Windows("QQ"))
            yield return (Loc.T("在 QQ 中改用 Windows 通知", "Switch QQ to Windows notifications"),
                [Loc.T("打开 QQ 的“设置”，进入“消息通知”。", "Open QQ's Settings and go to “消息通知” (message notifications)."),
                 Loc.T("在“桌面弹窗提醒”中，把“通知类型”改为“Windows通知”，并打开“通知显示消息详情”。", "Under “桌面弹窗提醒” (desktop popups), set “通知类型” (notification type) to “Windows通知” (Windows notifications) and turn on “通知显示消息详情” (show message details)."),
                 Loc.T("在下面打开想要提醒的消息，例如“好友消息”“群聊消息”。", "Below, turn on the messages you want to be told of, such as “好友消息” (friends' messages) and “群聊消息” (group messages).")], () => KnownSource(key) is null);
        else if (WindowsId(key) is { } appId && TelegramApp.Is(appId))
            yield return (Loc.T("在 Telegram 中改用 Windows 通知", "Switch Telegram to Windows notifications"),
                [Loc.T("打开 Telegram 的“设置”，进入“通知与声音”。", "Open Telegram's Settings and go to “Notifications and Sounds”."),
                 Loc.T("向下滚动到“系统整合”，打开“使用 Windows 原生通知”。它默认关闭，此时 Telegram 只显示自己的弹窗，BrimDeck 收不到消息。", "Scroll down to “System integration” and turn on “Use Windows notifications”. It is off by default: Telegram then only shows popups of its own, and BrimDeck receives nothing."),
                 Loc.T("回到这一页顶部，确认“桌面通知”已打开，“名称”和“文本”已勾选。不勾选“文本”时，不显示消息内容。", "Back at the top of the page, check that “Desktop notifications” is on and “Name” and “Text” are ticked. Without “Text”, the message's content is not shown.")], () => KnownSource(key) is null);
        else if (key == DingTalkPopups.AppKey)
            yield return (Loc.T("在钉钉中打开任务栏图标闪动", "Turn on the taskbar icon blink in DingTalk"),
                [Loc.T("点击钉钉左上角的头像和名字，在弹出的菜单中选择“设置”。", "In DingTalk, click your avatar and name at the top left, then choose “Settings” in the menu."),
                 Loc.T("进入“新消息通知”，勾选“消息任务栏图标闪动”。", "Go to “Notifications” and select “Message taskbar icon blinks”.")], () => !ReadsContent(key));
        else if (key == FeishuBanners.AppKey)
        {
            string open = Loc.T("单击飞书左上角的头像，选择“设置”，进入“通知”。", "In Feishu, click your avatar at the top left, choose “Settings”, then “Notifications”.");
            yield return (Loc.T("在飞书中打开新消息通知", "Turn on message notifications in Feishu"), [open, Loc.T("勾选“新消息通知”。", "Select “Message notifications”.")], () => !ReadsContent(key));
            yield return (Loc.T("在飞书中打开横幅消息通知", "Turn on banner notifications in Feishu"), [open, Loc.T("勾选“新消息通知”和“横幅消息通知”，并选择“显示消息详情”。", "Select “Message notifications” and “Banner notification”, and choose “Show message details”.")], () => ReadsContent(key));
        }
    }

    // ---- Choosing sources to set apart ----
    // The running programs the window lists. The rendering of this page for checking puts its own in its place.
    internal Func<IReadOnlyList<(string AppId, string Name, string Path)>> RunningSenders = () => [.. NoticeSenderIds.Running().Select(sender => (sender.AppId, sender.Name, sender.Path))];

    private sealed record PickItem(string Key, string Name, string Shown, string Detail, string? Icon);
    private sealed record PickGroup(string Title, string None, IReadOnlyList<PickItem> Items);

    // The applications that have sent notices, latest first, each with when and the title of its last notice, so that the sender
    // itself is listed and can be told apart; then the running programs by the id their notices are most likely sent under.
    private void PickNoticeApps() => PickSources(Loc.T("添加应用", "Add apps"), AppPicker);
    private TextBox AppPicker(StackPanel body, Window? owner)
    {
        var sent = KnownSources.Where(app => NoticeKeys.OnAppList(app.Key) && !IsCommonApp(app.Key)).OrderByDescending(app => app.LastSeen).ToList(); var keys = sent.Select(app => app.Key).ToHashSet(StringComparer.Ordinal);
        // A running program that has sent notices is listed once, among those.
        List<PickItem> Running(IReadOnlyList<(string AppId, string Name, string Path)> senders) => senders.Select(sender => (Key: NoticeKeys.Windows(sender.AppId), sender.Name, sender.Path)).Where(sender => !keys.Contains(sender.Key) && !IsCommonApp(sender.Key)).DistinctBy(sender => sender.Key)
            .Select(sender => new PickItem(sender.Key, sender.Name, sender.Name, Path.GetFileName(sender.Path), sender.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? "exe:" + sender.Path : null)).ToList();
        return SourcePicker(body, owner, Loc.T("搜索应用", "Search apps"), Loc.T("添加", "Add"), Loc.T("已添加", "Added"),
            [new(Loc.T("最近发送过通知", "Sent notices lately"), Loc.T("通知开启以来，还没有其他应用发送过通知。", "No other app has sent a notice since notices were turned on."), SentItems(sent, app => app.Name)),
             new(Loc.T("正在运行的应用", "Running apps"), Loc.T("正在查找…", "Looking…"), [])], browse: true,
            async () => { var ask = RunningSenders; return new(Loc.T("正在运行的应用", "Running apps"), Loc.T("没有可添加的应用", "No apps to add"), Running(await ShellAppIcon.RunOnStaAsync(ask) ?? [])); });
    }
    // The programs that have sent through brim; a coding agent's hook is not one of them.
    private void PickPrograms() => PickSources(Loc.T("管理来源", "Manage sources"), ProgramPicker);
    private TextBox ProgramPicker(StackPanel body, Window? owner) => SourcePicker(body, owner, Loc.T("搜索来源", "Search sources"), Loc.T("选出", "Choose"), Loc.T("已选出", "Chosen"),
        [new(Loc.T("发来过提示的来源", "Sources that have sent notices"), Loc.T("还没有程序用 brim 发来提示。程序用 brim 发来提示后，才会出现在这里。", "No program has sent a notice through brim yet. A program shows here once it has."),
            SentItems(KnownSources.Where(app => ProgramSource(app.Key) && !AgentSource(app.Key)).OrderByDescending(app => app.LastSeen), app => ProgramName(app.Key, app.Name)))], browse: false);

    private List<PickItem> SentItems(IEnumerable<NoticeKnownApp> sources, Func<NoticeKnownApp, string> name)
    {
        // The words of each source's latest notice still in the history: its title, else the first line of its body (codes hidden).
        var words = new Dictionary<string, string>(StringComparer.Ordinal); var now = DateTimeOffset.UtcNow;
        foreach (var notice in (Center?.Hub.Notices ?? []).OrderByDescending(notice => notice.CreatedAt))
        {
            if (words.ContainsKey(notice.AppKey)) continue;
            var (title, summary) = NoticeText.Presented(notice, CodeMask.Dots);
            if ((notice.Title.Length > 0 ? title : summary).Split('\n')[0].Trim() is { Length: > 0 } said) words[notice.AppKey] = said;
        }
        return [.. sources.Select(app => new PickItem(app.Key, app.Name, name(app), NoticeText.Relative(app.LastSeen, now) + (words.TryGetValue(app.Key, out var said) ? " · " + said : ""), app.IconRef))];
    }

    private void PickSources(string title, Func<StackPanel, Window?, TextBox> fill)
    {
        var shell = SyncDialog(title, 480);
        var search = fill(shell.Body, shell.Window);
        shell.Window.Loaded += (_, _) => search.Focus();
        shell.Window.ShowModal(); RefreshRows();
    }

    // The window's content: a field that filters by name, the groups, and under them the way to a program that is in neither. A choice
    // lists the source, or takes it off again, and the window stays open for the next one. One taken off by mistake keeps its settings
    // when it is chosen again. last: reads the last group, which takes a while.
    private TextBox SourcePicker(StackPanel body, Window? owner, string hint, string add, string added, IReadOnlyList<PickGroup> groups, bool browse, Func<Task<PickGroup>>? last = null)
    {
        var field = SearchField(hint, out var search); body.Children.Add(field);
        var list = new StackPanel { Margin = new Thickness(0, 0, 4, 0) }; var removed = new Dictionary<string, NoticeAppRule>(StringComparer.Ordinal);
        body.Children.Add(new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = list, Height = 320, Margin = new Thickness(0, 10, 0, 0), Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var said = TextLine("", 12, _palette.Negative); said.TextWrapping = TextWrapping.Wrap; said.Margin = new Thickness(0, 10, 0, 0); said.Visibility = Visibility.Collapsed; AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite); body.Children.Add(said);
        void Say(string text) { said.Text = text; said.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
        bool List(string key, string name)
        {
            if (NoticeSourceRules.Full(S, key)) { Say(NoticeSourceRules.FullText); return false; }
            Change(s => { if (s.NoticeRule(key) is null) s.NoticeApps.Add(removed.Remove(key, out var kept) ? kept : new NoticeAppRule { Key = key, Name = name }); });
            return true;
        }
        FrameworkElement Item(PickItem item)
        {
            var icon = Center is { } center ? NoticeAppIcon(item.Name, item.Icon ?? AppBrandIcons.Fallback(item.Key), 22, center) : NoticeLetter.Plate(item.Name, 22, (Color)ColorConverter.ConvertFromString(_palette.Accent)); icon.Margin = new Thickness(0, 0, 10, 0); icon.VerticalAlignment = VerticalAlignment.Center;
            var name = TextLine(item.Shown, 13); name.TextTrimming = TextTrimming.CharacterEllipsis;
            var detail = TextLine(item.Detail, 12, TextTertiary); detail.TextTrimming = TextTrimming.CharacterEllipsis; detail.Margin = new Thickness(0, 1, 0, 0);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(name); if (item.Detail.Length > 0) words.Children.Add(detail);
            var state = TextLine("", 12, TextTertiary); state.VerticalAlignment = VerticalAlignment.Center; var tick = Stroke("M 2,6.5 L 5,9.5 L 10.5,3.5", 13, 13, _palette.Link); tick.StrokeThickness = 1.6; tick.Margin = new Thickness(0, 0, 4, 0);
            var end = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) }; end.Children.Add(tick); end.Children.Add(state);
            var line = new DockPanel { MinHeight = 34 }; DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(end, Dock.Right); line.Children.Add(icon); line.Children.Add(end); line.Children.Add(words);
            var button = new Button { Style = (Style)FindResource("SettingsHit"), Content = line, ToolTip = item.Detail.Length > 0 ? item.Shown + "\n" + item.Detail : item.Shown };
            void Show()
            {
                bool on = S.NoticeRule(item.Key) is not null; tick.Visibility = on ? Visibility.Visible : Visibility.Collapsed; state.Text = on ? added : add; state.Foreground = UI.Brush(on ? _palette.Link : TextTertiary);
                AutomationProperties.SetName(button, item.Shown + " · " + state.Text);
            }
            button.Click += (_, _) =>
            {
                Say("");
                if (S.NoticeRule(item.Key) is { } listed) { removed[item.Key] = listed.Copy(); Change(s => s.NoticeApps.RemoveAll(rule => rule.Key == item.Key)); } else List(item.Key, item.Name);
                Show();
            };
            Show(); return button;
        }
        void Note(string text) { var none = TextLine(text, 12.5, TextSecondary); none.TextWrapping = TextWrapping.Wrap; none.Margin = new Thickness(11, 6, 11, 8); list.Children.Add(none); }
        int filled = 0;
        void Fill()
        {
            int fill = ++filled; using var fonts = OwnFonts(); list.Children.Clear(); string filter = search.Text.Trim(); bool any = false;
            foreach (var group in groups)
            {
                var found = group.Items.Where(item => filter.Length == 0 || item.Shown.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || item.Detail.Contains(filter, StringComparison.CurrentCultureIgnoreCase)).ToList();
                if (found.Count == 0 && filter.Length > 0) continue;
                any = true; var heading = TextLine(group.Title, 12, TextTertiary); heading.Margin = new Thickness(11, list.Children.Count == 0 ? 2 : 12, 0, 4); list.Children.Add(heading);
                var place = new StackPanel(); list.Children.Add(place); Gradually(found, 8, item => place.Children.Add(Item(item)), () => fill == filled && PresentationSource.FromVisual(list) is not null);
                if (found.Count == 0) Note(group.None);
            }
            if (!any) Note(Loc.T($"没有找到“{filter}”。", $"Nothing called “{filter}”."));
        }
        search.TextChanged += (_, _) => Fill(); Fill();
        if (last is not null) _ = Complete();
        async Task Complete() { var read = await last(); groups = [.. groups.SkipLast(1), read]; Fill(); }
        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        var done = ActionButton(Loc.T("完成", "Done"), () => owner?.Close(), true); done.MinWidth = 84; done.Padding = new Thickness(14, 6, 14, 6); DockPanel.SetDock(done, Dock.Right); foot.Children.Add(done);
        if (browse)
        {
            var file = ActionButton(Loc.T("浏览可执行文件…", "Browse for an executable…"), async () =>
            {
                Say("");
                if (BrowseExecutable(Loc.T("选择要添加的应用", "Choose an app to add"), owner) is not { } path) return;
                if (await Task.Run(() => NoticeSenderIds.ForExecutableAsync(path)) is not { } chosen)
                { Say(Loc.T("无法确定这个程序发送通知时使用的应用标识。请在它发送过通知后，从“最近发送过通知”中添加。", "The app id this program sends notices under could not be found. Add it from “Sent notices lately” once it has sent a notice.")); return; }
                string key = NoticeKeys.Windows(chosen.AppId); if (!IsCommonApp(key) && !List(key, chosen.Name)) return;
                Fill();
                Toast(Loc.T($"已添加“{chosen.Name}”", $"{chosen.Name} added"));
            });
            file.Style = (Style)FindResource("SettingsOutlineButton"); file.HorizontalAlignment = HorizontalAlignment.Left; foot.Children.Add(file);
        }
        else foot.LastChildFill = false;
        body.Children.Add(foot);
        return search;
    }

    // ---- The command line ----
    private bool _brimAdded, _brimAdding;
    private string _brimProblem = "";

    private SectionSpec CommandLineSection()
    {
        return new()
        {
            Id = "dev", Title = Loc.T("命令行", "Command line"), Words = ["brim", "开发者", "脚本", "程序", "CLI", "WSL", "Linux", "命令行与程序", "script", "developer"],
            Help = () => Loc.T("BrimDeck 自带命令行工具 brim。自己写的脚本或程序可以用它把提示发到岛上，例如编译完成、备份结束时提醒你。通常无需使用。",
                "BrimDeck comes with a command line tool, brim. Scripts and programs of your own can use it to show notices on the island, such as when a build or a backup finishes. It is not needed otherwise."),
            Rows =
            [
                // brim.exe, the command line; a copy without it (an older folder) has the notice helper in its place.
                ButtonRow("cliPath", Loc.T("命令行工具 brim", "The brim command line tool"),
                    new RowButton(Loc.T("使用说明", "Documentation"), () => UI.OpenUrl(Updates.GitHubUpdates.RepositoryUrl + Loc.T("/blob/main/docs/zh-CN/notices.md#brim-命令", "/blob/main/docs/en-US/notices.md#the-brim-command")), Plain: true),
                    new RowButton(Loc.T("复制路径", "Copy path"), () => Copied(s_noticeFacts?.Brim == false ? WslNoticeBridge.HelperPath : BrimCommand.File, Loc.T("已复制命令行工具的路径", "The tool's path is copied")))).Words("PATH", "环境变量", "找不到 brim", "复制命令行路径", "environment variables").Message(BrimMessage),
                ButtonRow("cliApps", Loc.T("单独设置某个来源", "Set a source apart"), new RowButton(Loc.T("管理来源", "Manage sources"), PickPrograms)).Words("脚本来源", "程序来源", "管理来源")
                    .Body(ProgramsTable, () => string.Join('|', ListedPrograms().Select(source => source.Key + source.Name))),
                new RowSpec("wslNotice", Loc.T("接收 WSL 中的提示", "Receive notices from WSL"))
                {
                    Value = Bind(s => s.NoticeWslDistros, (s, names) => s.NoticeWslDistros = [.. names]), OptionText = names => ((List<string>)names!).Count == 0 ? Loc.T("都不接收", "None") : string.Join(Loc.T("、", ", "), (List<string>)names),
                    Control = _ => new(new Border(), () => { })
                }.Words("Linux 通知", "notify-send", "Ubuntu", "WSL 发行版").Body(WslList, () => s_noticeFacts is { } facts ? string.Join('|', facts.Distros) : null, follows: true)
                    .Help(Loc.T("开启后，该发行版中的程序可以用命令行工具和 notify-send 在岛上提示。BrimDeck 不会为此启动发行版。发行版中你的程序全部结束 5 分钟后，接收程序自行退出，不妨碍 WSL 停止发行版。",
                        "Once on, programs in the distribution can show notices with the command line tool and notify-send. BrimDeck never starts a distribution for this; 5 minutes after the last of your programs there ended, the receiving agent ends by itself, so WSL can stop the distribution.")),
                // What brim notify list and remove may reach (NoticeEntries): without this, the notices the command line sent only.
                SwitchRow("cliAccess", Loc.T("允许命令行读取和删除所有通知", "Let the command line list and remove all notices"), Bind(s => s.NoticeCommandAccess, (s, on) => s.NoticeCommandAccess = on), () => Confirm(Loc.T("允许命令行读取和删除所有通知", "Let the command line list and remove all notices"),
                        Loc.T("开启后，本机的任何程序都可以通过命令行读取和删除 BrimDeck 收到的全部通知，包括微信、QQ 等应用的消息内容。\n\n删除 Windows 应用的通知时，Windows 通知中心里的也会删除。",
                            "Any program on this PC can then list and remove every notice BrimDeck receives through the command line, the messages of WeChat, QQ and other apps included.\n\nRemoving a Windows app's notice also removes it from Windows' notification center."), Loc.T("开启", "Turn on"), danger: false))
                    .Refresh(DeckRefresh.None).Words("命令行权限", "隐私", "brim notify list").Help(Loc.T("关闭时，命令行只能读取和删除它自己发来的提示。", "When off, the command line lists and removes only the notices it sent."))
                    .Note(Loc.T("开启后，本机的任何程序都可以读取和删除 BrimDeck 收到的全部通知。", "When on, any program on this PC can read and remove every notice BrimDeck receives."))
            ]
        };
    }
    private void Copied(string text, string said) => Toast(NoticeCenter.Copy(text) ? said : Loc.T("复制失败", "Copying failed"));

    // The local channel failing, else that brim is not found in a terminal, with the button that sets it right for the current user
    // and how to do the same by hand.
    private RowMessage? BrimMessage()
    {
        if (Center?.PipeError is { } error) return new(Loc.T($"本地通道不可用：{error.TrimEnd('。', '.')}。命令行暂时无法发送提示，请重新启动 BrimDeck。", $"The local channel is unavailable: {error.TrimEnd('.')}. The command line cannot send notices for now; restart BrimDeck."), MessageKind.Bad);
        (string, Action) copy = (Loc.T("复制目录", "Copy folder"), () => Copied(BrimCommand.Folder, Loc.T("已复制 BrimDeck 的目录", "BrimDeck's folder is copied"))), hand = (Loc.T("手动添加的方法", "How to add it by hand"), AddToPathByHand);
        if (_brimProblem.Length > 0) return new(_brimProblem, MessageKind.Bad, copy, hand);
        if (_brimAdded) return new(Loc.T("已加入 PATH，重新打开终端后生效。", "Added to PATH. Open a new terminal to use it."), MessageKind.Good);
        if (_brimAdding) return new(Loc.T("正在加入 PATH…", "Adding to PATH…"));
        if (s_noticeFacts?.Found != false) return null;
        return new(Loc.T("brim 命令未加入 PATH，终端、脚本和 AI 工具的 Hooks 找不到它。", "brim is not on PATH, so terminals, scripts and the hooks of AI tools do not find it."), MessageKind.Caution, (Loc.T("加入 PATH", "Add to PATH"), async () =>
        {
            _brimAdding = true; RefreshRows();
            string? failed = await Task.Run(BrimAddToPath); _brimAdding = false; _brimAdded = failed is null;
            _brimProblem = failed is null ? "" : Loc.T("无法修改 PATH：", "PATH could not be changed: ") + failed.TrimEnd('.', '。', ' ') + Loc.T("。请手动添加。", ". Add it by hand.");
            RefreshRows();
        }), copy, hand);
    }
    private void AddToPathByHand()
    {
        var shell = SyncDialog(Loc.T("手动加入 PATH", "Add to PATH by hand"), 460);
        shell.Body.Children.Add(SyncSteps(Loc.T("在开始菜单搜索“环境变量”，打开“编辑账户的环境变量”。", "Search the Start menu for “environment variables” and open “Edit environment variables for your account”."),
            Loc.T("在“用户变量”中选中 Path，单击“编辑”，再单击“新建”，填入下面的目录。", "Select Path under “User variables”, choose Edit, then New, and enter the folder below."), Loc.T("确定后重新打开终端。", "Confirm, and open a new terminal.")));
        var folder = TextLine(BrimCommand.Folder, 12.5); folder.TextWrapping = TextWrapping.Wrap; folder.VerticalAlignment = VerticalAlignment.Center;
        var copy = ActionButton(Loc.T("复制目录", "Copy folder"), () => { }); copy.Style = (Style)FindResource("SettingsOutlineButton"); copy.Margin = new Thickness(12, 0, 0, 0); copy.VerticalAlignment = VerticalAlignment.Center;
        copy.Click += (_, _) => copy.Content = NoticeCenter.Copy(BrimCommand.Folder) ? Loc.T("已复制", "Copied") : Loc.T("复制失败", "Copy failed");
        var line = new DockPanel(); DockPanel.SetDock(copy, Dock.Right); line.Children.Add(copy); line.Children.Add(folder);
        shell.Body.Children.Add(new Border { Child = line, Background = UI.Brush(Inset), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 9, 9), Margin = new Thickness(0, 14, 0, 0) });
        shell.Window.ShowModal();
    }

    private FrameworkElement ProgramsTable()
    {
        var sources = ListedPrograms(); if (sources.Count > 0) return SourceTable(sources, banners: false);
        var none = TextLine(Loc.T("程序第一次用 brim 发来提示后，才能在“管理来源”中选出它，单独关闭岛上提示或接收。没有选出的来源默认都会接收。",
            "Once a program has sent its first notice through brim, it can be chosen in Manage sources and kept off the island or not received. The sources not chosen are all received."), 12, TextSecondary);
        none.TextWrapping = TextWrapping.Wrap; none.LineHeight = 18; none.Margin = new Thickness(0, 0, 0, 3); return none;
    }

    // One switch for each distribution; none on by default.
    private FrameworkElement WslList()
    {
        var names = s_noticeFacts?.Distros ?? []; var list = new StackPanel();
        if (names.Count == 0) { list.Children.Add(TextLine(s_noticeFacts is null ? Loc.T("正在检测 WSL 发行版…", "Looking for WSL distributions…") : Loc.T("未检测到 WSL 发行版", "No WSL distribution was found"), 12, TextSecondary)); return list; }
        foreach (var name in names)
        {
            bool On() => S.NoticeWslDistros.Contains(name, StringComparer.OrdinalIgnoreCase);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }; var title = TextLine(name, 14); title.TextTrimming = TextTrimming.CharacterEllipsis; labels.Children.Add(title);
            var state = StateLine(() => On() && Center is { } center ? WslStatus(center, name) : (NoteDot.Waiting, "")); state.Margin = new Thickness(0, 1, 0, 0); labels.Children.Add(state);
            var toggle = TableSwitch(Loc.T("接收 WSL 中的提示", "Receive notices from WSL") + " · " + name, On, null, on =>
            {
                List<string> next = [.. S.NoticeWslDistros.Where(known => !string.Equals(known, name, StringComparison.OrdinalIgnoreCase))]; if (on) next.Add(name);
                SetRow(_rows["wslNotice"], next);
            });
            toggle.HorizontalAlignment = HorizontalAlignment.Right; DockPanel.SetDock(toggle, Dock.Right);
            var line = new DockPanel { MinHeight = 46 }; line.Children.Add(toggle); line.Children.Add(labels);
            list.Children.Add(new Border { Child = line, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, name == names[^1] ? 0 : 1) });
        }
        return list;
    }

    private static (NoteDot, string) WslStatus(NoticeCenter center, string name)
    {
        if (!center.WslStates.TryGetValue(name, out var state)) return (NoteDot.Waiting, "");
        // The agent ended by itself; said apart from the states below, which are the agent's own.
        if (state.State == WslAgentState.Idle)
            return (NoteDot.Waiting, Loc.T("发行版中已没有你的程序在运行，接收程序已退出；发行版下次运行时自动接入", "Nothing of yours runs there any more, so the agent ended; it connects again the next time the distribution runs"));
        var (dot, text) = state.State switch
        {
            WslAgentState.NotRunning => (NoteDot.Waiting, Loc.T("发行版未运行，运行后自动接入", "The distribution is not running; it connects once it runs")),
            WslAgentState.NotPackaged => (NoteDot.Problem, state.Detail.Length > 0 ? Loc.T($"此版本没有附带适用于该发行版（{state.Detail}）的接收程序", $"This build has no agent for this distribution ({state.Detail})") : Loc.T("此版本没有附带 WSL 接收程序", "This build has no WSL agent")),
            WslAgentState.Unsupported => (NoteDot.Problem, Loc.T($"该发行版的处理器架构或 C 库（{state.Detail}）没有可用的接收程序", $"No agent runs on this distribution's processor or C library ({state.Detail})")),
            WslAgentState.Installing => (NoteDot.Caution, Loc.T("正在安装接收程序…", "Installing the agent…")),
            WslAgentState.Starting => (NoteDot.Caution, Loc.T("正在启动…", "Starting…")),
            WslAgentState.Server or WslAgentState.Monitor => (NoteDot.Good, Loc.T("正在接收", "Receiving")),
            WslAgentState.MonitorDenied => (NoteDot.Problem, Loc.T("已有通知服务，且总线不允许监视；命令行工具仍可用", "Another notification service runs and the bus does not allow watching it; the command line tool still works")),
            WslAgentState.NoBus => (NoteDot.Problem, Loc.T("没有可用的会话总线；命令行工具仍可用", "No session bus is available; the command line tool still works")),
            WslAgentState.Failed => (NoteDot.Problem, Loc.T("连接失败，稍后重试", "Connection failed; trying again later") + (state.Detail.Length > 0 ? Loc.T("（", " (") + state.Detail + Loc.T("）", ")") : "")),
            _ => (NoteDot.Waiting, "")
        };
        return !state.Conflict ? (dot, text) : (NoteDot.Caution, text + Loc.T("。~/.local/bin 中已有你自己的同名文件，未改动它", ". A file of your own of the same name in ~/.local/bin was left as it is"));
    }
}
