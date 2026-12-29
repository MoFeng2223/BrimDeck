using BrimDeck.Core;

// The accounts of all columns, in order.
internal static class Shown
{
    public static IReadOnlyList<DashboardAccount> Accounts(DeckSettings settings, IReadOnlyList<ProviderSnapshot> snapshots)
        => [.. DashboardUsage.Columns(settings, snapshots).SelectMany(column => column.Accounts)];
}
