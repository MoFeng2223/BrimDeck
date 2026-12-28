using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// The page of one application of the AI usage: its sources and name, its connection (SettingsProviders.cs, SettingsBrowserSignIn.cs,
// SettingsQoder.cs), what its rings and the panel show, its colors and its off-peak time.
public sealed partial class SettingsWindow
{
    // The defaults of an application's own settings.
    private static readonly AppEntry s_newApp = new();
    private static string AppRowId(Guid app, string name) => $"app.{app:N}.{name}";
    // A value of one application. applies: the sources it is for; with another source it stands at its default.
    private static RowValue OfApp<T>(Guid id, Func<AppEntry, T> get, Action<AppEntry, T> set, Func<AppEntry, bool>? applies = null) => new()
    {
        Get = s => s.Entry(id) is { } app && applies?.Invoke(app) != false ? get(app) : get(s_newApp),
        Set = (s, value) => { if (s.Entry(id) is { } app) set(app, (T)value!); }, Default = _ => get(s_newApp)
    };
    private static Func<DeckSettings, bool> WithApp(Guid id, Func<AppEntry, bool> met) => s => s.Entry(id) is { } app && met(app);

    private SubSpec AppPage(AppEntry app)
    {
        var id = app.InstanceId; var (connection, sourceChanged, commit) = ConnectionRows(app);
        return new()
        {
            Id = id.ToString("N"), Title = app.Name, TitleNow = () => S.Entry(id)?.Name ?? app.Name, Section = "apps", SourceChanged = sourceChanged, Commit = commit,
            Sections =
            [
                new() { Id = "source", Rows = SourceRows(app) },
                new() { Id = "connect", Title = Loc.T("连接", "Connection"), Rows = connection, Shown = s => connection.Any(row => row.Shown?.Invoke(s) != false) },
                new() { Id = "display", Title = Loc.T("显示方式", "Display"), Rows = DisplayRows(id) },
                new() { Id = "offpeak", Title = Loc.T("低峰时间", "Off-peak time"), Rows = OffPeakRows(id) },
                new()
                {
                    Id = "remove", Top = () =>
                    {
                        var remove = OutlineButton(Loc.T("移除这个应用", "Remove this app"), () => RemoveUsageApp(id)); remove.HorizontalAlignment = HorizontalAlignment.Left;
                        AutomationProperties.SetAutomationId(remove, "remove-" + id.ToString("N")); return remove;
                    }
                }
            ]
        };
    }

    // ---- Its sources and name ----
    private List<RowSpec> SourceRows(AppEntry app)
    {
        var id = app.InstanceId;
        // The selector keeps the choice, so the row says for the search what is chosen, as the selector words it.
        RowSpec Source(string name, string title, bool quota) => new RowSpec(AppRowId(id, name), title) { Control = _ => { var (button, update) = SourceSelector(app, quota); return new(button, update); } }
            .FoundBy(() => S.Entry(id) is { } now ? [quota ? AppPresets.Name(now.QuotaSource) : ProviderCatalog.UsageName(now.UsageSource)] : []);
        // Which applications there are, what they read and whether they show is the user's own list: it has no default to go back to.
        var shown = SwitchRow(AppRowId(id, "on"), Loc.T("在面板中显示", "Show in the panel"), OfApp(id, a => a.Enabled, (a, v) => a.Enabled = v)).Default(s => s.Entry(id)?.Enabled ?? true)
            .Need(s => s.Entry(id)?.Enabled == true || !s.ShownAppsFull, null, TooManyApps);
        return
        [
            shown,
            Source("src", Loc.T("额度来源", "Quota source"), true).Words("配额来源")
                .Help(Loc.T("额度、余额和重置时间从哪里读取。更换来源后，原来填写的密钥和登录会一并清除。", "Where the quota, the balance and the reset time come from. Changing it also clears the key and the sign-in of the source before.")),
            Source("use", Loc.T("用量来源", "Usage source"), false).Words("统计应用", "usage app")
                .Help(Loc.T("Token 用量、费用和模型明细统计哪个应用。更换额度来源时，这一项不会随之改变。", "The app whose token usage, cost and model details are shown. It does not change with the quota source.")),
            ButtonRow(AppRowId(id, "mismatch"), Loc.T("两个来源不同", "The two sources differ"), new RowButton(Loc.T("改为相同", "Make them the same"), () => Change(s => { if (s.Entry(id) is { } now) now.UsageSource = now.QuotaSource; })))
                .ShowIf(WithApp(id, a => ProviderCatalog.IsUsageSource(a.QuotaSource) && a.QuotaSource != a.UsageSource))
                .Note(Loc.T("额度和用量来自两个应用，请确认这是你想要的。", "The quota and the usage come from two apps. Check that this is what you want.")),
            TextRow(AppRowId(id, "name"), Loc.T("显示名称", "Display name"), OfApp(id, a => a.DisplayName, (a, v) => a.DisplayName = v), Loc.T("与额度来源相同", "Same as the quota source"), 64)
                .DefaultText(Loc.T("与额度来源相同", "Same as the quota source"))
        ];
    }
    private static LinkedText TooManyApps => Loc.T($"最多同时显示 {AppPresets.MaximumShownApps} 个[应用|usageApps]，请先关闭一个", $"Up to {AppPresets.MaximumShownApps} [apps|usageApps] can be shown. Switch one off first.");

    private void RemoveUsageApp(Guid id)
    {
        if (S.Entry(id) is not { } app) return;
        // Removing drops the app's colors and sources with it, so it asks first.
        if (!Confirm(Loc.T("移除应用", "Remove app"), Loc.T($"将从面板移除“{app.Name}”，连同它的颜色和来源设置。", $"This removes {app.Name} from the panel, with its colors and sources."), Loc.T("移除", "Remove"))) return;
        CancelSignIn(id);
        if (S.Entry(id) is not { } last) return;
        int at = S.Apps.IndexOf(last); var kept = last.Copy();
        Go(new(SettingsPage.Usage, "apps"));
        Change(s => s.Apps.RemoveAll(one => one.InstanceId == id));
        // Its key stays while this can be taken back (App.DropLater). A sign-in is ended for good.
        Toast(Loc.T("已移除", "Removed"), ProviderCatalog.HasLogin(app.QuotaSource) ? null : () =>
        {
            if (S.Entry(id) is not null) return;
            if (!S.DroppedKeys.Contains(id)) kept.SecretRevision = Guid.Empty;
            Change(s => { kept.Enabled &= !s.ShownAppsFull; s.Apps.Insert(Math.Clamp(at, 0, s.Apps.Count), kept); });
        });
    }

    // ---- What its rings and the panel show ----
    private static string MetricName(UsageMetric metric) => metric.Kind == MetricKind.Text ? metric.Label : UI.QuotaLabel(new Quota(metric.Label, 0, null, metric.Window));
    // A chosen quota the source does not report now stays listed, so the choice is kept while the quota is away.
    private static string MissingName(string quota) => UI.QuotaLabel(new Quota(quota, 0, null)) + Loc.T("（暂无数据）", " (no data)");

    private List<RowSpec> DisplayRows(Guid id)
    {
        IReadOnlyList<UsageMetric> Choices() => S.Entry(id) is { } app ? QuotaRing.Choices(QuotasOf(app)) : [];
        RowSpec Pick(string name, string title, Func<(string, string)[]> options, RowValue value, Func<bool>? any = null) => new RowSpec(AppRowId(id, name), title)
        {
            Value = value, OptionText = now => options().FirstOrDefault(option => option.Item1 == (string)now!).Item2 ?? (string)now!,
            Control = row => { var (list, show) = DropDown(title, options, now => SetRow(row, now)); return new(list, () => { show(ValueOf(row)); list.IsEnabled = any?.Invoke() != false; }); }
        }.Options(() => options().Select(option => option.Item2));

        // The single ring. By default it shows the account balance where the source has one, else the most used quota (QuotaRing.For).
        (string, string)[] Single()
        {
            if (S.Entry(id) is not { } app) return [];
            var choices = Choices(); var account = choices.FirstOrDefault(QuotaRing.IsAccountBalance);
            List<(string, string)> options = [("", account is not null ? MetricName(account) : ProviderCatalog.HasAccountBalance(app.QuotaSource) && QuotasOf(app).Metrics.Count == 0 ? Loc.T("账户余额", "Account balance") : Loc.T("已用最高的一项", "Most used")),
                .. choices.Where(metric => metric != account).Select(metric => (metric.Id, MetricName(metric)))];
            if (app.SingleRingQuota.Length > 0 && choices.All(metric => metric.Id != app.SingleRingQuota)) options.Add((app.SingleRingQuota, MissingName(app.SingleRingQuota)));
            return [.. options];
        }
        var single = Pick("single", Loc.T("配额环显示", "Ring shows"), Single, OfApp(id, app => app.SingleRingQuota.Length > 0 && Choices().FirstOrDefault(QuotaRing.IsAccountBalance)?.Id == app.SingleRingQuota ? "" : app.SingleRingQuota, (app, quota) => app.SingleRingQuota = quota))
            // Found by a search while the rings are of the other kind, which it then says; the middle and inner ring are away
            // for more than that and are not.
            .ShowIf(s => s.QuotaRingStyle == QuotaRingStyle.Single, "ringStyle", Loc.T("需要先将“[环的样式]”设为“单环”", "Set [Ring style] to Single first"));

        // The nested rings, outside in. None chosen is the default rings (QuotaRing.Automatic), and choosing those is choosing none.
        (string, string)[] Nested()
        {
            if (S.Entry(id) is not { } app) return [];
            var choices = Choices();
            return [("", Loc.T("不显示", "None")), .. choices.Select(metric => (metric.Id, MetricName(metric))), .. app.RingQuotas.Where(saved => saved.Length > 0 && choices.All(metric => metric.Id != saved)).Select(saved => (saved, MissingName(saved)))];
        }
        List<string> Rings(IEnumerable<string> quotas) { var rings = quotas.Take(QuotaRing.MaximumRings).ToList(); while (rings.Count < QuotaRing.MaximumRings) rings.Add(""); return rings; }
        List<string> Automatic(AppEntry? app) => Rings(app is null ? [] : QuotaRing.Automatic(QuotasOf(app)));
        RowSpec Ring(int slot, string name, string title) => Pick(name, title, Nested, new()
        {
            Get = s => s.Entry(id) is { } app ? app.RingQuotas.Count == 0 ? Automatic(app)[slot] : Rings(app.RingQuotas)[slot] : "",
            Set = (s, value) =>
            {
                if (s.Entry(id) is not { } app) return;
                var usual = Automatic(app); var chosen = app.RingQuotas.Count == 0 ? usual.ToList() : Rings(app.RingQuotas); string quota = (string)value!;
                // A quota already in another ring trades places with this ring's quota, so no quota shows twice.
                int other = quota.Length > 0 ? chosen.IndexOf(quota) : -1;
                if (other >= 0 && other != slot) chosen[other] = chosen[slot];
                chosen[slot] = quota;
                app.RingQuotas = chosen.SequenceEqual(usual) ? [] : QuotaRing.Slots(chosen);
            },
            Default = s => Automatic(s.Entry(id))[slot]
        }, () => Nested().Length > 1).ShowIf(s => s.QuotaRingStyle == QuotaRingStyle.Nested && (slot == 0 || Nested().Length > 1), slot == 0 ? "ringStyle" : null,
            slot == 0 ? Loc.T("需要先将“[环的样式]”设为“多环”", "Set [Ring style] to Nested first") : null);
        var outer = Ring(0, "r1", Loc.T("外环显示", "Outer ring shows")).Help(Loc.T("选择另一个环正在显示的额度时，两个环互换。", "Choosing the quota another ring shows swaps the two rings."))
            // Nothing read yet, or a source whose figures have nothing to draw.
            .Message(() => Nested().Length > 1 || S.Entry(id) is not { } app ? null : new(QuotasOf(app).Metrics.Count == 0 ? Loc.T("读取到额度后可以选择。", "Can be chosen once quotas are read.")
                : Loc.T("这个来源没有可按比例显示的额度，配额环显示为满环。", "This source has no quota with a share to show; its ring is drawn full.")));

        // The quotas written beside its ring; none writes the ones the ring shows (QuotaRing.DetailMetrics).
        List<(string, string)> Written()
        {
            if (S.Entry(id) is not { } app) return [];
            List<(string Id, string)> options = [.. QuotaRing.DetailChoices(QuotasOf(app)).Select(metric => (metric.Id, MetricName(metric)))];
            foreach (var saved in app.CompactQuotas) if (options.All(option => option.Id != saved)) options.Add((saved, MissingName(saved)));
            return options;
        }
        string beside = Loc.T("环旁写出的额度", "Quotas beside the ring");
        var written = new RowSpec(AppRowId(id, "beside"), beside)
        {
            Value = OfApp<List<string>>(id, app => app.CompactQuotas, (app, quotas) => app.CompactQuotas = [.. quotas]),
            OptionText = now => now is List<string> { Count: > 0 } quotas ? Loc.T($"{quotas.Count} 项", $"{quotas.Count} chosen") : Loc.T("与配额环相同", "As the ring"),
            Control = row => Ticks(beside, Written, quota => ((List<string>)ValueOf(row)!).Contains(quota),
                (quota, on) => SetRow(row, (List<string>)[.. ((List<string>)ValueOf(row)!).Where(one => one != quota), .. on ? new[] { quota } : []]), Loc.IsEnglish ? 310 : 400)
        }.Named(() => S.ShowsQuotaRings ? beside : Loc.T("写出的额度", "Quotas written"))
            .Help(() => S.ShowsQuotaRings ? Loc.T("都不选时，写出配额环上显示的额度。", "With none chosen, those the ring shows are written.")
                : Loc.T("都不选时，写出账户余额；没有余额时写出已用比例最高的一项。", "With none chosen, the account balance is written, else the most used quota."))
            .ShowIf(s => s.Entry(id) is { } app && (app.CompactQuotas.Count > 0 || QuotaRing.DetailChoices(QuotasOf(app)).Count > 1))
            .Need(s => s.ShowsQuotaDetails, "ringWords", Loc.T("需要先在“[环旁文字]”中选择要写的内容", "Choose what is written in [Beside the rings] first"));

        RowSpec Tint(string name, string title, Func<AppEntry, string> usual, Func<AppEntry, string> get, Action<AppEntry, string> set, params (string, string)[] presets)
        {
            string Usual() => S.Entry(id) is { } app ? usual(app) : AppPresets.ManualColor;
            // The default written out (the picker's own "default") is the default.
            var value = OfApp(id, get, (app, color) => set(app, string.Equals(color, usual(app), StringComparison.OrdinalIgnoreCase) ? "" : color));
            return HexColorRow(AppRowId(id, name), title, [("", Loc.T("默认颜色", "Default color"), () => UI.Brush(PanelTheme.Readable(Usual()))), .. presets.Select(preset => (preset.Item1, preset.Item2, (Func<Brush>)(() => UI.Brush(PanelTheme.Readable(preset.Item1)))))], value, Usual());
        }
        return
        [
            single, outer, Ring(1, "r2", Loc.T("中环显示", "Middle ring shows")), Ring(2, "r3", Loc.T("内环显示", "Inner ring shows")), GroupRow(id), written,
            Tint("color", Loc.T("颜色", "Color"), app => PanelTheme.AppDefault(app.QuotaSource), app => app.ThemeColor, (app, color) => app.ThemeColor = color, ("#5CC8E0", Loc.T("青色", "Cyan")), ("#C9A0F5", Loc.T("紫色", "Purple")), ("#F28B82", Loc.T("红色", "Red")))
                .Help(Loc.T("进度条和配额环的颜色。", "The color of the progress bars and the quota ring.")),
            Tint("warn", Loc.T($"已用 {AppPresets.WarningPercent:0}% 时的颜色", $"Color at {AppPresets.WarningPercent:0}% used"), _ => PanelTheme.WarningDefault, app => app.WarningColor, (app, color) => app.WarningColor = color)
                .Help(Loc.T("进度条和数字改用这个颜色，配额环不变。", "Progress bars and numbers change to this color; the quota ring keeps its own.")),
            Tint("crit", Loc.T($"已用 {AppPresets.CriticalPercent:0}% 时的颜色", $"Color at {AppPresets.CriticalPercent:0}% used"), _ => PanelTheme.CriticalDefault, app => app.CriticalColor, (app, color) => app.CriticalColor = color)
        ];
    }

    // The order of the quota groups in the expanded panel (Claude's organizations, Antigravity's models), as chips dragged sideways
    // into place, or moved with Alt+Left/Right.
    private RowSpec GroupRow(Guid id)
    {
        static bool Grouped(AppEntry app) => app.QuotaSource is ProviderId.Claude or ProviderId.Antigravity;
        List<string> Groups() => S.Entry(id) is { } app && Grouped(app)
            ? [.. QuotaRing.OrderGroups(QuotaRing.Choices(QuotasOf(app)), metric => metric.Label, app.QuotaGroupOrder, app.QuotaSource, metric => metric.Window).Select(group => QuotaRing.GroupName(group[0].Label)).Where(name => name.Length > 0)] : [];
        StackPanel? line = null; List<string> drawn = []; bool dragging = false;
        var row = new RowSpec(AppRowId(id, "groups"), Loc.T("额度分组的顺序", "Order of the quota groups"))
        {
            Value = OfApp<List<string>>(id, app => app.QuotaGroupOrder, (app, order) => app.QuotaGroupOrder = [.. order], Grouped),
            OptionText = now => now is List<string> { Count: > 0 } ? Loc.T("自定义顺序", "Your order") : Loc.T("初始顺序", "Initial order"),
        }.ShowIf(_ => Groups().Count > 1).Help(Loc.T("拖动分组，调整展开后各分组的先后顺序。", "Drag the groups to set their order in the expanded panel."));
        // The chips stay as they are while one is dragged and after it is dropped; they are made again only for other groups.
        return row.Body(() =>
        {
            line ??= new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            _live.Add(Draw); return line;
        });
        void Draw()
        {
            var groups = Groups();
            if (dragging || line is null || drawn.SequenceEqual(groups)) return;
            drawn = groups; line.Children.Clear();
            foreach (var group in groups) line.Children.Add(Chip(group));
        }
        void Save(int from, int to)
        {
            if (from == to || S.Entry(id) is not { } app) return;
            var shown = drawn.ToList(); var moved = drawn[from]; drawn.RemoveAt(from); drawn.Insert(to, moved);
            SetRow(row, QuotaRing.MoveGroupOrder(app.QuotaGroupOrder, shown, from, to));
        }
        GripHandle Chip(string group)
        {
            const double gap = 8;
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(Grip(TextTertiary));
            content.Children.Add(Inked(new BrowserLabel { Text = group, FontSize = 12.5, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }));
            var chip = new GripHandle { Height = 32, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(8, 0, 10, 0), Background = UI.Brush(_palette.Card),
                Margin = new Thickness(0, 0, gap, 0), Child = content, Cursor = Cursors.SizeWE, Focusable = true, FocusVisualStyle = (Style)FindResource("SettingsFocus"), RenderTransform = new TranslateTransform() };
            chip.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
            AutomationProperties.SetName(chip, Loc.T($"{group}：拖动，或按 Alt+←/→ 调整顺序", $"{group}: drag, or press Alt+Left/Right, to move it"));
            Border[] chips = []; double[] lefts = [], widths = [];
            int from = -1, target = -1; double grab = 0;
            void Slide(Border other, double to)
            {
                var move = (TranslateTransform)other.RenderTransform; double start = move.X; move.BeginAnimation(TranslateTransform.XProperty, null); move.X = to;
                if (Soft.Enabled && Math.Abs(start - to) > .5) move.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(start, to, TimeSpan.FromMilliseconds(Soft.Choose)) { EasingFunction = Soft.Out, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
            }
            void Begin(MouseButtonEventArgs e)
            {
                chips = [.. line!.Children.OfType<Border>()];
                widths = [.. chips.Select(c => c.ActualWidth)];
                lefts = new double[chips.Length];
                for (int i = 1; i < chips.Length; i++) lefts[i] = lefts[i - 1] + widths[i - 1] + gap;
                from = target = Array.IndexOf(chips, chip); dragging = true;
                grab = e.GetPosition(line).X - lefts[from];
                chip.Focus(); Panel.SetZIndex(chip, 2);
                if (!chip.CaptureMouse()) { from = -1; dragging = false; Panel.SetZIndex(chip, 0); }
            }
            void Place(int to)
            {
                var others = chips.Where((_, i) => i != from).ToList();
                others.Insert(to, chips[from]);
                double x = 0;
                foreach (var other in others)
                {
                    int i = Array.IndexOf(chips, other);
                    if (i != from) Slide(other, x - lefts[i]);
                    x += widths[i] + gap;
                }
            }
            void End(bool commit)
            {
                if (from < 0) return;
                int start = from, end = commit ? target : from; from = -1; dragging = false;
                if (chip.IsMouseCaptured) chip.ReleaseMouseCapture();
                // Where each chip stands now, so it glides from there to its place in the new order.
                var stood = chips.Select((other, i) => lefts[i] + ((TranslateTransform)other.RenderTransform).X).ToArray();
                if (end != start) { line!.Children.Remove(chip); line.Children.Insert(end, chip); }
                double x = 0;
                foreach (var other in line!.Children.OfType<Border>())
                {
                    int i = Array.IndexOf(chips, other); var move = (TranslateTransform)other.RenderTransform; move.BeginAnimation(TranslateTransform.XProperty, null); move.X = stood[i] - x; Slide(other, 0); x += widths[i] + gap;
                }
                Panel.SetZIndex(chip, 0);
                Save(start, end); RefreshRows();
            }
            chip.MouseLeftButtonDown += (_, e) => { Begin(e); e.Handled = true; };
            chip.MouseMove += (_, e) =>
            {
                if (from < 0 || !chip.IsMouseCaptured) return;
                double left = Math.Clamp(e.GetPosition(line).X - grab, 0, lefts[^1] + widths[^1] - widths[from]);
                var move = (TranslateTransform)chip.RenderTransform; move.BeginAnimation(TranslateTransform.XProperty, null); move.X = left - lefts[from];
                // A chip passes a neighbour once its edge passes the neighbour's middle.
                int to = Enumerable.Range(0, chips.Length).Count(i => i < from ? left >= lefts[i] + widths[i] / 2 : i > from && left + widths[from] > lefts[i] + widths[i] / 2);
                if (to != target) { target = to; Place(to); }
            };
            chip.MouseLeftButtonUp += (_, e) => { if (from >= 0) { End(true); e.Handled = true; } };
            chip.LostMouseCapture += (_, e) => { if (e.OriginalSource == chip) End(false); };
            chip.PreviewKeyDown += (_, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Alt || e.Key != Key.System || e.SystemKey is not (Key.Left or Key.Right)) return;
                int at = line!.Children.IndexOf(chip), to = at + (e.SystemKey == Key.Right ? 1 : -1);
                e.Handled = true;
                if (to < 0 || to >= line.Children.Count) return;
                line.Children.Remove(chip); line.Children.Insert(to, chip); chip.Focus();
                Save(at, to);
            };
            return chip;
        }
    }

    // ---- Its targets ----
    // Every balance and amount spent has a target of its own: the account balance's is AppEntry.BalanceTarget, any other's is in
    // AppEntry.QuotaTargets. The rings, the panel's bars and the notices all follow them (DashboardUsage.Quota).
    private IEnumerable<RowSpec> TargetRows(Guid id)
    {
        List<UsageMetric> Metrics() => S.Entry(id) is { } app ? [.. QuotaRing.Choices(QuotasOf(app))] : [];
        UsageMetric? Account() => Metrics().FirstOrDefault(QuotaRing.IsAccountBalance);
        // Before anything is read the account balance is offered, as the source has one; once read, only what the source reports.
        yield return Target("target", Loc.T("目标余额", "Target balance"), null, Account, new()
        {
            Get = s => s.Entry(id) is { } app && ProviderCatalog.HasAccountBalance(app.QuotaSource) ? app.BalanceTarget : s_newApp.BalanceTarget,
            Set = (s, value) => { if (s.Entry(id) is { } app) app.BalanceTarget = (decimal?)value; }, Default = _ => s_newApp.BalanceTarget
        }).ShowIf(WithApp(id, app => ProviderCatalog.HasAccountBalance(app.QuotaSource) && (QuotasOf(app).Metrics.Count == 0 || Account() is not null)))
            .Help(Loc.T("以填写的金额为 100%，例如填写 100、剩余 20 时，显示已用 80%。配额环、进度条、预警颜色与提醒都按它计算。留空时只显示金额。",
                "The amount entered counts as 100%: with 100 entered and 20 left, 80% is shown as used. The quota rings, the bars, the warning colors and the reminder all follow it. Left empty, only the amount is shown."));
        // The source's other balances and amounts spent, one row each, as many as it reports.
        for (int i = 0; i < 8; i++)
        {
            int slot = i; UsageMetric? Other() => Metrics().Where(QuotaRing.TakesTarget).Skip(slot).FirstOrDefault();
            string Title() => Other() is { } metric ? Loc.T($"{MetricName(metric)}的目标金额", $"Target for {MetricName(metric)}") : "";
            yield return Target("target" + (i + 2), Loc.T("目标金额", "Target"), Title, Other, new()
            {
                Get = s => s.Entry(id) is { } app && Other() is { } metric && app.QuotaTargets.TryGetValue(metric.Id, out var amount) ? amount : (decimal?)null,
                Set = (s, value) =>
                {
                    if (s.Entry(id) is not { } app || Other() is not { } metric) return;
                    var targets = new Dictionary<string, decimal>(app.QuotaTargets);
                    if (value is decimal amount) targets[metric.Id] = amount; else targets.Remove(metric.Id);
                    app.QuotaTargets = targets;
                },
                Default = _ => null
            }).ShowIf(_ => Other() is not null).Named(Title)
                .Help(() => Other()?.Kind == MetricKind.Spend ? Loc.T("以填写的金额为 100%，按已花的比例计算。留空时只显示金额。", "The amount entered counts as 100%, and what is spent is measured against it. Left empty, only the amount is shown.")
                    : Loc.T("以填写的金额为 100%，按剩余的比例计算。留空时只显示金额。", "The amount entered counts as 100%, and what is left is measured against it. Left empty, only the amount is shown."));
        }

        RowSpec Target(string name, string title, Func<string>? named, Func<UsageMetric?> metric, RowValue value)
        {
            string wrong = "";
            return new RowSpec(AppRowId(id, name), title)
            {
                Value = value, OptionText = now => now is decimal amount ? amount.ToString("0.##", CultureInfo.InvariantCulture) : Loc.T("未设置", "Not set"),
                Control = row => AmountControl(() => named?.Invoke() ?? title, () => (decimal?)ValueOf(row), amount => { wrong = ""; SetRow(row, amount); },
                    () => { wrong = Loc.T("请填写 0.01 到 10 亿之间的金额，小数最多保留两位。", "Enter an amount from 0.01 to 1,000,000,000, kept to two decimals."); RefreshRows(); }, () => CurrencyName(metric()?.Currency))
            }.Message(() => wrong.Length > 0 ? new(wrong, MessageKind.Bad) : null);
        }
    }
    private static string CurrencyName(string? currency) => currency switch { "CNY" => Loc.T("元", "CNY"), "USD" => Loc.T("美元", "USD"), null => "", _ => currency };

    // An amount of money that may be left empty, with its currency and steppers. wrong: what was typed is not such an amount.
    private RowControl AmountControl(Func<string> title, Func<decimal?> get, Action<decimal?> put, Action wrong, Func<string> currency)
    {
        static string Write(decimal? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
        var box = new TextBox { Style = (Style)FindResource("SettingsNumber"), Width = 64, MaxLength = 20, VerticalAlignment = VerticalAlignment.Center };
        var empty = TextLine(Loc.T("未设置", "Not set"), 12.5, TextTertiary); empty.IsHitTestVisible = false; empty.VerticalAlignment = VerticalAlignment.Center; empty.HorizontalAlignment = HorizontalAlignment.Right; empty.Margin = new Thickness(0, 0, 2, 0);
        var units = TextLine("", 11, TextTertiary); units.Margin = new Thickness(4, 0, 6, 0); units.VerticalAlignment = VerticalAlignment.Center;
        RepeatButton Stepper(string sign, int way)
        {
            var button = new RepeatButton { Style = (Style)FindResource("SettingsStepper"), Content = sign };
            button.Click += (_, _) => { Commit(); decimal next = Math.Min((get() ?? 0) + way * 10, AppPresets.MaximumBalanceTarget); if (next > 0 && next != get()) put(next); Show(); };
            return button;
        }
        RepeatButton less = null!, more = null!; less = Stepper("−", -1); more = Stepper("+", 1);
        var chip = NumberBox.Create(box, Inked(units), less, more, UI.Brush(Divider), UI.Brush(_palette.Input), UI.Brush(_palette.InputBorder));
        var line = (Panel)chip.Child; line.Children.Remove(box); var field = new Grid(); field.Children.Add(empty); field.Children.Add(box); line.Children.Insert(0, field);
        FieldFocus(chip, box, () => UI.Brush(_palette.InputBorder));
        void Hint() => empty.Visibility = box.Text.Length == 0 && !box.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
        void Show()
        {
            string name = title(); AutomationProperties.SetName(box, name); AutomationProperties.SetName(less, Loc.T("减少" + name, "Decrease " + name)); AutomationProperties.SetName(more, Loc.T("增加" + name, "Increase " + name));
            units.Text = currency(); units.Visibility = units.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!(box.IsKeyboardFocusWithin && box.IsModified())) { box.Text = Write(get()); box.MarkClean(); }
            Hint();
        }
        void Commit()
        {
            if (!box.IsModified()) return;
            // A currency sign or thousands separator copied with the amount is accepted.
            var text = box.Text.Trim().TrimStart('¥', '￥', '$').Replace(",", "").Replace("，", "").Replace('．', '.').Trim();
            box.MarkClean(); decimal? value = null;
            if (text.Length > 0)
            {
                if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var typed)
                    || AppPresets.BalanceTargetOf(typed) is not { } kept) { wrong(); Show(); return; }
                value = kept;
            }
            put(value); Show();
        }
        box.TextChanged += (_, _) => Hint(); box.GotKeyboardFocus += (_, _) => Hint(); box.LostKeyboardFocus += (_, _) => { Commit(); Hint(); };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape && box.IsModified()) { box.MarkClean(); Show(); e.Handled = true; }
        };
        return new(chip, Show);
    }

    // ---- Its off-peak time ----
    private List<RowSpec> OffPeakRows(Guid id)
    {
        string title = Loc.T("低峰时间", "Off-peak time"); bool Any(DeckSettings s) => s.Entry(id)?.OffPeak.Count > 0;
        OffPeakGrid? grid = null; StackPanel? block = null; TextBlock words = null!; string pending = "";
        var hours = new RowSpec(AppRowId(id, "off"), title)
        {
            Value = OfApp<List<OffPeakPeriod>>(id, app => app.OffPeak, (app, periods) => app.OffPeak = [.. periods.Select(period => period.Copy())]),
            Control = row =>
            {
                var night = OutlineButton(Loc.T("填入每天 00:00–08:00", "Every day, 00:00–08:00"), () => SetRow(row, (List<OffPeakPeriod>)[new() { Start = 0, End = 8 * 60 }]));
                var clear = OutlineButton(Loc.T("清除", "Clear"), () => SetRow(row, (List<OffPeakPeriod>)[])); clear.Margin = new Thickness(8, 0, 0, 0); AutomationProperties.SetName(clear, Loc.T("清除低峰时间", "Clear off-peak time"));
                var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(night); line.Children.Add(clear);
                return new(line, () => clear.IsEnabled = Any(S));
            }
        }.Now(() => Any(S) ? Loc.T("已设置", "Set") : Loc.T("未设置", "Not set")).DefaultText(Loc.T("未设置", "Not set")).Buttons(Loc.T("填入每天 00:00–08:00", "Every day, 00:00–08:00"), Loc.T("清除低峰时间", "Clear off-peak time"))
            .Help(Loc.T("每格半小时，涂色的为低峰。按住拖动框选，松开后涂成低峰；从低峰的格子开始拖动则改回高峰，上下拖动可以同时修改几天。也可以用方向键移动、Shift 加方向键框选、空格键修改。时间按“常规 › 地区 › 时区”中选择的时区计算，只改变额度的颜色，不影响费用。",
                "Each cell is half an hour; the painted ones are off-peak. Press and drag across cells to paint them; start on a painted cell to make them peak again. Drag up or down to change several days. The arrow keys move, Shift and the arrows mark, Space paints. Times are in the time zone chosen under General › Region › Time zone. Only the colors of the quotas change, not the cost."));
        // The grid stays as it is while it is painted; other changes are brought into it.
        hours.Body(() =>
        {
            if (block is null)
            {
                grid = new OffPeakGrid(OffPeakWeek.From(S.Entry(id)?.OffPeak)) { Peak = UI.Brush(Inset), Outline = UI.Brush(_palette.Primary), FocusRing = UI.Brush(_palette.Accent), Ink = UI.Brush(TextSecondary), Margin = new Thickness(0, 6, 0, 0) };
                AutomationProperties.SetAutomationId(grid, "offpeak-week-" + id.ToString("N"));
                words = TextLine("", 12, TextSecondary); words.TextWrapping = TextWrapping.Wrap; words.MinHeight = 18; words.Margin = new Thickness(OffPeakGrid.Labels, 6, 0, 4);
                grid.Changing += now => { pending = now ?? ""; Say(); };
                grid.Committed += () => SetRow(hours, grid.Week.ToPeriods());
                block = new StackPanel(); block.Children.Add(grid); block.Children.Add(words);
            }
            _live.Add(() =>
            {
                if (S.Entry(id) is not { } app) return;
                grid!.Off = UI.Brush(app.OffPeakColor.Length > 0 ? PanelTheme.Readable(app.OffPeakColor) : PanelTheme.AppTheme(app));
                grid.Show(OffPeakWeek.From(app.OffPeak)); Say();
            });
            return block;
        });
        void Say()
        {
            words.Text = pending.Length > 0 ? pending : grid!.Week.Any ? Loc.T("低峰：", "Off-peak: ") + grid.Week.Describe() + Loc.T("。其余时间为高峰。", ". Other times are peak.") : Loc.T("没有设置低峰时间。", "No off-peak time is set.");
            AutomationProperties.SetName(grid!, title + Loc.T("：", ": ") + (grid!.Week.Any ? grid.Week.Describe() : Loc.T("未设置", "not set")));
        }
        RowSpec Tint(string name, string label, Func<AppEntry, string> usual, Func<AppEntry, string> get, Action<AppEntry, string> set)
        {
            string Usual() => S.Entry(id) is { } app ? usual(app) : AppPresets.ManualColor; string same = Loc.T("与平时相同", "As at other times");
            return HexColorRow(AppRowId(id, name), label, [("", same, () => UI.Brush(PanelTheme.Readable(Usual())))], OfApp(id, get, (app, color) => set(app, string.Equals(color, usual(app), StringComparison.OrdinalIgnoreCase) ? "" : color)), Usual())
                .Under().Need(Any, AppRowId(id, "off"), Loc.T("需要先设置[低峰时间]", "Set an [off-peak time] first")).DefaultText(same);
        }
        return
        [
            hours,
            Tint("offc", Loc.T("低峰时的颜色", "Off-peak color"), app => app.ThemeColor.Length > 0 ? app.ThemeColor : PanelTheme.AppDefault(app.QuotaSource), app => app.OffPeakColor, (app, color) => app.OffPeakColor = color),
            Tint("offw", Loc.T("低峰时的预警颜色", "Off-peak warning color"), app => app.WarningColor.Length > 0 ? app.WarningColor : PanelTheme.WarningDefault, app => app.OffPeakWarningColor, (app, color) => app.OffPeakWarningColor = color),
            Tint("offr", Loc.T("低峰时的告警颜色", "Off-peak critical color"), app => app.CriticalColor.Length > 0 ? app.CriticalColor : PanelTheme.CriticalDefault, app => app.OffPeakCriticalColor, (app, color) => app.OffPeakCriticalColor = color)
        ];
    }
}
