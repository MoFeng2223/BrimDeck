namespace BrimDeck.Core;

// One account as a column shows it. The two original snapshots stay separate: quota failures must not replace valid usage data.
public sealed record DashboardAccount(AppEntry Entry, ProviderSnapshot Quota, ProviderSnapshot Usage);

// A column of the panel with its accounts in order (UsageColumn). Id is the column's own: where its pages stand is kept by it.
public sealed record DashboardColumn(Guid Id, int PageSize, IReadOnlyList<DashboardAccount> Accounts);

public static class DashboardUsage
{
    public static IReadOnlyList<DashboardColumn> Columns(DeckSettings settings, IReadOnlyList<ProviderSnapshot> snapshots)
    {
        var columns = new List<DashboardColumn>();
        if (!settings.QuotaWanted) return columns;
        foreach (var column in settings.ShownColumns)
        {
            var accounts = settings.AccountsOf(column).SelectMany(entry => Accounts(entry, snapshots)).ToList();
            // A column of the settings is one column of the panel: the identities of one sign-in follow each other in it, as accounts do.
            if (accounts.Count > 0) columns.Add(new(column.Id, column.PageSize, accounts));
        }
        return columns;
    }

    private static IEnumerable<DashboardAccount> Accounts(AppEntry entry, IReadOnlyList<ProviderSnapshot> snapshots)
    {
        var quota = Quota(entry, snapshots);
        var usage = Find(snapshots, entry.UsageSource);
        if (quota.AccountQuotas.Count == 0) { yield return new(entry, WithPackages(quota), usage); yield break; }
        foreach (var account in quota.AccountQuotas)
        {
            // Each identity has its own page and animation state. Never add these display
            // rows to settings or to the list of sources used for token statistics.
            var row = entry.Copy();
            row.InstanceId = Derived(entry.InstanceId, account.AccountKey);
            yield return new(row, WithPackages(account), usage);
        }
    }

    // Each quota as it is, a sum of several packages followed by the packages under the same name, told apart by their amounts and
    // expiry. A single package is the sum itself and is not repeated.
    public static IEnumerable<UsageMetric> WithPackages(IEnumerable<UsageMetric> metrics)
    {
        foreach (var metric in metrics)
        {
            yield return metric;
            if (metric.Packages.Items is not { Count: > 1 } packages) continue;
            for (int i = 0; i < packages.Count; i++)
                yield return metric with { Id = $"{metric.Id}:{i + 1}", Total = packages[i].Total, Used = packages[i].Used, ExpiresAt = packages[i].ExpiresAt, Packages = QuotaPackages.None };
        }
    }

    private static ProviderSnapshot WithPackages(ProviderSnapshot snapshot)
    {
        if (!snapshot.Metrics.Any(metric => metric.Packages.Items.Count > 1)) return snapshot;
        var copy = snapshot.Copy();
        copy.Metrics = [.. WithPackages(snapshot.Metrics)];
        return copy;
    }

    private static Guid Derived(Guid id, string part) => new(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{id:N}/{part}")).AsSpan(0, 16));

    // The pages of one account's quotas: size to a page, in order, the last page holding the rest. An account without any has one empty
    // page. Accounts do not share a page (each is paged by itself).
    public static List<List<UsageMetric>> Pages(IEnumerable<UsageMetric> quotas, int size)
    {
        var pages = quotas.Chunk(size).Select(page => page.ToList()).ToList();
        if (pages.Count == 0) pages.Add([]);
        return pages;
    }

    // Reusing an application on several dashboard columns does not multiply its model totals.
    public static IReadOnlyList<ProviderSnapshot> Statistics(DeckSettings settings, IReadOnlyList<ProviderSnapshot> snapshots)
        => settings.StatisticsProviders.Select(id => Find(snapshots, id)).ToList();

    // The local Claude snapshot serves only the rows that chose it; statistics and online rows use the main snapshot.
    private static ProviderSnapshot Find(IReadOnlyList<ProviderSnapshot> snapshots, ProviderId id)
        => snapshots.FirstOrDefault(snapshot => snapshot.Id == id && snapshot.UsageAvailable && !snapshot.Configurations.Contains(ProviderCatalog.LocalQuota))
            ?? snapshots.FirstOrDefault(snapshot => snapshot.Id == id && (snapshot.LoginKey == Guid.Empty || ProviderCatalog.HasLogin(id)) && !snapshot.Configurations.Contains(ProviderCatalog.LocalQuota)) ?? new ProviderSnapshot(id);

    public static ProviderSnapshot Quota(AppEntry entry, IReadOnlyList<ProviderSnapshot> snapshots) => WithBalanceTarget(entry, Find(entry, snapshots));

    // The row's target balance becomes the total of its account balance, and each other target (AppEntry.QuotaTargets) the total
    // of its balance or amount spent, so the rings, the panel and the level notices read them as used shares. Several rows can
    // share one snapshot, so the snapshot itself is left unchanged.
    private static ProviderSnapshot WithBalanceTarget(AppEntry entry, ProviderSnapshot snapshot)
    {
        decimal? account = entry.BalanceTarget is { } balance && ProviderCatalog.HasAccountBalance(entry.QuotaSource) ? balance : null;
        var targets = entry.QuotaTargets ?? [];
        decimal? Target(UsageMetric metric) => ProviderCatalog.IsAccountBalance(metric) ? account
            : QuotaRing.TakesTarget(metric) && targets.TryGetValue(metric.Id, out var target) ? target : null;
        if (!snapshot.Metrics.Any(metric => Target(metric) is not null)) return snapshot;
        var copy = snapshot.Copy();
        copy.Metrics = [.. snapshot.Metrics.Select(metric => Target(metric) is { } target ? metric with { Total = target, TotalIsTarget = true } : metric)];
        return copy;
    }

    private static ProviderSnapshot Find(AppEntry entry, IReadOnlyList<ProviderSnapshot> snapshots)
        => ProviderCatalog.ReadsLocalQuota(entry)
            ? snapshots.FirstOrDefault(snapshot => snapshot.Id == entry.QuotaSource && snapshot.Configurations.Contains(ProviderCatalog.LocalQuota)) ?? new ProviderSnapshot(entry.QuotaSource)
            : ProviderCatalog.IsBuiltIn(entry.QuotaSource) && (ProviderCatalog.HasLogin(entry.QuotaSource) || entry.LoginFrom.Length > 0)
                ? snapshots.FirstOrDefault(snapshot => snapshot.Id == entry.QuotaSource && snapshot.LoginKey == entry.LoginKey) ?? new ProviderSnapshot(entry.QuotaSource)
            : ProviderCatalog.IsBuiltIn(entry.QuotaSource) ? Find(snapshots, entry.QuotaSource)
            : snapshots.FirstOrDefault(snapshot => snapshot.Id == entry.QuotaSource && snapshot.Configurations.Contains(entry.ConfigurationKey))
                ?? new ProviderSnapshot(entry.QuotaSource);
}
