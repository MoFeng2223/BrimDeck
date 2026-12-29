namespace BrimDeck.Core;

// What the AI usage is read for: every application shown by a profile in use, that is, the current one and those of the displays.
public static class UsageScope
{
    // The settings the usage is read with: the current ones, showing each application that any of the profiles in use shows. They may
    // show more than one profile can, so they are not normalized.
    public static DeckSettings Of(DeckSettings current, IEnumerable<DeckSettings> shown)
    {
        var used = shown.Prepend(current).Distinct().ToList();
        var scope = current.Copy();
        scope.UsageColumns = UsageColumn.Each(used.SelectMany(settings => settings.EnabledApps).DistinctBy(app => app.InstanceId));
        if (used.Any(settings => settings.QuotaWanted)) scope.UsagePage = true;
        return scope;
    }

    // What a round with these settings reads. A round is due when the settings ask for something the last one did not read.
    public static IReadOnlySet<string> Reads(DeckSettings scope)
    {
        if (!scope.QuotaWanted) return new HashSet<string>();
        return scope.EnabledApps.SelectMany(app => new[] { app.ConfigurationKey, "usage:" + app.UsageSource, app.QuotaSource == ProviderId.Antigravity ? "cli:" + app.AntigravityCli : "" })
            .Append("wsl:" + scope.IncludeWsl).ToHashSet(StringComparer.Ordinal);
    }

    // The settings of a profile in use that shows the application and reminds of its quota; null when none does.
    public static DeckSettings? Reminding(IEnumerable<DeckSettings> used, Guid app)
        => used.FirstOrDefault(settings => settings.QuotaAlerts && settings.EnabledApps.Any(one => one.InstanceId == app));
}
