using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Financial;

public static class VatPolicy
{
    public const decimal RateMin = 0m;
    public const decimal RateMax = 100m;
    public const int RateDecimals = 2;
    public const decimal RateStep = 0.01m;
    // Yeni tarife girişinde önerilen KDV oranı (alan tarifesinde üst alan tarifesi yoksa, genel tarife boş hücre / yeni yıl, rezervasyon kuralı).
    public const decimal DefaultRate = 20m;
    public const string InvalidRateMessage = "KDV oranı 0–100 arasında ve en fazla 2 ondalıklı olmalıdır.";

    public static bool IsValidRate(decimal vatRate)
        => FieldRules.IsInRange(vatRate, RateMin, RateMax)
            && FieldRules.HasAtMostDecimals(vatRate, RateDecimals);

    public static decimal CalculateAmount(decimal amountExcludingVat, decimal vatRate)
        => Math.Round(amountExcludingVat * vatRate / 100m, 2, MidpointRounding.ToEven);

    public static decimal CalculateIncludedAmount(decimal amountExcludingVat, decimal vatRate)
        => amountExcludingVat + CalculateAmount(amountExcludingVat, vatRate);
}
