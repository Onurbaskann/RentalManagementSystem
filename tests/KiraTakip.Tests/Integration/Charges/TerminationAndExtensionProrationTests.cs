using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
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

[Collection("Database collection")]
public sealed class TerminationAndExtensionProrationTests : IDisposable
{
    private static readonly DateTime March = new(2028, 3, 1);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly LeaseServiceTestHarness _harness;

    public TerminationAndExtensionProrationTests(DatabaseFixture fixture)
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

    [Fact]
    public async Task Extend_CalendarMonthlyUnpaidShortMonth_ShouldReplaceWithFullMonth()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2027, 12, 20));
        var shortCharge = (await CurrentAsync(lease))[^1];
        Assert.Equal(new DateTime(2027, 12, 20), shortCharge.PeriodEnd);

        await ExtendAsync(seed, lease, new DateTime(2028, 2, 29));

        var old = await _ctx.Charges.AsNoTracking().SingleAsync(charge => charge.Id == shortCharge.Id);
        Assert.Equal(ChargeStatus.Cancelled, old.Status);
        Assert.True(old.IsReplacedByRegeneration);
        var december = (await CurrentAsync(lease)).Single(charge => charge.PeriodStart == shortCharge.PeriodStart);
        Assert.Equal(shortCharge.Id, december.ReplacesChargeId);
        Assert.Equal(new DateTime(2027, 12, 31), december.PeriodEnd);
        Assert.Equal(1000m, december.ExpectedAmount);
        Assert.Equal(1200m, december.TotalAmount);
        Assert.Empty(await CurrentAsync(lease, ChargeSourceType.Manual));
    }

    [Fact]
    public async Task Extend_CalendarMonthlyPaidShortMonth_ShouldKeepItAndOpenDifference()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2027, 12, 20));
        var shortCharge = (await CurrentAsync(lease))[^1];
        await MarkPaidAsync(shortCharge);

        await ExtendAsync(seed, lease, new DateTime(2028, 2, 29));

        var december = (await CurrentAsync(lease)).Single(charge => charge.PeriodStart == shortCharge.PeriodStart);
        Assert.Equal(shortCharge.Id, december.Id);
        Assert.Equal(ChargeStatus.Paid, december.Status);
        Assert.Equal(shortCharge.PeriodEnd, december.PeriodEnd);
        Assert.Equal(shortCharge.TotalAmount, december.TotalAmount);
        var difference = Assert.Single(await CurrentAsync(lease, ChargeSourceType.Manual));
        Assert.Equal(shortCharge.PeriodStart, difference.PeriodStart);
        Assert.Equal(333.33m, difference.ExpectedAmount);
        Assert.Equal(400m, difference.TotalAmount);
    }

    [Fact]
    public async Task Terminate_CalendarMonthlyMidMonth_ShouldReplaceWithProratedMonth()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2028, 1, 1), new DateTime(2028, 12, 31));
        var march = await ChargeOfAsync(lease, March);

        var retained = await TerminateAsync(seed, lease, new DateTime(2028, 3, 5));

        Assert.Empty(retained);
        var old = await _ctx.Charges.AsNoTracking().SingleAsync(charge => charge.Id == march.Id);
        Assert.Equal(ChargeStatus.Cancelled, old.Status);
        Assert.True(old.IsReplacedByRegeneration);
        var prorated = await ChargeOfAsync(lease, March);
        Assert.Equal(march.Id, prorated.ReplacesChargeId);
        Assert.Equal(new DateTime(2028, 3, 5), prorated.PeriodEnd);
        Assert.Equal(166.67m, prorated.ExpectedAmount);
        Assert.Equal(200m, prorated.TotalAmount);
        Assert.All(
            (await CurrentAsync(lease)).Where(charge => charge.PeriodStart > March),
            charge => Assert.Equal(ChargeStatus.Cancelled, charge.Status));
    }

    [Fact]
    public async Task Terminate_Yearly_ShouldProrateByPeriodDayCount()
    {
        var (seed, lease) = await LeaseAsync(March, new DateTime(2029, 2, 28), BillingPeriod.Yearly, 12000m);

        await TerminateAsync(seed, lease, new DateTime(2028, 6, 10));

        var prorated = Assert.Single(await CurrentAsync(lease));
        Assert.NotNull(prorated.ReplacesChargeId);
        Assert.Equal(new DateTime(2028, 6, 10), prorated.PeriodEnd);
        Assert.Equal(3353.42m, prorated.ExpectedAmount);
    }

    [Fact]
    public async Task Terminate_PaidTerminationMonth_ShouldKeepItAndReturnIt()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2028, 1, 1), new DateTime(2028, 12, 31));
        var march = await ChargeOfAsync(lease, March);
        await MarkPaidAsync(march);

        var retained = await TerminateAsync(seed, lease, new DateTime(2028, 3, 5));

        Assert.Equal(march.Id, Assert.Single(retained).ChargeId);
        var kept = await ChargeOfAsync(lease, March);
        Assert.Equal(march.Id, kept.Id);
        Assert.Equal(ChargeStatus.Paid, kept.Status);
        Assert.Equal(march.TotalAmount, kept.TotalAmount);
    }

    [Fact]
    public async Task Terminate_OnPeriodEnd_ShouldNotChangeThatPeriod()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2028, 1, 1), new DateTime(2028, 12, 31));
        var march = await ChargeOfAsync(lease, March);

        var retained = await TerminateAsync(seed, lease, new DateTime(2028, 3, 31));

        Assert.Empty(retained);
        var kept = await ChargeOfAsync(lease, March);
        Assert.Equal(march.Id, kept.Id);
        Assert.Equal(march.Status, kept.Status);
        Assert.Equal(march.TotalAmount, kept.TotalAmount);
    }

    [Fact]
    public async Task Terminate_OnPeriodStart_ShouldBillOneDay()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2028, 1, 1), new DateTime(2028, 12, 31));

        await TerminateAsync(seed, lease, March);

        var prorated = await ChargeOfAsync(lease, March);
        Assert.Equal(March, prorated.PeriodEnd);
        Assert.Equal(33.33m, prorated.ExpectedAmount);
    }

    [Fact]
    public async Task Terminate_PeriodWithDifferenceCharge_ShouldKeepItAndReturnIt()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2027, 12, 20));
        var december = new DateTime(2027, 12, 1);
        var shortCharge = await ChargeOfAsync(lease, december);
        await MarkPaidAsync(shortCharge);
        await ExtendAsync(seed, lease, new DateTime(2028, 2, 29));
        var tracked = await _ctx.Charges.SingleAsync(charge => charge.Id == shortCharge.Id);
        tracked.Status = ChargeStatus.Pending;
        tracked.PaidAmount = 0;
        await _ctx.SaveChangesAsync();

        var retained = await TerminateAsync(seed, lease, new DateTime(2027, 12, 5));

        Assert.Equal(shortCharge.Id, Assert.Single(retained).ChargeId);
        var kept = await ChargeOfAsync(lease, december);
        Assert.Equal(shortCharge.Id, kept.Id);
        Assert.Equal(shortCharge.TotalAmount, kept.TotalAmount);
    }

    private async Task<Charge> ChargeOfAsync(Lease lease, DateTime periodStart)
        => (await CurrentAsync(lease)).Single(charge => charge.PeriodStart == periodStart);

    private async Task<IReadOnlyList<RetainedChargeDto>> TerminateAsync(
        LeaseServiceTestHarness.Seed seed, Lease lease, DateTime terminationDate)
    {
        var retained = await _harness.CreateService(seed.ReviewerId)
            .TerminateAsync(new TerminateLeaseInput(lease.Id, terminationDate, "Test", null));
        _ctx.ChangeTracker.Clear();
        return retained;
    }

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
        TestScopes.Global(), TestBusinessClock.Create(), new ChargeLineItemRepository(_ctx), new TestOperationalPolicyProvider());

    private Task<(LeaseServiceTestHarness.Seed Seed, Lease Lease)> MonthlyLeaseAsync(DateTime start, DateTime end)
        => LeaseAsync(start, end, BillingPeriod.Monthly, 1000m);

    private async Task<(LeaseServiceTestHarness.Seed Seed, Lease Lease)> LeaseAsync(
        DateTime start, DateTime end, BillingPeriod billingPeriod, decimal rent)
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await _harness.LoadLeaseAsync(await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(
            new CreateLeaseDraftInput(
                [seed.SpaceId], seed.TenantId, start, end, 0, "Kıst testi",
                [new LeaseRateOverrideInput(seed.RentChargeTypeId, rent, CalculationMethod.Fixed, 20)])));
        lease.Status = LeaseStatus.Active;
        lease.BillingPeriod = billingPeriod;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        _ctx.ChangeTracker.Clear();
        return (seed, lease);
    }

    private async Task<List<Charge>> CurrentAsync(Lease lease, ChargeSourceType source = ChargeSourceType.Lease)
    {
        _ctx.ChangeTracker.Clear();
        return await _ctx.Charges.AsNoTracking()
            .Where(charge => charge.LeaseId == lease.Id && charge.SourceType == source && !charge.IsReplacedByRegeneration)
            .OrderBy(charge => charge.PeriodStart)
            .ToListAsync();
    }

    private async Task ExtendAsync(LeaseServiceTestHarness.Seed seed, Lease lease, DateTime newEnd)
    {
        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, lease.Id, newEnd);
        await _harness.CreateService(seed.ReviewerId, PermissionCatalog.Lease.OverrideRate)
            .ExtendAsync(new ExtendLeaseInput(lease.Id, newEnd, false, 0, null, null, [], decisions.ToArray()));
        _ctx.ChangeTracker.Clear();
    }

    private async Task MarkPaidAsync(Charge charge)
    {
        var tracked = await _ctx.Charges.SingleAsync(item => item.Id == charge.Id);
        tracked.Status = ChargeStatus.Paid;
        tracked.PaidAmount = tracked.TotalAmount;
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();
    }
}
