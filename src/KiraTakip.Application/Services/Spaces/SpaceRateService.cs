using KiraTakip.Data;
using KiraTakip.Domain.Financial;
using KiraTakip.Domain.Pricing;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Catalog;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Spaces;

namespace KiraTakip.Services.Spaces;

public class SpaceRateService(
    ISpaceRateRepository rateRepository,
    ISpaceRepository spaceRepository,
    ICategoryRepository categoryRepository,
    IChargeTypeRepository chargeTypeRepository,
    IPermissionScopeReader scopeReader,
    IUnitOfWork uow) : ISpaceRateService
{
    private const string ValueField = "UnitValue";
    private const string SpaceField = "SpaceId";
    private const string ForbiddenCode = "Space.Forbidden";

    public async Task<List<SpaceRateDto>> GetListAsync(int spaceId)
    {
        await GetSpaceInScopeAsync(spaceId);
        return (await rateRepository.GetBySpaceAsync(spaceId))
            .Select(r => new SpaceRateDto(
                r.Id, r.SpaceId, r.TenantCategoryId, r.ChargeTypeId, r.CalculationMethod, r.UnitValue, r.KdvRate))
            .ToList();
    }

    public async Task<int> SaveAsync(SpaceRateInput input)
    {
        var space = await GetSpaceInScopeAsync(input.SpaceId);
        Guard.InvalidField(
            space.Usage == SpaceUsage.NotRentable,
            SpaceField,
            "Kiralanamaz alana tarife girilemez.",
            "SPACE_RATE_NOT_RENTABLE");
        Guard.NotFound(await categoryRepository.GetByIdAsync(input.TenantCategoryId), "Kiracı kategorisi bulunamadı.");
        var chargeType = Guard.NotFound(await chargeTypeRepository.GetByIdAsync(input.ChargeTypeId), "Borç tipi bulunamadı.");

        Guard.InvalidField(
            !VatPolicy.IsValidRate(input.KdvRate),
            "KdvRate",
            VatPolicy.InvalidRateMessage,
            "SPACE_RATE_INVALID_KDV");
        Guard.InvalidField(
            !RateValueInputRules.IsValidUnitValue(input.UnitValue),
            ValueField,
            RateValueInputRules.InvalidUnitValueMessage,
            "SPACE_RATE_INVALID_VALUE");
        Guard.InvalidField(
            !RateValuePolicy.IsValid(input.UnitValue, input.KdvRate, input.CalculationMethod, chargeType.Behavior),
            ValueField,
            "Tarife değerleri geçersiz.",
            "SPACE_RATE_INVALID_VALUE");

        var rate = await rateRepository.GetByKeyAsync(input.SpaceId, input.TenantCategoryId, input.ChargeTypeId);
        if (rate == null)
        {
            rate = new SpaceRate
            {
                SpaceId = input.SpaceId,
                TenantCategoryId = input.TenantCategoryId,
                ChargeTypeId = input.ChargeTypeId
            };
            await rateRepository.AddAsync(rate);
        }
        rate.CalculationMethod = input.CalculationMethod;
        rate.UnitValue = input.UnitValue;
        rate.KdvRate = input.KdvRate;
        await uow.SaveChangesAsync();
        return rate.Id;
    }

    public async Task DeleteAsync(int expectedSpaceId, int rateId)
    {
        await GetSpaceInScopeAsync(expectedSpaceId);
        var rate = Guard.NotFound(await rateRepository.GetByIdAsync(rateId), "Tarife bulunamadı.");
        Guard.NotFound(rate.SpaceId == expectedSpaceId ? rate : null, "Tarife bulunamadı.");
        await rateRepository.DeleteAsync(rateId);
        await uow.SaveChangesAsync();
    }

    private async Task<Space> GetSpaceInScopeAsync(int spaceId)
    {
        var space = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), "Alan bulunamadı.");
        Guard.Forbidden(!scopeReader.IsSpaceInScope(space.Path), "Bu alan için yetkiniz yok.", ForbiddenCode);
        return space;
    }
}
