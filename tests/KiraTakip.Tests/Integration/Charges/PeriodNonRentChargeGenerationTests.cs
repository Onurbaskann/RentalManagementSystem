using KiraTakip.Data;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Settings;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

// Kira dışı kalemler: Aylık Sabit dönemdeki ay sayısıyla çarpılır, ilk ay tek sefer yalnız ilk dönemde bir kez kesilir.
[Collection("Database collection")]
public sealed class PeriodNonRentChargeGenerationTests : IDisposable
{
    private static readonly DateTime Start = new(2029, 10, 18);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly LeaseServiceTestHarness _harness;

    public PeriodNonRentChargeGenerationTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _harness = new LeaseServiceTestHarness(_ctx);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private sealed record Scenario(int LeaseId, int RentTypeId, int MonthlyTypeId, int OneTimeTypeId);

    private ChargeGenerationService CreateGeneration() => new(
        new ChargeRepository(_ctx),
        new ChargeTypeRepository(_ctx),
        new UnitOfWork(_ctx),
        new RateResolverService(
            new LeaseRateRepository(_ctx),
            new SpaceRateResolver(
                new SpaceRepository(_ctx, TestBusinessClock.Create()),
                new SpaceRateRepository(_ctx),
                new RateScheduleRepository(_ctx)),
            new LeaseRepository(_ctx, TestBusinessClock.Create()),
            new TenantRepository(_ctx, TestBusinessClock.Create())),
        new LeaseRepository(_ctx, TestBusinessClock.Create()),
        new LeaseRateRepository(_ctx),
        new SpaceRepository(_ctx, TestBusinessClock.Create()),
        new TenantRepository(_ctx, TestBusinessClock.Create()),
        TestScopes.Global(), TestBusinessClock.Create(), new ChargeLineItemRepository(_ctx),
        new TestOperationalPolicyProvider(new OperationalPolicySettings { AnchoredMonthlyPeriods = _harness.AnchoredMonthly }));

    // Kira 5.000, aylık sabit kalem 500, ilk ay tek sefer 1.000 (alan tarifesi, KDV 0).
    private async Task<Scenario> FrozenLeaseAsync(BillingPeriod period, DateTime end, bool isRentFree = false)
    {
        var seed = await _harness.SeedAsync();
        foreach (var other in await _ctx.ChargeTypes.Where(type => type.Id != seed.RentChargeTypeId).ToListAsync())
            other.IsActive = false;
        var monthly = new ChargeType { Name = "Ortak", Code = $"ORT_{seed.Suffix}", Behavior = ChargeTypeBehavior.MonthlyFixed };
        var oneTime = new ChargeType { Name = "Depozito", Code = $"DEP_{seed.Suffix}", Behavior = ChargeTypeBehavior.FirstMonthOneTime };
        _ctx.ChargeTypes.AddRange(monthly, oneTime);
        await _ctx.SaveChangesAsync();

        var space = await _ctx.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        var categoryId = await _ctx.Tenants.Where(tenant => tenant.Id == seed.TenantId)
            .Select(tenant => tenant.TenantCategoryId).SingleAsync();
        await SpaceTestSeed.AddRateAsync(_ctx, space, categoryId, seed.RentChargeTypeId, 5000);
        await SpaceTestSeed.AddRateAsync(_ctx, space, categoryId, monthly.Id, 500);
        await SpaceTestSeed.AddRateAsync(_ctx, space, categoryId, oneTime.Id, 1000);

        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [seed.SpaceId], seed.TenantId, Start, end, 0, "Kira dışı dönem testi", [],
            IsRentFree: isRentFree, BillingPeriod: period));
        var lease = await _ctx.Leases.SingleAsync(item => item.Id == id);
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, id, anchoredMonthly: _harness.AnchoredMonthly);
        return new Scenario(id, seed.RentChargeTypeId, monthly.Id, oneTime.Id);
    }

    private async Task<List<Charge>> GenerateAsync(Scenario scenario)
    {
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(scenario.LeaseId));
        _ctx.ChangeTracker.Clear();
        return await _ctx.Charges.AsNoTracking()
            .Include(charge => charge.LineItems)
            .Where(charge => charge.LeaseId == scenario.LeaseId)
            .OrderBy(charge => charge.PeriodStart)
            .ToListAsync();
    }

    private static decimal Line(Charge charge, int chargeTypeId)
        => charge.LineItems.Single(line => line.ChargeTypeId == chargeTypeId).Amount;

    [Theory]
    [InlineData(BillingPeriod.Monthly, true, 1)]
    [InlineData(BillingPeriod.Quarterly, false, 3)]
    [InlineData(BillingPeriod.Yearly, false, 12)]
    public async Task Generate_ShouldMultiplyMonthlyItemsAndChargeOneTimeItemOnce(BillingPeriod period, bool anchored, int months)
    {
        _harness.AnchoredMonthly = anchored;
        var scenario = await FrozenLeaseAsync(period, Start.AddMonths(months * 3).AddDays(-1));

        var frozen = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == scenario.LeaseId)
            .ToDictionaryAsync(rate => rate.ChargeTypeId);
        var charges = await GenerateAsync(scenario);

        Assert.NotEqual(LeaseRateSource.NotCharged, frozen[scenario.MonthlyTypeId].Source);
        Assert.Equal(500m * months, frozen[scenario.MonthlyTypeId].UnitValue);
        Assert.Equal(1000m, frozen[scenario.OneTimeTypeId].UnitValue);
        Assert.Equal(3, charges.Count);
        Assert.Equal(5500m * months + 1000m, charges[0].ExpectedAmount);
        Assert.All(charges.Skip(1), charge => Assert.Equal(5500m * months, charge.ExpectedAmount));
    }

    [Fact]
    public async Task Generate_ShortLastPeriod_ShouldProrateNonRentItem()
    {
        var scenario = await FrozenLeaseAsync(BillingPeriod.Quarterly, new DateTime(2030, 6, 30));

        var last = (await GenerateAsync(scenario))[^1];

        Assert.Equal(new DateTime(2030, 4, 18), last.PeriodStart);
        Assert.Equal(1219.78m, Line(last, scenario.MonthlyTypeId));
        Assert.DoesNotContain(last.LineItems, line => line.ChargeTypeId == scenario.OneTimeTypeId);
    }

    [Fact]
    public async Task Generate_RentFreeQuarterly_ShouldChargeOnlyNonRentItems()
    {
        var scenario = await FrozenLeaseAsync(BillingPeriod.Quarterly, new DateTime(2030, 4, 17), isRentFree: true);

        var charges = await GenerateAsync(scenario);

        Assert.Equal([2500m, 1500m], charges.Select(charge => charge.ExpectedAmount).ToArray());
        Assert.All(charges, charge => Assert.DoesNotContain(charge.LineItems, line => line.ChargeTypeId == scenario.RentTypeId));
    }

    [Fact]
    public async Task Generate_RateChangeMidPeriod_ShouldUsePeriodStartRate()
    {
        var scenario = await FrozenLeaseAsync(BillingPeriod.Quarterly, new DateTime(2030, 4, 17));
        var first = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .SingleAsync(rate => rate.LeaseId == scenario.LeaseId && rate.ChargeTypeId == scenario.MonthlyTypeId);
        _ctx.SozlesmeTarifeler.Add(new LeaseRate
        {
            LeaseId = first.LeaseId,
            LeaseAreaId = first.LeaseAreaId,
            ChargeTypeId = first.ChargeTypeId,
            TenantCategoryId = first.TenantCategoryId,
            EffectiveFrom = new DateTime(2029, 12, 1),
            Source = LeaseRateSource.LeaseSpecific,
            CalculationMethod = CalculationMethod.Fixed,
            UnitValue = 1800m,
            KdvRate = 0m,
            FrozenAt = first.FrozenAt
        });
        await _ctx.SaveChangesAsync();

        var charges = await GenerateAsync(scenario);

        Assert.Equal([1500m, 1800m], charges.Select(charge => Line(charge, scenario.MonthlyTypeId)).ToArray());
    }
}
