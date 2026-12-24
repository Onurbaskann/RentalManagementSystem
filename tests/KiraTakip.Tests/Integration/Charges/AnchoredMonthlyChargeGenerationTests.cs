using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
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
using KiraTakip.Services.Leases;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class AnchoredMonthlyChargeGenerationTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly LeaseServiceTestHarness _harness;

    public AnchoredMonthlyChargeGenerationTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _harness = new LeaseServiceTestHarness(_ctx) { AnchoredMonthly = true };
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
        TestScopes.Global(),
        TestBusinessClock.Create(),
        new ChargeLineItemRepository(_ctx),
        new TestOperationalPolicyProvider(new OperationalPolicySettings { AnchoredMonthlyPeriods = _harness.AnchoredMonthly }));

    private async Task<(LeaseServiceTestHarness.Seed Seed, Lease Lease)> MonthlyLeaseAsync(
        DateTime start, DateTime end, int graceDays = 0, bool tufe = false)
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await _harness.LoadLeaseAsync(await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(
            new CreateLeaseDraftInput(
                [seed.SpaceId], seed.TenantId, start, end, graceDays, "Çapalı aylık testi", _harness.Rates(seed),
                IsTufeIncreaseEnabled: tufe)));
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id, anchoredMonthly: _harness.AnchoredMonthly);
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        _ctx.ChangeTracker.Clear();
        return (seed, lease);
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

    private async Task ExtendAsync(LeaseServiceTestHarness.Seed seed, Lease lease, DateTime newEnd)
    {
        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, lease.Id, newEnd, anchoredMonthly: true);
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

    [Fact]
    public async Task Generate_TenYearLease_ShouldCreate120DayAnchoredCharges()
    {
        var (_, lease) = await MonthlyLeaseAsync(new DateTime(2025, 10, 21), new DateTime(2035, 10, 20));

        var charges = await CurrentAsync(lease);

        Assert.Equal(120, charges.Count);
        Assert.Equal(new DateTime(2025, 10, 21), charges[0].PeriodStart);
        Assert.Equal(new DateTime(2025, 11, 20), charges[0].PeriodEnd);
        Assert.Equal(new DateTime(2025, 10, 21), charges[0].DueDate);
        Assert.Equal(new DateTime(2035, 9, 21), charges[^1].PeriodStart);
        Assert.Equal(new DateTime(2035, 10, 20), charges[^1].PeriodEnd);
        Assert.All(charges, charge => Assert.Equal(charges[0].ExpectedAmount, charge.ExpectedAmount));
    }

    [Fact]
    public async Task Generate_ShortLastPeriod_ShouldProrateByPeriodDayCount()
    {
        var (_, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2028, 11, 10));

        var charges = await CurrentAsync(lease);

        var last = charges[^1];
        Assert.Equal(new DateTime(2028, 10, 21), last.PeriodStart);
        Assert.Equal(new DateTime(2028, 11, 10), last.PeriodEnd);
        Assert.Equal(Math.Round(charges[0].ExpectedAmount * 21m / 31m, 2), last.ExpectedAmount);
    }

    [Fact]
    public async Task Generate_FlagOff_ShouldKeepCalendarMonthPeriods()
    {
        _harness.AnchoredMonthly = false;
        var (_, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2027, 12, 31));

        var charges = await CurrentAsync(lease);

        Assert.Equal(
            [new DateTime(2027, 10, 1), new DateTime(2027, 11, 1), new DateTime(2027, 12, 1)],
            charges.Select(charge => charge.PeriodStart).ToArray());
        Assert.Equal(new DateTime(2027, 10, 31), charges[0].PeriodEnd);
        Assert.Equal(new DateTime(2027, 10, 21), charges[0].DueDate);
    }

    [Fact]
    public async Task Extend_UnpaidShortPeriod_ShouldRegenerateFullPeriod()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2028, 11, 10));
        var before = await CurrentAsync(lease);
        var shortCharge = before[^1];

        await ExtendAsync(seed, lease, new DateTime(2028, 12, 20));

        var old = await _ctx.Charges.AsNoTracking().SingleAsync(charge => charge.Id == shortCharge.Id);
        Assert.True(old.IsReplacedByRegeneration);
        var current = await CurrentAsync(lease);
        Assert.Equal(new DateTime(2028, 11, 20), current[^2].PeriodEnd);
        Assert.Equal(new DateTime(2028, 12, 20), current[^1].PeriodEnd);
        Assert.Equal(before[0].ExpectedAmount, current[^2].ExpectedAmount);
        Assert.Empty(await CurrentAsync(lease, ChargeSourceType.Manual));
    }

    [Fact]
    public async Task Extend_PaidShortPeriod_ShouldOpenManualDifference()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2028, 11, 10));
        var before = await CurrentAsync(lease);
        var shortCharge = before[^1];
        await MarkPaidAsync(shortCharge);

        await ExtendAsync(seed, lease, new DateTime(2028, 11, 20));

        var current = await CurrentAsync(lease);
        Assert.Equal(shortCharge.Id, current[^1].Id);
        Assert.Equal(shortCharge.PeriodEnd, current[^1].PeriodEnd);
        var difference = Assert.Single(await CurrentAsync(lease, ChargeSourceType.Manual));
        Assert.Equal(shortCharge.PeriodStart, difference.PeriodStart);
        Assert.Equal(before[0].ExpectedAmount - shortCharge.ExpectedAmount, difference.ExpectedAmount);
    }

    [Fact]
    public async Task Extend_EndNotPeriodEnd_ShouldBeRejected()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2028, 10, 20));

        var error = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            ExtendAsync(seed, lease, new DateTime(2028, 12, 15)));

        Assert.Equal(LeaseErrorCodes.ExtensionEndNotPeriodEnd, error.Code);
    }

    [Fact]
    public async Task Extend_EndOnPeriodEnd_ShouldAddAnchoredPeriods()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2028, 10, 20));

        await ExtendAsync(seed, lease, new DateTime(2028, 12, 20));

        var current = await CurrentAsync(lease);
        Assert.Equal(
            [new DateTime(2028, 10, 21), new DateTime(2028, 11, 21)],
            current.TakeLast(2).Select(charge => charge.PeriodStart).ToArray());
        Assert.Equal(new DateTime(2028, 12, 20), current[^1].PeriodEnd);
    }

    [Fact]
    public async Task Terminate_MidPeriod_ShouldProrateContainingPeriodAndCancelFollowing()
    {
        var (_, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2028, 10, 20));

        var tracked = await _ctx.Leases.SingleAsync(item => item.Id == lease.Id);
        tracked.Status = LeaseStatus.Terminated;
        tracked.TerminationDate = new DateTime(2028, 3, 5);
        await _ctx.SaveChangesAsync();

        await CreateGeneration().CancelFutureChargesAsync(new CancelFutureLeaseChargesInput(lease.Id, new DateTime(2028, 3, 5)));

        _ctx.ChangeTracker.Clear();
        var charges = await _ctx.Charges.AsNoTracking()
            .Where(charge => charge.LeaseId == lease.Id).OrderBy(charge => charge.PeriodStart).ToListAsync();
        var containing = charges.Where(charge => charge.PeriodStart == new DateTime(2028, 2, 21)).ToList();
        var full = Assert.Single(containing, charge => charge.IsReplacedByRegeneration);
        Assert.Equal(ChargeStatus.Cancelled, full.Status);
        var prorated = Assert.Single(containing, charge => !charge.IsReplacedByRegeneration);
        Assert.Equal(full.Id, prorated.ReplacesChargeId);
        Assert.Equal(new DateTime(2028, 3, 5), prorated.PeriodEnd);
        Assert.Equal(Math.Round(full.ExpectedAmount * 14m / 29m, 2), prorated.ExpectedAmount);
        Assert.Equal(ChargeStatus.Cancelled, charges.Single(charge => charge.PeriodStart == new DateTime(2028, 3, 21)).Status);
        Assert.All(
            charges.Where(charge => charge.PeriodStart >= new DateTime(2028, 3, 21)),
            charge => Assert.Equal(ChargeStatus.Cancelled, charge.Status));
    }

    [Fact]
    public async Task Regeneration_DateNotPeriodStart_ShouldBeRejected_PeriodStartAllowed()
    {
        var (_, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2028, 10, 20));
        var generation = CreateGeneration();

        var error = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            generation.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, new DateTime(2027, 11, 1))));
        var preview = await generation.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, new DateTime(2027, 11, 21)));

        Assert.Equal(LeaseErrorCodes.RegenerationStartNotPeriodStart, error.Code);
        Assert.Equal(new DateTime(2027, 11, 21), preview.StartMonth);
    }

    [Fact]
    public async Task Regeneration_TariffFromNovember_ShouldApplyFromPeriodStartingNovember21()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2027, 10, 21), new DateTime(2028, 10, 20));
        var november = new DateTime(2027, 11, 21);
        var areaId = await _ctx.LeaseAreas.Where(area => area.LeaseId == lease.Id).Select(area => area.Id).SingleAsync();
        var decisions = await ExtensionDecisions.ForRegenerationAsync(
            _ctx, lease.Id, november,
            explicitDecisions: [new LeaseRateFreezeDecision(areaId, seed.RentChargeTypeId, false, CalculationMethod.Fixed, 2000m, 20m)],
            anchoredMonthly: true);
        var service = _harness.CreateService(seed.ReviewerId, PermissionCatalog.Lease.OverrideRate);
        var preview = await service.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, november));

        await service.RegenerateAsync(new RegenerateLeaseInput(lease.Id, november, [], decisions.ToArray(), preview.ProtectedSignature));

        var charges = await CurrentAsync(lease);
        Assert.Equal(1000m, charges.Single(charge => charge.PeriodStart == new DateTime(2027, 10, 21)).ExpectedAmount);
        Assert.All(
            charges.Where(charge => charge.PeriodStart >= november && charge.Status != ChargeStatus.Cancelled),
            charge => Assert.Equal(2000m, charge.ExpectedAmount));
    }

    [Fact]
    public async Task CreateDraft_NonRentLineItem_ShouldBeAllowed_WhenAnchored()
    {
        var nonRent = (await new ChargeTypeRepository(_ctx).GetActiveGenerationTypesAsync())
            .First(type => !string.Equals(type.Code, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase));
        var seed = await _harness.SeedAsync();
        var rates = new[] { new LeaseRateOverrideInput(nonRent.Id, 100, CalculationMethod.Fixed, 20) };
        var input = new CreateLeaseDraftInput(
            [seed.SpaceId], seed.TenantId, new DateTime(2030, 1, 1), new DateTime(2030, 12, 31), 0, "Test", rates);

        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(input);

        Assert.True(await _ctx.SozlesmeTarifeler.AnyAsync(rate => rate.LeaseId == id && rate.ChargeTypeId == nonRent.Id));
    }

    [Fact]
    public async Task CreateGroup_NonRentLineItem_ShouldBeAllowed_WhenAnchored()
    {
        var nonRent = (await new ChargeTypeRepository(_ctx).GetActiveGenerationTypesAsync())
            .First(type => !string.Equals(type.Code, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase));
        var seed = await _harness.SeedAsync(area: 60);
        var tenantB = await _harness.AddTenantAsync($"b{seed.Suffix}");
        var rates = new[] { new LeaseRateOverrideInput(nonRent.Id, 100, CalculationMethod.Fixed, 20) };

        await _harness.CreateGroupService(seed.ApplicantId).CreateGroupAsync(new CreateLeaseGroupInput(
                seed.SpaceId,
                new DateTime(2030, 1, 1),
                new DateTime(2030, 12, 31),
                0,
                "Paylaşımlı çapa testi",
                false,
                [
                    new LeaseGroupMemberInput(null, seed.TenantId, 30, rates),
                    new LeaseGroupMemberInput(null, tenantB, 30, rates)
                ]));

        Assert.Equal(2, await _ctx.SozlesmeTarifeler.CountAsync(rate =>
            rate.ChargeTypeId == nonRent.Id && (rate.Lease.TenantId == seed.TenantId || rate.Lease.TenantId == tenantB)));
    }

    [Fact]
    public async Task ChargeDetail_Label_ShouldShowRangeForLeaseChargeAndMonthForManualCharge()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2025, 10, 21), new DateTime(2026, 10, 20));
        var first = (await CurrentAsync(lease))[0];
        var manual = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = seed.TenantId,
            LeaseId = lease.Id,
            SpaceId = seed.SpaceId,
            PeriodStart = new DateTime(2025, 10, 31),
            PeriodEnd = new DateTime(2025, 11, 1),
            DueDate = new DateTime(2025, 10, 31),
            ExpectedAmount = 100,
            TotalAmount = 100,
            SourceType = ChargeSourceType.Manual,
            Status = ChargeStatus.Pending
        };
        _ctx.Charges.Add(manual);
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();

        var repository = new ChargeRepository(_ctx);
        var leaseCharge = await repository.GetDetailsAsync(first.Id);
        var manualCharge = await repository.GetDetailsAsync(manual.Id);

        Assert.Equal("21.10.2025 – 20.11.2025", leaseCharge!.PeriodLabel);
        Assert.Equal("Ekim 2025", manualCharge!.PeriodLabel);
    }

    [Fact]
    public async Task Tufe_Anchored_ShouldBePendingOnAnniversaryAndIncreaseFromPeriodStartMonth()
    {
        var (seed, lease) = await MonthlyLeaseAsync(new DateTime(2025, 10, 21), new DateTime(2028, 10, 20), tufe: true);
        await SetTufeRateAsync(2026, 9, 25m);
        var service = CreateTufeService(new DateTime(2026, 10, 22), anchored: true);

        Assert.Contains(await service.GetPendingAsync(), item => item.LeaseId == lease.Id);
        var preview = await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id));
        await service.ApplyAsync(new ApplyLeaseTufeIncreaseInput(lease.Id, preview!.AnniversaryDate, preview.ProtectedSignature));
        _ctx.ChangeTracker.Clear();

        var rates = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == lease.Id && rate.ChargeTypeId == seed.RentChargeTypeId)
            .OrderBy(rate => rate.EffectiveFrom)
            .ToListAsync();
        Assert.Equal(new DateTime(2026, 10, 1), rates[^1].EffectiveFrom);
        Assert.Equal(1250m, rates[^1].UnitValue);
        var charges = await CurrentAsync(lease);
        Assert.Equal(1000m, charges.Single(charge => charge.PeriodStart == new DateTime(2026, 9, 21)).ExpectedAmount);
        Assert.Equal(1250m, charges.Single(charge => charge.PeriodStart == new DateTime(2026, 10, 21)).ExpectedAmount);
    }

    [Fact]
    public async Task Tufe_Pending_ShouldDependOnFlagWhenAnniversaryIsMidMonthAndLeaseEndsSoonAfter()
    {
        var (_, lease) = await MonthlyLeaseAsync(new DateTime(2025, 10, 21), new DateTime(2026, 10, 31), tufe: true);

        var anchored = await CreateTufeService(new DateTime(2026, 10, 22), anchored: true).GetPendingAsync();
        var calendar = await CreateTufeService(new DateTime(2026, 10, 22), anchored: false).GetPendingAsync();

        Assert.Contains(anchored, item => item.LeaseId == lease.Id);
        Assert.DoesNotContain(calendar, item => item.LeaseId == lease.Id);
    }

    private LeaseTufeIncreaseService CreateTufeService(DateTime today, bool anchored)
    {
        var clock = TestBusinessClock.At(new DateTimeOffset(DateTime.SpecifyKind(today.Date.AddHours(9), DateTimeKind.Utc)));
        var provider = new TestOperationalPolicyProvider(new OperationalPolicySettings { AnchoredMonthlyPeriods = anchored });
        _harness.AnchoredMonthly = anchored;
        return new LeaseTufeIncreaseService(
            new LeaseRepository(_ctx, clock),
            new LeaseRateRepository(_ctx),
            new ChargeTypeRepository(_ctx),
            new ReferenceRateService(new ReferenceRateRepository(_ctx), new UnitOfWork(_ctx)),
            CreateGeneration(),
            _harness.CreateApplicationRules(),
            _harness.ScopeReader,
            clock,
            new UnitOfWork(_ctx),
            provider);
    }

    private async Task SetTufeRateAsync(int year, int month, decimal value)
    {
        var existing = await _ctx.ReferenceRates.SingleOrDefaultAsync(rate =>
            rate.RateType == ReferenceRateType.TufeOrtalama12 && rate.Year == year && rate.Month == month);
        if (existing != null) _ctx.ReferenceRates.Remove(existing);
        _ctx.ReferenceRates.Add(new ReferenceRate
        {
            RateType = ReferenceRateType.TufeOrtalama12,
            Year = year,
            Month = month,
            Value = value
        });
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();
    }
}
