using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

internal static class SpaceTestSeed
{
    public static async Task<SpaceType> AddTypeAsync(ApplicationDbContext ctx)
    {
        var s = Guid.NewGuid().ToString("N")[..8];
        var type = new SpaceType { Code = $"ST_{s}", Name = $"Test Alan Türü {s}" };
        ctx.SpaceTypes.Add(type);
        await ctx.SaveChangesAsync();
        return type;
    }

    public static Task<Space> AddRootAsync(ApplicationDbContext ctx, string name, decimal area = 100m)
        => AddAsync(ctx, null, name, area);

    public static Task<Space> AddChildAsync(ApplicationDbContext ctx, Space parent, string name, decimal area = 50m)
        => AddAsync(ctx, parent, name, area);

    public static async Task<SpaceRate> AddRateAsync(ApplicationDbContext ctx, Space space, int categoryId,
        int chargeTypeId, decimal value, CalculationMethod method = CalculationMethod.Fixed, decimal kdv = 0m,
        bool isActive = true)
    {
        var rate = new SpaceRate
        {
            SpaceId = space.Id, TenantCategoryId = categoryId, ChargeTypeId = chargeTypeId,
            CalculationMethod = method, UnitValue = value, KdvRate = kdv, IsActive = isActive
        };
        ctx.SpaceRates.Add(rate);
        await ctx.SaveChangesAsync();
        return rate;
    }

    public static async Task<LeaseRate> CreateLeaseRateAsync(ApplicationDbContext ctx, int leaseId, int chargeTypeId,
        decimal value, CalculationMethod method = CalculationMethod.Fixed, decimal kdv = 0m)
    {
        var lease = await ctx.Leases.AsNoTracking().Where(l => l.Id == leaseId)
            .Select(l => new { l.StartDate, l.Tenant.TenantCategoryId }).FirstAsync();
        var leaseAreaId = await ctx.LeaseAreas.Where(a => a.LeaseId == leaseId).MinAsync(a => a.Id);
        return new LeaseRate
        {
            LeaseId = leaseId, LeaseAreaId = leaseAreaId, ChargeTypeId = chargeTypeId,
            EffectiveFrom = new DateTime(lease.StartDate.Year, lease.StartDate.Month, 1),
            TenantCategoryId = lease.TenantCategoryId, Source = LeaseRateSource.LeaseSpecific,
            CalculationMethod = method, UnitValue = value, KdvRate = kdv
        };
    }

    private static async Task<Space> AddAsync(ApplicationDbContext ctx, Space? parent, string name, decimal area)
    {
        var type = await AddTypeAsync(ctx);
        var space = new Space
        {
            ParentId = parent?.Id, SpaceTypeId = type.Id, Name = name,
            Code = $"S_{Guid.NewGuid():N}"[..20], Area = area, Depth = parent == null ? 0 : parent.Depth + 1
        };
        ctx.Spaces.Add(space);
        await ctx.SaveChangesAsync();
        space.Path = SpaceTreePolicy.BuildPath(parent?.Path, space.Id);
        await ctx.SaveChangesAsync();
        return space;
    }
}
