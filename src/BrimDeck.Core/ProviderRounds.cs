namespace BrimDeck.Core;

// A quota-only fill round updates only the quota side of what the panels hold: token histories and their prices stay from the
// earlier full reading until a full round replaces them.
public static class ProviderRounds
{
    public static IReadOnlyList<ProviderSnapshot> MergeQuotas(IReadOnlyList<ProviderSnapshot> current, IReadOnlyList<ProviderSnapshot> fresh)
    {
        static string Key(ProviderSnapshot snapshot)
            => ((int)snapshot.Id).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":"
                + (snapshot.Configurations.Contains(ProviderCatalog.LocalQuota) ? "L" : "R") + ":" + snapshot.LoginKey.ToString("N");
        var freshByKey = new Dictionary<string, ProviderSnapshot>();
        foreach (var item in fresh) freshByKey.TryAdd(Key(item), item);
        var result = new List<ProviderSnapshot>(current.Count + fresh.Count);
        var placed = new HashSet<string>();
        foreach (var old in current)
        {
            string key = Key(old);
            placed.Add(key);
            result.Add(freshByKey.TryGetValue(key, out var next) ? WithQuotas(old, next) : old);
        }
        foreach (var item in fresh)
            if (placed.Add(Key(item))) result.Add(item);
        return result;
    }

    private static ProviderSnapshot WithQuotas(ProviderSnapshot old, ProviderSnapshot fresh)
    {
        var merged = old.Copy();
        merged.Configurations = old.Configurations.Concat(fresh.Configurations).ToHashSet();
        merged.Quotas = fresh.Quotas;
        merged.Metrics = fresh.Metrics;
        merged.AccountQuotas = fresh.AccountQuotas;
        merged.AccountKey = fresh.AccountKey;
        merged.AccountTitle = fresh.AccountTitle;
        merged.Plan = fresh.Plan;
        merged.PlanSource = fresh.PlanSource;
        merged.Status = fresh.Status;
        merged.StatusLabel = fresh.StatusLabel;
        merged.Source = fresh.Source;
        merged.QuotaTime = fresh.QuotaTime;
        merged.LiveQuota = fresh.LiveQuota;
        merged.IsStale = fresh.IsStale;
        merged.LastSeenAt = fresh.LastSeenAt;
        merged.OmitSavedQuota = fresh.OmitSavedQuota;
        merged.Scope = fresh.Scope;
        return merged;
    }
}
