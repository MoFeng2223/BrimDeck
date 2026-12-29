using BrimDeck.Core;

namespace BrimDeck;

// "AI 用量": the columns whose quotas are shown (SettingsQuotas), the accounts, the quota rings, the reminder and the statistics. Each
// column and each account has a page below (SettingsAccounts.Pages.cs), and so have the model prices (SettingsPricing.cs).
public sealed partial class SettingsWindow
{
    // What is written beside each collapsed ring, or in its place without rings.
    private sealed record RingWords(bool Name = false, bool Label = false, bool Figure = false, bool Reset = false)
    {
        public int Count => (Name ? 1 : 0) + (Label ? 1 : 0) + (Figure ? 1 : 0) + (Reset ? 1 : 0);
    }

    private PageSpec UsagePage()
    {
        var usage = Loc.T("AI 用量", "AI usage");
        string words = Loc.T("环旁文字", "Beside the rings"), plain = Loc.T("显示文字", "Words shown");
        // Every source by its name: one not added yet is found with the page and the list it is added to.
        string[] sources = [.. ProviderCatalog.Sources.Select(AppPresets.Name)]; _alsoFound.Add(FindableApps);
        // Without rings the words are all the row shows: leaving the rings with none chosen writes the name and the figure, and the
        // last one on stays on.
        static void KeepWords(DeckSettings s) { if (!s.ShowsQuotaRings && !s.QuotaRingNames && !s.QuotaRingLabels && !s.QuotaRingFigures && !s.QuotaRingResets) s.QuotaRingNames = s.QuotaRingFigures = true; }
        return new()
        {
            Id = SettingsPage.Usage, Title = usage, Group = FeaturesGroup, Icon = "M8 2A6 6 0 1 1 2 8M8 2V8H14", Feature = SettingsPage.Usage,
            Words = ["配额", "额度", "用量", "Token", "费用", .. sources, "配额与统计", "quota", "quotas and usage", "cost"],
            Keeps = Loc.T("恢复默认不会移除你添加的应用和账户，也不会退出登录。", "The apps and accounts you added stay, and so do their sign-ins."),
            Entered = EnterUsage, Left = LeaveUsage,
            Subs = [AccountsPage(), PricesPage()],
            MakeSub = UsageSub, MadeSubs = UsageSubs, SubsListed = true,
            Sections =
            [
                new()
                {
                    Id = "apps", Title = Loc.T("应用", "Apps"),
                    Words = [.. sources, "添加账户", "添加账号", "API 密钥", "低峰颜色", "目标金额", "目标余额", "站点地址", "登录", "添加应用",
                        "target", "API key", "sign in", "account", "add app"],
                    Help = () => Loc.T($"每个应用是面板中的一列，最多同时显示 {AppPresets.MaximumColumns} 列。单击一行，可以设置它的额度来源、颜色和低峰时间。\n已显示 {AppPresets.MaximumColumns} 列时，新添加的应用默认不显示。",
                        $"Each app is a column of the panel; up to {AppPresets.MaximumColumns} are shown at once. Click one to set its quota source, colors and off-peak time.\nWith {AppPresets.MaximumColumns} shown, a new app is added switched off."),
                    // A new app opens its page, whose settings cannot be used while the feature is off.
                    Action = () => WhileOn(SettingsPage.Usage, AddAppButton()),
                    Rows =
                    [
                        AppListRow(),
                        OpenRow("accounts", AccountsTitle, () => new(SettingsPage.Usage, "apps", AccountsSub), () => KeptAccounts.Count() is var count and > 0 ? Loc.T($"{count} 个", count.ToString()) : "")
                            .Words("账号", "登录", "密钥", "多个账户", "重命名", "account", "sign in", "API key", "rename")
                            .Help(Loc.T("通过登录或填写信息添加的账户。自动读取的应用不需要添加账户。", "The accounts added by signing in or entering details. Apps read automatically need none."))
                    ]
                },
                new()
                {
                    Id = "ring", Title = Loc.T("配额环", "Quota rings"), Words = ["圆环", "两个孔", "余量", "剩余", "配额显示", "rings", "quota display"],
                    Rows =
                    [
                        NeedsBar(ChoiceRow("ringStyle", Loc.T("环的样式", "Ring style"), [(QuotaRingStyle.Single, Loc.T("单环", "Single")), (QuotaRingStyle.Nested, Loc.T("多环", "Nested")), (QuotaRingStyle.None, Loc.T("不显示环", "None"))],
                            s => s.QuotaRingStyle, (s, v) => { s.QuotaRingStyle = v; KeepWords(s); }), CompactPart.Rings).Demo("ring").Words("圆环", "两个孔", "5 小时", "每周")
                            .Help(Loc.T("单环：每个应用一个环，默认显示已用比例最高的一项额度。\n多环：每个应用最多三个环，分别显示不同的额度。\n不显示环：只写出下方所选的文字。\n各环显示哪项额度，在上方单击该应用后设置。",
                                "Single: one ring per app, showing its most used quota by default.\nNested: up to three rings per app, each showing a different quota.\nNone: only the words chosen below are written.\nWhich quota each ring shows is set on the app's own page, above.")),
                        ChoiceRow("ringLeft", Loc.T("显示已用或剩余", "Used or left"), [(false, Loc.T("已用额度", "Used")), (true, Loc.T("剩余额度", "Left"))], s => s.QuotaRingRemaining, (s, v) => s.QuotaRingRemaining = v)
                            .Demo("left").Words("余量", "还剩多少", "百分比", "remaining", "percentage")
                            .Help(Loc.T("配额环、展开面板的进度条和百分比、积分等计数、配额提醒都按这里显示；余额、扣费等金额不受影响。",
                                "The quota rings, the panel's bars and percentages, credit counts and the quota reminder all follow it. Amounts such as balances and spending stay as they are.")),
                        NeedsBar(SwitchRow("ringLetters", Loc.T("环内显示首字母", "Letter in the rings"), s => s.QuotaRingLetters, (s, v) => s.QuotaRingLetters = v), CompactPart.Rings)
                            .Need(s => s.ShowsQuotaRings, "ringStyle", Loc.T("选择“[不显示环]”时没有位置显示首字母", "Without [rings] there is no place for the letter"))
                            .Help(Loc.T("在配额环中间显示应用名称的首字母，以该应用的“显示名称”为准。", "Shows the first letter of the app's display name inside its ring.")),
                        NeedsBar(new RowSpec("ringWords", words)
                        {
                            Value = Bind(s => new RingWords(s.QuotaRingNames, s.QuotaRingLabels, s.QuotaRingFigures, s.QuotaRingResets),
                                (s, v) => { (s.QuotaRingNames, s.QuotaRingLabels, s.QuotaRingFigures, s.QuotaRingResets) = (v.Name, v.Label, v.Figure, v.Reset); KeepWords(s); }),
                            OptionText = now => now is RingWords { Count: > 0 } chosen ? Loc.T($"{chosen.Count} 项", $"{chosen.Count} chosen") : Loc.T("都不显示", "None"),
                            OptionWords = [Loc.T("名称", "Name"), Loc.T("额度说明", "Quota label"), Loc.T("数值", "Figure"), Loc.T("重置时间", "Reset time")],
                            Control = row => Ticks(words, () => [("name", Loc.T("名称", "Name")), ("label", Loc.T("额度说明", "Quota label")), ("figure", Loc.T("数值", "Figure")), ("reset", Loc.T("重置时间", "Reset time"))],
                                part => (RingWords)ValueOf(row)! is var now && part switch { "name" => now.Name, "label" => now.Label, "figure" => now.Figure, _ => now.Reset },
                                (part, on) =>
                                {
                                    var now = (RingWords)ValueOf(row)!;
                                    var next = part switch { "name" => now with { Name = on }, "label" => now with { Label = on }, "figure" => now with { Figure = on }, _ => now with { Reset = on } };
                                    if (next.Count == 0 && !S.ShowsQuotaRings) RefreshRows(); else SetRow(row, next);
                                })
                        }.Default(s => s.ShowsQuotaRings ? new RingWords() : new RingWords(Name: true, Figure: true)), CompactPart.Rings).Named(() => S.ShowsQuotaRings ? words : plain).Words("显示文字", "words shown")
                    ]
                },
                new()
                {
                    Id = "alerts", Title = Loc.T("提醒", "Reminder"),
                    Rows =
                    [
                        // A rise sends a notice (QuotaNotices).
                        SwitchRow("quotaAlerts", Loc.T("额度快用完时提醒", "Remind when a quota runs low"), s => s.QuotaAlerts, (s, v) => s.QuotaAlerts = v).Refresh(DeckRefresh.None)
                            .Need(s => Features.IsOn(s, SettingsPage.Notices), InPanel(DeckPage.Notices), Loc.T("[通知]已关闭", "[Notices] are off"))
                            .Words("预警", "告警", "预警和告警提示", "提示", "warning and critical notices")
                            .Help(Loc.T($"某个应用的已用比例升到 {AppPresets.WarningPercent:0}%（预警）或 {AppPresets.CriticalPercent:0}%（告警）时，在岛上显示名称、比例和重置时间，并记入通知页。",
                                $"When an app's used share rises to {AppPresets.WarningPercent:0}% (warning) or {AppPresets.CriticalPercent:0}% (critical), its name, share and reset time show on the island and are kept on the notices page."))
                    ]
                },
                new()
                {
                    Id = "cost", Title = Loc.T("统计", "Statistics"), Words = ["价格", "Token", "数据来源", "price", "data sources"],
                    Rows =
                    [
                        OpenRow("prices", Loc.T("模型价格", "Model prices"), () => new(SettingsPage.Usage, "cost", PricesSub), () => Loc.T("OpenRouter 价格，每天更新", "OpenRouter prices, updated daily"))
                            .Words("单价", "费用不准", "OpenRouter", "模型单价", "更新价格", "搜索模型", "添加模型", "unit price", "update prices", "add model"),
                        SwitchRow("wsl", Loc.T("统计 WSL 中的用量", "Include usage from WSL"), s => s.IncludeWsl, (s, v) => s.IncludeWsl = v).Words("同步 WSL 中的用量统计", "Linux")
                            .Help(Loc.T("读取 WSL 中 Claude Code 和 Codex CLI 的会话记录，计入 Token 用量与费用。读取时会唤醒尚未运行的 WSL。",
                                "Reads the Claude Code and Codex CLI session records inside WSL and counts them in token usage and cost. Reading wakes a WSL distribution that is not running."))
                    ]
                },
                PanelSize(DeckPage.Usage, Loc.T("推荐尺寸和最小宽度按当前显示的列数计算。", "The suggested sizes and the least width follow the number of columns shown."))
            ]
        };
    }

    // An application's quotas as the panel last read them, for what its rows offer.
    private ProviderSnapshot QuotasOf(AppEntry app) => DashboardUsage.Quota(app, _app.Deck?.Snapshots ?? []);

    private void EnterUsage()
    {
        LoginChanged -= LoginsMoved; LoginChanged += LoginsMoved; ReadSignedIn(); ReadKeyEnds();
        foreach (var source in S.Apps.Select(app => app.QuotaSource).Distinct().Where(HasLocalLogins)) ReadLocalLogins(source);
    }
    private void LeaveUsage()
    {
        LoginChanged -= LoginsMoved; _sourceTestCancellation?.Cancel(); TellUnsavedKey();
        _priceTable = null; _priceSearch = null; _priceCount = null; _priceUpdated = _priceNote = null; _priceReading++;
    }

    // A new reading may bring quotas the open page did not offer yet. While a list is open nothing changes under it; its closing calls
    // this again.
    internal void QuotasChanged()
    {
        if (!IsLoaded) return;
        // On another page only the search has the applications' settings, the amounts a source reports among them.
        if (_at.Page != SettingsPage.Usage) { RefreshHits(); return; }
        if (_shownPopups.Count > 0) return;
        RefreshRows(); ReadSignedIn();
    }
}
