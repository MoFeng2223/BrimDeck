namespace BrimDeck.Core;

// A quota-only fill round updates only the quota side of what the panels hold: token histories and their prices stay from the
// earlier full reading (when they belong to the same session's full round and, for Cursor, never across accounts) until a full
// round replaces them.
public static class ProviderRounds
{
    public static IReadOnlyList<ProviderSnapshot> MergeQuotas(IReadOnlyList<ProviderSnapshot> current, IReadOnlyList<ProviderSnapshot> fresh)
    {
        var result = current.Where(old => !fresh.Any(item => SameSource(old, item))).ToList();
        foreach (var item in fresh)
        {
            var old = current.FirstOrDefault(other => SameSource(other, item));
            result.Add(old is null ? item : WithQuotas(old, item));
        }
        return result;
    }

    // Built-in sources are one snapshot per source/login (and per local snapshot); custom and API-configured sources are
    // grouped by ConfigurationKey and carry an empty LoginKey, so they match by overlapping configuration keys.
    private static bool SameSource(ProviderSnapshot old, ProviderSnapshot fresh)
    {
        if (old.Id != fresh.Id) return false;
        if (!ProviderCatalog.IsBuiltIn(old.Id) || !ProviderCatalog.IsBuiltIn(fresh.Id))
            return old.Configurations.Overlaps(fresh.Configurations);
        return old.Configurations.Contains(ProviderCatalog.LocalQuota) == fresh.Configurations.Contains(ProviderCatalog.LocalQuota)
            && old.LoginKey == fresh.LoginKey;
    }

    private static ProviderSnapshot WithQuotas(ProviderSnapshot old, ProviderSnapshot fresh)
    {
        var merged = old.Copy();
        merged.Configurations = ProviderCatalog.IsBuiltIn(fresh.Id)
            ? old.Configurations.Concat(fresh.Configurations).ToHashSet()
            : new HashSet<string>(fresh.Configurations);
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
        // Keep token figures only from this session's full round (never restored LastSeenAt ones, whose dimming would go, and
        // never Cursor's cross-account billing history when only quotas were read).
        if (fresh.Id == ProviderId.Cursor || old.LastSeenAt is not null)
        {
            merged.Entries = [];
            merged.UsageAvailable = false;
            merged.UsageComplete = false;
            merged.WeeklyShares = false;
            merged.WeeklyPrices = null;
            merged.ListedPrices = null;
            merged.UsageNote = fresh.UsageNote;
        }
        return merged;
    }
}
