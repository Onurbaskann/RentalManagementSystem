using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Leases;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class LeaseTufeIncreaseTests : IDisposable
{
    private const string DifferenceDescription = "TÜFE artış farkı";

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public LeaseTufeIncreaseTests(DatabaseFixture fixture)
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

    private LeaseTufeIncreaseService CreateService(LeaseServiceTestHarness harness, DateTime today, IPermissionScopeReader? scope = null)
    {
        var clock = TestBusinessClock.At(new DateTimeOffset(DateTime.SpecifyKind(today.Date.AddHours(9), DateTimeKind.Utc)));
        return new LeaseTufeIncreaseService(
            new LeaseRepository(_ctx, clock),
            new LeaseRateRepository(_ctx),
            new ChargeTypeRepository(_ctx),
            new ReferenceRateService(new ReferenceRateRepository(_ctx), new UnitOfWork(_ctx)),
            CreateGeneration(),
            harness.CreateApplicationRules(),
            scope ?? harness.ScopeReader,
            clock,
            new UnitOfWork(_ctx), new TestOperationalPolicyProvider());
    }

    private async Task<(LeaseServiceTestHarness Harness, Lease Lease)> ActiveLeaseAsync(
        DateTime start, DateTime end, decimal rent, bool tufe = true, BillingPeriod period = BillingPeriod.Monthly, bool twoAreas = false)
    {
        var harness = new LeaseServiceTestHarness(_ctx);
        var seed = await harness.SeedAsync(area: 50);
        List<int> spaceIds = twoAreas ? [seed.SpaceId, (await harness.AddSpaceAsync(seed, 50)).Id] : [seed.SpaceId];
        var lease = await harness.LoadLeaseAsync(await harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            spaceIds, seed.TenantId, start, end, 9, "TÜFE testi",
            [new LeaseRateOverrideInput(seed.RentChargeTypeId, rent, CalculationMethod.Fixed, 20)])));
        lease.Status = LeaseStatus.Active;
        lease.BillingPeriod = period;
        lease.IsTufeIncreaseEnabled = tufe;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        _ctx.ChangeTracker.Clear();
        return (harness, lease);
    }

    private async Task SetTufeRateAsync(int year, int month, decimal? value)
    {
        var existing = await _ctx.ReferenceRates.SingleOrDefaultAsync(rate =>
            rate.RateType == ReferenceRateType.TufeOrtalama12 && rate.Year == year && rate.Month == month);
        if (existing != null) _ctx.ReferenceRates.Remove(existing);
        if (value != null)
            _ctx.ReferenceRates.Add(new ReferenceRate
            {
                RateType = ReferenceRateType.TufeOrtalama12,
                Year = year,
                Month = month,
                Value = value.Value
            });
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();
    }

    private async Task ApplyAsync(LeaseTufeIncreaseService service, int leaseId)
    {
        var preview = await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(leaseId));
        await service.ApplyAsync(new ApplyLeaseTufeIncreaseInput(leaseId, preview!.AnniversaryDate, preview.ProtectedSignature));
        _ctx.ChangeTracker.Clear();
    }

    private async Task<List<LeaseRate>> RatesAsync(int leaseId)
    {
        var rentTypeId = await _ctx.ChargeTypes.AsNoTracking()
            .Where(type => type.Code == BorcTipiConsts.Kira)
            .Select(type => type.Id)
            .SingleAsync();
        return await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == leaseId && rate.ChargeTypeId == rentTypeId)
            .OrderBy(rate => rate.EffectiveFrom)
            .ToListAsync();
    }

    private async Task<List<Charge>> ChargesAsync(int leaseId, ChargeSourceType source = ChargeSourceType.Lease)
    {
        _ctx.ChangeTracker.Clear();
        return await _ctx.Charges.AsNoTracking()
            .Include(charge => charge.LineItems)
            .Where(charge => charge.LeaseId == leaseId && charge.SourceType == source && !charge.IsReplacedByRegeneration
                && charge.Status != ChargeStatus.Cancelled)
            .OrderBy(charge => charge.PeriodStart)
            .ToListAsync();
    }

    [Fact]
    public async Task Apply_Monthly25Percent_ShouldAddRateRowAndRegenerateFromAnniversary()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m);
        await SetTufeRateAsync(2026, 2, 25m);
        var service = CreateService(harness, new DateTime(2026, 3, 10));

        await ApplyAsync(service, lease.Id);

        var rates = await RatesAsync(lease.Id);
        Assert.Equal([10000m, 12500m], rates.Select(rate => rate.UnitValue!.Value).ToArray());
        Assert.Equal(new DateTime(2026, 3, 1), rates[1].EffectiveFrom);
        var charges = await ChargesAsync(lease.Id);
        Assert.All(charges.Where(charge => charge.PeriodStart < new DateTime(2026, 3, 1)),
            charge => Assert.Equal(10000m, charge.ExpectedAmount));
        var increased = charges.Where(charge => charge.PeriodStart >= new DateTime(2026, 3, 1)).ToList();
        Assert.NotEmpty(increased);
        Assert.All(increased, charge =>
        {
            Assert.Equal(12500m, charge.ExpectedAmount);
            Assert.Equal(15000m, charge.TotalAmount);
        });
        var log = await _ctx.Set<LeaseActivityLog>().AsNoTracking()
            .SingleAsync(item => item.LeaseId == lease.Id && item.ActivityType == LeaseActivityType.TufeIncrease);
        Assert.Equal(25m, log.InflationRate);
        Assert.Equal(10000m, log.OldRentAmount);
        Assert.Equal(12500m, log.NewRentAmount);
        Assert.DoesNotContain(await service.GetPendingAsync(), item => item.LeaseId == lease.Id);
    }

    [Fact]
    public async Task Apply_StepRounding_ShouldRoundToTwoDecimals()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 4500m);
        await SetTufeRateAsync(2026, 2, 55.30m);

        await ApplyAsync(CreateService(harness, new DateTime(2026, 3, 10)), lease.Id);

        Assert.Equal(6988.50m, (await RatesAsync(lease.Id))[1].UnitValue);
    }

    [Fact]
    public async Task Apply_RateMissing_ShouldRejectWithoutWrite()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m);
        await SetTufeRateAsync(2026, 2, null);
        var service = CreateService(harness, new DateTime(2026, 3, 10));

        var preview = await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id));
        Assert.NotNull(preview);
        Assert.False(preview.CanApply);
        Assert.Contains("oranı girilmemiş", preview.MissingRateMessage);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(
            () => service.ApplyAsync(new ApplyLeaseTufeIncreaseInput(lease.Id, preview.AnniversaryDate, preview.ProtectedSignature)));

        Assert.Equal(LeaseErrorCodes.TufeRateMissing, exception.Code);
        _ctx.ChangeTracker.Clear();
        Assert.Single(await RatesAsync(lease.Id));
    }

    [Fact]
    public async Task Apply_PaidAnniversaryPeriod_ShouldOpenDifferenceOnce()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m);
        await SetTufeRateAsync(2026, 2, 25m);
        var march = (await ChargesAsync(lease.Id)).Single(charge => charge.PeriodStart == new DateTime(2026, 3, 1));
        var tracked = await _ctx.Charges.SingleAsync(charge => charge.Id == march.Id);
        tracked.Status = ChargeStatus.Paid;
        tracked.PaidAmount = tracked.TotalAmount;
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();

        await ApplyAsync(CreateService(harness, new DateTime(2026, 3, 10)), lease.Id);

        var current = await ChargesAsync(lease.Id);
        var kept = current.Single(charge => charge.PeriodStart == new DateTime(2026, 3, 1));
        Assert.Equal(march.Id, kept.Id);
        Assert.Equal(10000m, kept.ExpectedAmount);
        Assert.Equal(12500m, current.Single(charge => charge.PeriodStart == new DateTime(2026, 4, 1)).ExpectedAmount);
        var difference = Assert.Single(await ChargesAsync(lease.Id, ChargeSourceType.Manual));
        Assert.Equal(new DateTime(2026, 3, 1), difference.PeriodStart);
        Assert.Equal(2500m, difference.ExpectedAmount);
        Assert.Equal(3000m, difference.TotalAmount);
        Assert.Equal(DifferenceDescription, Assert.Single(difference.LineItems).Description);

        await CreateGeneration().OpenRateDifferenceAsync(
            new OpenRateDifferenceInput(lease.Id, new DateTime(2026, 3, 1), DifferenceDescription));
        Assert.Single(await ChargesAsync(lease.Id, ChargeSourceType.Manual));
    }

    [Fact]
    public async Task Apply_TwoPaidPeriodsAfterAnniversary_ShouldOpenDifferenceForEach()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m);
        await SetTufeRateAsync(2026, 2, 25m);
        foreach (var month in new[] { new DateTime(2026, 3, 1), new DateTime(2026, 4, 1) })
        {
            var charge = await _ctx.Charges.SingleAsync(item => item.LeaseId == lease.Id && item.PeriodStart == month
                && item.SourceType == ChargeSourceType.Lease && !item.IsReplacedByRegeneration);
            charge.Status = ChargeStatus.Paid;
            charge.PaidAmount = charge.TotalAmount;
        }
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();

        await ApplyAsync(CreateService(harness, new DateTime(2026, 4, 20)), lease.Id);

        var differences = await ChargesAsync(lease.Id, ChargeSourceType.Manual);
        Assert.Equal([new DateTime(2026, 3, 1), new DateTime(2026, 4, 1)], differences.Select(item => item.PeriodStart).ToArray());
        Assert.All(differences, item => Assert.Equal(2500m, item.ExpectedAmount));
        Assert.Equal(12500m, (await ChargesAsync(lease.Id)).Single(charge => charge.PeriodStart == new DateTime(2026, 5, 1)).ExpectedAmount);
    }

    [Fact]
    public async Task Apply_TwoDelayedYearsOverPaidPeriods_ShouldOpenEachYearDifferenceWithoutDoubling()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2024, 3, 1), new DateTime(2027, 2, 28), 10000m);
        await SetTufeRateAsync(2025, 2, 10m);
        await SetTufeRateAsync(2026, 2, 20m);
        foreach (var charge in await _ctx.Charges.Where(item => item.LeaseId == lease.Id
            && item.SourceType == ChargeSourceType.Lease && !item.IsReplacedByRegeneration
            && item.PeriodStart <= new DateTime(2026, 4, 1)).ToListAsync())
        {
            charge.Status = ChargeStatus.Paid;
            charge.PaidAmount = charge.TotalAmount;
        }
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();
        var service = CreateService(harness, new DateTime(2026, 4, 20));

        await ApplyAsync(service, lease.Id);
        await ApplyAsync(service, lease.Id);

        var differences = await ChargesAsync(lease.Id, ChargeSourceType.Manual);
        decimal TotalFor(DateTime month) => differences.Where(item => item.PeriodStart == month).Sum(item => item.ExpectedAmount);
        Assert.Equal(1000m, TotalFor(new DateTime(2025, 3, 1)));
        Assert.Equal(1000m, TotalFor(new DateTime(2026, 2, 1)));
        Assert.Equal(3200m, TotalFor(new DateTime(2026, 3, 1)));
        Assert.Equal(3200m, TotalFor(new DateTime(2026, 4, 1)));
        Assert.Equal(13200m, (await ChargesAsync(lease.Id)).Single(charge => charge.PeriodStart == new DateTime(2026, 5, 1)).ExpectedAmount);

        await CreateGeneration().OpenRateDifferenceAsync(
            new OpenRateDifferenceInput(lease.Id, new DateTime(2025, 3, 1), DifferenceDescription));
        Assert.Equal(differences.Count, (await ChargesAsync(lease.Id, ChargeSourceType.Manual)).Count);
    }

    [Fact]
    public async Task Preview_ShouldListOnlyRentLine()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m);
        await SetTufeRateAsync(2026, 2, 25m);
        var rentTypeId = await _ctx.ChargeTypes.AsNoTracking()
            .Where(type => type.Code == BorcTipiConsts.Kira).Select(type => type.Id).SingleAsync();

        var preview = await CreateService(harness, new DateTime(2026, 3, 10)).GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id));

        Assert.Equal(rentTypeId, Assert.Single(preview!.Lines).ChargeTypeId);
    }

    private async Task AddRentRowAsync(int leaseId, DateTime effectiveFrom, decimal value)
    {
        var copy = (await RatesAsync(leaseId))[0];
        copy.Id = 0;
        copy.EffectiveFrom = effectiveFrom;
        copy.UnitValue = value;
        copy.Source = LeaseRateSource.LeaseSpecific;
        _ctx.SozlesmeTarifeler.Add(copy);
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Skip_RateRowExistsOnIncreaseDate_ShouldKeepRateAndMoveToNextYear()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m);
        await SetTufeRateAsync(2026, 2, 25m);
        await AddRentRowAsync(lease.Id, new DateTime(2026, 3, 1), 15000m);
        var service = CreateService(harness, new DateTime(2026, 3, 10));

        var preview = await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id));
        Assert.True(preview!.RateRowExists);
        Assert.False(preview.CanApply);
        Assert.True(preview.CanSkip);

        await service.SkipAsync(new SkipLeaseTufeIncreaseInput(lease.Id, preview.AnniversaryDate));
        _ctx.ChangeTracker.Clear();

        Assert.Equal([10000m, 15000m], (await RatesAsync(lease.Id)).Select(rate => rate.UnitValue!.Value).ToArray());
        var log = await _ctx.Set<LeaseActivityLog>().AsNoTracking()
            .SingleAsync(item => item.LeaseId == lease.Id && item.ActivityType == LeaseActivityType.TufeIncrease);
        Assert.Null(log.InflationRate);
        Assert.Contains("atlandı", log.Description);
        Assert.DoesNotContain(await service.GetPendingAsync(), item => item.LeaseId == lease.Id);
        Assert.Null(await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id)));
    }

    [Fact]
    public async Task Apply_TwoAreasOneWithRateRow_ShouldIncreaseOnlyOtherArea()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m, twoAreas: true);
        await SetTufeRateAsync(2026, 2, 25m);
        var keptRow = (await RatesAsync(lease.Id))[0];
        await AddRentRowAsync(lease.Id, new DateTime(2026, 3, 1), 15000m);
        var service = CreateService(harness, new DateTime(2026, 3, 10));

        var preview = await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id));
        Assert.False(preview!.RateRowExists);
        Assert.True(preview.CanApply);
        Assert.False(preview.CanSkip);
        Assert.Equal(2, preview.Lines.Count);
        Assert.Single(preview.Lines, line => line.IsKept && line.LeaseAreaId == keptRow.LeaseAreaId && line.NewUnitValue == null);

        await ApplyAsync(service, lease.Id);

        var march = (await RatesAsync(lease.Id)).Where(rate => rate.EffectiveFrom == new DateTime(2026, 3, 1)).ToList();
        Assert.Equal(15000m, march.Single(rate => rate.LeaseAreaId == keptRow.LeaseAreaId).UnitValue);
        Assert.Equal(12500m, march.Single(rate => rate.LeaseAreaId != keptRow.LeaseAreaId).UnitValue);
        Assert.DoesNotContain(await service.GetPendingAsync(), item => item.LeaseId == lease.Id);
    }

    [Fact]
    public async Task Skip_NoRateRowOnIncreaseDate_ShouldReject()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m);
        await SetTufeRateAsync(2026, 2, 25m);
        var service = CreateService(harness, new DateTime(2026, 3, 10));

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(
            () => service.SkipAsync(new SkipLeaseTufeIncreaseInput(lease.Id, new DateTime(2026, 3, 1))));

        Assert.Equal(LeaseErrorCodes.TufeIncreaseSkipNotAllowed, exception.Code);
        _ctx.ChangeTracker.Clear();
        Assert.False(await _ctx.Set<LeaseActivityLog>().AnyAsync(item =>
            item.LeaseId == lease.Id && item.ActivityType == LeaseActivityType.TufeIncrease));
    }

    [Fact]
    public async Task Apply_MonthlyMidMonthAnniversary_ShouldStartNextMonthFirst()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 15), new DateTime(2027, 3, 14), 10000m);
        await SetTufeRateAsync(2026, 2, 25m);

        await ApplyAsync(CreateService(harness, new DateTime(2026, 3, 20)), lease.Id);

        var rates = await RatesAsync(lease.Id);
        Assert.Equal(new DateTime(2026, 4, 1), rates[1].EffectiveFrom);
        var charges = await ChargesAsync(lease.Id);
        Assert.Equal(10000m, charges.Single(charge => charge.PeriodStart == new DateTime(2026, 3, 1)).ExpectedAmount);
        Assert.Equal(12500m, charges.Single(charge => charge.PeriodStart == new DateTime(2026, 4, 1)).ExpectedAmount);
    }

    [Fact]
    public async Task Apply_Quarterly_ShouldUseMonthFirstOfAnniversaryPeriod()
    {
        var (harness, lease) = await ActiveLeaseAsync(
            new DateTime(2025, 2, 16), new DateTime(2027, 2, 15), 10000m, period: BillingPeriod.Quarterly);
        await SetTufeRateAsync(2026, 1, 25m);

        await ApplyAsync(CreateService(harness, new DateTime(2026, 2, 20)), lease.Id);

        var rates = await RatesAsync(lease.Id);
        Assert.Equal(new DateTime(2026, 2, 1), rates[1].EffectiveFrom);
        Assert.Equal(12500m, rates[1].UnitValue);
        var charges = await ChargesAsync(lease.Id);
        Assert.Equal(10000m, charges.Single(charge => charge.PeriodStart == new DateTime(2025, 11, 16)).ExpectedAmount);
        Assert.Equal(12500m, charges.Single(charge => charge.PeriodStart == new DateTime(2026, 2, 16)).ExpectedAmount);
    }

    [Fact]
    public async Task Pending_FlagOff_ShouldBeEmptyAndNotApplicable()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m, tufe: false);
        await SetTufeRateAsync(2026, 2, 25m);
        var service = CreateService(harness, new DateTime(2026, 3, 10));

        Assert.DoesNotContain(await service.GetPendingAsync(), item => item.LeaseId == lease.Id);
        Assert.Null(await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id)));
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(
            () => service.ApplyAsync(new ApplyLeaseTufeIncreaseInput(lease.Id, new DateTime(2026, 3, 1), "x")));
        Assert.Equal(LeaseErrorCodes.TufeIncreaseNotPending, exception.Code);
    }

    [Fact]
    public async Task Pending_FlagOnAnniversaryPassed_ShouldBeListedAndCounted()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m);
        var service = CreateService(harness, new DateTime(2026, 3, 10));

        var pending = Assert.Single(await service.GetPendingAsync(), item => item.LeaseId == lease.Id);
        Assert.Equal(new DateTime(2026, 3, 1), pending.AnniversaryDate);
        Assert.True(await service.GetPendingCountAsync() >= 1);
        Assert.DoesNotContain(
            await CreateService(harness, new DateTime(2026, 2, 28)).GetPendingAsync(), item => item.LeaseId == lease.Id);
    }

    [Fact]
    public async Task Apply_OutOfScope_ShouldBeForbidden()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 1), new DateTime(2027, 2, 28), 10000m);
        await SetTufeRateAsync(2026, 2, 25m);
        var outOfScope = CreateService(harness, new DateTime(2026, 3, 10), new LeaseServiceTestHarness(_ctx, TestScopes.For()).ScopeReader);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(
            () => outOfScope.ApplyAsync(new ApplyLeaseTufeIncreaseInput(lease.Id, new DateTime(2026, 3, 1), "x")));

        Assert.Equal(ErrorType.Forbidden, exception.ErrorType);
        _ctx.ChangeTracker.Clear();
        Assert.Single(await RatesAsync(lease.Id));
    }

    [Fact]
    public async Task Pending_MonthlyMidMonthAnniversaryInLastMonth_ShouldNotBePendingAnywhere()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2025, 3, 15), new DateTime(2026, 3, 31), 10000m);
        await SetTufeRateAsync(2026, 2, 25m);
        var service = CreateService(harness, new DateTime(2026, 3, 20));

        Assert.DoesNotContain(await service.GetPendingAsync(), item => item.LeaseId == lease.Id);
        Assert.Null(await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id)));
        var before = await service.GetPendingCountAsync();
        Assert.Equal((await service.GetPendingAsync()).Count, before);
    }

    [Fact]
    public async Task Apply_TwoYearsSkipped_ShouldMoveToSecondYearAfterFirstApproval()
    {
        var (harness, lease) = await ActiveLeaseAsync(new DateTime(2024, 3, 1), new DateTime(2027, 2, 28), 10000m);
        await SetTufeRateAsync(2025, 2, 25m);
        await SetTufeRateAsync(2026, 2, 10m);
        var service = CreateService(harness, new DateTime(2026, 3, 10));

        var first = await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id));
        Assert.Equal(new DateTime(2025, 3, 1), first!.AnniversaryDate);
        await ApplyAsync(service, lease.Id);

        var second = await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id));
        Assert.Equal(new DateTime(2026, 3, 1), second!.AnniversaryDate);
        Assert.Equal(10m, second.Rate);
        await ApplyAsync(service, lease.Id);

        Assert.Equal([10000m, 12500m, 13750m], (await RatesAsync(lease.Id)).Select(rate => rate.UnitValue!.Value).ToArray());
        Assert.Null(await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(lease.Id)));
    }

    [Fact]
    public async Task Apply_Yearly_ShouldUseMonthFirstOfAnniversaryPeriod()
    {
        var (harness, lease) = await ActiveLeaseAsync(
            new DateTime(2025, 2, 16), new DateTime(2027, 2, 15), 10000m, period: BillingPeriod.Yearly);
        await SetTufeRateAsync(2026, 1, 25m);

        await ApplyAsync(CreateService(harness, new DateTime(2026, 2, 20)), lease.Id);

        var rates = await RatesAsync(lease.Id);
        Assert.Equal(new DateTime(2026, 2, 1), rates[1].EffectiveFrom);
        Assert.Equal(12500m, rates[1].UnitValue);
        Assert.Equal(12500m, (await ChargesAsync(lease.Id)).Single(charge => charge.PeriodStart == new DateTime(2026, 2, 16)).ExpectedAmount);
    }

    [Fact]
    public async Task PagedList_TufeFilter_ShouldReturnOnlyPendingLeases()
    {
        var today = TestBusinessClock.Create().Today;
        var start = new DateTime(today.Year - 1, today.Month, 1).AddMonths(-1);
        var (harness, pendingLease) = await ActiveLeaseAsync(start, start.AddYears(2).AddDays(-1), 10000m);
        var (_, flagOff) = await ActiveLeaseAsync(start, start.AddYears(2).AddDays(-1), 10000m, tufe: false);
        var service = harness.CreateService("test-user");

        var pending = await service.GetPagedAsync(new GetPagedLeasesInput(
            new KiraTakip.Models.Common.TableQuery { Q = pendingLease.LeaseNo }, "tufebekleyen"));
        var off = await service.GetPagedAsync(new GetPagedLeasesInput(
            new KiraTakip.Models.Common.TableQuery { Q = flagOff.LeaseNo }, "tufebekleyen"));

        Assert.Contains(pending.Items, item => item.Id == pendingLease.Id);
        Assert.Equal(1, pending.Total);
        Assert.Empty(off.Items);
    }
}
