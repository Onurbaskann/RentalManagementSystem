using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class LeaseRateFreezeTests : IDisposable
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 12, 31);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly LeaseServiceTestHarness _harness;

    public LeaseRateFreezeTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
        _harness = new LeaseServiceTestHarness(_context);
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    private static int FreezeYear => TestBusinessClock.Create().Today.Year;

    [Fact]
    public async Task Approve_ShouldFreezeDraftSpecificPriceAsLeaseSpecific()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await DraftAsync(seed, [seed.SpaceId], _harness.Rates(seed));

        await ApproveAsync(lease, seed);

        var row = Assert.Single(await RentRowsAsync(lease.Id, seed.RentChargeTypeId));
        Assert.Equal(LeaseRateSource.LeaseSpecific, row.Source);
        Assert.NotNull(row.FrozenAt);
        Assert.Equal(1000m, row.UnitValue);
        Assert.Equal(Start, row.EffectiveFrom);
        Assert.Equal(await CategoryIdAsync(seed.TenantId), row.TenantCategoryId);
    }

    [Fact]
    public async Task Approve_ShouldFreezeAncestorSpaceRateWithSourceIds()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var parent = await _harness.AddSpaceAsync(seed, 200);
        var child = await SpaceTestSeed.AddChildAsync(_context, parent, $"Alt {seed.Suffix}", 80);
        var rate = await SpaceTestSeed.AddRateAsync(
            _context, parent, await CategoryIdAsync(seed.TenantId), seed.RentChargeTypeId, 400, CalculationMethod.M2);
        var lease = await DraftAsync(seed, [child.Id], []);

        await ApproveAsync(lease, seed);

        var row = Assert.Single(await RentRowsAsync(lease.Id, seed.RentChargeTypeId));
        Assert.Equal(LeaseRateSource.SpaceRate, row.Source);
        Assert.Equal(parent.Id, row.SourceSpaceId);
        Assert.Equal(rate.Id, row.SourceSpaceRateId);
        Assert.Null(row.SourceRateScheduleId);
        Assert.Equal(400m, row.UnitValue);
        Assert.NotNull(row.FrozenAt);
    }

    [Fact]
    public async Task Approve_ShouldFreezeGeneralRateOfApprovalYear()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var schedule = await AddScheduleAsync(seed, FreezeYear, 500);
        var lease = await DraftAsync(seed, [seed.SpaceId], []);

        await ApproveAsync(lease, seed);

        var row = Assert.Single(await RentRowsAsync(lease.Id, seed.RentChargeTypeId));
        Assert.Equal(LeaseRateSource.GeneralRate, row.Source);
        Assert.Equal(schedule.Id, row.SourceRateScheduleId);
        Assert.Null(row.SourceSpaceId);
        Assert.Equal(500m, row.UnitValue);
    }

    [Fact]
    public async Task Plan_ShouldReportMissingWhenOnlyPreviousYearGeneralRateExists()
    {
        var seed = await _harness.SeedAsync(area: 50);
        await AddScheduleAsync(seed, FreezeYear - 1, 500);
        var lease = await DraftAsync(seed, [seed.SpaceId], []);

        var plan = await _harness.CreateFreezeService().BuildPlanByIdAsync(new BuildLeaseRateFreezePlanByIdInput(lease.Id, Start, FreezeYear));

        var line = Assert.Single(plan.Lines, item => item.ChargeTypeId == seed.RentChargeTypeId);
        Assert.True(line.IsMissing);
        Assert.True(line.BlocksApproval);
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => ApproveAsync(lease, seed));
        Assert.Equal(LeaseErrorCodes.PositiveRentRateRequired, exception.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Fact]
    public async Task Approve_ShouldKeepFrozenValueWhenSourceRateChangesLater()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var kat = await _harness.AddSpaceAsync(seed, 500);
        var ofis = await SpaceTestSeed.AddChildAsync(_context, kat, $"Ofis 102 {seed.Suffix}", 80);
        var rate = await SpaceTestSeed.AddRateAsync(
            _context, kat, await CategoryIdAsync(seed.TenantId), seed.RentChargeTypeId, 400, CalculationMethod.M2);
        var lease = await DraftAsync(seed, [ofis.Id], []);

        await ApproveAsync(lease, seed);
        rate.UnitValue = 500;
        await _context.SaveChangesAsync();

        var row = Assert.Single(await RentRowsAsync(lease.Id, seed.RentChargeTypeId));
        Assert.Equal(400m, row.UnitValue);
        Assert.Equal(kat.Id, row.SourceSpaceId);
    }

    [Fact]
    public async Task Approve_ShouldFreezeEachAreaOfMultiSpaceLeaseAndSumMonthlyRent()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var categoryId = await CategoryIdAsync(seed.TenantId);
        var kat = await _harness.AddSpaceAsync(seed, 500);
        var acikOfis = await SpaceTestSeed.AddRootAsync(_context, $"Açık Ofis {seed.Suffix}", 100);
        var ofis = await SpaceTestSeed.AddChildAsync(_context, kat, $"Ofis 102 {seed.Suffix}", 80);
        var masa = await SpaceTestSeed.AddChildAsync(_context, acikOfis, $"Masa 2 {seed.Suffix}", 10);
        await SpaceTestSeed.AddRateAsync(_context, kat, categoryId, seed.RentChargeTypeId, 400, CalculationMethod.M2);
        await SpaceTestSeed.AddRateAsync(_context, acikOfis, categoryId, seed.RentChargeTypeId, 250, CalculationMethod.M2);
        var lease = await DraftAsync(seed, [ofis.Id, masa.Id], []);

        var preview = await _harness.CreateService(seed.ReviewerId).GetApprovalPreviewAsync(new GetLeaseApprovalPreviewInput(lease.Id));
        await ApproveAsync(lease, seed);

        Assert.Equal(34500m, preview.MonthlyRentAmount);
        var rows = await RentRowsAsync(lease.Id, seed.RentChargeTypeId);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(LeaseRateSource.SpaceRate, row.Source));
        var areas = await _context.LeaseAreas.Where(area => area.LeaseId == lease.Id).ToListAsync();
        var ofisRow = rows.Single(row => row.LeaseAreaId == areas.Single(area => area.SpaceId == ofis.Id).Id);
        var masaRow = rows.Single(row => row.LeaseAreaId == areas.Single(area => area.SpaceId == masa.Id).Id);
        Assert.Equal(kat.Id, ofisRow.SourceSpaceId);
        Assert.Equal(acikOfis.Id, masaRow.SourceSpaceId);
        Assert.Equal(LeaseStatus.Active, lease.Status);
        var monthly = await _context.SozlesmeIslemGecmisleri
            .Where(log => log.LeaseId == lease.Id && log.ActivityType == LeaseActivityType.Creation)
            .Select(log => log.NewRentAmount)
            .SingleAsync();
        Assert.Equal(34500m, monthly);
    }

    [Fact]
    public async Task ApprovalPreview_ShouldSumAllMonthlyItemsButNotFirstMonthItems()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var categoryId = await CategoryIdAsync(seed.TenantId);
        var kat = await _harness.AddSpaceAsync(seed, 500);
        var ofis = await SpaceTestSeed.AddChildAsync(_context, kat, $"Ofis 103 {seed.Suffix}", 80);
        var extra = await AddExtraTypeAsync(seed);
        var deposit = await AddExtraTypeAsync(seed, "DEP");
        deposit.Behavior = ChargeTypeBehavior.FirstMonthOneTime;
        await _context.SaveChangesAsync();
        await SpaceTestSeed.AddRateAsync(_context, kat, categoryId, seed.RentChargeTypeId, 400, CalculationMethod.M2, 20);
        await SpaceTestSeed.AddRateAsync(_context, kat, categoryId, extra.Id, 1000, CalculationMethod.Fixed, 10);
        await SpaceTestSeed.AddRateAsync(_context, kat, categoryId, deposit.Id, 200, CalculationMethod.M2);
        var lease = await DraftAsync(seed, [ofis.Id], []);

        var preview = await _harness.CreateService(seed.ReviewerId).GetApprovalPreviewAsync(new GetLeaseApprovalPreviewInput(lease.Id));

        Assert.Equal(32000m, preview.MonthlyRentAmount);
        Assert.Equal(33000m, preview.MonthlyTotalAmount);
        Assert.Equal(39500m, preview.MonthlyTotalWithKdv);
    }

    [Fact]
    public async Task Approve_ShouldWriteNotChargedRowForNotChargedDecision()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var extra = await AddExtraTypeAsync(seed);
        var lease = await DraftAsync(seed, [seed.SpaceId], _harness.Rates(seed));
        var areaId = await AreaIdAsync(lease.Id);

        await ApproveAsync(lease, seed, [new LeaseRateFreezeDecision(areaId, extra.Id, true)]);

        var row = (await RowsAsync(lease.Id)).Single(item => item.ChargeTypeId == extra.Id);
        Assert.Equal(LeaseRateSource.NotCharged, row.Source);
        Assert.Null(row.UnitValue);
        Assert.Null(row.CalculationMethod);
        Assert.Null(row.KdvRate);
        Assert.Null(row.SourceSpaceId);
        Assert.Null(row.SourceSpaceRateId);
        Assert.Null(row.SourceRateScheduleId);
        Assert.NotNull(row.FrozenAt);
    }

    [Fact]
    public async Task Approve_ShouldWriteLeaseSpecificRowForCustomPriceDecision()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var extra = await AddExtraTypeAsync(seed);
        var lease = await DraftAsync(seed, [seed.SpaceId], _harness.Rates(seed));
        var areaId = await AreaIdAsync(lease.Id);

        await ApproveAsync(lease, seed,
            [new LeaseRateFreezeDecision(areaId, extra.Id, false, CalculationMethod.Fixed, 300, 20)]);

        var row = (await RowsAsync(lease.Id)).Single(item => item.ChargeTypeId == extra.Id);
        Assert.Equal(LeaseRateSource.LeaseSpecific, row.Source);
        Assert.Equal(300m, row.UnitValue);
        Assert.Equal(20m, row.KdvRate);
        Assert.NotNull(row.FrozenAt);
    }

    [Theory]
    [InlineData("12.345", false)]
    [InlineData("12.34", true)]
    [InlineData("99999999999999.99", true)]
    [InlineData("100000000000000", false)]
    public async Task Approve_CustomPriceUnitValue_PrecisionAndMaxEnforcedBeforeWrite(string unit, bool accepted)
    {
        var seed = await _harness.SeedAsync(area: 50);
        var extra = await AddExtraTypeAsync(seed);
        var lease = await DraftAsync(seed, [seed.SpaceId], _harness.Rates(seed));
        var areaId = await AreaIdAsync(lease.Id);
        var value = decimal.Parse(unit, System.Globalization.CultureInfo.InvariantCulture);
        var decisions = new[] { new LeaseRateFreezeDecision(areaId, extra.Id, false, CalculationMethod.Fixed, value, 20) };

        if (accepted)
        {
            await ApproveAsync(lease, seed, decisions);
            Assert.Equal(value, (await RowsAsync(lease.Id)).Single(item => item.ChargeTypeId == extra.Id).UnitValue);
            return;
        }

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => ApproveAsync(lease, seed, decisions));
        Assert.Equal(LeaseErrorCodes.RateDecisionInvalid, exception.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.DoesNotContain(await RowsAsync(lease.Id), item => item.ChargeTypeId == extra.Id);
    }

    [Fact]
    public async Task Approve_ShouldFailWhenMissingRowHasNoDecision()
    {
        var seed = await _harness.SeedAsync(area: 50);
        await AddExtraTypeAsync(seed);
        var lease = await DraftAsync(seed, [seed.SpaceId], _harness.Rates(seed));

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(
            () => ApproveAsync(lease, seed, completeMissing: false));

        Assert.Equal(LeaseErrorCodes.RateDecisionRequired, exception.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Fact]
    public async Task Approve_ShouldReportPreviewChangedWhenDecisionsExistButAMissingRowHasNone()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var decided = await AddExtraTypeAsync(seed, "A");
        await AddExtraTypeAsync(seed, "B");
        var lease = await DraftAsync(seed, [seed.SpaceId], _harness.Rates(seed));
        var areaId = await AreaIdAsync(lease.Id);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => ApproveAsync(
            lease, seed, [new LeaseRateFreezeDecision(areaId, decided.Id, true)], completeMissing: false));

        Assert.Equal(LeaseErrorCodes.RatePreviewChanged, exception.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Fact]
    public async Task Approve_ShouldBlockRentWithoutPositivePriceAndRejectNotChargedRent()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await DraftAsync(seed, [seed.SpaceId], []);
        var areaId = await AreaIdAsync(lease.Id);

        var none = await Assert.ThrowsAnyAsync<BusinessException>(() => ApproveAsync(lease, seed));
        var notCharged = await Assert.ThrowsAnyAsync<BusinessException>(() => ApproveAsync(
            lease, seed, [new LeaseRateFreezeDecision(areaId, seed.RentChargeTypeId, true)]));

        Assert.Equal(LeaseErrorCodes.PositiveRentRateRequired, none.Code);
        Assert.Equal(LeaseErrorCodes.RentNotChargedForbidden, notCharged.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Fact]
    public async Task Approve_ShouldNotWriteRentRowForRentFreeLease()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var extra = await AddExtraTypeAsync(seed);
        var lease = await DraftAsync(seed, [seed.SpaceId], [], rentFree: true);
        var areaId = await AreaIdAsync(lease.Id);

        await ApproveAsync(lease, seed, [new LeaseRateFreezeDecision(areaId, extra.Id, true)]);

        var rows = await RowsAsync(lease.Id);
        Assert.DoesNotContain(rows, row => row.ChargeTypeId == seed.RentChargeTypeId);
        Assert.Contains(rows, row => row.ChargeTypeId == extra.Id);
    }

    [Fact]
    public async Task Approve_ShouldStopWhenDecisionSetNoLongerMatchesMissingSet()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await DraftAsync(seed, [seed.SpaceId], _harness.Rates(seed));
        var areaId = await AreaIdAsync(lease.Id);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => ApproveAsync(
            lease, seed, [new LeaseRateFreezeDecision(areaId, seed.RentChargeTypeId, true)]));

        Assert.Equal(LeaseErrorCodes.RatePreviewChanged, exception.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.DoesNotContain(await RowsAsync(lease.Id), row => row.FrozenAt != null);
    }

    [Fact]
    public async Task Approve_ShouldBlockWhenAreasRouteToDifferentStores()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        var storeA = await AddStoreAsync("A");
        var storeB = await AddStoreAsync("B");
        await AddRoutingAsync(seed.RentChargeTypeId, seed.SpaceId, storeA);
        await AddRoutingAsync(seed.RentChargeTypeId, second.Id, storeB);
        var lease = await DraftAsync(seed, [seed.SpaceId, second.Id], _harness.Rates(seed));

        var preview = await _harness.CreateService(seed.ReviewerId).GetApprovalPreviewAsync(new GetLeaseApprovalPreviewInput(lease.Id));
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => ApproveAsync(lease, seed));

        Assert.Equal(LeaseErrorCodes.StoreMismatch, exception.Code);
        Assert.Contains("ayrı sözleşme yapın", exception.Message);
        Assert.Contains(preview.BlockingMessages, message => message.Contains("ayrı sözleşme yapın"));
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Fact]
    public async Task Approve_ShouldPassWhenAreasRouteToSameStore()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        var store = await AddStoreAsync("A");
        await AddRoutingAsync(seed.RentChargeTypeId, seed.SpaceId, store);
        await AddRoutingAsync(seed.RentChargeTypeId, second.Id, store);
        var lease = await DraftAsync(seed, [seed.SpaceId, second.Id], _harness.Rates(seed));

        await ApproveAsync(lease, seed);

        Assert.Equal(LeaseStatus.Active, lease.Status);
        Assert.Equal(2, (await RentRowsAsync(lease.Id, seed.RentChargeTypeId)).Count);
    }

    [Fact]
    public async Task Approve_ShouldBlockWhenAreasRouteToDifferentInactiveStores()
    {
        var storeA = await AddStoreAsync("A", isActive: false);
        var storeB = await AddStoreAsync("B", isActive: false);

        await AssertStoreMismatchBlocksApprovalAsync(storeA, storeB);
    }

    [Fact]
    public async Task Approve_ShouldBlockWhenAreasRouteToDifferentStoresWithoutActiveAccount()
    {
        var storeA = await AddStoreAsync("A", withAccount: false);
        var storeB = await AddStoreAsync("B", withAccount: false);

        await AssertStoreMismatchBlocksApprovalAsync(storeA, storeB);
    }

    [Fact]
    public async Task Approve_ShouldNotRaiseStoreMismatchWhenAreasRouteToSameInactiveStore()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        var store = await AddStoreAsync("A", isActive: false);
        await AddRoutingAsync(seed.RentChargeTypeId, seed.SpaceId, store);
        await AddRoutingAsync(seed.RentChargeTypeId, second.Id, store);
        var lease = await DraftAsync(seed, [seed.SpaceId, second.Id], _harness.Rates(seed));

        var preview = await _harness.CreateService(seed.ReviewerId).GetApprovalPreviewAsync(new GetLeaseApprovalPreviewInput(lease.Id));
        await ApproveAsync(lease, seed);

        Assert.DoesNotContain(preview.BlockingMessages, message => message.Contains("ayrı sözleşme yapın"));
        Assert.Equal(LeaseStatus.Active, lease.Status);
    }

    private async Task AssertStoreMismatchBlocksApprovalAsync(Store storeA, Store storeB)
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        await AddRoutingAsync(seed.RentChargeTypeId, seed.SpaceId, storeA);
        await AddRoutingAsync(seed.RentChargeTypeId, second.Id, storeB);
        var lease = await DraftAsync(seed, [seed.SpaceId, second.Id], _harness.Rates(seed));

        var preview = await _harness.CreateService(seed.ReviewerId).GetApprovalPreviewAsync(new GetLeaseApprovalPreviewInput(lease.Id));
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => ApproveAsync(lease, seed));

        Assert.Contains(preview.BlockingMessages, message => message.Contains("ayrı sözleşme yapın"));
        Assert.Equal(LeaseErrorCodes.StoreMismatch, exception.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.DoesNotContain(await RowsAsync(lease.Id), row => row.FrozenAt != null);
    }

    [Theory]
    [InlineData(BillingPeriod.Monthly, 30000)]
    [InlineData(BillingPeriod.Quarterly, 90000)]
    [InlineData(BillingPeriod.Yearly, 360000)]
    public async Task Approve_ShouldFreezeSpaceRateMultipliedByBillingPeriodMonths(BillingPeriod period, decimal expected)
    {
        var seed = await _harness.SeedAsync(area: 50);
        var space = await _context.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        await SpaceTestSeed.AddRateAsync(
            _context, space, await CategoryIdAsync(seed.TenantId), seed.RentChargeTypeId, 30000);
        var lease = await DraftAsync(seed, [seed.SpaceId], [], billingPeriod: period);

        await ApproveAsync(lease, seed);

        var row = Assert.Single(await RentRowsAsync(lease.Id, seed.RentChargeTypeId));
        Assert.Equal(LeaseRateSource.SpaceRate, row.Source);
        Assert.Equal(expected, row.UnitValue);
    }

    [Fact]
    public async Task Approve_ShouldFreezeGeneralRateMultipliedByBillingPeriodMonths()
    {
        var seed = await _harness.SeedAsync(area: 50);
        await AddScheduleAsync(seed, FreezeYear, 10000);
        var lease = await DraftAsync(seed, [seed.SpaceId], [], billingPeriod: BillingPeriod.Quarterly);

        await ApproveAsync(lease, seed);

        var row = Assert.Single(await RentRowsAsync(lease.Id, seed.RentChargeTypeId));
        Assert.Equal(LeaseRateSource.GeneralRate, row.Source);
        Assert.Equal(30000m, row.UnitValue);
    }

    [Fact]
    public async Task Approve_ShouldKeepLeaseSpecificRateAsPeriodAmount()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var space = await _context.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        await SpaceTestSeed.AddRateAsync(
            _context, space, await CategoryIdAsync(seed.TenantId), seed.RentChargeTypeId, 30000);
        var lease = await DraftAsync(
            seed, [seed.SpaceId],
            [new LeaseRateOverrideInput(seed.RentChargeTypeId, 90000, CalculationMethod.Fixed, 20)],
            billingPeriod: BillingPeriod.Quarterly);

        await ApproveAsync(lease, seed);

        var row = Assert.Single(await RentRowsAsync(lease.Id, seed.RentChargeTypeId));
        Assert.Equal(LeaseRateSource.LeaseSpecific, row.Source);
        Assert.Equal(90000m, row.UnitValue);
    }

    [Theory]
    [InlineData(BillingPeriod.Monthly, LeaseRateSource.SpaceRate)]
    [InlineData(BillingPeriod.Quarterly, LeaseRateSource.NotCharged)]
    [InlineData(BillingPeriod.Yearly, LeaseRateSource.NotCharged)]
    public async Task Approve_ShouldAutoNotChargeNonRentSpaceRateOnlyWhenPeriodAboveMonthly(
        BillingPeriod period, LeaseRateSource expectedSource)
    {
        var seed = await _harness.SeedAsync(area: 50);
        var space = await _context.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        var categoryId = await CategoryIdAsync(seed.TenantId);
        await SpaceTestSeed.AddRateAsync(_context, space, categoryId, seed.RentChargeTypeId, 30000);
        var nonRent = await NonRentTypeAsync();
        await SpaceTestSeed.AddRateAsync(_context, space, categoryId, nonRent.Id, 500);
        var lease = await DraftAsync(seed, [seed.SpaceId], [], billingPeriod: period);

        await ApproveAsync(lease, seed);

        var rows = await RowsAsync(lease.Id);
        var rent = Assert.Single(rows, row => row.ChargeTypeId == seed.RentChargeTypeId);
        Assert.Equal(LeaseRateSource.SpaceRate, rent.Source);
        var other = Assert.Single(rows, row => row.ChargeTypeId == nonRent.Id);
        Assert.Equal(expectedSource, other.Source);
        Assert.Equal(expectedSource == LeaseRateSource.NotCharged ? null : (decimal?)500m, other.UnitValue);
        Assert.Equal(expectedSource == LeaseRateSource.NotCharged, other.CalculationMethod == null);
    }

    [Fact]
    public async Task ApprovalPreview_Quarterly_ShouldShowNonRentSpaceRateAsNotCharged()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var space = await _context.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        var categoryId = await CategoryIdAsync(seed.TenantId);
        await SpaceTestSeed.AddRateAsync(_context, space, categoryId, seed.RentChargeTypeId, 30000);
        var nonRent = await NonRentTypeAsync();
        await SpaceTestSeed.AddRateAsync(_context, space, categoryId, nonRent.Id, 500);
        var lease = await DraftAsync(seed, [seed.SpaceId], [], billingPeriod: BillingPeriod.Quarterly);

        var preview = await _harness.CreateService(seed.ReviewerId).GetApprovalPreviewAsync(new GetLeaseApprovalPreviewInput(lease.Id));

        var line = Assert.Single(preview.Plan.Lines, item => item.ChargeTypeId == nonRent.Id);
        Assert.Equal(LeaseRateSource.NotCharged, line.Source);
        Assert.False(line.IsMissing);
        Assert.Equal(90000m, preview.MonthlyRentAmount);
        Assert.Equal(90000m, preview.MonthlyTotalAmount);
    }

    private async Task<ChargeType> NonRentTypeAsync()
        => (await new ChargeTypeRepository(_context).GetActiveGenerationTypesAsync())
            .First(type => !string.Equals(type.Code, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase));

    private async Task<Lease> DraftAsync(
        LeaseServiceTestHarness.Seed seed,
        int[] spaceIds,
        IReadOnlyCollection<LeaseRateOverrideInput> rates,
        bool rentFree = false,
        BillingPeriod billingPeriod = BillingPeriod.Monthly)
    {
        var lease = await _harness.LoadLeaseAsync(await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            spaceIds,
            seed.TenantId,
            Start,
            End,
            billingPeriod == BillingPeriod.Monthly ? DueDateRuleType.FixedDayOfMonth : DueDateRuleType.PeriodStartOffset,
            billingPeriod == BillingPeriod.Monthly ? 10 : 1,
            "Tarife dondurma testi",
            rates,
            rentFree,
            BillingPeriod: billingPeriod)));
        lease.CreatedBy = seed.ApplicantId;
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();
        await _harness.AddAllRequiredDocumentsAsync(lease.Id);
        return lease;
    }

    private async Task ApproveAsync(
        Lease lease,
        LeaseServiceTestHarness.Seed seed,
        IReadOnlyList<LeaseRateFreezeDecision>? decisions = null,
        bool completeMissing = true)
        => await _harness.CreateService(seed.ReviewerId).ApproveAsync(
            new ApproveLeaseInput(
                lease.Id, null, lease.RowVersion,
                completeMissing
                    ? await ApprovalDecisions.ForLeaseAsync(_context, lease.Id, decisions)
                    : decisions));

    private Task<List<LeaseRate>> RowsAsync(int leaseId)
        => _context.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == leaseId)
            .ToListAsync();

    private async Task<List<LeaseRate>> RentRowsAsync(int leaseId, int rentChargeTypeId)
        => (await RowsAsync(leaseId)).Where(rate => rate.ChargeTypeId == rentChargeTypeId).ToList();

    private Task<int> CategoryIdAsync(int tenantId)
        => _context.Tenants.Where(tenant => tenant.Id == tenantId)
            .Select(tenant => tenant.TenantCategoryId)
            .SingleAsync();

    private Task<int> AreaIdAsync(int leaseId)
        => _context.LeaseAreas.Where(area => area.LeaseId == leaseId)
            .OrderBy(area => area.Id)
            .Select(area => area.Id)
            .FirstAsync();

    private async Task<RateSchedule> AddScheduleAsync(LeaseServiceTestHarness.Seed seed, int year, decimal value)
    {
        var schedule = new RateSchedule
        {
            TenantCategoryId = await CategoryIdAsync(seed.TenantId),
            Year = year,
            ChargeTypeId = seed.RentChargeTypeId,
            CalculationMethod = CalculationMethod.Fixed,
            UnitValue = value,
            KdvRate = 0,
            IsActive = true
        };
        _context.GenelTarifeler.Add(schedule);
        await _context.SaveChangesAsync();
        return schedule;
    }

    private async Task<ChargeType> AddExtraTypeAsync(LeaseServiceTestHarness.Seed seed, string tag = "")
    {
        var type = new ChargeType
        {
            Code = $"FRZ{tag}_{seed.Suffix}",
            Name = $"Dondurma Gideri {seed.Suffix}",
            Behavior = ChargeTypeBehavior.MonthlyFixed,
            SortOrder = 50
        };
        _context.ChargeTypes.Add(type);
        await _context.SaveChangesAsync();
        return type;
    }

    private async Task<Store> AddStoreAsync(string tag, bool isActive = true, bool withAccount = true)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var store = new Store { Name = $"Dondurma Mağaza {tag} {suffix}", Code = $"FRZ_{tag}_{suffix}", IsActive = isActive };
        if (withAccount)
            store.Accounts.Add(new StoreAccount
            {
                ProviderCode = PaymentProviderCodes.Paratika,
                Currency = CurrencyCodes.Try,
                MerchantId = $"MERCHANT-{suffix}",
                MerchantUser = "test-user",
                ProtectedMerchantPassword = "protected",
                ValidFrom = TestBusinessClock.Create().Now,
                IsActive = true
            });
        _context.Stores.Add(store);
        await _context.SaveChangesAsync();
        return store;
    }

    private async Task AddRoutingAsync(int chargeTypeId, int spaceId, Store store)
    {
        _context.PaymentStoreRoutings.Add(new PaymentStoreRouting
        {
            ChargeTypeId = chargeTypeId,
            SpaceId = spaceId,
            StoreId = store.Id,
            IsActive = true
        });
        await _context.SaveChangesAsync();
    }
}
