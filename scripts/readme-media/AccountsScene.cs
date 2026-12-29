using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The usage page with several accounts to a column, three to six quotas to a page and one account in two columns, and the collapsed
// row's rings for them. For checking, not for the README.
internal sealed partial class Renderer
{
    private sealed record AccountsCase(string Name, double Width, double Height, int[][] Columns, int PageSize = 2, string Theme = PanelThemes.Dark, int[]? Pages = null);

    private async Task AccountsScene()
    {
        DateTimeOffset In(double hours) => _now.AddHours(hours).AddSeconds(30);
        // The accounts, by number: 0 Claude, 1 Claude's second, 2 Codex, 3 Antigravity, 4 DeepSeek, 5 WorkBuddy, 6 Kimi API, 7 Codex's second.
        AppEntry Account(ProviderId id, string from = "", string user = "") => new()
        {
            QuotaSource = id, UsageSource = ProviderCatalog.UsageBeside(id), LoginFrom = from, AccountUser = user,
            LoginRevision = from == LocalLogin.Own || ProviderCatalog.HasLogin(id) ? Guid.NewGuid() : Guid.Empty
        };
        List<AppEntry> accounts =
        [
            Account(ProviderId.Claude), Account(ProviderId.Claude, LocalLogin.Own, "studio@example.com"), Account(ProviderId.Codex), Account(ProviderId.Antigravity),
            Account(ProviderId.DeepSeek), Account(ProviderId.WorkBuddy), Account(ProviderId.KimiApi), Account(ProviderId.Codex, LocalLogin.Own, "studio@example.com"),
        ];
        ProviderSnapshot Snap(int account, string plan, params Quota[] quotas)
        {
            var entry = accounts[account]; var id = entry.QuotaSource;
            var snapshot = new ProviderSnapshot(id)
            {
                Plan = plan, Quotas = quotas.ToList(), LiveQuota = true, QuotaTime = _now, UsageAvailable = entry.LoginFrom.Length == 0 && ProviderCatalog.IsUsageSource(id),
                StatusLabel = Loc.T("已连接", "Connected"), Status = Loc.T("已连接", "Connected"), Entries = Entries((int)id + 1, ["m"], [1], 9_000_000, 4.2m), Configurations = [entry.ConfigurationKey]
            };
            typeof(ProviderSnapshot).GetProperty(nameof(ProviderSnapshot.LoginKey))!.GetSetMethod(true)!.Invoke(snapshot, [entry.LoginKey]);
            return snapshot;
        }
        List<ProviderSnapshot> data =
        [
            Snap(0, "Max 5x", new Quota("5 小时额度", 34, In(3.2), 300), new Quota("每周额度", 61, In(102), 10080), new Quota("Fable 每周", 22, In(102), 10080)),
            Snap(1, "Pro", new Quota("5 小时额度", 8, In(4.4), 300), new Quota("每周额度", 92, In(51), 10080), new Quota("Fable 每周", 40, In(51), 10080)),
            Snap(2, "plus", new Quota("5 小时额度", 12, In(2.7), 300), new Quota("每周额度", 47, In(57), 10080)),
            Snap(3, "", new Quota("Gemini · 5 小时", 9, In(3.7), 300), new Quota("Gemini · 每周", 14, In(74), 10080), new Quota("Claude · 5 小时", 41, In(1.3), 300), new Quota("Claude · 每周", 73, In(74), 10080)),
            Snap(5, "", new Quota("体验版积分", 36, In(288)), new Quota("奖励积分", 10, In(120))),
            Snap(6, "", new Quota("5 小时额度", 27, In(2), 300), new Quota("每周额度", 44, In(80), 10080), new Quota("每月额度", 31, In(340), 43200)),
            Snap(7, "pro", new Quota("5 小时额度", 55, In(1.2), 300), new Quota("每周额度", 18, In(145), 10080)),
        ];
        data[^1].StatusLabel = ProviderSnapshot.Expired; data[^1].IsStale = true;
        data.Add(new ProviderSnapshot(ProviderId.DeepSeek) { Metrics = [new UsageMetric(MetricKind.Balance, "账户余额") { Amount = 37.52m, Currency = "CNY" }], LiveQuota = true, QuotaTime = _now,
            StatusLabel = Loc.T("已连接", "Connected"), Status = Loc.T("已连接", "Connected"), Configurations = [accounts[4].ConfigurationKey] });
        int[][] usual = [[0, 1], [2, 7], [3]];
        var cases = new List<AccountsCase>
        {
            new("two", 730, 240, usual), new("two-page2", 730, 240, usual, Pages: [2, 1, 1]), new("light", 730, 240, usual, Theme: PanelThemes.Light, Pages: [3, 1, 0]),
            new("three", 730, 250, usual, 3), new("four", 730, 290, usual, 4), new("five", 730, 340, usual, 5), new("six", 730, 380, usual, 6),
            new("six-low", 730, 240, usual, 6), new("mixed", 730, 240, [[0, 2, 4, 5, 6, 3], [0], [1, 0]], 3), new("mixed-page4", 730, 250, [[0, 2, 4, 5, 6, 3], [0], [1, 0]], 3, Pages: [2, 0, 1]),
            new("one", 640, 240, [[0, 1]], 2), new("one-tall", 440, 400, [[3, 0]], 6), new("narrow", 1090, 240, [[0, 1], [2, 7], [3], [0], [1], [5], [6]], 2), new("small", 470, 140, [[0, 1], [2, 7], [3]]),
        };
        var theme = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!; theme.GetProperty("Loaded", Program.Any)!.SetValue(null, true); var use = theme.GetMethod("Use", Program.Any)!;
        _settings.Animations = false;
        foreach (var scale in new[] { 2.0, 1.25 })
            foreach (var c in cases)
            {
                if (scale != 2 && c.Name is not ("two" or "mixed")) continue;
                var used = c.Columns.SelectMany(column => column).Distinct().Order().ToList();
                _settings.Apps = [.. used.Select(i => accounts[i])];
                _settings.UsageColumns = [.. c.Columns.Select(column => new UsageColumn { Accounts = [.. column.Select(i => accounts[i].InstanceId)], PageSize = c.PageSize })];
                _settings.Normalize(); _settings.Width = c.Width; _settings.Height = c.Height;
                _settings.PanelTheme = c.Theme; use.Invoke(null, [_settings, false, false]);
                var pages = (Dictionary<Guid, int>)Program.Field(_deck, "_quotaPages")!; pages.Clear();
                for (int i = 0; i < (c.Pages?.Length ?? 0); i++) pages[_settings.UsageColumns[i].Id] = c.Pages![i];
                Refresh(); SelectPage(DeckPage.Usage); _deck.SetSnapshots(data); _deck.SetExpanded(true, true);
                await Settle(); SetSyncRing(.4); _deck.RenderUsage(); await Settle();
                var page = Capture(scale);
                var island = (FrameworkElement)_deck.FindName("Island")!; var corner = island.TranslatePoint(new Point(), _stage);
                double left = Math.Max(0, corner.X - 14), right = Math.Min(page.PixelWidth / scale, corner.X + island.ActualWidth + 14), low = corner.Y + island.ActualHeight + 14;
                page = new CroppedBitmap(page, new Int32Rect((int)Math.Round(left * scale), 0, (int)Math.Round((right - left) * scale), Math.Min(page.PixelHeight, (int)Math.Ceiling(low * scale))));
                string name = "accounts-" + c.Name + (scale == 2 ? "" : "-125");
                Write(page, Path.Combine(output, name + ".png")); Console.WriteLine($"{name} room {_deck.PageRoom(_settings, c.Height)} rings {_settings.RingApps.Count} names {string.Join("|", _settings.Apps.Select(app => app.Name))}");
            }
    }
}
