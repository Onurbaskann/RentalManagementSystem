using KiraTakip.Data;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Common;
using KiraTakip.Repositories.Interfaces.Pricing;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Repositories.Pricing;

public class LeaseRateRepository(
    ApplicationDbContext ctx) : RepositoryBase<LeaseRate>(ctx), ILeaseRateRepository
{
    public async Task<RateValueDto?> GetRateAsync(int leaseId, int chargeTypeId)
        => await _dbSet.AsNoTracking()
            .Where(r => r.LeaseId == leaseId && r.ChargeTypeId == chargeTypeId
                && r.Source == LeaseRateSource.LeaseSpecific
                && r.CalculationMethod != null && r.UnitValue != null && r.KdvRate != null)
            .OrderBy(r => r.LeaseAreaId)
            .ThenBy(r => r.EffectiveFrom)
            .Select(r => new RateValueDto
            {
                CalculationMethod = r.CalculationMethod!.Value,
                UnitValue = r.UnitValue!.Value,
                KdvRate = r.KdvRate!.Value
            })
            .FirstOrDefaultAsync();

    public async Task<List<(int LeaseId, int ChargeTypeId, RateValueDto Rate)>> GetRatesAsync(
        IReadOnlyCollection<int> leaseIds, IReadOnlyCollection<int> chargeTypeIds)
    {
        var rows = await _dbSet.AsNoTracking()
            .Where(r => leaseIds.Contains(r.LeaseId) && chargeTypeIds.Contains(r.ChargeTypeId)
                && r.Source == LeaseRateSource.LeaseSpecific
                && r.CalculationMethod != null && r.UnitValue != null && r.KdvRate != null)
            .Select(r => new
            {
                r.LeaseId,
                r.ChargeTypeId,
                r.LeaseAreaId,
                r.EffectiveFrom,
                CalculationMethod = r.CalculationMethod!.Value,
                UnitValue = r.UnitValue!.Value,
                KdvRate = r.KdvRate!.Value
            })
            .ToListAsync();

        return rows
            .GroupBy(r => (r.LeaseId, r.ChargeTypeId))
            .Select(group => group.OrderBy(r => r.LeaseAreaId).ThenBy(r => r.EffectiveFrom).First())
            .Select(r => (r.LeaseId, r.ChargeTypeId, new RateValueDto
            {
                CalculationMethod = r.CalculationMethod,
                UnitValue = r.UnitValue,
                KdvRate = r.KdvRate
            }))
            .ToList();
    }

    public async Task ReplaceAsync(int leaseId, int tenantId, DateTime leaseStartDate, IReadOnlyCollection<LeaseRate> rates)
    {
        var existingRates = await _dbSet.Where(rate => rate.LeaseId == leaseId).ToListAsync();
        _dbSet.RemoveRange(existingRates.Where(rate => rate.FrozenAt == null));
        var frozenKeys = existingRates
            .Where(rate => rate.FrozenAt != null)
            .Select(rate => (rate.LeaseAreaId, rate.ChargeTypeId, rate.EffectiveFrom))
            .ToHashSet();
        if (rates.Count == 0) return;

        var tenantCategoryId = await ctx.Tenants
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => tenant.TenantCategoryId)
            .FirstAsync();
        await ctx.LeaseAreas.Where(area => area.LeaseId == leaseId).ToListAsync();
        var areas = ctx.LeaseAreas.Local
            .Where(area => area.LeaseId == leaseId && ctx.Entry(area).State != EntityState.Deleted)
            .OrderBy(area => area.Id)
            .ToList();

        var effectiveFrom = new DateTime(leaseStartDate.Year, leaseStartDate.Month, 1);
        foreach (var template in rates)
        {
            foreach (var area in areas)
            {
                if (frozenKeys.Contains((area.Id, template.ChargeTypeId, effectiveFrom))) continue;
                await _dbSet.AddAsync(new LeaseRate
                {
                    LeaseId = leaseId,
                    LeaseArea = area,
                    ChargeTypeId = template.ChargeTypeId,
                    EffectiveFrom = effectiveFrom,
                    TenantCategoryId = tenantCategoryId,
                    Source = LeaseRateSource.LeaseSpecific,
                    CalculationMethod = template.CalculationMethod,
                    UnitValue = template.UnitValue,
                    KdvRate = template.KdvRate
                });
            }
        }
    }

    public Task<List<LeaseRate>> GetWithChargeTypeAsync(int leaseId)
        => _dbSet
            .Include(rate => rate.ChargeType)
            .Where(rate => rate.LeaseId == leaseId
                && rate.Source == LeaseRateSource.LeaseSpecific
                && rate.CalculationMethod != null && rate.UnitValue != null && rate.KdvRate != null
                && rate.LeaseAreaId == _dbSet
                    .Where(other => other.LeaseId == leaseId && other.ChargeTypeId == rate.ChargeTypeId
                        && other.Source == LeaseRateSource.LeaseSpecific && other.UnitValue != null)
                    .Min(other => other.LeaseAreaId)
                && rate.EffectiveFrom == _dbSet
                    .Where(other => other.LeaseId == leaseId && other.ChargeTypeId == rate.ChargeTypeId
                        && other.LeaseAreaId == rate.LeaseAreaId
                        && other.Source == LeaseRateSource.LeaseSpecific && other.UnitValue != null)
                    .Max(other => other.EffectiveFrom))
            .ToListAsync();

    public Task<List<LeaseRate>> GetAllForLeaseAsync(int leaseId)
        => _dbSet.Where(rate => rate.LeaseId == leaseId).ToListAsync();

    public Task<List<LeaseRate>> GetFrozenForLeaseAsync(int leaseId)
        => _dbSet.AsNoTracking()
            .Where(rate => rate.LeaseId == leaseId && rate.FrozenAt != null)
            .ToListAsync();

    public Task<List<LeaseRate>> GetFrozenForLeasesAsync(IReadOnlyCollection<int> leaseIds)
    {
        var ids = leaseIds.ToList();
        return _dbSet.AsNoTracking()
            .Where(rate => ids.Contains(rate.LeaseId) && rate.FrozenAt != null)
            .ToListAsync();
    }

    public async Task UpsertFrozenFromMonthAsync(
        int leaseId, int tenantId, DateTime effectiveFrom, DateTime frozenAt, IReadOnlyCollection<LeaseRate> rates)
    {
        if (rates.Count == 0) return;

        var tenantCategoryId = await ctx.Tenants
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => tenant.TenantCategoryId)
            .FirstAsync();
        var areaIds = await ctx.LeaseAreas
            .Where(area => area.LeaseId == leaseId)
            .OrderBy(area => area.Id)
            .Select(area => area.Id)
            .ToListAsync();
        var existing = await _dbSet
            .Where(rate => rate.LeaseId == leaseId && rate.EffectiveFrom == effectiveFrom)
            .ToListAsync();

        foreach (var template in rates)
        {
            foreach (var areaId in areaIds)
            {
                var row = existing.FirstOrDefault(rate =>
                    rate.LeaseAreaId == areaId && rate.ChargeTypeId == template.ChargeTypeId);
                if (row == null)
                {
                    row = new LeaseRate
                    {
                        LeaseId = leaseId,
                        LeaseAreaId = areaId,
                        ChargeTypeId = template.ChargeTypeId,
                        EffectiveFrom = effectiveFrom
                    };
                    await _dbSet.AddAsync(row);
                    existing.Add(row);
                }

                row.TenantCategoryId = tenantCategoryId;
                row.Source = LeaseRateSource.LeaseSpecific;
                row.SourceSpaceId = null;
                row.SourceSpaceRateId = null;
                row.SourceRateScheduleId = null;
                row.CalculationMethod = template.CalculationMethod;
                row.UnitValue = template.UnitValue;
                row.KdvRate = template.KdvRate;
                row.FrozenAt = frozenAt;
            }
        }
    }

    public async Task SoftDeleteByLeaseIdAsync(int leaseId)
    {
        var rates = await _dbSet.Where(rate => rate.LeaseId == leaseId && rate.FrozenAt == null).ToListAsync();
        foreach (var rate in rates)
        {
            rate.IsDeleted = true;
            rate.IsActive = false;
        }
    }
}
