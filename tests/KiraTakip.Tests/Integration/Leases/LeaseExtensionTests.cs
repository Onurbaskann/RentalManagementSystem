using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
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
public sealed class LeaseExtensionTests : IDisposable
{
    private static readonly DateTime Jan = new(2026, 1, 1);
    private static readonly DateTime Apr = new(2026, 4, 1);
    private static readonly DateTime MidMarch = new(2026, 3, 15);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly LeaseServiceTestHarness _harness;

    public LeaseExtensionTests(DatabaseFixture fixture)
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

    private sealed record Setup(
        LeaseServiceTestHarness.Seed Seed,
        Space First,
        Space Second,
        int CategoryId,
        Lease Lease,
        int AreaA,
        int AreaB);

    private async Task<Setup> ActiveMultiAreaLeaseAsync(DateTime end)
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 80);
        var lease = await _harness.LoadLeaseAsync(await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [seed.SpaceId, second.Id], seed.TenantId, Jan, end, 9,
            "Uzatma testi", _harness.Rates(seed))));
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        var first = await _ctx.Spaces.SingleAsync(space => space.Id == seed.SpaceId);
        var areas = await _ctx.LeaseAreas.Where(area => area.LeaseId == lease.Id).ToListAsync();
        var categoryId = await _ctx.Tenants.Where(tenant => tenant.Id == seed.TenantId)
            .Select(tenant => tenant.TenantCategoryId).SingleAsync();
        return new Setup(
            seed, first, second, categoryId, lease,
            areas.Single(area => area.SpaceId == first.Id).Id,
            areas.Single(area => area.SpaceId == second.Id).Id);
    }

    private static ExtendLeaseInput Extend(
        Setup setup,
        DateTime newEnd,
        params LeaseRateFreezeDecision[] decisions)
        => new(setup.Lease.Id, newEnd, false, 0, null, null, [], decisions);

    private LeaseService ReviewerService(Setup setup, bool canOverride)
        => canOverride
            ? _harness.CreateService(setup.Seed.ReviewerId, PermissionCatalog.Lease.OverrideRate)
            : _harness.CreateService(setup.Seed.ReviewerId);

    private async Task ExtendWithDecisionsAsync(
        Setup setup, DateTime newEnd, bool canOverride = false, params LeaseRateFreezeDecision[] explicitDecisions)
    {
        var decisions = await ExtensionDecisions.ForLeaseAsync(
            _ctx, setup.Lease.Id, newEnd, null, explicitDecisions);
        await ReviewerService(setup, canOverride)
            .ExtendAsync(Extend(setup, newEnd, decisions.ToArray()));
    }

    private static LeaseRateFreezeDecision Specific(int areaId, int typeId, decimal value)
        => new(areaId, typeId, false, CalculationMethod.Fixed, value, 0m);

    private Task<List<LeaseRate>> RentRowsAsync(Setup setup)
        => _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == setup.Lease.Id && rate.ChargeTypeId == setup.Seed.RentChargeTypeId)
            .OrderBy(rate => rate.EffectiveFrom).ThenBy(rate => rate.LeaseAreaId)
            .ToListAsync();

    private async Task AddTreeRatesAsync(Setup setup, decimal first, decimal second)
    {
        await SpaceTestSeed.AddRateAsync(
            _ctx, setup.First, setup.CategoryId, setup.Seed.RentChargeTypeId, first, CalculationMethod.Fixed);
        await SpaceTestSeed.AddRateAsync(
            _ctx, setup.Second, setup.CategoryId, setup.Seed.RentChargeTypeId, second, CalculationMethod.Fixed);
    }

    private async Task<DateTime> EndDateAsync(Setup setup)
        => (await _ctx.Leases.AsNoTracking().SingleAsync(lease => lease.Id == setup.Lease.Id)).EndDate;

    [Fact]
    public async Task Extend_MultiAreaLease_ShouldWriteTreeRateRowPerAreaFromEffectiveMonth()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        await AddTreeRatesAsync(setup, 1200m, 1300m);

        await ExtendWithDecisionsAsync(setup, new DateTime(2026, 6, 30));

        var rows = await RentRowsAsync(setup);
        var added = rows.Where(row => row.EffectiveFrom == Apr).ToList();
        Assert.Equal(2, added.Count);
        Assert.All(added, row =>
        {
            Assert.Equal(LeaseRateSource.SpaceRate, row.Source);
            Assert.NotNull(row.FrozenAt);
            Assert.NotNull(row.SourceSpaceRateId);
        });
        Assert.Equal(1200m, added.Single(row => row.LeaseAreaId == setup.AreaA).UnitValue);
        Assert.Equal(1300m, added.Single(row => row.LeaseAreaId == setup.AreaB).UnitValue);
        Assert.Equal(2, rows.Count(row => row.EffectiveFrom == Jan));
    }

    [Fact]
    public async Task Extend_ShouldChargeNewPricesAndRecordOldAndNewRentAmount()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        await AddTreeRatesAsync(setup, 1200m, 1300m);

        await ExtendWithDecisionsAsync(setup, new DateTime(2026, 6, 30));

        var log = await _ctx.SozlesmeIslemGecmisleri.AsNoTracking().SingleAsync(item =>
            item.LeaseId == setup.Lease.Id && item.ActivityType == LeaseActivityType.Extension);
        Assert.Equal(2000m, log.OldRentAmount);
        Assert.Equal(2500m, log.NewRentAmount);
        var charges = await _ctx.Charges.AsNoTracking()
            .Where(charge => charge.LeaseId == setup.Lease.Id).ToListAsync();
        var fromApril = charges.Where(charge => charge.PeriodStart >= Apr).ToList();
        Assert.Equal(3, fromApril.Count);
        Assert.All(fromApril, charge => Assert.Equal(2500m, charge.ExpectedAmount));
        Assert.All(
            charges.Where(charge => charge.PeriodStart < new DateTime(2026, 3, 1)),
            charge => Assert.Equal(2000m, charge.ExpectedAmount));
    }

    [Theory]
    [InlineData(BillingPeriod.Quarterly, false)]
    [InlineData(BillingPeriod.Monthly, true)]
    [InlineData(BillingPeriod.Monthly, false)]
    public async Task Extend_MidMonthStart_ShouldRecordRentAmountOfFirstExtensionPeriod(
        BillingPeriod billingPeriod, bool anchoredMonthly)
    {
        var start = new DateTime(2026, 1, 21);
        _harness.AnchoredMonthly = anchoredMonthly;
        var seed = await _harness.SeedAsync();
        var lease = await _harness.LoadLeaseAsync(await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(
            new CreateLeaseDraftInput(
                [seed.SpaceId], seed.TenantId, start, new DateTime(2026, 10, 20), 9,
                "Uzatma testi", _harness.Rates(seed), BillingPeriod: billingPeriod)));
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id, anchoredMonthly: anchoredMonthly);
        var space = await _ctx.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        var categoryId = await _ctx.Tenants.Where(tenant => tenant.Id == seed.TenantId)
            .Select(tenant => tenant.TenantCategoryId).SingleAsync();
        await SpaceTestSeed.AddRateAsync(
            _ctx, space, categoryId, seed.RentChargeTypeId, 1200m, CalculationMethod.Fixed);
        var newEnd = new DateTime(2027, 1, 20);

        await _harness.CreateService(seed.ReviewerId).ExtendAsync(new ExtendLeaseInput(
            lease.Id, newEnd, false, 0, null, null, [],
            await ExtensionDecisions.ForLeaseAsync(_ctx, lease.Id, newEnd, null, [])));

        var log = await _ctx.SozlesmeIslemGecmisleri.AsNoTracking().SingleAsync(item =>
            item.LeaseId == lease.Id && item.ActivityType == LeaseActivityType.Extension);
        var months = (int)billingPeriod;
        Assert.Equal(1000m, log.OldRentAmount);
        Assert.Equal(1200m * months, log.NewRentAmount);
    }

    [Fact]
    public async Task Preview_ShouldShowOldFrozenAndCurrentTreeRateSideBySideWithoutWriting()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        await AddTreeRatesAsync(setup, 1200m, 1300m);
        var before = await _ctx.SozlesmeTarifeler.CountAsync(rate => rate.LeaseId == setup.Lease.Id);

        var preview = await _harness.CreateService(setup.Seed.ReviewerId)
            .GetExtensionPreviewAsync(new GetLeaseExtensionPreviewInput(setup.Lease.Id, new DateTime(2026, 6, 30)));

        Assert.Equal(Apr, preview.EffectiveFrom);
        Assert.Equal(TestBusinessClock.Create().Today.Year, preview.FreezeYear);
        var line = Assert.Single(preview.Lines, item =>
            item.Current.LeaseAreaId == setup.AreaA && item.Current.ChargeTypeId == setup.Seed.RentChargeTypeId);
        Assert.Equal(LeaseRateSource.SpaceRate, line.Current.Source);
        Assert.Equal(1200m, line.Current.UnitValue);
        Assert.Equal(LeaseRateSource.LeaseSpecific, line.OldSource);
        Assert.Equal(1000m, line.OldUnitValue);
        Assert.Equal(20m, line.OldKdvRate);
        Assert.True(line.HasPreviousSpecific);
        Assert.False(line.NeedsDecision);
        Assert.False(line.UpdatesExistingRowAtEffectiveFrom);
        Assert.Equal(before, await _ctx.SozlesmeTarifeler.CountAsync(rate => rate.LeaseId == setup.Lease.Id));
    }

    [Fact]
    public async Task Preview_ShouldNotFallBackToPreviousYearGeneralRateAndMarkLineMissingWithPreviousSpecific()
    {
        var setup = await ActiveMultiAreaLeaseAsync(new DateTime(2026, 12, 15));
        _ctx.GenelTarifeler.Add(new RateSchedule
        {
            TenantCategoryId = setup.CategoryId,
            Year = 2026,
            ChargeTypeId = setup.Seed.RentChargeTypeId,
            CalculationMethod = CalculationMethod.Fixed,
            UnitValue = 500m,
            KdvRate = 0,
            IsActive = true
        });
        await _ctx.SaveChangesAsync();
        var lease = await _ctx.Leases.AsNoTracking().Include(item => item.Areas)
            .SingleAsync(item => item.Id == setup.Lease.Id);
        var newEnd = new DateTime(2027, 6, 30);

        var november = await FreezeAt(new DateTimeOffset(2026, 11, 15, 9, 0, 0, TimeSpan.Zero))
            .GetExtensionPreviewAsync(new GetLeaseRateExtensionPreviewInput(lease, newEnd));
        var january = await FreezeAt(new DateTimeOffset(2027, 1, 5, 9, 0, 0, TimeSpan.Zero))
            .GetExtensionPreviewAsync(new GetLeaseRateExtensionPreviewInput(lease, newEnd));

        Assert.Equal(new DateTime(2027, 1, 1), november.EffectiveFrom);
        Assert.Equal(2026, november.FreezeYear);
        var found = Assert.Single(november.Lines, item =>
            item.Current.LeaseAreaId == setup.AreaA && item.Current.ChargeTypeId == setup.Seed.RentChargeTypeId);
        Assert.Equal(LeaseRateSource.GeneralRate, found.Current.Source);
        Assert.Equal(500m, found.Current.UnitValue);
        Assert.Equal(2027, january.FreezeYear);
        var line = Assert.Single(january.Lines, item =>
            item.Current.LeaseAreaId == setup.AreaA && item.Current.ChargeTypeId == setup.Seed.RentChargeTypeId);
        Assert.True(line.Current.IsMissing);
        Assert.True(line.NeedsDecision);
        Assert.True(line.BlocksExtension);
        Assert.True(line.HasPreviousSpecific);
        Assert.Equal(1000m, line.OldUnitValue);
    }

    private LeaseRateFreezeService FreezeAt(DateTimeOffset utcNow)
        => new(
            new LeaseRepository(_ctx, TestBusinessClock.Create()),
            new LeaseRateRepository(_ctx),
            new ChargeTypeRepository(_ctx),
            new TenantRepository(_ctx, TestBusinessClock.Create()),
            _harness.CreateSpaceRateResolver(),
            new PaymentStoreRoutingRepository(_ctx),
            TestBusinessClock.At(utcNow), new TestOperationalPolicyProvider());

    [Fact]
    public async Task Extend_NotChargedDecisionOnLineWithTreeRate_ShouldBeRejectedEvenWithPermission()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        await AddTreeRatesAsync(setup, 1200m, 1300m);
        var aidat = new ChargeType
        {
            Code = $"AID_{setup.Seed.Suffix}",
            Name = $"Aidat {setup.Seed.Suffix}",
            Behavior = ChargeTypeBehavior.MonthlyFixed,
            SortOrder = 50
        };
        _ctx.ChargeTypes.Add(aidat);
        await _ctx.SaveChangesAsync();
        await SpaceTestSeed.AddRateAsync(_ctx, setup.First, setup.CategoryId, aidat.Id, 100m, CalculationMethod.Fixed);

        foreach (var canOverride in new[] { false, true })
        {
            var service = ReviewerService(setup, canOverride);
            var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
                service.ExtendAsync(Extend(
                    setup, new DateTime(2026, 6, 30),
                    decisions: new LeaseRateFreezeDecision(setup.AreaA, aidat.Id, true))));
            Assert.Equal(LeaseErrorCodes.RatePreviewChanged, exception.Code);
        }

        Assert.False(await _ctx.SozlesmeTarifeler.AnyAsync(rate =>
            rate.LeaseId == setup.Lease.Id && rate.ChargeTypeId == aidat.Id && rate.EffectiveFrom == Apr));
    }

    [Fact]
    public async Task Extend_ZeroRentFromTree_ShouldBeRejected()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        await AddTreeRatesAsync(setup, 0m, 0m);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            ExtendWithDecisionsAsync(setup, new DateTime(2026, 6, 30)));

        Assert.Equal(LeaseErrorCodes.PositiveRentRateRequired, exception.Code);
        Assert.All(await RentRowsAsync(setup), row => Assert.Equal(Jan, row.EffectiveFrom));
    }

    [Fact]
    public async Task Extend_WhenRentChargeTypeIsInactive_ShouldBeRejected()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        var rent = await _ctx.ChargeTypes.SingleAsync(type => type.Id == setup.Seed.RentChargeTypeId);
        rent.IsActive = false;
        await _ctx.SaveChangesAsync();

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateService(setup.Seed.ReviewerId).ExtendAsync(Extend(setup, new DateTime(2026, 6, 30))));

        Assert.Equal(LeaseErrorCodes.ActiveRentChargeTypeRequired, exception.Code);
    }

    [Fact]
    public async Task Extend_WithoutTreeRate_ShouldRequireRentDecisionAndWriteNothing()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        var service = _harness.CreateService(setup.Seed.ReviewerId);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            service.ExtendAsync(Extend(setup, new DateTime(2026, 6, 30))));
        Assert.Equal(LeaseErrorCodes.PositiveRentRateRequired, exception.Code);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(MidMarch, await EndDateAsync(setup));
        Assert.All(await RentRowsAsync(setup), row => Assert.Equal(Jan, row.EffectiveFrom));
    }

    [Fact]
    public async Task Extend_SpecificPriceDecision_ShouldWriteLeaseSpecificRowForThatAreaOnly()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        await AddTreeRatesAsync(setup, 1200m, 1300m);

        await ExtendWithDecisionsAsync(
            setup, new DateTime(2026, 6, 30), true, Specific(setup.AreaA, setup.Seed.RentChargeTypeId, 1700m));

        var added = (await RentRowsAsync(setup)).Where(row => row.EffectiveFrom == Apr).ToList();
        var specific = added.Single(row => row.LeaseAreaId == setup.AreaA);
        Assert.Equal(LeaseRateSource.LeaseSpecific, specific.Source);
        Assert.Equal(1700m, specific.UnitValue);
        Assert.Null(specific.SourceSpaceRateId);
        var tree = added.Single(row => row.LeaseAreaId == setup.AreaB);
        Assert.Equal(LeaseRateSource.SpaceRate, tree.Source);
        Assert.Equal(1300m, tree.UnitValue);
    }

    [Fact]
    public async Task Extend_SpecificPriceDecisionWithoutPermission_ShouldBeRejectedAndWriteNothing()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        await AddTreeRatesAsync(setup, 1200m, 1300m);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateService(setup.Seed.ReviewerId).ExtendAsync(Extend(
                setup, new DateTime(2026, 6, 30),
                decisions: Specific(setup.AreaA, setup.Seed.RentChargeTypeId, 1700m))));

        Assert.Equal(LeaseErrorCodes.OverrideRateForbidden, exception.Code);
        Assert.All(await RentRowsAsync(setup), row => Assert.Equal(Jan, row.EffectiveFrom));
        Assert.Equal(MidMarch, await EndDateAsync(setup));
    }

    [Fact]
    public async Task Extend_WithoutOverridePermission_ShouldFreezeCurrentTreeRateFromExtensionStartAndKeepOldRow()
    {
        var seed = await _harness.SeedAsync(area: 80);
        var space = await _ctx.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        var categoryId = await _ctx.Tenants.Where(tenant => tenant.Id == seed.TenantId)
            .Select(tenant => tenant.TenantCategoryId).SingleAsync();
        var treeRate = await SpaceTestSeed.AddRateAsync(
            _ctx, space, categoryId, seed.RentChargeTypeId, 400m, CalculationMethod.M2);
        var lease = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = seed.TenantId,
            StartDate = Jan,
            EndDate = new DateTime(2026, 12, 31),
            Status = LeaseStatus.Active
        };
        _ctx.Leases.Add(lease);
        await _ctx.SaveChangesAsync();
        _ctx.LeaseAreas.Add(new LeaseArea
        {
            LeaseId = lease.Id,
            SpaceId = space.Id,
            RentedArea = 80m,
            SnapshotArea = space.Area,
            SnapshotPath = space.Path
        });
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        await CreateChargeGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        treeRate.UnitValue = 500m;
        await _ctx.SaveChangesAsync();
        var newEnd = new DateTime(2027, 1, 31);
        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, lease.Id, newEnd);
        Assert.DoesNotContain(decisions, decision => decision.ChargeTypeId == seed.RentChargeTypeId);

        await _harness.CreateService(seed.ReviewerId).ExtendAsync(new ExtendLeaseInput(
            lease.Id, newEnd, false, 0, null, null, [], decisions.ToList()));

        _ctx.ChangeTracker.Clear();
        var rows = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == lease.Id && rate.ChargeTypeId == seed.RentChargeTypeId)
            .OrderBy(rate => rate.EffectiveFrom).ToListAsync();
        Assert.Equal([Jan, new DateTime(2027, 1, 1)], rows.Select(row => row.EffectiveFrom));
        Assert.Equal(400m, rows[0].UnitValue);
        Assert.Equal(500m, rows[1].UnitValue);
        Assert.Equal(LeaseRateSource.SpaceRate, rows[1].Source);
        var charges = await _ctx.Charges.AsNoTracking()
            .Where(charge => charge.LeaseId == lease.Id && !charge.IsReplacedByRegeneration)
            .ToListAsync();
        Assert.Equal(32000m, charges.Single(charge => charge.PeriodStart == new DateTime(2026, 12, 1)).ExpectedAmount);
        Assert.Equal(40000m, charges.Single(charge => charge.PeriodStart == new DateTime(2027, 1, 1)).ExpectedAmount);
    }

    private ChargeGenerationService CreateChargeGeneration() => new(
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

    [Fact]
    public async Task Extend_RentNotChargedDecision_ShouldBeRejected()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            ReviewerService(setup, canOverride: true).ExtendAsync(Extend(
                setup, new DateTime(2026, 6, 30),
                decisions: new LeaseRateFreezeDecision(setup.AreaA, setup.Seed.RentChargeTypeId, true))));

        Assert.Equal(LeaseErrorCodes.RentNotChargedForbidden, exception.Code);
    }

    [Fact]
    public async Task Extend_NewChargeTypeWithoutAnyRate_ShouldRequireDecision()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        var extra = new ChargeType
        {
            Code = $"EXT_{setup.Seed.Suffix}",
            Name = $"Uzatma Gideri {setup.Seed.Suffix}",
            Behavior = ChargeTypeBehavior.MonthlyFixed,
            SortOrder = 50
        };
        _ctx.ChargeTypes.Add(extra);
        await _ctx.SaveChangesAsync();
        await AddTreeRatesAsync(setup, 1200m, 1300m);
        var service = _harness.CreateService(setup.Seed.ReviewerId);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            service.ExtendAsync(Extend(setup, new DateTime(2026, 6, 30))));
        Assert.Equal(LeaseErrorCodes.RateDecisionRequired, exception.Code);

        await ExtendWithDecisionsAsync(setup, new DateTime(2026, 6, 30));
        var rows = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == setup.Lease.Id && rate.ChargeTypeId == extra.Id)
            .ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(LeaseRateSource.NotCharged, row.Source);
            Assert.Equal(Apr, row.EffectiveFrom);
        });
    }

    [Fact]
    public async Task Extend_MidMonthEnd_ShouldUpdateSameMonthRowAndKeepLaterRow()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        var sameMonth = await AddRowAsync(setup, Apr, 900m);
        var later = await AddRowAsync(setup, new DateTime(2026, 7, 1), 2000m);

        await ExtendWithDecisionsAsync(
            setup, new DateTime(2026, 12, 31), true, Specific(setup.AreaA, setup.Seed.RentChargeTypeId, 1500m));

        var rows = (await RentRowsAsync(setup)).Where(row => row.LeaseAreaId == setup.AreaA).ToList();
        var atApril = Assert.Single(rows, row => row.EffectiveFrom == Apr);
        Assert.Equal(sameMonth.Id, atApril.Id);
        Assert.Equal(1500m, atApril.UnitValue);
        var atJuly = Assert.Single(rows, row => row.EffectiveFrom == new DateTime(2026, 7, 1));
        Assert.Equal(later.Id, atJuly.Id);
        Assert.Equal(2000m, atJuly.UnitValue);
        Assert.Equal(1000m, rows.Single(row => row.EffectiveFrom == Jan).UnitValue);
    }

    [Fact]
    public async Task Extend_MonthEndLease_ShouldStartNewRateFromNextMonthFirstDay()
    {
        var setup = await ActiveMultiAreaLeaseAsync(new DateTime(2026, 3, 31));
        await AddTreeRatesAsync(setup, 1200m, 1300m);

        await ExtendWithDecisionsAsync(setup, new DateTime(2026, 6, 30));

        Assert.Equal(2, (await RentRowsAsync(setup)).Count(row => row.EffectiveFrom == Apr));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Extend_WhenAnyAreaIsInactiveOrNotRentable_ShouldBeRejected(bool inactive)
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        var space = await _ctx.Spaces.SingleAsync(item => item.Id == setup.Second.Id);
        if (inactive) space.IsActive = false;
        else space.Usage = SpaceUsage.NotRentable;
        await _ctx.SaveChangesAsync();

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateService(setup.Seed.ReviewerId).ExtendAsync(Extend(setup, new DateTime(2026, 6, 30))));

        Assert.Equal(LeaseErrorCodes.SpaceNotRentable, exception.Code);
        Assert.Equal(MidMarch, await EndDateAsync(setup));
    }

    [Fact]
    public async Task Extend_WhenSecondAreaIsOccupiedInExtendedPeriod_ShouldBeRejected()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        var otherTenantId = await _harness.AddTenantAsync(setup.Seed.Suffix);
        _ctx.Leases.Add(new Lease
        {
            LeaseNo = $"EXT-{Guid.NewGuid():N}"[..20],
            TenantId = otherTenantId,
            Status = LeaseStatus.Active,
            StartDate = Apr,
            EndDate = new DateTime(2026, 12, 31),
            Areas =
            [
                new LeaseArea
                {
                    SpaceId = setup.Second.Id,
                    RentedArea = setup.Second.Area,
                    SnapshotArea = setup.Second.Area,
                    SnapshotPath = setup.Second.Path
                }
            ]
        });
        await _ctx.SaveChangesAsync();

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateService(setup.Seed.ReviewerId).ExtendAsync(Extend(setup, new DateTime(2026, 6, 30))));

        Assert.Equal(LeaseErrorCodes.SpaceOccupied, exception.Code);
        Assert.Equal(MidMarch, await EndDateAsync(setup));
    }

    [Fact]
    public async Task PreviewAndExtend_OutOfScopeUser_ShouldBeRejected()
    {
        var setup = await ActiveMultiAreaLeaseAsync(MidMarch);
        var outOfScope = new LeaseServiceTestHarness(_ctx, TestScopes.For()).CreateService(setup.Seed.ReviewerId);

        var preview = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            outOfScope.GetExtensionPreviewAsync(new GetLeaseExtensionPreviewInput(setup.Lease.Id, new DateTime(2026, 6, 30))));
        var extend = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            outOfScope.ExtendAsync(Extend(setup, new DateTime(2026, 6, 30))));

        Assert.Equal("Lease.OutOfScope", preview.Code);
        Assert.Equal("Lease.OutOfScope", extend.Code);
        Assert.Equal(MidMarch, await EndDateAsync(setup));
    }

    private async Task<LeaseRate> AddRowAsync(Setup setup, DateTime from, decimal value)
    {
        var row = new LeaseRate
        {
            LeaseId = setup.Lease.Id,
            LeaseAreaId = setup.AreaA,
            ChargeTypeId = setup.Seed.RentChargeTypeId,
            EffectiveFrom = from,
            TenantCategoryId = setup.CategoryId,
            Source = LeaseRateSource.LeaseSpecific,
            CalculationMethod = CalculationMethod.Fixed,
            UnitValue = value,
            KdvRate = 0m,
            FrozenAt = Jan
        };
        _ctx.SozlesmeTarifeler.Add(row);
        await _ctx.SaveChangesAsync();
        return row;
    }
}
