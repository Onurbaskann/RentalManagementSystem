namespace KiraTakip.Domain.Payments;

public sealed record PaymentRoutingRecord(string? SpacePath, int StoreId);

public static class PaymentRoutingResolutionPolicy
{
    public static int? Resolve(string spacePath, IEnumerable<PaymentRoutingRecord> records)
    {
        PaymentRoutingRecord? best = null;
        foreach (var record in records)
        {
            if (record.SpacePath == null)
            {
                best ??= record;
                continue;
            }

            if (!spacePath.StartsWith(record.SpacePath, StringComparison.Ordinal)) continue;
            if (best?.SpacePath == null || record.SpacePath.Length > best.SpacePath.Length)
                best = record;
        }

        return best?.StoreId;
    }
}
