using KiraTakip.Data;
using KiraTakip.Domain.Financial;
using KiraTakip.Domain.Pricing;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Catalog;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Spaces;

namespace KiraTakip.Services.Spaces;

public class SpaceRateService(
    ISpaceRateRepository rateRepository,
    ISpaceRepository spaceRepository,
    ICategoryRepository categoryRepository,
    IChargeTypeRepository chargeTypeRepository,
    IPermissionScopeReader scopeReader,
    IReferenceRateService referenceRateService,
    IUnitOfWork uow) : ISpaceRateService
{
    private const string ValueField = "UnitValue";
    private const string KdvField = "KdvRate";
    private const string MethodField = "CalculationMethod";
    private const string ForbiddenCode = "Space.Forbidden";

    public async Task<List<SpaceRateDto>> GetListAsync(GetSpaceRatesInput input)
    {
        await GetSpaceInScopeAsync(input.SpaceId);
        return (await rateRepository.GetBySpaceAsync(input.SpaceId))
            .Select(r => new SpaceRateDto(
                r.Id, r.SpaceId, r.TenantCategoryId, r.ChargeTypeId, r.CalculationMethod, r.UnitValue, r.KdvRate))
            .ToList();
    }

    public async Task<List<SpaceDescendantRateDto>> GetDescendantRatesAsync(GetSpaceDescendantRatesInput input)
    {
        var space = await GetSpaceInScopeAsync(input.SpaceId);
        var rows = await rateRepository.GetDescendantRowsAsync(space.Id, space.Path);
        if (rows.Count == 0)
            return [];

        var names = (await spaceRepository.GetTreeRowsAsync(space.Path)).ToDictionary(r => r.Id, r => r.Name);
        return rows
            .Select(r => new SpaceDescendantRateDto(
                r.SpaceId, r.Code, r.Name, SpaceTreePolicy.GetRelativeNamePath(r.Path, space.Id, names),
                r.CategoryName, r.ChargeTypeName, r.CalculationMethod, r.UnitValue, r.KdvRate))
            .ToList();
    }

    public Task<decimal?> GetDefaultKdvRateAsync() => referenceRateService.GetKdvRateAsync();

    public async Task<int> SaveAsync(SpaceRateInput input)
    {
        await GetSpaceInScopeAsync(input.SpaceId);
        Guard.NotFound(await categoryRepository.GetByIdAsync(input.TenantCategoryId), "Kiracı kategorisi bulunamadı.");
        Guard.NotFound(await chargeTypeRepository.GetByIdAsync(input.ChargeTypeId), "Borç tipi bulunamadı.");

        Guard.InvalidField(input.KdvRate is null, KdvField, "KDV oranı zorunludur.", "SPACE_RATE_KDV_REQUIRED");
        Guard.InvalidField(input.UnitValue is null, ValueField, "Tutar zorunludur.", "SPACE_RATE_VALUE_REQUIRED");
        var kdvRate = input.KdvRate!.Value;
        var unitValue = input.UnitValue!.Value;

        Guard.InvalidField(
            !VatPolicy.IsValidRate(kdvRate),
            KdvField,
            VatPolicy.InvalidRateMessage,
            "SPACE_RATE_INVALID_KDV");
        Guard.InvalidField(
            !RateValueInputRules.IsValidUnitValue(unitValue),
            ValueField,
            RateValueInputRules.InvalidUnitValueMessage,
            "SPACE_RATE_INVALID_VALUE");
        Guard.InvalidField(
            !RateValuePolicy.IsValid(unitValue, kdvRate, input.CalculationMethod),
            MethodField,
            "Hesaplama yöntemi geçersiz.",
            "SPACE_RATE_INVALID_METHOD");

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
        rate.UnitValue = unitValue;
        rate.KdvRate = kdvRate;
        await uow.SaveChangesAsync();
        return rate.Id;
    }

    public async Task DeleteAsync(DeleteSpaceRateInput input)
    {
        await GetSpaceInScopeAsync(input.ExpectedSpaceId);
        var rate = Guard.NotFound(await rateRepository.GetByIdAsync(input.RateId), "Tarife bulunamadı.");
        Guard.NotFound(rate.SpaceId == input.ExpectedSpaceId ? rate : null, "Tarife bulunamadı.");
        await rateRepository.DeleteAsync(input.RateId);
        await uow.SaveChangesAsync();
    }

    private async Task<Space> GetSpaceInScopeAsync(int spaceId)
    {
        var space = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), "Alan bulunamadı.");
        Guard.Forbidden(!scopeReader.IsSpaceInScope(space.Path), "Bu alan için yetkiniz yok.", ForbiddenCode);
        return space;
    }
}
