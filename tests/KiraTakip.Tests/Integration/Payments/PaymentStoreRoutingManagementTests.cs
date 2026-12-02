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

        var managementData = await service.GetManagementDataAsync(new());
        Assert.Contains(managementData.Routings.Items, item => item.Id == general.Id);
        Assert.DoesNotContain(managementData.MissingDefaults, item => item.ChargeTypeId == seed.ChargeTypeId);
        Assert.Contains(managementData.Stores, item => item.Id == seed.StoreAId);

        var unitOverride = await _context.PaymentStoreRoutings.SingleAsync(routing => routing.SpaceId == seed.SpaceId);
        await service.DeactivateOverrideAsync(unitOverride.Id);
        await service.UpsertAsync(new(seed.ChargeTypeId, seed.SpaceId, seed.StoreBId));

        var unitHistory = await _context.PaymentStoreRoutings.IgnoreQueryFilters()
            .Where(routing => routing.SpaceId == seed.SpaceId)
            .OrderBy(routing => routing.Id)
            .ToListAsync();
        Assert.Equal(2, unitHistory.Count);
        Assert.False(unitHistory[0].IsActive);
        Assert.True(unitHistory[1].IsActive);
        Assert.False(unitHistory[0].IsDeleted);

        var exception = await Assert.ThrowsAsync<BusinessException>(() => service.DeactivateOverrideAsync(general.Id));
        Assert.Equal("PAYMENT_ROUTING_DEFAULT_CANNOT_DEACTIVATE", exception.Code);
    }

    [Fact]
    public async Task GetManagementDataAsync_ShouldHideHistoryByDefaultAndExposeItViaStatusFilter()
    {
        var seed = await SeedAsync();
        var service = CreateService();
        await service.UpsertAsync(new(seed.ChargeTypeId, seed.SpaceId, seed.StoreAId));
        var unitOverride = await _context.PaymentStoreRoutings.SingleAsync(routing => routing.SpaceId == seed.SpaceId);
        await service.DeactivateOverrideAsync(unitOverride.Id);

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

    private sealed class NoOpScopeCacheInvalidator : IPermissionScopeCacheInvalidator
    {
        public void InvalidateAfterCommit(string userId)
        {
        }

        public void InvalidateManyAfterCommit(IEnumerable<string> userIds)
        {
        }
    }

    private PaymentStoreRoutingService CreateService()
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
            TestBusinessClock.Create());
        var rules = new PaymentStoreRoutingBusinessRules(
            chargeTypeRepository,
            spaceRepository,
            storeRepository,
            routingRepository,
            TestScopes.Global(),
            TestBusinessClock.Create());
        return new PaymentStoreRoutingService(
            routingRepository,
            chargeTypeRepository,
            spaceService,
            storeRepository,
            rules,
            new SpaceLockRepository(_context),
            unitOfWork,
            new SqlServerUniqueConstraintViolationDetector());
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
}
