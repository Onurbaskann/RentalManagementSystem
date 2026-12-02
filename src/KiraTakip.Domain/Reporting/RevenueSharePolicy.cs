namespace KiraTakip.Domain.Reporting;

// K33/K49/K56: bir kaleme düşen tutarın detaylara (alan paylarına) bölünmesi.
// Ağırlıklar çağıran tarafından K49 sırasıyla verilir (LeaseAreaId artan, eşitlikte detay Id artan); "son" en sondaki detaydır.
public static class RevenueSharePolicy
{
    public static IReadOnlyList<decimal> Split(decimal amount, IReadOnlyList<decimal> weights)
    {
        var count = weights.Count;
        if (count == 0)
            return [];

        var shares = new decimal[count];
        var totalWeight = weights.Sum();
        var remaining = amount;

        // Fazla ödeme (tutar > Σağırlık), negatif tutar veya Σağırlık = 0: pay ağırlığı aşabilir;
        // ilk n-1 pay oransal yuvarlanır, fazla/kalan son detaya düşer.
        var capped = amount >= 0m && totalWeight > 0m && amount <= totalWeight;

        for (var i = 0; i < count - 1; i++)
        {
            if (totalWeight == 0m || weights[i] == 0m)
                continue;

            var share = Math.Round(amount * weights[i] / totalWeight, 2, MidpointRounding.AwayFromZero);
            if (capped)
                share = Math.Min(share, weights[i]);
            share = Math.Min(share, remaining);
            shares[i] = share;
            remaining -= share;
        }

        var last = count - 1;
        if (capped && remaining > weights[last])
        {
            // Son paya sığmayan fazla, sondan başa doğru kapasitesi (ağırlık - pay) olan detaylara eklenir.
            var excess = remaining - weights[last];
            remaining = weights[last];
            for (var i = count - 2; i >= 0 && excess > 0m; i--)
            {
                var add = Math.Min(excess, weights[i] - shares[i]);
                shares[i] += add;
                excess -= add;
            }
        }

        shares[last] = remaining;
        return shares;
    }
}
