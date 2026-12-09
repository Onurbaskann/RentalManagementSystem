using KiraTakip.Models.Settings;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class LeaseExtensionPaymentStoreTests : IDisposable
{
    private static readonly DateTime Jan = new(2026, 1, 1);
    private static readonly DateTime MidMarch = new(2026, 3, 15);
    private static readonly DateTime NewEnd = new(2026, 6, 30);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly LeaseServiceTestHarness _harness;

    public LeaseExtensionPaymentStoreTests(DatabaseFixture fixture)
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

    private sealed record Setup(LeaseServiceTestHarness.Seed Seed, Space First, Space Second, int CategoryId, Lease Lease);

    private async Task<Setup> ActiveMultiAreaLeaseAsync()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 80);
        var lease = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [seed.SpaceId, second.Id], seed.TenantId, Jan, MidMarch, DueDateRuleType.FixedDayOfMonth, 10,
            "Uzatma mağaza testi", _harness.Rates(seed), seed.ApplicantId));
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        var first = await _ctx.Spaces.SingleAsync(space => space.Id == seed.SpaceId);
        var categoryId = await _ctx.Tenants.Where(tenant => tenant.Id == seed.TenantId)
            .Select(tenant => tenant.TenantCategoryId).SingleAsync();
        return new Setup(seed, first, second, categoryId, lease);
    }

    private async Task AddTreeRatesAsync(Setup setup)
    {
        await SpaceTestSeed.AddRateAsync(
            _ctx, setup.First, setup.CategoryId, setup.Seed.RentChargeTypeId, 1200m, CalculationMethod.Fixed);
        await SpaceTestSeed.AddRateAsync(
            _ctx, setup.Second, setup.CategoryId, setup.Seed.RentChargeTypeId, 1300m, CalculationMethod.Fixed);
    }

    private async Task SplitRoutingAsync(Setup setup)
    {
        var storeX = await AddStoreAsync("X");
        var storeY = await AddStoreAsync("Y");
        _ctx.PaymentStoreRoutings.AddRange(
            new PaymentStoreRouting
            {
                ChargeTypeId = setup.Seed.RentChargeTypeId, SpaceId = setup.First.Id, StoreId = storeX, IsActive = true
            },
            new PaymentStoreRouting
            {
                ChargeTypeId = setup.Seed.RentChargeTypeId, SpaceId = setup.Second.Id, StoreId = storeY, IsActive = true
            });
        await _ctx.SaveChangesAsync();
    }

    private async Task<int> AddStoreAsync(string tag)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var store = new Store { Name = $"Uzatma Mağaza {tag} {suffix}", Code = $"EXT_{tag}_{suffix}", IsActive = true };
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
        _ctx.Stores.Add(store);
        await _ctx.SaveChangesAsync();
        return store.Id;
    }

    [Fact]
    public async Task Extend_ShouldBeRejectedWhenNewPeriodChargesAreasRoutedToDifferentStores()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        await SplitRoutingAsync(setup);
        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, setup.Lease.Id, NewEnd, null, []);

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            _harness.CreateService(setup.Seed.ReviewerId).ExtendAsync(
                new(setup.Lease.Id, NewEnd, false, 0, null, null, false, [], decisions.ToArray())));

        Assert.Equal(LeaseErrorCodes.StoreMismatch, exception.Code);
        Assert.Equal(MidMarch, (await _ctx.Leases.AsNoTracking().SingleAsync(l => l.Id == setup.Lease.Id)).EndDate);
    }

    [Fact]
    public async Task ExtensionPreview_ShouldShowStoreMessageWhenAreasRouteToDifferentStores()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        await SplitRoutingAsync(setup);

        var preview = await _harness.CreateService(setup.Seed.ReviewerId)
            .GetExtensionPreviewAsync(new GetLeaseExtensionPreviewInput(setup.Lease.Id, NewEnd));

        Assert.NotNull(preview.StoreMessages);
        Assert.Contains(preview.StoreMessages, message => message.Contains("ayrı sözleşme yapın"));
    }

    [Fact]
    public async Task OnlinePaymentDisabled_ShouldSkipStoreCheckInExtensionPreviewAndExtend()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        await SplitRoutingAsync(setup);
        _harness.FreezePolicy = new OperationalPolicySettings { OnlinePaymentEnabled = false };
        var service = _harness.CreateService(setup.Seed.ReviewerId);

        var preview = await service.GetExtensionPreviewAsync(new GetLeaseExtensionPreviewInput(setup.Lease.Id, NewEnd));
        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, setup.Lease.Id, NewEnd, null, []);
        await service.ExtendAsync(new(setup.Lease.Id, NewEnd, false, 0, null, null, false, [], decisions.ToArray()));

        Assert.True(preview.StoreMessages == null || preview.StoreMessages.Count == 0);
        Assert.Equal(NewEnd, (await _ctx.Leases.AsNoTracking().SingleAsync(l => l.Id == setup.Lease.Id)).EndDate);
    }

    [Fact]
    public async Task OnlinePaymentDisabled_ShouldReturnNoRegenerationStoreMessages()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        await SeedForwardTypeAsync(setup, forwardRowForSecond: true);
        await SetEndDateAsync(setup, FarEnd);
        var lease = await _ctx.Leases.AsNoTracking().Include(item => item.Areas).SingleAsync(item => item.Id == setup.Lease.Id);
        _harness.FreezePolicy = new OperationalPolicySettings { OnlinePaymentEnabled = false };
        var freeze = _harness.CreateFreezeService();
        var lines = await freeze.GetRegenerationRatesAsync(new GetLeaseRegenerationRatesInput(lease, June));

        Assert.Empty(await freeze.GetStoreMismatchesAsync(new GetLeaseRateStoreMismatchesInput(lease, June, lease.EndDate, lines)));
    }

    private static readonly DateTime June = new(2026, 6, 1);
    private static readonly DateTime August = new(2026, 8, 1);
    private static readonly DateTime FarEnd = new(2026, 12, 31);

    private async Task SetEndDateAsync(Setup setup, DateTime endDate)
    {
        setup.Lease.EndDate = endDate;
        await _ctx.SaveChangesAsync();
    }

    // A'nın tarifesi var, B'nin yok (kesilmeyecek karar alır); A ve B farklı mağazalara yönlü tek bir ücretsiz-olmayan tip.
    // forwardRowForSecond: B için Ağustos'tan geçerli ücretli (K64 ile korunan) frozen satır.
    private async Task SeedForwardTypeAsync(Setup setup, bool forwardRowForSecond)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var type = new ChargeType
        {
            Name = $"K34 İleri {suffix}",
            Code = $"K34F_{suffix}",
            IsActive = true,
            Behavior = ChargeTypeBehavior.MonthlyFixed
        };
        _ctx.ChargeTypes.Add(type);
        await _ctx.SaveChangesAsync();
        await SpaceTestSeed.AddRateAsync(_ctx, setup.First, setup.CategoryId, type.Id, 100m, CalculationMethod.Fixed);
        var storeX = await AddStoreAsync("FX");
        var storeY = await AddStoreAsync("FY");
        _ctx.PaymentStoreRoutings.AddRange(
            new PaymentStoreRouting { ChargeTypeId = type.Id, SpaceId = setup.First.Id, StoreId = storeX, IsActive = true },
            new PaymentStoreRouting { ChargeTypeId = type.Id, SpaceId = setup.Second.Id, StoreId = storeY, IsActive = true });
        if (forwardRowForSecond)
        {
            var areaId = await _ctx.LeaseAreas
                .Where(area => area.LeaseId == setup.Lease.Id && area.SpaceId == setup.Second.Id)
                .Select(area => area.Id)
                .SingleAsync();
            _ctx.SozlesmeTarifeler.Add(new LeaseRate
            {
                LeaseId = setup.Lease.Id,
                LeaseAreaId = areaId,
                ChargeTypeId = type.Id,
                EffectiveFrom = August,
                TenantCategoryId = setup.CategoryId,
                Source = LeaseRateSource.LeaseSpecific,
                CalculationMethod = CalculationMethod.Fixed,
                UnitValue = 100m,
                KdvRate = 0m,
                FrozenAt = Jan
            });
        }

        await _ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Regeneration_ShouldBeRejectedWhenLaterFrozenRowMakesAreasSplitInAugust()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        await SeedForwardTypeAsync(setup, forwardRowForSecond: true);
        await SetEndDateAsync(setup, FarEnd);
        var lease = await _ctx.Leases.AsNoTracking().Include(item => item.Areas).SingleAsync(item => item.Id == setup.Lease.Id);
        var decisions = await ExtensionDecisions.ForRegenerationAsync(_ctx, lease.Id, June);

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            _harness.CreateFreezeService().ApplyRegenerationAsync(new ApplyLeaseRateRegenerationInput(lease, June, decisions, true)));

        Assert.Equal(LeaseErrorCodes.StoreMismatch, exception.Code);
        Assert.Contains("08.2026", exception.Message);
    }

    [Fact]
    public async Task Regeneration_ShouldPassWhenNoLaterRowExists()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        await SeedForwardTypeAsync(setup, forwardRowForSecond: false);
        await SetEndDateAsync(setup, FarEnd);
        var lease = await _ctx.Leases.AsNoTracking().Include(item => item.Areas).SingleAsync(item => item.Id == setup.Lease.Id);
        var decisions = await ExtensionDecisions.ForRegenerationAsync(_ctx, lease.Id, June);

        var written = await _harness.CreateFreezeService().ApplyRegenerationAsync(new ApplyLeaseRateRegenerationInput(lease, June, decisions, true));

        Assert.NotEmpty(written);
    }

    [Fact]
    public async Task RegenerationPreview_ShouldShowStoreMessageForLaterFrozenRow()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        await SeedForwardTypeAsync(setup, forwardRowForSecond: true);
        await SetEndDateAsync(setup, FarEnd);
        var lease = await _ctx.Leases.AsNoTracking().Include(item => item.Areas).SingleAsync(item => item.Id == setup.Lease.Id);
        var freeze = _harness.CreateFreezeService();
        var lines = await freeze.GetRegenerationRatesAsync(new GetLeaseRegenerationRatesInput(lease, June));

        var messages = await freeze.GetStoreMismatchesAsync(new GetLeaseRateStoreMismatchesInput(lease, June, lease.EndDate, lines));

        Assert.Contains(messages, message => message.Contains("08.2026"));
    }

    [Fact]
    public async Task Extend_ShouldBeRejectedWhenLaterFrozenRowMakesAreasSplit()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        await SeedForwardTypeAsync(setup, forwardRowForSecond: true);
        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, setup.Lease.Id, FarEnd, null, []);

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            _harness.CreateService(setup.Seed.ReviewerId).ExtendAsync(
                new(setup.Lease.Id, FarEnd, false, 0, null, null, false, [], decisions.ToArray())));

        Assert.Equal(LeaseErrorCodes.StoreMismatch, exception.Code);
        Assert.Equal(MidMarch, (await _ctx.Leases.AsNoTracking().SingleAsync(l => l.Id == setup.Lease.Id)).EndDate);
    }

    [Fact]
    public async Task Extend_ShouldPassWhenLaterFrozenRowIsAfterNewEndDate()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        await SeedForwardTypeAsync(setup, forwardRowForSecond: true);
        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, setup.Lease.Id, NewEnd, null, []);

        await _harness.CreateService(setup.Seed.ReviewerId).ExtendAsync(
            new(setup.Lease.Id, NewEnd, false, 0, null, null, false, [], decisions.ToArray()));

        Assert.Equal(NewEnd, (await _ctx.Leases.AsNoTracking().SingleAsync(l => l.Id == setup.Lease.Id)).EndDate);
    }

    [Fact]
    public async Task Extend_ShouldPassWhenNoLaterFrozenRowExists()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        await SeedForwardTypeAsync(setup, forwardRowForSecond: false);
        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, setup.Lease.Id, NewEnd, null, []);

        await _harness.CreateService(setup.Seed.ReviewerId).ExtendAsync(
            new(setup.Lease.Id, NewEnd, false, 0, null, null, false, [], decisions.ToArray()));

        Assert.Equal(NewEnd, (await _ctx.Leases.AsNoTracking().SingleAsync(l => l.Id == setup.Lease.Id)).EndDate);
    }

    [Fact]
    public async Task Extend_ShouldPassWhenAreasRouteToSameStore()
    {
        var setup = await ActiveMultiAreaLeaseAsync();
        await AddTreeRatesAsync(setup);
        var store = await AddStoreAsync("S");
        var general = await _ctx.PaymentStoreRoutings.FirstOrDefaultAsync(routing =>
            routing.ChargeTypeId == setup.Seed.RentChargeTypeId && routing.SpaceId == null && routing.IsActive);
        if (general != null)
            general.StoreId = store;
        else
            _ctx.PaymentStoreRoutings.Add(new PaymentStoreRouting
            {
                ChargeTypeId = setup.Seed.RentChargeTypeId, SpaceId = null, StoreId = store, IsActive = true
            });
        await _ctx.SaveChangesAsync();
        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, setup.Lease.Id, NewEnd, null, []);

        await _harness.CreateService(setup.Seed.ReviewerId).ExtendAsync(
            new(setup.Lease.Id, NewEnd, false, 0, null, null, false, [], decisions.ToArray()));

        Assert.Equal(NewEnd, (await _ctx.Leases.AsNoTracking().SingleAsync(l => l.Id == setup.Lease.Id)).EndDate);
    }
}
