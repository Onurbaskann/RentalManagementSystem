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
public sealed class PaymentGraceDueDateTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly LeaseServiceTestHarness _harness;

    public PaymentGraceDueDateTests(DatabaseFixture fixture)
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

    private async Task<(LeaseServiceTestHarness.Seed Seed, int LeaseId)> ActiveLeaseWithChargesAsync(
        DateTime start, DateTime end, int graceDays)
    {
        var seed = await _harness.SeedAsync(area: 50);
        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [seed.SpaceId], seed.TenantId, start, end, graceDays, "Ek süre testi", _harness.Rates(seed)));
        var lease = await _harness.LoadLeaseAsync(id);
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, id);
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(id));
        _ctx.ChangeTracker.Clear();
        return (seed, id);
    }

    private async Task<List<Charge>> ChargesAsync(int leaseId)
    {
        _ctx.ChangeTracker.Clear();
        return await _ctx.Charges.AsNoTracking()
            .Where(charge => charge.LeaseId == leaseId
                && charge.SourceType == ChargeSourceType.Lease
                && !charge.IsReplacedByRegeneration)
            .OrderBy(charge => charge.PeriodStart)
            .ToListAsync();
    }

    [Fact]
    public async Task Generate_MidMonthStart_FirstChargeDueOnLeaseStartPlusGrace()
    {
        var start = new DateTime(2026, 10, 18);
        var (_, leaseId) = await ActiveLeaseWithChargesAsync(start, new DateTime(2027, 3, 31), graceDays: 4);

        var charges = await ChargesAsync(leaseId);

        Assert.True(charges.Count >= 2);
        Assert.Equal(start.AddDays(4), charges[0].DueDate);
        Assert.NotEqual(new DateTime(2026, 10, 1), charges[0].DueDate);
        Assert.Equal(charges[1].PeriodStart.AddDays(4), charges[1].DueDate);
    }

    [Fact]
    public async Task UpdateDueDate_GraceIncreased_OpenChargesShiftAndPaidChargeUnchanged()
    {
        var (seed, leaseId) = await ActiveLeaseWithChargesAsync(
            new DateTime(2026, 1, 1), new DateTime(2026, 6, 30), graceDays: 0);
        var before = await ChargesAsync(leaseId);
        Assert.True(before.Count >= 2);
        Assert.All(before, charge => Assert.Equal(charge.PeriodStart, charge.DueDate));

        var paid = await _ctx.Charges.SingleAsync(charge => charge.Id == before[0].Id);
        paid.Status = ChargeStatus.Paid;
        paid.PaidAmount = paid.TotalAmount;
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();

        await _harness.CreateService(seed.ReviewerId).UpdateDueDateAsync(new UpdateLeaseDueDateInput(leaseId, 5, null));

        var after = await ChargesAsync(leaseId);
        Assert.Equal(before[0].DueDate, after[0].DueDate);
        foreach (var charge in after.Skip(1))
            Assert.Equal(charge.PeriodStart.AddDays(5), charge.DueDate);
        Assert.Equal(5, (await _ctx.Leases.AsNoTracking().SingleAsync(item => item.Id == leaseId)).PaymentGraceDays);
    }
}
