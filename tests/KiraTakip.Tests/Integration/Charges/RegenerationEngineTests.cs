using KiraTakip.Data;
using KiraTakip.Domain.Charges;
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
using KiraTakip.Services.Leases;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class RegenerationEngineTests : IDisposable
{
    private static readonly DateTime Jan = new(2026, 1, 1);
    private static readonly DateTime Feb = new(2026, 2, 1);
    private static readonly DateTime Mar = new(2026, 3, 1);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private int? _storeAccountId;

    public RegenerationEngineTests(DatabaseFixture fixture)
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
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        _ctx.ChangeTracker.Clear();
        return (harness, seed, lease);
    }

    private async Task<List<Charge>> CurrentChargesAsync(Lease lease)
    {
        _ctx.ChangeTracker.Clear();
        return await _ctx.Charges.AsNoTracking()
            .Include(charge => charge.LineItems)
            .Where(charge => charge.LeaseId == lease.Id && !charge.IsReplacedByRegeneration)
            .OrderBy(charge => charge.PeriodStart)
            .ToListAsync();
    }

    private async Task<Charge> ChargeAtAsync(Lease lease, DateTime month)
        => (await CurrentChargesAsync(lease)).Single(charge => charge.PeriodStart == month);

    private async Task<int> StoreAccountIdAsync()
    {
        if (_storeAccountId != null) return _storeAccountId.Value;

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var store = new Store { Name = $"Yeniden Üretim Mağaza {suffix}", Code = $"RGSTORE_{suffix}", IsActive = true };
        store.Accounts.Add(new StoreAccount
        {
            ProviderCode = PaymentProviderCodes.Paratika,
            Currency = CurrencyCodes.Try,
            MerchantId = $"MERCHANT-{suffix}",
            MerchantUser = "test-user",
            ProtectedMerchantPassword = "test-password",
            ValidFrom = new DateTime(2026, 1, 1),
            IsActive = true
        });
        _ctx.Add(store);
        await _ctx.SaveChangesAsync();
        _storeAccountId = store.Accounts.Single().Id;
        return _storeAccountId.Value;
    }

    private async Task AddCardAsync(Charge charge, OnlinePaymentTransactionStatus status, string actorId)
    {
        _ctx.OnlinePaymentTransactions.Add(new OnlinePaymentTransaction
        {
            ChargeLineItemId = charge.LineItems.First().Id,
            StoreAccountId = await StoreAccountIdAsync(),
            InitiatedByUserId = actorId,
            ProviderCode = PaymentProviderCodes.Paratika,
            MerchantPaymentId = Guid.NewGuid().ToString("N"),
            Amount = 200m,
            Currency = CurrencyCodes.Try,
            Status = status
        });
        await _ctx.SaveChangesAsync();
    }

    private async Task AddPaymentAsync(Lease lease, Charge charge, decimal amount, string actorId)
    {
        _ctx.PaymentAllocations.Add(new PaymentAllocation
        {
            EntryDate = TestBusinessClock.Create().Now,
            PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
            ChargeId = charge.Id,
            ChargeLineItemId = charge.LineItems.First().Id,
            StoreAccountId = await StoreAccountIdAsync(),
            LeaseId = lease.Id,
            CreatedByUserId = actorId,
            PaymentDate = charge.PeriodStart,
            Amount = amount,
            PaymentChannel = PaymentChannel.Eft,
            Status = PaymentStatus.Approved
        });
        await _ctx.SaveChangesAsync();
    }

    private const string OverrideRate = KiraTakip.Authorization.PermissionCatalog.Lease.OverrideRate;

    private static RegenerateLeaseInput Regenerate(
        Lease lease, DateTime start, string? signature = null,
        IReadOnlyCollection<LeaseRateFreezeDecision>? decisions = null)
        => new(lease.Id, start, [], decisions, signature);

    private async Task<RegenerateLeaseInput> SignedAsync(
        KiraTakip.Services.Interfaces.Leases.ILeaseService service, Lease lease, DateTime start)
        => Regenerate(
            lease,
            start,
            (await service.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, start)))
                .ProtectedSignature,
            await ExtensionDecisions.ForRegenerationAsync(_ctx, lease.Id, start));

    [Fact]
    public async Task Regenerate_MonthWithFailedCard_ShouldTrackCancelOldAndLinkNewWithoutFkError()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var oldFeb = await ChargeAtAsync(lease, Feb);
        await AddCardAsync(oldFeb, OnlinePaymentTransactionStatus.Failed, seed.ApplicantId);

        var failedCardService = harness.CreateService(seed.ReviewerId, OverrideRate);
        await failedCardService.RegenerateAsync(await SignedAsync(failedCardService, lease, Jan));

        _ctx.ChangeTracker.Clear();
        var old = await _ctx.Charges.AsNoTracking().SingleAsync(charge => charge.Id == oldFeb.Id);
        Assert.True(old.IsReplacedByRegeneration);
        Assert.Equal(ChargeStatus.Cancelled, old.Status);
        var current = await CurrentChargesAsync(lease);
        Assert.Equal(3, current.Count);
        var newFeb = current.Single(charge => charge.PeriodStart == Feb);
        Assert.NotEqual(oldFeb.Id, newFeb.Id);
        Assert.Equal(oldFeb.Id, newFeb.ReplacesChargeId);
        Assert.All(current.Where(charge => charge.PeriodStart != Feb), charge => Assert.Null(charge.ReplacesChargeId));
        var card = await _ctx.OnlinePaymentTransactions.AsNoTracking().SingleAsync();
        Assert.Equal(oldFeb.LineItems.First().Id, card.ChargeLineItemId);
    }

    [Fact]
    public async Task Regenerate_MonthWithPendingCard_ShouldBeProtected()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var oldMar = await ChargeAtAsync(lease, Mar);
        var oldJan = await ChargeAtAsync(lease, Jan);
        await AddCardAsync(oldMar, OnlinePaymentTransactionStatus.Pending, seed.ApplicantId);

        var pendingService = harness.CreateService(seed.ReviewerId, OverrideRate);
        await pendingService.RegenerateAsync(await SignedAsync(pendingService, lease, Jan));

        var current = await CurrentChargesAsync(lease);
        Assert.Equal(3, current.Count);
        Assert.Equal(oldMar.Id, current.Single(charge => charge.PeriodStart == Mar).Id);
        Assert.NotEqual(oldJan.Id, current.Single(charge => charge.PeriodStart == Jan).Id);
    }

    [Fact]
    public async Task Regenerate_PartiallyPaidMonth_ShouldBeProtected_AndTerminationShouldNotCancelItButList()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var feb = await ChargeAtAsync(lease, Feb);
        await AddPaymentAsync(lease, feb, 100m, seed.ApplicantId);
        var service = harness.CreateService(seed.ReviewerId, OverrideRate);

        await service.RegenerateAsync(await SignedAsync(service, lease, Jan));

        var current = await CurrentChargesAsync(lease);
        Assert.Equal(feb.Id, current.Single(charge => charge.PeriodStart == Feb).Id);
        Assert.Equal(ChargeStatus.Pending, current.Single(charge => charge.PeriodStart == Feb).Status);

        var retained = await service.TerminateAsync(
            new TerminateLeaseInput(lease.Id, new DateTime(2026, 1, 15), "Test", null));

        var kept = Assert.Single(retained);
        Assert.Equal(feb.Id, kept.ChargeId);
        Assert.Equal(feb.TotalAmount, kept.TotalAmount);
        var after = await CurrentChargesAsync(lease);
        Assert.NotEqual(ChargeStatus.Cancelled, after.Single(charge => charge.PeriodStart == Feb).Status);
        Assert.Equal(ChargeStatus.Cancelled, after.Single(charge => charge.PeriodStart == Mar).Status);
        Assert.NotEqual(ChargeStatus.Cancelled, after.Single(charge => charge.PeriodStart == Jan).Status);
    }

    [Fact]
    public async Task Regenerate_Twice_ShouldKeepChainAndNeverDeleteProductOfPreviousRegeneration()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var a = await ChargeAtAsync(lease, Feb);
        await AddCardAsync(a, OnlinePaymentTransactionStatus.Failed, seed.ApplicantId);
        var service = harness.CreateService(seed.ReviewerId, OverrideRate);

        await service.RegenerateAsync(await SignedAsync(service, lease, Jan));
        var b = await ChargeAtAsync(lease, Feb);
        await service.RegenerateAsync(await SignedAsync(service, lease, Jan));
        var c = await ChargeAtAsync(lease, Feb);

        _ctx.ChangeTracker.Clear();
        Assert.Equal(a.Id, b.ReplacesChargeId);
        Assert.Equal(b.Id, c.ReplacesChargeId);
        var oldB = await _ctx.Charges.AsNoTracking().SingleAsync(charge => charge.Id == b.Id);
        Assert.True(oldB.IsReplacedByRegeneration);
        Assert.Equal(ChargeStatus.Cancelled, oldB.Status);
        Assert.True((await _ctx.Charges.AsNoTracking().SingleAsync(charge => charge.Id == a.Id)).IsReplacedByRegeneration);
    }

    [Fact]
    public async Task Regenerate_WithPriceFromJune_ShouldKeepForwardAugustRow()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 12, 31));
        var areaId = await _ctx.LeaseAreas.Where(area => area.LeaseId == lease.Id).Select(area => area.Id).SingleAsync();
        var template = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .SingleAsync(rate => rate.LeaseId == lease.Id && rate.ChargeTypeId == seed.RentChargeTypeId);
        _ctx.SozlesmeTarifeler.Add(new LeaseRate
        {
            LeaseId = lease.Id,
            LeaseAreaId = areaId,
            ChargeTypeId = seed.RentChargeTypeId,
            EffectiveFrom = new DateTime(2026, 8, 1),
            TenantCategoryId = template.TenantCategoryId,
            Source = LeaseRateSource.LeaseSpecific,
            CalculationMethod = CalculationMethod.Fixed,
            UnitValue = 500m,
            KdvRate = 20m,
            FrozenAt = Jan
        });
        await _ctx.SaveChangesAsync();
        var decisions = await ExtensionDecisions.ForRegenerationAsync(
            _ctx, lease.Id, new DateTime(2026, 6, 1), null,
            [new LeaseRateFreezeDecision(areaId, seed.RentChargeTypeId, false, CalculationMethod.Fixed, 450m, 20m)]);
        var service = harness.CreateService(seed.ReviewerId, OverrideRate);

        var preview = await service.GetRegenerationPreviewAsync(
            new GetRegenerationPreviewInput(lease.Id, new DateTime(2026, 6, 15)));
        await service.RegenerateAsync(Regenerate(
            lease, new DateTime(2026, 6, 1), preview.ProtectedSignature, decisions));

        var line = Assert.Single(preview.Rates, rate => rate.ChargeTypeId == seed.RentChargeTypeId);
        Assert.Equal(1000m, line.OldUnitValue);
        Assert.Equal(new DateTime(2026, 8, 1), line.WindowUntilExclusive);
        Assert.Equal(LeaseRateSource.LeaseSpecific, line.NextSource);
        Assert.Equal(CalculationMethod.Fixed, line.NextMethod);
        Assert.Equal(500m, line.NextUnitValue);
        Assert.Equal(20m, line.NextKdvRate);
        Assert.False(line.NextNotCharged);
        var current = await CurrentChargesAsync(lease);
        Assert.Equal(12, current.Count);
        Assert.All(current.Where(c => c.PeriodStart < new DateTime(2026, 6, 1)), c => Assert.Equal(1000m, c.ExpectedAmount));
        Assert.All(
            current.Where(c => c.PeriodStart >= new DateTime(2026, 6, 1) && c.PeriodStart < new DateTime(2026, 8, 1)),
            c => Assert.Equal(450m, c.ExpectedAmount));
        Assert.All(current.Where(c => c.PeriodStart >= new DateTime(2026, 8, 1)), c => Assert.Equal(500m, c.ExpectedAmount));
        var rows = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(r => r.LeaseId == lease.Id && r.ChargeTypeId == seed.RentChargeTypeId)
            .OrderBy(r => r.EffectiveFrom).ToListAsync();
        Assert.Equal([Jan, new DateTime(2026, 6, 1), new DateTime(2026, 8, 1)], rows.Select(r => r.EffectiveFrom));
    }

    [Fact]
    public async Task Preview_WithForwardNotChargedRow_ShouldExposeNextNotCharged()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 12, 31));
        var areaId = await _ctx.LeaseAreas.Where(area => area.LeaseId == lease.Id).Select(area => area.Id).SingleAsync();
        var template = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .SingleAsync(rate => rate.LeaseId == lease.Id && rate.ChargeTypeId == seed.RentChargeTypeId);
        _ctx.SozlesmeTarifeler.Add(new LeaseRate
        {
            LeaseId = lease.Id,
            LeaseAreaId = areaId,
            ChargeTypeId = seed.RentChargeTypeId,
            EffectiveFrom = new DateTime(2026, 8, 1),
            TenantCategoryId = template.TenantCategoryId,
            Source = LeaseRateSource.NotCharged,
            FrozenAt = Jan
        });
        await _ctx.SaveChangesAsync();
        var service = harness.CreateService(seed.ReviewerId, OverrideRate);

        var preview = await service.GetRegenerationPreviewAsync(
            new GetRegenerationPreviewInput(lease.Id, new DateTime(2026, 6, 15)));

        var line = Assert.Single(preview.Rates, rate => rate.ChargeTypeId == seed.RentChargeTypeId);
        Assert.Equal(new DateTime(2026, 8, 1), line.WindowUntilExclusive);
        Assert.Equal(LeaseRateSource.NotCharged, line.NextSource);
        Assert.True(line.NextNotCharged);
        Assert.Null(line.NextUnitValue);
    }

    [Fact]
    public async Task Regenerate_WithLegacyRateOverride_ShouldUpdateSameMonthRowAndChargeNewPrice()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));

        var legacyService = harness.CreateService(seed.ReviewerId, KiraTakip.Authorization.PermissionCatalog.Lease.OverrideRate);
        var legacySignature = (await legacyService.GetRegenerationPreviewAsync(
            new GetRegenerationPreviewInput(lease.Id, Jan))).ProtectedSignature;
        await legacyService.RegenerateAsync(new RegenerateLeaseInput(
            lease.Id, Jan,
            [new LeaseRateOverrideInput(seed.RentChargeTypeId, 1500, CalculationMethod.Fixed, 20)],
            await ExtensionDecisions.ForRegenerationAsync(_ctx, lease.Id, Jan, [seed.RentChargeTypeId]),
            legacySignature));

        var current = await CurrentChargesAsync(lease);
        Assert.Equal(3, current.Count);
        Assert.All(current, charge => Assert.Equal(1500m, charge.ExpectedAmount));
        var row = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .SingleAsync(r => r.LeaseId == lease.Id && r.ChargeTypeId == seed.RentChargeTypeId);
        Assert.Equal(1500m, row.UnitValue);
        Assert.Equal(Jan, row.EffectiveFrom);
    }

    [Fact]
    public async Task Regenerate_ShouldWriteCurrentTreeRateFromSelectedMonthForUndecidedLine()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var space = await _ctx.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        var categoryId = await _ctx.Tenants.Where(tenant => tenant.Id == seed.TenantId)
            .Select(tenant => tenant.TenantCategoryId).SingleAsync();
        var treeRate = await SpaceTestSeed.AddRateAsync(
            _ctx, space, categoryId, seed.RentChargeTypeId, 1200m, CalculationMethod.Fixed);
        var service = harness.CreateService(seed.ReviewerId, KiraTakip.Authorization.PermissionCatalog.Lease.OverrideRate);
        var preview = await service.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, Feb));
        var previewLine = Assert.Single(preview.Rates, rate => rate.ChargeTypeId == seed.RentChargeTypeId);
        Assert.Equal(1000m, previewLine.OldUnitValue);
        Assert.Equal(LeaseRateSource.SpaceRate, previewLine.CurrentSource);
        Assert.Equal(1200m, previewLine.CurrentUnitValue);
        Assert.False(previewLine.NeedsDecision);

        await service.RegenerateAsync(new RegenerateLeaseInput(
            lease.Id, Feb, [],
            await ExtensionDecisions.ForRegenerationAsync(_ctx, lease.Id, Feb),
            preview.ProtectedSignature));

        var rows = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(r => r.LeaseId == lease.Id && r.ChargeTypeId == seed.RentChargeTypeId)
            .OrderBy(r => r.EffectiveFrom).ToListAsync();
        Assert.Equal([Jan, Feb], rows.Select(r => r.EffectiveFrom));
        Assert.Equal(LeaseRateSource.SpaceRate, rows[1].Source);
        Assert.Equal(treeRate.Id, rows[1].SourceSpaceRateId);
        Assert.Equal(1200m, rows[1].UnitValue);
        var current = await CurrentChargesAsync(lease);
        Assert.Equal(1000m, current.Single(charge => charge.PeriodStart == Jan).ExpectedAmount);
        Assert.All(current.Where(charge => charge.PeriodStart >= Feb), charge => Assert.Equal(1200m, charge.ExpectedAmount));
    }

    [Fact]
    public async Task Regenerate_WithNoTreeRate_ShouldRequireDecisionAndWriteNothing()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var service = harness.CreateService(seed.ReviewerId, KiraTakip.Authorization.PermissionCatalog.Lease.OverrideRate);
        var preview = await service.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, Feb));
        var previewLine = Assert.Single(preview.Rates, rate => rate.ChargeTypeId == seed.RentChargeTypeId);
        Assert.True(previewLine.NeedsDecision);
        Assert.Null(previewLine.CurrentUnitValue);

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RegenerateAsync(new RegenerateLeaseInput(
                lease.Id, Feb, [], null, preview.ProtectedSignature)));

        Assert.Equal(LeaseErrorCodes.PositiveRentRateRequired, exception.Code);
        Assert.Single(await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(r => r.LeaseId == lease.Id && r.ChargeTypeId == seed.RentChargeTypeId).ToListAsync());
    }

    [Fact]
    public async Task Regenerate_WithoutPrice_ShouldKeepEarlierMonthsAndRebuildSelectedOnesWithSameAmounts()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var before = await CurrentChargesAsync(lease);

        var feb = harness.CreateService(seed.ReviewerId, OverrideRate);
        await feb.RegenerateAsync(await SignedAsync(feb, lease, Feb));

        var current = await CurrentChargesAsync(lease);
        Assert.Equal(3, current.Count);
        Assert.Equal(before[0].Id, current[0].Id);
        Assert.NotEqual(before[1].Id, current[1].Id);
        Assert.NotEqual(before[2].Id, current[2].Id);
        Assert.All(current, charge => Assert.Equal(1000m, charge.ExpectedAmount));
        var rows = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(r => r.LeaseId == lease.Id && r.ChargeTypeId == seed.RentChargeTypeId)
            .OrderBy(r => r.EffectiveFrom).ToListAsync();
        Assert.Equal([Jan, Feb], rows.Select(r => r.EffectiveFrom));
        Assert.All(rows, row => Assert.Equal(1000m, row.UnitValue));
    }

    [Fact]
    public async Task Regenerate_WhenPaymentArrivesAfterPreview_ShouldStopWithPreviewChanged()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var service = harness.CreateService(seed.ReviewerId, OverrideRate);
        var preview = await service.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, Jan));
        Assert.Equal(string.Empty, preview.ProtectedSignature);
        Assert.All(preview.Months, month => Assert.Equal(ChargeRegenerationClass.Delete, month.Class));
        var feb = await ChargeAtAsync(lease, Feb);
        await AddPaymentAsync(lease, feb, 100m, seed.ApplicantId);

        var decisions = await ExtensionDecisions.ForRegenerationAsync(_ctx, lease.Id, Jan);

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RegenerateAsync(Regenerate(lease, Jan, preview.ProtectedSignature, decisions)));

        Assert.Equal(LeaseErrorCodes.RegenerationPreviewChanged, exception.Code);
        var current = await CurrentChargesAsync(lease);
        Assert.Equal(3, current.Count);
        Assert.Equal(feb.Id, current.Single(charge => charge.PeriodStart == Feb).Id);
    }

    [Fact]
    public async Task Regenerate_WithoutSignature_ShouldStopWithPreviewChangedAndKeepCharges()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var before = await CurrentChargesAsync(lease);

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            harness.CreateService(seed.ReviewerId).RegenerateAsync(Regenerate(lease, Jan)));

        Assert.Equal(LeaseErrorCodes.RegenerationPreviewChanged, exception.Code);
        Assert.Equal(before.Select(c => c.Id), (await CurrentChargesAsync(lease)).Select(c => c.Id));
    }

    [Fact]
    public async Task RegenerateCharges_WithoutSignature_ShouldStopWithPreviewChanged()
    {
        var (_, _, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            CreateGeneration().RegenerateAsync(new RegenerateLeaseChargesInput(lease.Id, Jan)));

        Assert.Equal(LeaseErrorCodes.RegenerationPreviewChanged, exception.Code);
    }

    [Fact]
    public async Task PreviewAndRegenerate_OutOfScopeUser_ShouldBeForbidden()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var other = await SpaceTestSeed.AddRootAsync(_ctx, $"Başka Kök {Guid.NewGuid():N}"[..20], 40m);
        var outsider = new LeaseServiceTestHarness(_ctx, TestScopes.For(other.Path)).CreateService(seed.ReviewerId);
        var before = await CurrentChargesAsync(lease);

        var preview = await Assert.ThrowsAsync<BusinessException>(() =>
            outsider.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, Jan)));
        var save = await Assert.ThrowsAsync<BusinessException>(() => outsider.RegenerateAsync(Regenerate(lease, Jan)));

        Assert.Equal("Lease.OutOfScope", preview.Code);
        Assert.Equal("Lease.OutOfScope", save.Code);
        Assert.Equal(before.Select(c => c.Id), (await CurrentChargesAsync(lease)).Select(c => c.Id));
    }

    [Fact]
    public async Task IsChargeCancelledAsync_AfterTrackedCancel_ShouldBeTrueForOldLineItemOnly()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 31));
        var oldFeb = await ChargeAtAsync(lease, Feb);
        await AddCardAsync(oldFeb, OnlinePaymentTransactionStatus.Failed, seed.ApplicantId);
        var repository = new ChargeLineItemRepository(_ctx);
        Assert.False(await repository.IsChargeCancelledAsync(oldFeb.LineItems.First().Id));

        var service = harness.CreateService(seed.ReviewerId, OverrideRate);
        await service.RegenerateAsync(await SignedAsync(service, lease, Jan));

        Assert.True(await repository.IsChargeCancelledAsync(oldFeb.LineItems.First().Id));
        var newFeb = await ChargeAtAsync(lease, Feb);
        Assert.False(await repository.IsChargeCancelledAsync(newFeb.LineItems.First().Id));
    }

    private async Task<(ChargeType Aidat, int AreaId)> AddFrozenAidatAsync(
        LeaseServiceTestHarness.Seed seed, Lease lease, bool withTreeRate)
    {
        var aidat = new ChargeType
        {
            Name = "Aidat", Code = $"AID_{seed.Suffix}", Behavior = ChargeTypeBehavior.MonthlyFixed, SortOrder = 50
        };
        _ctx.ChargeTypes.Add(aidat);
        await _ctx.SaveChangesAsync();
        var frozen = await SpaceTestSeed.CreateLeaseRateAsync(_ctx, lease.Id, aidat.Id, 400m);
        frozen.FrozenAt = Jan;
        _ctx.SozlesmeTarifeler.Add(frozen);
        if (withTreeRate)
        {
            var space = await _ctx.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
            _ctx.SpaceRates.Add(new SpaceRate
            {
                SpaceId = space.Id,
                TenantCategoryId = frozen.TenantCategoryId,
                ChargeTypeId = aidat.Id,
                CalculationMethod = CalculationMethod.Fixed,
                UnitValue = 100m,
                KdvRate = 0m,
                IsActive = true
            });
        }

        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();
        return (aidat, frozen.LeaseAreaId);
    }

    [Fact]
    public async Task Regenerate_WithNotChargedDecision_ShouldProduceNoLineFromThatMonth()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 4, 30));
        var (aidat, areaId) = await AddFrozenAidatAsync(seed, lease, withTreeRate: false);
        var service = harness.CreateService(seed.ReviewerId, OverrideRate);
        var janPreview = await service.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, Jan));
        await service.RegenerateAsync(Regenerate(
            lease, Jan, janPreview.ProtectedSignature,
            await ExtensionDecisions.ForRegenerationAsync(
                _ctx, lease.Id, Jan, null,
                [new LeaseRateFreezeDecision(areaId, aidat.Id, false, CalculationMethod.Fixed, 400m, 0m)])));
        var decisions = await ExtensionDecisions.ForRegenerationAsync(
            _ctx, lease.Id, Mar, null, [new LeaseRateFreezeDecision(areaId, aidat.Id, true)]);
        var preview = await service.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, Mar));

        await service.RegenerateAsync(Regenerate(lease, Mar, preview.ProtectedSignature, decisions));

        var current = await CurrentChargesAsync(lease);
        Assert.Equal(
            [Jan, Feb],
            current.Where(charge => charge.LineItems.Any(item => item.ChargeTypeId == aidat.Id))
                .Select(charge => charge.PeriodStart));
        var row = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .SingleAsync(r => r.LeaseId == lease.Id && r.ChargeTypeId == aidat.Id && r.EffectiveFrom == Mar);
        Assert.Equal(LeaseRateSource.NotCharged, row.Source);
    }

    [Fact]
    public async Task Regenerate_NotChargedDecisionForLineWithTreeRate_ShouldBeRejectedAndChangeNothing()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 4, 30));
        var (aidat, areaId) = await AddFrozenAidatAsync(seed, lease, withTreeRate: true);
        var service = harness.CreateService(seed.ReviewerId, OverrideRate);
        await service.RegenerateAsync(await SignedAsync(service, lease, Jan));
        var preview = await service.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, Mar));
        var chargesBefore = (await CurrentChargesAsync(lease)).Select(charge => (charge.Id, charge.ExpectedAmount)).ToList();
        var ratesBefore = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == lease.Id)
            .OrderBy(rate => rate.Id)
            .Select(rate => new { rate.Id, rate.EffectiveFrom, rate.Source, rate.UnitValue })
            .ToListAsync();

        foreach (var canOverride in new[] { false, true })
        {
            var scopedService = harness.CreateService(
                seed.ReviewerId,
                canOverride ? [KiraTakip.Authorization.PermissionCatalog.Lease.OverrideRate] : []);
            var exception = await Assert.ThrowsAsync<BusinessException>(() => scopedService.RegenerateAsync(
                new RegenerateLeaseInput(
                    lease.Id, Mar, [],
                    [new LeaseRateFreezeDecision(areaId, aidat.Id, true)], preview.ProtectedSignature)));
            Assert.Equal(LeaseErrorCodes.RatePreviewChanged, exception.Code);
        }

        _ctx.ChangeTracker.Clear();
        Assert.Equal(chargesBefore, (await CurrentChargesAsync(lease)).Select(charge => (charge.Id, charge.ExpectedAmount)));
        Assert.Equal(ratesBefore, await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == lease.Id)
            .OrderBy(rate => rate.Id)
            .Select(rate => new { rate.Id, rate.EffectiveFrom, rate.Source, rate.UnitValue })
            .ToListAsync());
    }
}
