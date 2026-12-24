using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Services.Leases;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Pricing;
using KiraTakip.Services.Reporting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class LeaseAreaChargeGenerationTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public LeaseAreaChargeGenerationTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private RateResolverService CreateResolver() => new(
        new LeaseRateRepository(_ctx),
        new SpaceRateResolver(
            new SpaceRepository(_ctx, TestBusinessClock.Create()),
            new SpaceRateRepository(_ctx),
            new RateScheduleRepository(_ctx)),
        new LeaseRepository(_ctx, TestBusinessClock.Create()),
        new TenantRepository(_ctx, TestBusinessClock.Create()));

    private ChargeGenerationService CreateGeneration() => new(
        new ChargeRepository(_ctx),
        new ChargeTypeRepository(_ctx),
        new UnitOfWork(_ctx),
        CreateResolver(),
        new LeaseRepository(_ctx, TestBusinessClock.Create()),
        new LeaseRateRepository(_ctx),
        new SpaceRepository(_ctx, TestBusinessClock.Create()),
        new TenantRepository(_ctx, TestBusinessClock.Create()),
        TestScopes.Global(), TestBusinessClock.Create(), new ChargeLineItemRepository(_ctx), new TestOperationalPolicyProvider());

    private StatisticsService CreateStatistics() => new(
        new ChargeTypeRepository(_ctx),
        new LeaseRepository(_ctx, TestBusinessClock.Create()),
        new LeaseRateRepository(_ctx),
        CreateResolver(),
        new BatchRateResolver(
            new LeaseRateRepository(_ctx),
            new SpaceRepository(_ctx, TestBusinessClock.Create()),
            new SpaceRateRepository(_ctx),
            new RateScheduleRepository(_ctx),
            new LeaseRepository(_ctx, TestBusinessClock.Create())),
        new TestOperationalPolicyProvider(), TestBusinessClock.Create());

    private record Seed(Space Parent, Space Space, Category Category, ChargeType Fee);

    private async Task<Seed> SeedAsync(decimal unitArea = 60m)
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var fee = new ChargeType { Name = "Aidat", Code = $"AIDAT_{uid}", Behavior = ChargeTypeBehavior.MonthlyFixed };
        var category = new Category { Type = CategoryType.Tenant, Name = "Kategori", Code = $"KAT_{uid}" };
        _ctx.ChargeTypes.Add(fee);
        _ctx.Kategoriler.Add(category);
        await _ctx.SaveChangesAsync();

        var parent = await SpaceTestSeed.AddRootAsync(_ctx, "Test Plaza");
        var space = await SpaceTestSeed.AddChildAsync(_ctx, parent, "Alan 1", unitArea);
        return new Seed(parent, space, category, fee);
    }

    private async Task AddPropertyRateAsync(Seed seed, int chargeTypeId, decimal value, CalculationMethod method)
    {
        await SpaceTestSeed.AddRateAsync(_ctx, seed.Parent, seed.Category.Id, chargeTypeId, value, method, 20);
    }

    private async Task<Lease> AddLeaseAsync(Seed seed, decimal? rentedArea, bool inGroup = false)
    {
        LeaseGroup? group = null;
        if (inGroup)
        {
            group = new LeaseGroup { SpaceId = seed.Space.Id };
            _ctx.Set<LeaseGroup>().Add(group);
            await _ctx.SaveChangesAsync();
        }

        var tenant = new Tenant { TenantNo = $"T{Guid.NewGuid():N}"[..12], Name = $"Kiracı {Guid.NewGuid():N}"[..20], TenantCategoryId = seed.Category.Id };
        _ctx.Tenants.Add(tenant);
        await _ctx.SaveChangesAsync();

        var lease = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 1, 31),
            Status = LeaseStatus.Active,
            LeaseGroupId = group?.Id
        };
        _ctx.Leases.Add(lease);
        await _ctx.SaveChangesAsync();

        _ctx.LeaseAreas.Add(new LeaseArea
        {
            LeaseId = lease.Id,
            SpaceId = seed.Space.Id,
            RentedArea = rentedArea ?? seed.Space.Area,
            SnapshotPath = seed.Space.Path
        });
        await _ctx.SaveChangesAsync();

        return lease;
    }

    private async Task<decimal> GenerateAndGetAmountAsync(Lease lease, int chargeTypeId)
    {
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        return await _ctx.Charges
            .Where(charge => charge.LeaseId == lease.Id)
            .SelectMany(charge => charge.LineItems)
            .Where(item => item.ChargeTypeId == chargeTypeId)
            .Select(item => item.Amount)
            .SingleAsync();
    }

    [Fact]
    public async Task FixedUpperLayerRate_InLeaseGroup_ShouldBeProportionalToRentedArea()
    {
        var seed = await SeedAsync();
        await AddPropertyRateAsync(seed, seed.Fee.Id, 6000m, CalculationMethod.Fixed);
        var a = await AddLeaseAsync(seed, 20m, inGroup: true);
        var b = await AddLeaseAsync(seed, 40m, inGroup: true);

        Assert.Equal(2000m, await GenerateAndGetAmountAsync(a, seed.Fee.Id));
        Assert.Equal(4000m, await GenerateAndGetAmountAsync(b, seed.Fee.Id));
    }

    [Fact]
    public async Task FixedUpperLayerRate_SingleLease_ShouldIgnoreBilledArea()
    {
        var seed = await SeedAsync(unitArea: 7m);
        await AddPropertyRateAsync(seed, seed.Fee.Id, 1000m, CalculationMethod.Fixed);
        var billed = await AddLeaseAsync(seed, 5m);
        var physical = await AddLeaseAsync(seed, null);

        Assert.Equal(1000m, await GenerateAndGetAmountAsync(billed, seed.Fee.Id));
        Assert.Equal(1000m, await GenerateAndGetAmountAsync(physical, seed.Fee.Id));
    }

    [Fact]
    public async Task FixedUpperLayerRate_InLeaseGroup_ShouldProrateFixedFeeByBilledArea()
    {
        var seed = await SeedAsync(unitArea: 7m);
        await AddPropertyRateAsync(seed, seed.Fee.Id, 1000m, CalculationMethod.Fixed);
        var member = await AddLeaseAsync(seed, 5m, inGroup: true);

        Assert.Equal(714.29m, await GenerateAndGetAmountAsync(member, seed.Fee.Id));
    }

    [Fact]
    public async Task FixedLeaseRate_ShouldNotBeProportioned()
    {
        var seed = await SeedAsync();
        await AddPropertyRateAsync(seed, seed.Fee.Id, 6000m, CalculationMethod.Fixed);
        var a = await AddLeaseAsync(seed, 20m);
        var b = await AddLeaseAsync(seed, 40m);
        _ctx.SozlesmeTarifeler.Add(await SpaceTestSeed.CreateLeaseRateAsync(_ctx, a.Id, seed.Fee.Id, 1500m, CalculationMethod.Fixed, 20));
        await _ctx.SaveChangesAsync();

        Assert.Equal(1500m, await GenerateAndGetAmountAsync(a, seed.Fee.Id));
        Assert.Equal(6000m, await GenerateAndGetAmountAsync(b, seed.Fee.Id));
    }

    [Fact]
    public async Task M2Rate_ShouldUseRentedArea()
    {
        var seed = await SeedAsync();
        await AddPropertyRateAsync(seed, seed.Fee.Id, 100m, CalculationMethod.M2);
        var a = await AddLeaseAsync(seed, 20m);

        Assert.Equal(2000m, await GenerateAndGetAmountAsync(a, seed.Fee.Id));
    }

    [Fact]
    public async Task LeaseWithoutLeaseArea_ShouldKeepExistingAmounts()
    {
        var seed = await SeedAsync();
        await AddPropertyRateAsync(seed, seed.Fee.Id, 6000m, CalculationMethod.Fixed);
        await AddPropertyRateAsync(seed, 1, 100m, CalculationMethod.M2);
        var lease = await AddLeaseAsync(seed, null);

        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        var items = await _ctx.Charges
            .Where(charge => charge.LeaseId == lease.Id)
            .SelectMany(charge => charge.LineItems)
            .ToListAsync();

        Assert.Equal(6000m, items.Single(item => item.ChargeTypeId == seed.Fee.Id).Amount);
        Assert.Equal(6000m, items.Single(item => item.ChargeTypeId == 1).Amount);
    }

    [Fact]
    public async Task Statistics_ShouldUseSameMultiplier()
    {
        var seed = await SeedAsync();
        await AddPropertyRateAsync(seed, seed.Fee.Id, 6000m, CalculationMethod.Fixed);
        var a = await AddLeaseAsync(seed, 20m, inGroup: true);
        var b = await AddLeaseAsync(seed, 40m);
        var c = await AddLeaseAsync(seed, null);
        _ctx.SozlesmeTarifeler.Add(await SpaceTestSeed.CreateLeaseRateAsync(_ctx, b.Id, seed.Fee.Id, 1500m, CalculationMethod.Fixed, 20));
        await _ctx.SaveChangesAsync();
        var statistics = CreateStatistics();

        var leases = await _ctx.Leases.Include(l => l.Areas).ThenInclude(area => area.Space)
            .Where(l => l.Id == a.Id || l.Id == b.Id || l.Id == c.Id).ToListAsync();
        var contexts = leases.Select(LeaseAmountContextMapper.FromLease).ToList();
        var batch = await statistics.GetMonthlyAmountsAsync(new GetLeaseMonthlyAmountsInput(contexts));

        Assert.Equal(2000m, batch[a.Id]);
        Assert.Equal(1500m, batch[b.Id]);
        Assert.Equal(6000m, batch[c.Id]);
        Assert.Equal(2000m, await statistics.GetMonthlyAmountAsync(
            new GetLeaseMonthlyAmountInput(contexts.Single(lease => lease.LeaseId == a.Id))));
        Assert.Equal(1500m, await statistics.GetMonthlyAmountAsync(
            new GetLeaseMonthlyAmountInput(contexts.Single(lease => lease.LeaseId == b.Id))));
    }

    private async Task<(Lease Lease, Space Second)> AddTwoAreaLeaseAsync(Seed seed, decimal firstBilled, decimal secondBilled)
    {
        var second = await SpaceTestSeed.AddChildAsync(_ctx, seed.Parent, "Alan 2", 40m);
        var lease = await AddLeaseAsync(seed, firstBilled);
        _ctx.LeaseAreas.Add(new LeaseArea
        {
            LeaseId = lease.Id,
            SpaceId = second.Id,
            RentedArea = secondBilled,
            SnapshotPath = second.Path
        });
        await _ctx.SaveChangesAsync();
        return (lease, second);
    }

    private async Task<(decimal Single, decimal Batch)> StatisticsAmountsAsync(Lease lease)
    {
        var loaded = await _ctx.Leases.Include(l => l.Areas).ThenInclude(area => area.Space)
            .SingleAsync(l => l.Id == lease.Id);
        var statistics = CreateStatistics();
        var context = LeaseAmountContextMapper.FromLease(loaded);
        var single = await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountInput(context));
        var batch = await statistics.GetMonthlyAmountsAsync(new GetLeaseMonthlyAmountsInput([context]));
        return (single, batch[lease.Id]);
    }

    [Theory]
    [InlineData(CalculationMethod.M2, 100, 3000)]
    [InlineData(CalculationMethod.Fixed, 1000, 2000)]
    public async Task Statistics_MultiAreaLease_ShouldSumPerAreaBilledAreaForSingleBatchAndFrozen(
        CalculationMethod method, decimal unitValue, decimal expected)
    {
        var seed = await SeedAsync();
        await AddPropertyRateAsync(seed, seed.Fee.Id, unitValue, method);
        var (lease, _) = await AddTwoAreaLeaseAsync(seed, 20m, 10m);

        var (unfrozenSingle, unfrozenBatch) = await StatisticsAmountsAsync(lease);
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        var (frozenSingle, frozenBatch) = await StatisticsAmountsAsync(lease);

        Assert.Equal(expected, unfrozenSingle);
        Assert.Equal(expected, unfrozenBatch);
        var frozenExpected = expected + 2 * 1000m;
        Assert.Equal(frozenExpected, frozenSingle);
        Assert.Equal(frozenExpected, frozenBatch);
    }

    [Fact]
    public async Task Statistics_MultiAreaLeaseInGroup_ShouldProrateFixedFeePerAreaInAllPaths()
    {
        var seed = await SeedAsync();
        await AddPropertyRateAsync(seed, seed.Fee.Id, 1000m, CalculationMethod.Fixed);
        var (lease, _) = await AddTwoAreaLeaseAsync(seed, 30m, 10m);
        var group = new LeaseGroup { SpaceId = seed.Space.Id };
        _ctx.LeaseGroups.Add(group);
        await _ctx.SaveChangesAsync();
        lease.LeaseGroupId = group.Id;
        await _ctx.SaveChangesAsync();

        var (unfrozenSingle, unfrozenBatch) = await StatisticsAmountsAsync(lease);
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        var (frozenSingle, frozenBatch) = await StatisticsAmountsAsync(lease);

        // Dondurma yardımcısı her alana 1.000 TL sabit kira kararı ekler
        Assert.Equal(750m, unfrozenSingle);
        Assert.Equal(750m, unfrozenBatch);
        Assert.Equal(750m + 2 * 1000m, frozenSingle);
        Assert.Equal(750m + 2 * 1000m, frozenBatch);
    }

    [Fact]
    public async Task Preview_ShouldUseBilledAreaOfRequestedSpace()
    {
        var seed = await SeedAsync(unitArea: 60m);
        await AddPropertyRateAsync(seed, seed.Fee.Id, 100m, CalculationMethod.M2);
        var (lease, _) = await AddTwoAreaLeaseAsync(seed, 20m, 10m);

        var items = await CreateGeneration().ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(
            seed.Space.Id, lease.TenantId, new DateTime(2026, 1, 1), lease.Id));

        var fee = Assert.Single(items, item => item.ChargeTypeId == seed.Fee.Id);
        Assert.Equal(20m, fee.Multiplier);
        Assert.Equal(2000m, fee.Amount);
    }

    [Fact]
    public async Task Preview_SingleLease_ShouldNotScaleFixedFeeByBilledArea()
    {
        var seed = await SeedAsync(unitArea: 7m);
        await AddPropertyRateAsync(seed, seed.Fee.Id, 1000m, CalculationMethod.Fixed);
        var lease = await AddLeaseAsync(seed, 5m);

        var items = await CreateGeneration().ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(
            seed.Space.Id, lease.TenantId, new DateTime(2026, 1, 1), lease.Id));

        Assert.Equal(1000m, Assert.Single(items, item => item.ChargeTypeId == seed.Fee.Id).Amount);
    }

    [Theory]
    [InlineData(BillingPeriod.Quarterly, 3000)]
    [InlineData(BillingPeriod.Yearly, 12000)]
    public async Task Preview_PeriodLease_ShouldShowPeriodAmountOnlyForMonthlyFixed(BillingPeriod period, decimal expectedFee)
    {
        var seed = await SeedAsync(unitArea: 7m);
        var oneTime = new ChargeType
        {
            Name = "Giriş",
            Code = $"GIRIS_{Guid.NewGuid().ToString("N")[..8]}",
            Behavior = ChargeTypeBehavior.FirstMonthOneTime
        };
        _ctx.ChargeTypes.Add(oneTime);
        await _ctx.SaveChangesAsync();
        await AddPropertyRateAsync(seed, seed.Fee.Id, 1000m, CalculationMethod.Fixed);
        await AddPropertyRateAsync(seed, oneTime.Id, 500m, CalculationMethod.Fixed);
        var lease = await AddLeaseAsync(seed, 5m);

        var items = await CreateGeneration().ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(
            seed.Space.Id, lease.TenantId, new DateTime(2026, 1, 1), null, period));

        var fee = Assert.Single(items, item => item.ChargeTypeId == seed.Fee.Id);
        Assert.Equal(expectedFee, fee.UnitValue);
        Assert.Equal(expectedFee, fee.Amount);
        var entry = Assert.Single(items, item => item.ChargeTypeId == oneTime.Id);
        Assert.Equal(500m, entry.UnitValue);
        Assert.Equal(500m, entry.Amount);
    }

    [Fact]
    public async Task Preview_InvalidBillingPeriod_ShouldBeRejected()
    {
        var seed = await SeedAsync();
        var lease = await AddLeaseAsync(seed, 5m);

        var error = await Assert.ThrowsAsync<BusinessValidationException>(() => CreateGeneration().ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(
            seed.Space.Id, lease.TenantId, new DateTime(2026, 1, 1), null, (BillingPeriod)2)));
        Assert.Equal(LeaseErrorCodes.InvalidBillingPeriod, error.Code);
    }
}
