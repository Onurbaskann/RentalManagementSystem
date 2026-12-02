using KiraTakip.Models.Enums;

namespace KiraTakip.Services.Interfaces.Pricing;

public sealed record FrozenRateResolution(
    CalculationMethod CalculationMethod,
    decimal UnitValue,
    decimal KdvRate,
    LeaseRateSource Source,
    int? SourceSpaceId,
    int? SourceSpaceRateId,
    int? SourceRateScheduleId);

public interface ISpaceRateResolver
{
    // Alanın kendi tarifesi > en yakın ata > genel tarife (yıl düşmesi dahil). Sözleşme override bu katmanda yok.
    Task<RateSnapshot?> ResolveAsync(int spaceId, int tenantCategoryId, int chargeTypeId, DateTime donem);

    // Dondurma (K55): alan, sonra atalar (yakından uzağa), sonra yalnız freezeYear genel tarifesi. Yıla düşme yok.
    Task<FrozenRateResolution?> ResolveForFreezeAsync(int spaceId, int tenantCategoryId, int chargeTypeId, int freezeYear);
}
