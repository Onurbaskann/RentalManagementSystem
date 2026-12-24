using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Leases;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class BillingPeriodChargeGenerationTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 8, 16);
    private static readonly DateTime End = new(2026, 12, 31);
    private static readonly DateTime Q1 = new(2026, 8, 16);
    private static readonly DateTime Q2 = new(2026, 11, 16);
    private static readonly DateTime Q3 = new(2027, 2, 16);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public BillingPeriodChargeGenerationTests(DatabaseFixture fixture)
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

    private async Task<(LeaseServiceTestHarness Harness, LeaseServiceTestHarness.Seed Seed, Lease Lease)> QuarterlyLeaseAsync(bool twoAreas = false)
    {
        var harness = new LeaseServiceTestHarness(_ctx);
        var seed = await harness.SeedAsync(area: 50);
        int[] spaceIds = twoAreas ? [seed.SpaceId, (await harness.AddSpaceAsync(seed, 80)).Id] : [seed.SpaceId];
        var lease = await harness.LoadLeaseAsync(await harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            spaceIds, seed.TenantId, Start, End, 9, "Dönem testi",
            harness.Rates(seed))));
        lease.Status = LeaseStatus.Active;
        lease.BillingPeriod = BillingPeriod.Quarterly;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        _ctx.ChangeTracker.Clear();
        return (harness, seed, lease);
    }

    private async Task<List<Charge>> CurrentAsync(Lease lease, ChargeSourceType source = ChargeSourceType.Lease)
    {
        _ctx.ChangeTracker.Clear();
        return await _ctx.Charges.AsNoTracking()
            .Include(charge => charge.LineItems)
            .Where(charge => charge.LeaseId == lease.Id && charge.SourceType == source && !charge.IsReplacedByRegeneration)
            .OrderBy(charge => charge.PeriodStart)
            .ToListAsync();
    }

    private async Task ExtendAsync(
        LeaseServiceTestHarness harness, LeaseServiceTestHarness.Seed seed, Lease lease, DateTime newEnd, decimal? newRent = null)
    {
        var explicitDecisions = new List<LeaseRateFreezeDecision>();
        if (newRent != null)
        {
            var areaId = await _ctx.LeaseAreas.Where(area => area.LeaseId == lease.Id).Select(area => area.Id).SingleAsync();
            explicitDecisions.Add(new LeaseRateFreezeDecision(
                areaId, seed.RentChargeTypeId, false, CalculationMethod.Fixed, newRent.Value, 20m));
        }

        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, lease.Id, newEnd, null, explicitDecisions);
        await harness.CreateService(seed.ReviewerId, PermissionCatalog.Lease.OverrideRate)
            .ExtendAsync(new ExtendLeaseInput(lease.Id, newEnd, false, 0, null, null, [], decisions.ToArray()));
        _ctx.ChangeTracker.Clear();
    }

    private async Task MarkAsync(int chargeId, ChargeStatus status, decimal paid)
    {
        var charge = await _ctx.Charges.SingleAsync(item => item.Id == chargeId);
        charge.Status = status;
        charge.PaidAmount = paid;
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Generate_QuarterlyLease_ShouldCreateAnchoredPeriodsWithShortLastPeriod()
    {
        var (_, _, lease) = await QuarterlyLeaseAsync();

        var charges = await CurrentAsync(lease);

        Assert.Equal([Q1, Q2], charges.Select(charge => charge.PeriodStart).ToArray());
        Assert.Equal(new DateTime(2026, 11, 15), charges[0].PeriodEnd);
        Assert.Equal(End, charges[1].PeriodEnd);
        Assert.Equal(Math.Round(charges[0].ExpectedAmount * 46m / 92m, 2), charges[1].ExpectedAmount);
    }

    [Fact]
    public async Task Extend_UnpaidShortPeriod_ShouldCancelAndRegenerateFullPeriodWithOldRate()
    {
        var (harness, seed, lease) = await QuarterlyLeaseAsync();
        var before = await CurrentAsync(lease);
        var full = before[0].ExpectedAmount;
        var shortId = before[1].Id;

        await ExtendAsync(harness, seed, lease, new DateTime(2027, 5, 15), newRent: 2000m);

        var old = await _ctx.Charges.AsNoTracking().SingleAsync(charge => charge.Id == shortId);
        Assert.True(old.IsReplacedByRegeneration);
        Assert.Equal(ChargeStatus.Cancelled, old.Status);
        var current = await CurrentAsync(lease);
        Assert.Equal([Q1, Q2, Q3], current.Select(charge => charge.PeriodStart).ToArray());
        Assert.Equal(full, current[1].ExpectedAmount);
        Assert.Equal(new DateTime(2027, 2, 15), current[1].PeriodEnd);
        Assert.Equal(shortId, current[1].ReplacesChargeId);
        Assert.Equal(2000m, current[2].ExpectedAmount);
        Assert.Empty(await CurrentAsync(lease, ChargeSourceType.Manual));
    }

    [Theory]
    [InlineData(ChargeStatus.Paid)]
    [InlineData(ChargeStatus.PartiallyPaid)]
    public async Task Extend_PaidShortPeriod_ShouldKeepItAndOpenManualDifference(ChargeStatus status)
    {
        var (harness, seed, lease) = await QuarterlyLeaseAsync();
        var before = await CurrentAsync(lease);
        var shortCharge = before[1];
        await MarkAsync(shortCharge.Id, status, status == ChargeStatus.Paid ? shortCharge.TotalAmount : 10m);

        await ExtendAsync(harness, seed, lease, new DateTime(2027, 5, 15));

        var current = await CurrentAsync(lease);
        Assert.Equal(shortCharge.Id, current.Single(charge => charge.PeriodStart == Q2).Id);
        Assert.Equal(End, current.Single(charge => charge.PeriodStart == Q2).PeriodEnd);
        var difference = Assert.Single(await CurrentAsync(lease, ChargeSourceType.Manual));
        Assert.Equal(Q2, difference.PeriodStart);
        Assert.Equal(before[0].ExpectedAmount - shortCharge.ExpectedAmount, difference.ExpectedAmount);
        var line = Assert.Single(difference.LineItems);
        Assert.Equal("Uzatma farkı", line.Description);
        Assert.Equal(seed.RentChargeTypeId, line.ChargeTypeId);

        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        Assert.Single(await CurrentAsync(lease, ChargeSourceType.Manual));
    }

    [Fact]
    public async Task Extend_PaidShortPeriodOnTwoAreas_ShouldOpenDifferencePerAreaWithOwnVat()
    {
        var (harness, seed, lease) = await QuarterlyLeaseAsync(twoAreas: true);
        var before = await CurrentAsync(lease);
        var shortCharge = before[1];
        await MarkAsync(shortCharge.Id, ChargeStatus.Paid, shortCharge.TotalAmount);
        _ctx.ChangeTracker.Clear();
        var fullDetails = await _ctx.ChargeLineItemDetails.AsNoTracking()
            .Where(detail => detail.ChargeLineItem.ChargeId == before[0].Id).ToListAsync();
        var shortDetails = await _ctx.ChargeLineItemDetails.AsNoTracking()
            .Where(detail => detail.ChargeLineItem.ChargeId == shortCharge.Id).ToListAsync();

        await ExtendAsync(harness, seed, lease, new DateTime(2027, 5, 15));

        var difference = Assert.Single(await CurrentAsync(lease, ChargeSourceType.Manual));
        var line = Assert.Single(difference.LineItems);
        var details = await _ctx.ChargeLineItemDetails.AsNoTracking()
            .Where(detail => detail.ChargeLineItemId == line.Id).ToListAsync();
        Assert.Equal(2, details.Count);
        foreach (var detail in details)
        {
            var full = fullDetails.Single(item => item.LeaseAreaId == detail.LeaseAreaId);
            var paid = shortDetails.Single(item => item.LeaseAreaId == detail.LeaseAreaId);
            Assert.Equal(full.Amount - paid.Amount, detail.Amount);
            Assert.Equal(full.KdvAmount - paid.KdvAmount, detail.KdvAmount);
            Assert.Equal(full.KdvRate, detail.KdvRate);
        }

        Assert.Equal(details.Sum(item => item.Amount), difference.ExpectedAmount);
        Assert.Equal(details.Sum(item => item.KdvAmount), difference.KdvAmount);
    }

    [Fact]
    public async Task Extend_PeriodNotEndingOnPeriodEnd_ShouldBeRejected()
    {
        var (harness, seed, lease) = await QuarterlyLeaseAsync();

        var error = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            ExtendAsync(harness, seed, lease, new DateTime(2027, 2, 28)));

        Assert.Equal(LeaseErrorCodes.ExtensionEndNotPeriodEnd, error.Code);
    }

    [Fact]
    public async Task Regeneration_DateNotPeriodStart_ShouldBeRejected_PeriodStartAllowed()
    {
        var (_, _, lease) = await QuarterlyLeaseAsync();
        var generation = CreateGeneration();

        var error = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            generation.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, new DateTime(2026, 11, 17))));
        var preview = await generation.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, Q2));

        Assert.Equal(LeaseErrorCodes.RegenerationStartNotPeriodStart, error.Code);
        Assert.Equal(Q2, preview.StartMonth);
    }

    [Fact]
    public async Task Terminate_MidPeriod_ShouldProrateContainingPeriodAndCancelFollowing()
    {
        var (_, _, lease) = await QuarterlyLeaseAsync();

        var tracked = await _ctx.Leases.SingleAsync(item => item.Id == lease.Id);
        tracked.Status = LeaseStatus.Terminated;
        tracked.TerminationDate = new DateTime(2026, 11, 10);
        await _ctx.SaveChangesAsync();

        await CreateGeneration().CancelFutureChargesAsync(new CancelFutureLeaseChargesInput(lease.Id, new DateTime(2026, 11, 10)));

        _ctx.ChangeTracker.Clear();
        var charges = await _ctx.Charges.AsNoTracking()
            .Where(charge => charge.LeaseId == lease.Id).OrderBy(charge => charge.PeriodStart).ToListAsync();
        var containing = charges.Where(charge => charge.PeriodStart == Q1).ToList();
        var full = Assert.Single(containing, charge => charge.IsReplacedByRegeneration);
        Assert.Equal(ChargeStatus.Cancelled, full.Status);
        var prorated = Assert.Single(containing, charge => !charge.IsReplacedByRegeneration);
        Assert.Equal(full.Id, prorated.ReplacesChargeId);
        Assert.Equal(new DateTime(2026, 11, 10), prorated.PeriodEnd);
        Assert.Equal(Math.Round(full.ExpectedAmount * 87m / 92m, 2), prorated.ExpectedAmount);
        Assert.Equal(ChargeStatus.Cancelled, charges.Single(charge => charge.PeriodStart == Q2).Status);
    }
}
