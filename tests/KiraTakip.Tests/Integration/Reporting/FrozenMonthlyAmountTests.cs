using KiraTakip.Data;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Services.Leases;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Settings;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Pricing;
using KiraTakip.Services.Reporting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class FrozenMonthlyAmountTests : IDisposable
{
    private static readonly DateTime Jan = new(2026, 1, 1);
    private static readonly DateTime Mar = new(2026, 3, 1);
    private static readonly DateTime Apr = new(2026, 4, 1);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public FrozenMonthlyAmountTests(DatabaseFixture fixture)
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

    private LeaseRateRepository RateRepository() => new(_ctx);

    private RateResolverService CreateResolver() => new(
        RateRepository(),
        new SpaceRateResolver(
            new SpaceRepository(_ctx, TestBusinessClock.Create()),
            new SpaceRateRepository(_ctx),
            new RateScheduleRepository(_ctx)),
        new LeaseRepository(_ctx, TestBusinessClock.Create()),
        new TenantRepository(_ctx, TestBusinessClock.Create()));

    private StatisticsService CreateStatistics(IOperationalPolicyProvider? policy = null) => new(
        new ChargeTypeRepository(_ctx),
        new LeaseRepository(_ctx, TestBusinessClock.Create()),
        RateRepository(),
        CreateResolver(),
        new BatchRateResolver(
            RateRepository(),
            new SpaceRepository(_ctx, TestBusinessClock.Create()),
            new SpaceRateRepository(_ctx),
            new RateScheduleRepository(_ctx),
            new LeaseRepository(_ctx, TestBusinessClock.Create())),
        policy ?? new TestOperationalPolicyProvider(), TestBusinessClock.Create());

    private ChargeGenerationService CreateGeneration(IOperationalPolicyProvider? policy = null)
        => TestChargeGeneration.Create(_ctx, policy);

    private sealed record Context(Category Category, Tenant Tenant, Space Parent);

    private async Task<Context> ContextAsync()
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var category = new Category { Type = CategoryType.Tenant, Name = "Kategori", Code = $"KAT_{uid}" };
        _ctx.Kategoriler.Add(category);
        await _ctx.SaveChangesAsync();
        var tenant = new Tenant { TenantNo = $"T{uid}", Name = $"Kiracı {uid}", TenantCategoryId = category.Id };
        _ctx.Tenants.Add(tenant);
        await _ctx.SaveChangesAsync();
        var parent = await SpaceTestSeed.AddRootAsync(_ctx, $"Kat {uid}", 500m);
        return new Context(category, tenant, parent);
    }

    private async Task<ChargeType> AddTypeAsync()
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var type = new ChargeType { Name = $"Aidat {uid}", Code = $"T_{uid}", Behavior = ChargeTypeBehavior.MonthlyFixed };
        _ctx.ChargeTypes.Add(type);
        await _ctx.SaveChangesAsync();
        return type;
    }

    private async Task<Lease> LeaseAsync(
        Context context, DateTime start, DateTime end, params (Space Space, decimal Rented)[] spaces)
    {
        var lease = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = context.Tenant.Id,
            StartDate = start,
            EndDate = end,
            Status = LeaseStatus.Active
        };
        _ctx.Leases.Add(lease);
        await _ctx.SaveChangesAsync();
        foreach (var (space, rented) in spaces)
        {
            _ctx.LeaseAreas.Add(new LeaseArea
            {
                LeaseId = lease.Id,
                SpaceId = space.Id,
                RentedArea = rented,
                SnapshotArea = space.Area,
                SnapshotPath = space.Path
            });
        }

        await _ctx.SaveChangesAsync();
        return lease;
    }

    private async Task AddRowAsync(
        Context context, Lease lease, Space space, ChargeType type, DateTime from,
        CalculationMethod? method, decimal? unit, bool notCharged = false)
    {
        var areaId = await _ctx.LeaseAreas
            .Where(area => area.LeaseId == lease.Id && area.SpaceId == space.Id)
            .Select(area => area.Id)
            .SingleAsync();
        _ctx.SozlesmeTarifeler.Add(new LeaseRate
        {
            LeaseId = lease.Id,
            LeaseAreaId = areaId,
            ChargeTypeId = type.Id,
            EffectiveFrom = from,
            TenantCategoryId = context.Category.Id,
            Source = notCharged ? LeaseRateSource.NotCharged : LeaseRateSource.LeaseSpecific,
            CalculationMethod = notCharged ? null : method,
            UnitValue = notCharged ? null : unit,
            KdvRate = notCharged ? null : 0m,
            FrozenAt = new DateTime(2026, 1, 1)
        });
        await _ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task AfterTariffChange_ShouldUseFrozenPriceAndMatchGeneratedCharge()
    {
        var context = await ContextAsync();
        var type = await AddTypeAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 80);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 3, 31), (space, 80m));
        await AddRowAsync(context, lease, space, type, Jan, CalculationMethod.M2, 400m);
        await SpaceTestSeed.AddRateAsync(_ctx, context.Parent, context.Category.Id, type.Id, 500m, CalculationMethod.M2);
        var statistics = CreateStatistics();

        var amountContext = LeaseAmountContextMapper.FromLease(lease);
        Assert.Equal(32000m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountInput(amountContext)));
        Assert.Equal(32000m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountAtMonthInput(amountContext, Jan)));
        Assert.Equal(32000m, (await statistics.GetMonthlyAmountsAsync(new GetLeaseMonthlyAmountsInput([amountContext])))[lease.Id]);
        var summary = await statistics.GetLeaseSummaryAsync(new GetLeaseSummaryInput(
            lease.Id, context.Tenant.Id, space.Id, space.Area, Jan, lease.EndDate,
            LeaseStatus.Active, new DateTime(2026, 2, 10)));
        Assert.Equal(32000m, summary.MonthlyAmount);
        Assert.Equal(384000m, summary.AnnualAmount);

        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        var charge = await _ctx.Charges.AsNoTracking()
            .Where(item => item.LeaseId == lease.Id).OrderBy(item => item.PeriodStart).FirstAsync();
        Assert.Equal(charge.ExpectedAmount, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountAtMonthInput(amountContext, Jan)));
    }

    [Theory]
    [InlineData(BillingPeriod.Monthly, 32000)]
    [InlineData(BillingPeriod.Yearly, 32000)]
    public async Task AnchoredLease_ShouldMatchGeneratedCharge(BillingPeriod period, int expected)
    {
        var context = await ContextAsync();
        var type = await AddTypeAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 80);
        var start = new DateTime(2026, 1, 21);
        var lease = await LeaseAsync(context, start, new DateTime(2027, 1, 20), (space, 80m));
        lease.BillingPeriod = period;
        await _ctx.SaveChangesAsync();
        await AddRowAsync(context, lease, space, type, Jan, CalculationMethod.M2, 400m);
        var policy = new TestOperationalPolicyProvider(new OperationalPolicySettings { AnchoredMonthlyPeriods = true });
        var statistics = CreateStatistics(policy);

        var amountContext = LeaseAmountContextMapper.FromLease(lease);
        var amount = await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountAtMonthInput(amountContext, start));
        await CreateGeneration(policy).GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        var charge = await _ctx.Charges.AsNoTracking()
            .Where(item => item.LeaseId == lease.Id).OrderBy(item => item.PeriodStart).FirstAsync();

        Assert.Equal(expected, amount);
        Assert.Equal(charge.ExpectedAmount, amount);
    }

    [Fact]
    public async Task TwoAreas_ShouldSumAreasSingleAndBatch()
    {
        var context = await ContextAsync();
        var type = await AddTypeAsync();
        var office = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 80);
        var desk = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Masa", 10);
        var other = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Depo", 20);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 12, 31), (office, 80m), (desk, 10m));
        var single = await LeaseAsync(context, Jan, new DateTime(2026, 12, 31), (other, 20m));
        await AddRowAsync(context, lease, office, type, Jan, CalculationMethod.M2, 400m);
        await AddRowAsync(context, lease, desk, type, Jan, CalculationMethod.M2, 250m);
        await AddRowAsync(context, single, other, type, Jan, CalculationMethod.Fixed, 700m);
        var statistics = CreateStatistics();

        var amountContext = LeaseAmountContextMapper.FromLease(lease);
        var batch = await statistics.GetMonthlyAmountsAsync(
            new GetLeaseMonthlyAmountsInput([amountContext, LeaseAmountContextMapper.FromLease(single)]));

        Assert.Equal(34500m, batch[lease.Id]);
        Assert.Equal(700m, batch[single.Id]);
        Assert.Equal(34500m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountAtMonthInput(amountContext, Mar)));
    }

    [Fact]
    public async Task NotChargedRow_ShouldNotEnterTotal()
    {
        var context = await ContextAsync();
        var rent = await AddTypeAsync();
        var fee = await AddTypeAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 80);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 12, 31), (space, 80m));
        await AddRowAsync(context, lease, space, rent, Jan, CalculationMethod.Fixed, 1000m);
        await AddRowAsync(context, lease, space, fee, Jan, null, null, notCharged: true);
        var statistics = CreateStatistics();

        var amountContext = LeaseAmountContextMapper.FromLease(lease);
        Assert.Equal(1000m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountAtMonthInput(amountContext, Mar)));
        Assert.Equal(1000m, (await statistics.GetMonthlyAmountsAsync(new GetLeaseMonthlyAmountsInput([amountContext])))[lease.Id]);
    }

    [Fact]
    public async Task FutureRows_ShouldApplyOnlyFromTheirMonth()
    {
        var context = await ContextAsync();
        var rent = await AddTypeAsync();
        var later = await AddTypeAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 80);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 12, 31), (space, 80m));
        await AddRowAsync(context, lease, space, rent, Jan, CalculationMethod.Fixed, 1000m);
        await AddRowAsync(context, lease, space, rent, Apr, CalculationMethod.Fixed, 1500m);
        await AddRowAsync(context, lease, space, later, Apr, CalculationMethod.Fixed, 200m);
        var statistics = CreateStatistics();

        var amountContext = LeaseAmountContextMapper.FromLease(lease);
        Assert.Equal(1000m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountAtMonthInput(amountContext, Mar)));
        Assert.Equal(1700m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountAtMonthInput(amountContext, Apr)));
        Assert.Equal(1700m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountAtMonthInput(amountContext, new DateTime(2026, 6, 20))));
    }

    private async Task<(LeaseServiceTestHarness Harness, LeaseServiceTestHarness.Seed Seed, Lease Lease)> ActiveLeaseAsync(
        DateTime end)
    {
        var harness = new LeaseServiceTestHarness(_ctx);
        var seed = await harness.SeedAsync(area: 50);
        var lease = await harness.LoadLeaseAsync(await harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [seed.SpaceId], seed.TenantId, Jan, end, 9, "Test",
            harness.Rates(seed))));
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        return (harness, seed, lease);
    }

    private async Task<LeaseActivityLog> ExtensionLogAsync(Lease lease)
        => await _ctx.SozlesmeIslemGecmisleri.AsNoTracking()
            .SingleAsync(log => log.LeaseId == lease.Id && log.ActivityType == LeaseActivityType.Extension);

    [Fact]
    public async Task Extend_WithRateUpdate_ShouldRecordOldAndNewAmountFromTheirMonths()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 15));

        await harness.CreateService(seed.ReviewerId, KiraTakip.Authorization.PermissionCatalog.Lease.OverrideRate).ExtendAsync(new ExtendLeaseInput(
            lease.Id, new DateTime(2026, 6, 30), false, 0, null, null,
            [new LeaseRateOverrideInput(seed.RentChargeTypeId, 1500, CalculationMethod.Fixed, 20)],
            await ExtensionDecisions.ForLeaseAsync(
                _ctx, lease.Id, new DateTime(2026, 6, 30), [seed.RentChargeTypeId])));

        var log = await ExtensionLogAsync(lease);
        Assert.Equal(1000m, log.OldRentAmount);
        Assert.Equal(1500m, log.NewRentAmount);
    }

    [Fact]
    public async Task ApprovedNotYetStartedLease_ShouldShowStartMonthAmount()
    {
        var clock = TestBusinessClock.Create();
        var start = new DateTime(clock.Today.Year, clock.Today.Month, 1).AddMonths(2);
        var context = await ContextAsync();
        var type = await AddTypeAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 80);
        var lease = await LeaseAsync(context, start, start.AddMonths(6).AddDays(-1), (space, 80m));
        await AddRowAsync(context, lease, space, type, start, CalculationMethod.Fixed, 1000m);
        var statistics = CreateStatistics();

        var amountContext = LeaseAmountContextMapper.FromLease(lease);
        Assert.Equal(1000m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountInput(amountContext)));
        Assert.Equal(1000m, (await statistics.GetMonthlyAmountsAsync(new GetLeaseMonthlyAmountsInput([amountContext])))[lease.Id]);
        var summary = await statistics.GetLeaseSummaryAsync(new GetLeaseSummaryInput(
            lease.Id, context.Tenant.Id, space.Id, space.Area, start, lease.EndDate,
            LeaseStatus.Active, clock.Now));
        Assert.Equal(1000m, summary.MonthlyAmount);
    }

    [Fact]
    public async Task Draft_WithoutFrozenRows_ShouldKeepUsingLiveResolution()
    {
        var context = await ContextAsync();
        var type = await AddTypeAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 80);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 12, 31), (space, 80m));
        lease.Status = LeaseStatus.Draft;
        await _ctx.SaveChangesAsync();
        _ctx.SozlesmeTarifeler.Add(await SpaceTestSeed.CreateLeaseRateAsync(_ctx, lease.Id, type.Id, 1500m));
        await _ctx.SaveChangesAsync();
        var statistics = CreateStatistics();
        var loaded = await _ctx.Leases.Include(item => item.Areas).ThenInclude(area => area.Space)
            .SingleAsync(item => item.Id == lease.Id);

        var amountContext = LeaseAmountContextMapper.FromLease(loaded);
        Assert.Equal(1500m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountInput(amountContext)));
        Assert.Equal(1500m, (await statistics.GetMonthlyAmountsAsync(new GetLeaseMonthlyAmountsInput([amountContext])))[lease.Id]);
    }

    private async Task<(Lease Lease, LeaseAmountContextDto Context, Space Space)> QuarterlyDraftAsync(
        Context context, ChargeType type, bool leaseSpecific, decimal value)
    {
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 80);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 12, 31), (space, 80m));
        lease.Status = LeaseStatus.Draft;
        lease.BillingPeriod = BillingPeriod.Quarterly;
        await _ctx.SaveChangesAsync();
        if (leaseSpecific)
            _ctx.SozlesmeTarifeler.Add(await SpaceTestSeed.CreateLeaseRateAsync(_ctx, lease.Id, type.Id, value));
        else
            await SpaceTestSeed.AddRateAsync(_ctx, context.Parent, context.Category.Id, type.Id, value);
        await _ctx.SaveChangesAsync();
        var loaded = await _ctx.Leases.Include(item => item.Areas).ThenInclude(area => area.Space)
            .SingleAsync(item => item.Id == lease.Id);
        return (lease, LeaseAmountContextMapper.FromLease(loaded), space);
    }

    [Fact]
    public async Task QuarterlyDraft_SpaceRate_ShouldMultiplyMonthlyRateByPeriod()
    {
        var context = await ContextAsync();
        var type = await AddTypeAsync();
        var (lease, amountContext, space) = await QuarterlyDraftAsync(context, type, leaseSpecific: false, 30000m);
        var statistics = CreateStatistics();

        Assert.Equal(90000m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountInput(amountContext)));
        Assert.Equal(90000m, (await statistics.GetMonthlyAmountsAsync(new GetLeaseMonthlyAmountsInput([amountContext])))[lease.Id]);
        Assert.Equal(360000m, await statistics.GetAnnualAmountAsync(new GetLeaseAnnualAmountInput(amountContext)));
        var summary = await statistics.GetLeaseSummaryAsync(new GetLeaseSummaryInput(
            lease.Id, context.Tenant.Id, space.Id, space.Area, Jan, lease.EndDate, LeaseStatus.Draft, Jan));
        Assert.Equal(90000m, summary.MonthlyAmount);
        Assert.Equal(360000m, summary.AnnualAmount);
    }

    [Fact]
    public async Task QuarterlyDraft_LeaseSpecificRate_ShouldStayAsEntered()
    {
        var context = await ContextAsync();
        var type = await AddTypeAsync();
        var (lease, amountContext, _) = await QuarterlyDraftAsync(context, type, leaseSpecific: true, 90000m);
        var statistics = CreateStatistics();

        Assert.Equal(90000m, await statistics.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountInput(amountContext)));
        Assert.Equal(90000m, (await statistics.GetMonthlyAmountsAsync(new GetLeaseMonthlyAmountsInput([amountContext])))[lease.Id]);
        Assert.Equal(360000m, await statistics.GetAnnualAmountAsync(new GetLeaseAnnualAmountInput(amountContext)));
    }

    [Fact]
    public async Task CurrentLeaseCharge_ManualChargeBeforeLeaseStart_ShouldReturnItsOwnPeriod()
    {
        var context = await ContextAsync();
        var type = await AddTypeAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 80);
        var lease = await LeaseAsync(context, new DateTime(2026, 8, 16), new DateTime(2027, 8, 15), (space, 80m));
        lease.BillingPeriod = BillingPeriod.Quarterly;
        _ctx.Charges.Add(new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = context.Tenant.Id,
            LeaseId = lease.Id,
            SpaceId = space.Id,
            PeriodStart = new DateTime(2026, 8, 1),
            PeriodEnd = new DateTime(2026, 8, 2),
            DueDate = new DateTime(2026, 8, 1),
            ExpectedAmount = 100,
            TotalAmount = 100,
            SourceType = ChargeSourceType.Manual,
            Status = ChargeStatus.Pending
        });
        await _ctx.SaveChangesAsync();

        var current = await new ChargeRepository(_ctx).GetCurrentLeaseChargeAsync(
            new KiraTakip.Models.Dtos.Charge.GetCurrentLeaseChargeInput(lease.Id, new DateTime(2026, 9, 1)));

        Assert.NotNull(current.Period);
        Assert.Equal(0, current.Period!.Months);
        Assert.Equal("Ağustos 2026", current.Period.Label);
    }
}
