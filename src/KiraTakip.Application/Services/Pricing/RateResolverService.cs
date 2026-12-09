using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Pricing;
using KiraTakip.Repositories.Interfaces.Tenants;
using KiraTakip.Services.Interfaces.Pricing;

namespace KiraTakip.Services.Pricing;

public class RateResolverService(
    ILeaseRateRepository leaseRateRepository,
    ISpaceRateResolver spaceRateResolver,
    ILeaseRepository sozlesmeRepository,
    ITenantRepository tenantRepository) : IRateResolverService
{
    // Sıra: sözleşme override > alan zinciri (alan, sonra atalar) > genel tarife (ISpaceRateResolver).
    public async Task<RateSnapshot?> ResolveAsync(ResolveRateInput input)
    {
        var spaceId = input.SpaceId;
        if (input.LeaseId.HasValue)
        {
            var sozRate = await leaseRateRepository.GetRateAsync(input.LeaseId.Value, input.ChargeTypeId);
            if (sozRate != null)
                return new RateSnapshot
                {
                    CalculationMethod = sozRate.CalculationMethod,
                    UnitValue = sozRate.UnitValue,
                    KdvRate = sozRate.KdvRate,
                    SourceType = LineItemSourceType.LeaseRateOverride
                };
        }

        int? tenantCategoryId = null;

        if (input.LeaseId.HasValue)
        {
            var info = await sozlesmeRepository.GetSpaceAndCategoryAsync(input.LeaseId.Value);
            if (info != null)
            {
                tenantCategoryId = info.Value.TenantCategoryId;
                // Sözleşmeli çağrıda alan sözleşmeden gelir (BatchRateResolver ile aynı); girdi spaceId yok sayılır.
                spaceId = info.Value.SpaceId;
            }
        }
        else if (input.TenantId.HasValue)
        {
            tenantCategoryId = await tenantRepository.GetCategoryIdAsync(input.TenantId.Value);
        }

        if (!tenantCategoryId.HasValue) return null;

        return await spaceRateResolver.ResolveAsync(
            new ResolveSpaceRateInput(spaceId, tenantCategoryId.Value, input.ChargeTypeId, input.Period));
    }
}
