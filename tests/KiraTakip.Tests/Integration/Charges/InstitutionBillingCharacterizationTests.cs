using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class InstitutionBillingCharacterizationTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly LeaseServiceTestHarness _harness;

    public InstitutionBillingCharacterizationTests(DatabaseFixture fixture)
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

    private void UsePrivate() => _harness.AnchoredMonthly = false;

    private void UsePublic() => _harness.AnchoredMonthly = true;

    private void UseInstitution(bool isPublic)
    {
        if (isPublic) UsePublic();
        else UsePrivate();
    }

    [Fact]
    public async Task Private_Monthly_ShouldProrateFirstAndLastCalendarMonth()
    {
        UsePrivate();
        var (_, lease) = await LeaseAsync(
            new DateTime(2027, 10, 21), new DateTime(2028, 10, 20), 0, BillingPeriod.Monthly, 1000m);

        var charges = await _harness.CurrentChargesAsync(lease.Id);

        Assert.Equal(13, charges.Count);
        Assert.Equal(366.67m, charges[0].ExpectedAmount);
        Assert.Equal(666.67m, charges[^1].ExpectedAmount);
        Assert.All(charges.Skip(1).SkipLast(1), charge => Assert.Equal(1000m, charge.ExpectedAmount));
        Assert.Equal(new DateTime(2027, 10, 21), charges[0].DueDate);
        Assert.All(charges.Skip(1), charge =>
        {
            Assert.Equal(1, charge.PeriodStart.Day);
            Assert.Equal(charge.PeriodStart, charge.DueDate);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Quarterly_ShouldAnchorPeriodsToLeaseStart(bool isPublic)
    {
        UseInstitution(isPublic);
        var (_, lease) = await LeaseAsync(
            new DateTime(2026, 8, 16), new DateTime(2027, 2, 28), 9, BillingPeriod.Quarterly, 3000m);

        var charges = await _harness.CurrentChargesAsync(lease.Id);

        Assert.Equal(
            [new DateTime(2026, 8, 16), new DateTime(2026, 11, 16), new DateTime(2027, 2, 16)],
            charges.Select(charge => charge.PeriodStart).ToArray());
        Assert.Equal(
            [new DateTime(2026, 8, 25), new DateTime(2026, 11, 25), new DateTime(2027, 2, 25)],
            charges.Select(charge => charge.DueDate).ToArray());
        Assert.Equal([3000m, 3000m, 438.20m], charges.Select(charge => charge.ExpectedAmount).ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Yearly_ShouldProrateLastPeriodByDays(bool isPublic)
    {
        UseInstitution(isPublic);
        var (_, lease) = await YearlyLeaseAsync();

        var charges = await _harness.CurrentChargesAsync(lease.Id);

        Assert.Equal(
            [new DateTime(2027, 3, 1), new DateTime(2028, 3, 1), new DateTime(2029, 3, 1)],
            charges.Select(charge => charge.PeriodStart).ToArray());
        Assert.Equal([12000m, 12000m, 3024.66m], charges.Select(charge => charge.ExpectedAmount).ToArray());
    }

    [Fact]
    public async Task Public_YearlyExtension_ShouldReplaceShortPeriodAndAllowRegenerationOnlyFromPeriodStart()
    {
        UsePublic();
        var (seed, lease) = await YearlyLeaseAsync();
        var shortCharge = (await _harness.CurrentChargesAsync(lease.Id))[^1];

        await ExtendAsync(seed, lease, new DateTime(2030, 2, 28));

        var old = await _ctx.Charges.AsNoTracking().SingleAsync(charge => charge.Id == shortCharge.Id);
        Assert.Equal(ChargeStatus.Cancelled, old.Status);
        Assert.True(old.IsReplacedByRegeneration);
        var charges = await _harness.CurrentChargesAsync(lease.Id);
        Assert.Equal(3, charges.Count);
        Assert.Equal(shortCharge.Id, charges[^1].ReplacesChargeId);
        Assert.Equal(new DateTime(2029, 3, 1), charges[^1].PeriodStart);
        Assert.Equal(new DateTime(2030, 2, 28), charges[^1].PeriodEnd);
        Assert.Equal(12000m, charges[^1].ExpectedAmount);

        var service = _harness.CreateService(seed.ReviewerId, PermissionCatalog.Lease.OverrideRate);
        var error = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            service.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, new DateTime(2028, 4, 1))));
        Assert.Equal(LeaseErrorCodes.RegenerationStartNotPeriodStart, error.Code);
        var preview = await service.GetRegenerationPreviewAsync(
            new GetRegenerationPreviewInput(lease.Id, new DateTime(2028, 3, 1)));
        Assert.Equal(new DateTime(2028, 3, 1), preview.StartMonth);
        Assert.NotEmpty(preview.Months);
    }

    [Fact]
    public async Task Public_Monthly_ShouldClampAnchorToMonthEnd()
    {
        UsePublic();
        var (_, lease) = await LeaseAsync(
            new DateTime(2027, 1, 31), new DateTime(2027, 4, 30), 4, BillingPeriod.Monthly, 1000m);

        var charges = await _harness.CurrentChargesAsync(lease.Id);

        Assert.Equal(
            [new DateTime(2027, 1, 31), new DateTime(2027, 2, 28), new DateTime(2027, 3, 31), new DateTime(2027, 4, 30)],
            charges.Select(charge => charge.PeriodStart).ToArray());
        Assert.Equal(
            [new DateTime(2027, 2, 4), new DateTime(2027, 3, 4), new DateTime(2027, 4, 4), new DateTime(2027, 5, 4)],
            charges.Select(charge => charge.DueDate).ToArray());
        Assert.Equal([1000m, 1000m, 1000m, 32.26m], charges.Select(charge => charge.ExpectedAmount).ToArray());
    }

    private async Task<(LeaseServiceTestHarness.Seed Seed, Lease Lease)> LeaseAsync(
        DateTime start, DateTime end, int graceDays, BillingPeriod period, decimal rent)
    {
        var seed = await _harness.SeedAsync(area: 50);
        return (seed, await _harness.CreateActiveLeaseWithChargesAsync(seed, start, end, graceDays, period, rent));
    }

    private Task<(LeaseServiceTestHarness.Seed Seed, Lease Lease)> YearlyLeaseAsync()
        => LeaseAsync(new DateTime(2027, 3, 1), new DateTime(2029, 5, 31), 0, BillingPeriod.Yearly, 12000m);

    private async Task ExtendAsync(LeaseServiceTestHarness.Seed seed, Lease lease, DateTime newEnd)
    {
        var decisions = await ExtensionDecisions.ForLeaseAsync(
            _ctx, lease.Id, newEnd, anchoredMonthly: _harness.AnchoredMonthly);
        await _harness.CreateService(seed.ReviewerId, PermissionCatalog.Lease.OverrideRate)
            .ExtendAsync(new ExtendLeaseInput(lease.Id, newEnd, false, 0, null, null, [], decisions.ToArray()));
        _ctx.ChangeTracker.Clear();
    }
}
