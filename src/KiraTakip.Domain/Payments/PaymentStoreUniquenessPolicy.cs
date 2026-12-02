namespace KiraTakip.Domain.Payments;

public static class PaymentStoreUniquenessPolicy
{
    public static IReadOnlySet<int?> GetStores(
        IEnumerable<string> chargedSpacePaths,
        IReadOnlyCollection<PaymentRoutingRecord> records)
        => chargedSpacePaths
            .Select(path => PaymentRoutingResolutionPolicy.Resolve(path, records))
            .ToHashSet();

    public static bool ChangesAnyStore(
        IReadOnlyCollection<string> chargedSpacePaths,
        IReadOnlyCollection<PaymentRoutingRecord> before,
        IReadOnlyCollection<PaymentRoutingRecord> after)
        => chargedSpacePaths.Any(path =>
            PaymentRoutingResolutionPolicy.Resolve(path, before) != PaymentRoutingResolutionPolicy.Resolve(path, after));

    public static bool IsSplit(IReadOnlySet<int?> stores) => stores.Count > 1;

    public static bool ShouldReject(
        IReadOnlyCollection<string> chargedSpacePaths,
        IReadOnlyCollection<PaymentRoutingRecord> before,
        IReadOnlyCollection<PaymentRoutingRecord> after)
    {
        if (chargedSpacePaths.Count < 2) return false;
        if (!ChangesAnyStore(chargedSpacePaths, before, after)) return false;

        var afterCount = GetStores(chargedSpacePaths, after).Count;
        return afterCount > 1 && afterCount >= GetStores(chargedSpacePaths, before).Count;
    }
}
