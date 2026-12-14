using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Models.Settings;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Identity;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Spaces;
using KiraTakip.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class PaymentStoreRoutingManagementTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public PaymentStoreRoutingManagementTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task UpsertAndDeactivate_ShouldPreserveScopeAndHistory()
    {
        var seed = await SeedAsync();
        var service = CreateService();

        await service.UpsertAsync(new(seed.ChargeTypeId, null, seed.StoreAId));
        await service.UpsertAsync(new(seed.ChargeTypeId, seed.ParentSpaceId, seed.StoreBId));
        await service.UpsertAsync(new(seed.ChargeTypeId, seed.SpaceId, seed.StoreAId));

        await service.UpsertAsync(new(seed.ChargeTypeId, null, seed.StoreBId));
        var general = await _context.PaymentStoreRoutings.SingleAsync(routing =>
            routing.ChargeTypeId == seed.ChargeTypeId && routing.SpaceId == null);
        Assert.Equal(seed.StoreBId, general.StoreId);
        Assert.Equal(seed.StoreBId, await service.GetDefaultStoreIdAsync(new GetDefaultPaymentStoreInput(seed.ChargeTypeId)));
        Assert.True(await service.HasUsableDefaultAsync(new CheckUsableDefaultPaymentStoreInput(seed.ChargeTypeId)));

        var managementData = await service.GetManagementDataAsync(new());
        Assert.Contains(managementData.Routings.Items, item => item.Id == general.Id);
        Assert.DoesNotContain(managementData.MissingDefaults, item => item.ChargeTypeId == seed.ChargeTypeId);
        Assert.Contains(managementData.Stores, item => item.Id == seed.StoreAId);

        var unitOverride = await _context.PaymentStoreRoutings.SingleAsync(routing => routing.SpaceId == seed.SpaceId);
        await service.DeactivateOverrideAsync(new DeactivatePaymentStoreOverrideInput(unitOverride.Id));
        await service.UpsertAsync(new(seed.ChargeTypeId, seed.SpaceId, seed.StoreBId));

        var unitHistory = await _context.PaymentStoreRoutings.IgnoreQueryFilters()
            .Where(routing => routing.SpaceId == seed.SpaceId)
            .OrderBy(routing => routing.Id)
            .ToListAsync();
        Assert.Equal(2, unitHistory.Count);
        Assert.False(unitHistory[0].IsActive);
        Assert.True(unitHistory[1].IsActive);
        Assert.False(unitHistory[0].IsDeleted);

        var exception = await Assert.ThrowsAsync<BusinessException>(() => service.DeactivateOverrideAsync(new DeactivatePaymentStoreOverrideInput(general.Id)));
        Assert.Equal("PAYMENT_ROUTING_DEFAULT_CANNOT_DEACTIVATE", exception.Code);
    }

    [Fact]
    public async Task GetManagementDataAsync_ShouldHideHistoryByDefaultAndExposeItViaStatusFilter()
    {
        var seed = await SeedAsync();
        var service = CreateService();
        await service.UpsertAsync(new(seed.ChargeTypeId, seed.SpaceId, seed.StoreAId));
        var unitOverride = await _context.PaymentStoreRoutings.SingleAsync(routing => routing.SpaceId == seed.SpaceId);
        await service.DeactivateOverrideAsync(new DeactivatePaymentStoreOverrideInput(unitOverride.Id));

        var defaultView = await service.GetManagementDataAsync(new());
        Assert.DoesNotContain(defaultView.Routings.Items, item => item.Id == unitOverride.Id);
        Assert.True(defaultView.HistoryCount > 0);

        var historyView = await service.GetManagementDataAsync(new TableQuery { Status = "gecmis" });
        Assert.Contains(historyView.Routings.Items, item => item.Id == unitOverride.Id && !item.IsActive);
    }

    [Fact]
    public async Task Database_ShouldEnforceScopeConstraintAndFilteredUniqueIndexes()
    {
        var seed = await SeedAsync();
        _context.PaymentStoreRoutings.AddRange(
            new PaymentStoreRouting { ChargeTypeId = seed.ChargeTypeId, StoreId = seed.StoreAId },
            new PaymentStoreRouting { ChargeTypeId = seed.ChargeTypeId, StoreId = seed.StoreBId });
        await Assert.ThrowsAsync<DbUpdateException>(() => _context.SaveChangesAsync());
    }

    [Fact]
    public async Task Upsert_ShouldRejectInactiveOrAccountlessStore()
    {
        var seed = await SeedAsync();
        var service = CreateService();
        var inactiveStore = new Store
        {
            Name = Unique("Pasif"),
            Code = Unique("PASIF"),
            IsActive = false
        };
        var accountlessStore = new Store
        {
            Name = Unique("Hesapsız"),
            Code = Unique("HESAPSIZ"),
            IsActive = true
        };
        _context.Stores.AddRange(inactiveStore, accountlessStore);
        await _context.SaveChangesAsync();

        var inactive = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            service.UpsertAsync(new(seed.ChargeTypeId, null, inactiveStore.Id)));
        Assert.Equal("PAYMENT_ROUTING_STORE_INACTIVE", inactive.Code);

        var accountless = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            service.UpsertAsync(new(seed.ChargeTypeId, null, accountlessStore.Id)));
        Assert.Equal("PAYMENT_ROUTING_ACTIVE_ACCOUNT_NOT_FOUND", accountless.Code);
    }

    [Fact]
    public async Task GetManagementDataAsync_ShouldReturnChargeTypeOptionsAndSurfaceInactiveMissingDefaults()
    {
        var seed = await SeedAsync();
        var inactiveChargeType = new ChargeType
        {
            Name = Unique("Pasif Borç"),
            Code = Unique("PASIFBORC"),
            Behavior = ChargeTypeBehavior.UserManual,
            IsActive = false
        };
        _context.ChargeTypes.Add(inactiveChargeType);
        await _context.SaveChangesAsync();
        var service = CreateService();

        var managementData = await service.GetManagementDataAsync(new());

        var activeOption = Assert.Single(managementData.ChargeTypes, item => item.Id == seed.ChargeTypeId);
        Assert.True(activeOption.IsActive);
        var inactiveOption = Assert.Single(managementData.ChargeTypes, item => item.Id == inactiveChargeType.Id);
        Assert.False(inactiveOption.IsActive);

        var missing = Assert.Single(managementData.MissingDefaults, item => item.ChargeTypeId == inactiveChargeType.Id);
        Assert.False(missing.IsChargeTypeActive);
    }

    [Fact]
    public async Task GetManagementDataAsync_ScopedActor_SeesOnlyInScopeSpacesAndRoutingsPlusGeneral()
    {
        var seed = await SeedAsync();
        var other = await SpaceTestSeed.AddRootAsync(_context, Unique("Diğer"));
        var global = CreateService();
        await global.UpsertAsync(new(seed.ChargeTypeId, null, seed.StoreAId));
        await global.UpsertAsync(new(seed.ChargeTypeId, seed.SpaceId, seed.StoreBId));
        await global.UpsertAsync(new(seed.ChargeTypeId, other.Id, seed.StoreBId));
        var rootPath = (await _context.Spaces.AsNoTracking().SingleAsync(item => item.Id == seed.ParentSpaceId)).Path;
        var chargeTypeName = (await _context.ChargeTypes.AsNoTracking().SingleAsync(item => item.Id == seed.ChargeTypeId)).Name;
        var query = new TableQuery { Q = chargeTypeName, Size = 100 };

        var scoped = await CreateService(TestScopes.For(rootPath)).GetManagementDataAsync(query);
        var full = await global.GetManagementDataAsync(query);

        Assert.Contains(scoped.Spaces, item => item.Id == seed.SpaceId);
        Assert.DoesNotContain(scoped.Spaces, item => item.Id == other.Id);
        Assert.Contains(scoped.Routings.Items, item => item.SpaceId == seed.SpaceId);
        Assert.Contains(scoped.Routings.Items, item => item.SpaceId == null);
        Assert.DoesNotContain(scoped.Routings.Items, item => item.SpaceId == other.Id);
        Assert.False(scoped.CanManageGeneral);

        Assert.Contains(full.Spaces, item => item.Id == other.Id);
        Assert.Contains(full.Routings.Items, item => item.SpaceId == other.Id);
        Assert.Contains(full.Routings.Items, item => item.SpaceId == null);
        Assert.True(full.CanManageGeneral);
    }

    [Fact]
    public async Task ScopedActor_SaveAndDeactivateOutOfScopeTarget_ReturnNotFound()
    {
        var seed = await SeedAsync();
        var other = await SpaceTestSeed.AddRootAsync(_context, Unique("Diğer"));
        var global = CreateService();
        await global.UpsertAsync(new(seed.ChargeTypeId, null, seed.StoreAId));
        await global.UpsertAsync(new(seed.ChargeTypeId, other.Id, seed.StoreBId));
        var otherRouting = await _context.PaymentStoreRoutings.SingleAsync(item => item.SpaceId == other.Id);
        var rootPath = (await _context.Spaces.AsNoTracking().SingleAsync(item => item.Id == seed.ParentSpaceId)).Path;
        var scoped = CreateService(TestScopes.For(rootPath));

        var save = await Assert.ThrowsAsync<BusinessException>(() =>
            scoped.UpsertAsync(new(seed.ChargeTypeId, other.Id, seed.StoreAId)));
        var missingSpace = await Assert.ThrowsAsync<BusinessException>(() =>
            scoped.UpsertAsync(new(seed.ChargeTypeId, int.MaxValue, seed.StoreAId)));
        var deactivate = await Assert.ThrowsAsync<BusinessException>(() =>
            scoped.DeactivateOverrideAsync(new DeactivatePaymentStoreOverrideInput(otherRouting.Id)));

        Assert.Equal(ErrorType.NotFound, save.ErrorType);
        Assert.Equal(missingSpace.Message, save.Message);
        Assert.Equal(missingSpace.Code, save.Code);
        Assert.Equal(ErrorType.NotFound, deactivate.ErrorType);
        Assert.Null(await scoped.GetOverrideChargeTypeIdAsync(new GetPaymentStoreOverrideChargeTypeInput(otherRouting.Id)));
        Assert.True((await _context.PaymentStoreRoutings.AsNoTracking().SingleAsync(item => item.Id == otherRouting.Id)).IsActive);
    }

    [Fact]
    public async Task ScopedActor_GeneralRouting_IsReadOnlyForbiddenToChange_AndInScopeSaveWorks()
    {
        var seed = await SeedAsync();
        var global = CreateService();
        await global.UpsertAsync(new(seed.ChargeTypeId, null, seed.StoreAId));
        var general = await _context.PaymentStoreRoutings.SingleAsync(item =>
            item.ChargeTypeId == seed.ChargeTypeId && item.SpaceId == null);
        var rootPath = (await _context.Spaces.AsNoTracking().SingleAsync(item => item.Id == seed.ParentSpaceId)).Path;
        var scoped = CreateService(TestScopes.For(rootPath));

        var save = await Assert.ThrowsAsync<BusinessException>(() =>
            scoped.UpsertAsync(new(seed.ChargeTypeId, null, seed.StoreBId)));
        var deactivate = await Assert.ThrowsAsync<BusinessException>(() =>
            scoped.DeactivateOverrideAsync(new DeactivatePaymentStoreOverrideInput(general.Id)));
        await scoped.UpsertAsync(new(seed.ChargeTypeId, seed.SpaceId, seed.StoreBId));

        Assert.Equal(ErrorType.Forbidden, save.ErrorType);
        Assert.Equal(PaymentRoutingErrorCodes.GeneralRequiresGlobalAccess, save.Code);
        Assert.Equal(ErrorType.Forbidden, deactivate.ErrorType);
        Assert.Equal(seed.ChargeTypeId, await scoped.GetOverrideChargeTypeIdAsync(new GetPaymentStoreOverrideChargeTypeInput(general.Id)));
        Assert.Equal(seed.StoreAId, (await _context.PaymentStoreRoutings.AsNoTracking().SingleAsync(item => item.Id == general.Id)).StoreId);
        Assert.Contains(await _context.PaymentStoreRoutings.AsNoTracking().ToListAsync(),
            item => item.SpaceId == seed.SpaceId && item.IsActive && item.StoreId == seed.StoreBId);
    }

    [Fact]
    public async Task DeactivateOverrideAsync_ReturnsChargeTypeIdOfDeactivatedRouting()
    {
        var seed = await SeedAsync();
        var service = CreateService();
        await service.UpsertAsync(new(seed.ChargeTypeId, seed.SpaceId, seed.StoreAId));
        var routing = await _context.PaymentStoreRoutings.SingleAsync(item => item.SpaceId == seed.SpaceId);

        Assert.Equal(seed.ChargeTypeId, await service.GetOverrideChargeTypeIdAsync(new GetPaymentStoreOverrideChargeTypeInput(routing.Id)));
        Assert.Equal(seed.ChargeTypeId, await service.DeactivateOverrideAsync(new DeactivatePaymentStoreOverrideInput(routing.Id)));
    }

    private sealed class NoOpScopeCacheInvalidator : IPermissionScopeCacheInvalidator
    {
        public void InvalidateAfterCommit(string userId)
        {
        }

        public void InvalidateManyAfterCommit(IEnumerable<string> userIds)
        {
        }
    }

    private PaymentStoreRoutingService CreateService(IPermissionScopeReader? scope = null, OperationalPolicySettings? policy = null)
    {
        var routingRepository = new PaymentStoreRoutingRepository(_context);
        var chargeTypeRepository = new ChargeTypeRepository(_context);
        var spaceRepository = new SpaceRepository(_context, TestBusinessClock.Create());
        var storeRepository = new StoreRepository(_context);
        var unitOfWork = new UnitOfWork(_context);
        var spaceService = new SpaceService(
            spaceRepository,
            new SpaceTypeRepository(_context),
            new SpaceLockRepository(_context),
            new UserPermissionScopeRepository(_context),
            new NoOpScopeCacheInvalidator(),
            TestScopes.Global(),
            unitOfWork,
            new PaymentTestUserContext(),
            TestBusinessClock.Create(),
            KiraTakip.Tests.Integration.Spaces.SpaceTestServices.Occupancy(_context),
            new KiraTakip.Repositories.Reservations.ReservationRateOverrideRepository(_context));
        var rules = new PaymentStoreRoutingBusinessRules(
            chargeTypeRepository,
            spaceRepository,
            storeRepository,
            routingRepository,
            scope ?? TestScopes.Global(),
            TestBusinessClock.Create());
        return new PaymentStoreRoutingService(
            routingRepository,
            chargeTypeRepository,
            spaceService,
            storeRepository,
            rules,
            new SpaceLockRepository(_context),
            unitOfWork,
            new SqlServerUniqueConstraintViolationDetector(),
            scope ?? TestScopes.Global(), new TestOperationalPolicyProvider(policy));
    }

    private async Task<Seed> SeedAsync()
    {
        var chargeType = new ChargeType
        {
            Name = Unique("Portal"),
            Code = Unique("PORTAL"),
            Behavior = ChargeTypeBehavior.UserManual,
            IsActive = true
        };
        var storeA = CreateStore("A");
        var storeB = CreateStore("B");
        _context.AddRange(chargeType, storeA, storeB);
        await _context.SaveChangesAsync();
        var parent = await SpaceTestSeed.AddRootAsync(_context, Unique("Taşınmaz"));
        var space = await SpaceTestSeed.AddChildAsync(_context, parent, Unique("Ofis 101"));
        return new Seed(chargeType.Id, parent.Id, space.Id, storeA.Id, storeB.Id);
    }

    private Store CreateStore(string suffix)
    {
        var store = new Store { Name = Unique($"Mağaza {suffix}"), Code = Unique($"STORE-{suffix}"), IsActive = true };
        store.Accounts.Add(new StoreAccount
        {
            ProviderCode = PaymentProviderCodes.Paratika,
            Currency = CurrencyCodes.Try,
            MerchantId = Unique("merchant"),
            MerchantUser = "user",
            ProtectedMerchantPassword = "protected",
            ValidFrom = DateTime.UtcNow,
            IsActive = true
        });
        return store;
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}";
    private sealed record Seed(int ChargeTypeId, int ParentSpaceId, int SpaceId, int StoreAId, int StoreBId);

    [Fact]
    public async Task OnlinePaymentDisabled_ShouldRejectRoutingWrites()
    {
        var service = CreateService(policy: new OperationalPolicySettings { OnlinePaymentEnabled = false });

        var upsert = await Assert.ThrowsAsync<BusinessException>(
            () => service.UpsertAsync(new KiraTakip.Models.Dtos.PaymentStoreRouting.UpsertPaymentStoreRoutingInput(1, null, 1)));
        var deactivate = await Assert.ThrowsAsync<BusinessException>(
            () => service.DeactivateOverrideAsync(new DeactivatePaymentStoreOverrideInput(1)));

        Assert.Equal(OnlinePaymentFeature.DisabledCode, upsert.Code);
        Assert.Equal(OnlinePaymentFeature.DisabledCode, deactivate.Code);
    }
}
