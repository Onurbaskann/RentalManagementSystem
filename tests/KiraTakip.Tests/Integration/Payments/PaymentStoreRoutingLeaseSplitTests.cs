using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Identity;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Spaces;
using KiraTakip.Tests.Integration.Spaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class PaymentStoreRoutingLeaseSplitTests : IDisposable
{
    private static readonly DateTime LeaseStart = new(2026, 1, 1);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public PaymentStoreRoutingLeaseSplitTests(DatabaseFixture fixture)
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
    public async Task Upsert_ShouldRejectMovingOneAreaToThirdStoreWhenLeaseAlreadySplit()
    {
        var seed = await SeedAsync();
        await AddRoutingAsync(seed.TypeId, seed.A, seed.StoreX);
        await AddRoutingAsync(seed.TypeId, seed.B, seed.StoreY);
        var lease = await AddLeaseAsync(seed, LeaseStatus.Active, seed.A, seed.B);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateService().UpsertAsync(new(seed.TypeId, seed.B.Id, seed.StoreZ)));

        Assert.Equal(PaymentRoutingErrorCodes.SplitsLeases, exception.Code);
        Assert.Contains(lease.LeaseNo, exception.Message);
        Assert.Contains(seed.TenantName, exception.Message);
    }

    [Fact]
    public async Task Upsert_ShouldAcceptMovingOneAreaToTheStoreOfTheOtherWhenLeaseAlreadySplit()
    {
        var seed = await SeedAsync();
        await AddRoutingAsync(seed.TypeId, seed.A, seed.StoreX);
        await AddRoutingAsync(seed.TypeId, seed.B, seed.StoreY);
        await AddLeaseAsync(seed, LeaseStatus.Active, seed.A, seed.B);

        await CreateService().UpsertAsync(new(seed.TypeId, seed.B.Id, seed.StoreX));

        var active = await _context.PaymentStoreRoutings
            .SingleAsync(routing => routing.SpaceId == seed.B.Id && routing.IsActive);
        Assert.Equal(seed.StoreX, active.StoreId);
    }

    [Fact]
    public async Task Upsert_ShouldRejectRoutingOnlyOneOfTwoUnroutedAreas()
    {
        var seed = await SeedAsync();
        await AddLeaseAsync(seed, LeaseStatus.Draft, seed.A, seed.B);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateService().UpsertAsync(new(seed.TypeId, seed.A.Id, seed.StoreX)));

        Assert.Equal(PaymentRoutingErrorCodes.SplitsLeases, exception.Code);
    }

    [Fact]
    public async Task Upsert_ShouldRejectGeneralRoutingThatSplitsAreaWithOwnOverride()
    {
        var seed = await SeedAsync();
        await AddRoutingAsync(seed.TypeId, seed.A, seed.StoreY);
        await AddLeaseAsync(seed, LeaseStatus.Active, seed.A, seed.B);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateService().UpsertAsync(new(seed.TypeId, null, seed.StoreX)));

        Assert.Equal(PaymentRoutingErrorCodes.SplitsLeases, exception.Code);
    }

    [Fact]
    public async Task Upsert_ShouldAcceptGeneralChangeHiddenByNearerOverrides()
    {
        var seed = await SeedAsync();
        await AddRoutingAsync(seed.TypeId, seed.A, seed.StoreX);
        await AddRoutingAsync(seed.TypeId, seed.B, seed.StoreX);
        await AddLeaseAsync(seed, LeaseStatus.Active, seed.A, seed.B);

        await CreateService().UpsertAsync(new(seed.TypeId, null, seed.StoreZ));

        Assert.True(await _context.PaymentStoreRoutings.AnyAsync(routing =>
            routing.ChargeTypeId == seed.TypeId && routing.SpaceId == null && routing.StoreId == seed.StoreZ));
    }

    [Fact]
    public async Task Upsert_ShouldRejectWhenTerminatedLeaseStillHasUnpaidLine()
    {
        var seed = await SeedAsync();
        var lease = await AddLeaseAsync(
            seed, LeaseStatus.Terminated, seed.A, seed.B, terminationDate: LeaseStart.AddDays(10));
        await AddLineItemAsync(seed, lease, total: 100m, paid: 40m);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateService().UpsertAsync(new(seed.TypeId, seed.A.Id, seed.StoreX)));

        Assert.Equal(PaymentRoutingErrorCodes.SplitsLeases, exception.Code);
    }

    [Fact]
    public async Task Upsert_ShouldNotBlockWhenEndedLeaseDebtIsSettled()
    {
        var seed = await SeedAsync();
        var lease = await AddLeaseAsync(seed, LeaseStatus.Ended, seed.A, seed.B);
        await AddLineItemAsync(seed, lease, total: 100m, paid: 100m);

        await CreateService().UpsertAsync(new(seed.TypeId, seed.A.Id, seed.StoreX));

        Assert.True(await _context.PaymentStoreRoutings.AnyAsync(routing =>
            routing.SpaceId == seed.A.Id && routing.IsActive));
    }

    [Fact]
    public async Task Upsert_ShouldNotBlockSingleAreaLease()
    {
        var seed = await SeedAsync();
        await AddLeaseAsync(seed, LeaseStatus.Active, seed.A);

        await CreateService().UpsertAsync(new(seed.TypeId, seed.A.Id, seed.StoreX));

        Assert.True(await _context.PaymentStoreRoutings.AnyAsync(routing =>
            routing.SpaceId == seed.A.Id && routing.IsActive));
    }

    [Fact]
    public async Task Upsert_ShouldIgnoreAreaNotChargedInFrozenLease()
    {
        var seed = await SeedAsync();
        await AddLeaseAsync(seed, LeaseStatus.Active, seed.A, seed.B, notChargedSpaceIds: [seed.B.Id]);

        await CreateService().UpsertAsync(new(seed.TypeId, seed.A.Id, seed.StoreX));

        Assert.True(await _context.PaymentStoreRoutings.AnyAsync(routing =>
            routing.SpaceId == seed.A.Id && routing.IsActive));
    }

    [Fact]
    public async Task Upsert_ShouldRejectWhenClosedLeaseUnpaidLineDetailsWouldSplitEvenIfAreaNotChargedNow()
    {
        var seed = await SeedAsync();
        await AddRoutingAsync(seed.TypeId, seed.A, seed.StoreX);
        await AddRoutingAsync(seed.TypeId, seed.B, seed.StoreX);
        var lease = await AddClosedLeaseWithBNotChargedFromFebAsync(seed);
        await AddLineItemWithDetailsAsync(seed, lease, total: 100m, paid: 40m);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateService().UpsertAsync(new(seed.TypeId, seed.B.Id, seed.StoreY)));

        Assert.Equal(PaymentRoutingErrorCodes.SplitsLeases, exception.Code);
        Assert.Contains(lease.LeaseNo, exception.Message);
    }

    [Fact]
    public async Task Upsert_ShouldAcceptWhenClosedLeaseLineWithNotChargedAreaIsPaid()
    {
        var seed = await SeedAsync();
        await AddRoutingAsync(seed.TypeId, seed.A, seed.StoreX);
        await AddRoutingAsync(seed.TypeId, seed.B, seed.StoreX);
        var lease = await AddClosedLeaseWithBNotChargedFromFebAsync(seed);
        await AddLineItemWithDetailsAsync(seed, lease, total: 100m, paid: 100m);

        await CreateService().UpsertAsync(new(seed.TypeId, seed.B.Id, seed.StoreY));

        Assert.True(await _context.PaymentStoreRoutings.AnyAsync(routing =>
            routing.SpaceId == seed.B.Id && routing.StoreId == seed.StoreY && routing.IsActive));
    }

    [Fact]
    public async Task Deactivate_ShouldRejectWhenFallingBackToGeneralStoreSplitsLease()
    {
        var seed = await SeedAsync();
        await AddRoutingAsync(seed.TypeId, null, seed.StoreY);
        await AddRoutingAsync(seed.TypeId, seed.A, seed.StoreX);
        await AddRoutingAsync(seed.TypeId, seed.B, seed.StoreX);
        await AddLeaseAsync(seed, LeaseStatus.Active, seed.A, seed.B);
        var routing = await _context.PaymentStoreRoutings.SingleAsync(item =>
            item.SpaceId == seed.B.Id && item.IsActive);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateService().DeactivateOverrideAsync(new DeactivatePaymentStoreOverrideInput(routing.Id)));

        Assert.Equal(PaymentRoutingErrorCodes.SplitsLeases, exception.Code);
        Assert.True((await _context.PaymentStoreRoutings.AsNoTracking().SingleAsync(item => item.Id == routing.Id)).IsActive);
    }

    [Fact]
    public async Task Upsert_ShouldOnlyCountLeasesOutsideScopeAndNotNameThem()
    {
        var seed = await SeedAsync();
        await AddRoutingAsync(seed.TypeId, seed.A, seed.StoreX);
        await AddRoutingAsync(seed.TypeId, seed.B, seed.StoreY);
        var lease = await AddLeaseAsync(seed, LeaseStatus.Active, seed.A, seed.B);
        var service = CreateService(TestScopes.For(seed.B.Path));

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            service.UpsertAsync(new(seed.TypeId, seed.B.Id, seed.StoreZ)));

        Assert.Equal(PaymentRoutingErrorCodes.SplitsLeases, exception.Code);
        Assert.DoesNotContain(lease.LeaseNo, exception.Message);
        Assert.Contains("kapsamınız dışında 1 sözleşme", exception.Message);
    }

    [Fact]
    public async Task Upsert_ShouldListFirstTenLeasesAndCountTheRest()
    {
        var seed = await SeedAsync();
        await AddRoutingAsync(seed.TypeId, seed.A, seed.StoreX);
        await AddRoutingAsync(seed.TypeId, seed.B, seed.StoreY);
        for (var i = 0; i < 12; i++)
            await AddLeaseAsync(seed, LeaseStatus.Active, seed.A, seed.B);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateService().UpsertAsync(new(seed.TypeId, seed.B.Id, seed.StoreZ)));

        Assert.Contains("ve 2 sözleşme daha", exception.Message);
    }

    private PaymentStoreRoutingService CreateService(IPermissionScopeReader? scope = null)
    {
        var routingRepository = new PaymentStoreRoutingRepository(_context);
        var chargeTypeRepository = new ChargeTypeRepository(_context);
        var spaceRepository = new SpaceRepository(_context, TestBusinessClock.Create());
        var storeRepository = new StoreRepository(_context);
        var unitOfWork = new UnitOfWork(_context);
        var lockRepository = new SpaceLockRepository(_context);
        var spaceService = new SpaceService(
            spaceRepository,
            new SpaceTypeRepository(_context),
            lockRepository,
            new UserPermissionScopeRepository(_context),
            new NoOpScopeCacheInvalidator(),
            TestScopes.Global(),
            unitOfWork,
            new PaymentTestUserContext(),
            TestBusinessClock.Create(),
            SpaceTestServices.Occupancy(_context),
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
            lockRepository,
            unitOfWork,
            new SqlServerUniqueConstraintViolationDetector(),
            scope ?? TestScopes.Global(), new TestOperationalPolicyProvider());
    }

    private async Task<Seed> SeedAsync()
    {
        var chargeType = new ChargeType
        {
            Name = Unique("K35 Tip"),
            Code = Unique("K35TIP"),
            Behavior = ChargeTypeBehavior.UserManual,
            IsActive = true
        };
        var storeX = CreateStore("X");
        var storeY = CreateStore("Y");
        var storeZ = CreateStore("Z");
        var tenant = new Tenant
        {
            TenantCategory = TestTenantCategory.New(),
            TenantNo = $"K{Guid.NewGuid():N}"[..20],
            Name = Unique("Firma")
        };
        _context.AddRange(chargeType, storeX, storeY, storeZ, tenant);
        await _context.SaveChangesAsync();
        var root = await SpaceTestSeed.AddRootAsync(_context, Unique("Taşınmaz"));
        var a = await SpaceTestSeed.AddChildAsync(_context, root, Unique("A"));
        var b = await SpaceTestSeed.AddChildAsync(_context, root, Unique("B"));
        var otherRoot = await SpaceTestSeed.AddRootAsync(_context, Unique("Başka"));
        return new Seed(chargeType.Id, storeX.Id, storeY.Id, storeZ.Id, tenant, a, b, otherRoot);
    }

    private async Task<Lease> AddLeaseAsync(
        Seed seed,
        LeaseStatus status,
        Space first,
        Space? second = null,
        DateTime? terminationDate = null,
        int[]? notChargedSpaceIds = null)
    {
        var lease = new Lease
        {
            LeaseNo = Unique("K35-L")[..20],
            TenantId = seed.Tenant.Id,
            StartDate = LeaseStart,
            EndDate = LeaseStart.AddYears(1).AddDays(-1),
            Status = status,
            TerminationDate = terminationDate
        };
        _context.Leases.Add(lease);
        await _context.SaveChangesAsync();
        var spaces = second == null ? new[] { first } : [first, second];
        var areas = new List<LeaseArea>();
        foreach (var space in spaces)
        {
            var area = new LeaseArea
            {
                LeaseId = lease.Id,
                SpaceId = space.Id,
                RentedArea = space.Area,
                SnapshotCode = space.Code,
                SnapshotName = space.Name,
                SnapshotPath = space.Path,
                SnapshotArea = space.Area
            };
            areas.Add(area);
            _context.LeaseAreas.Add(area);
        }

        await _context.SaveChangesAsync();
        if (notChargedSpaceIds != null)
        {
            foreach (var area in areas)
            {
                var notCharged = notChargedSpaceIds.Contains(area.SpaceId);
                _context.SozlesmeTarifeler.Add(new LeaseRate
                {
                    LeaseId = lease.Id,
                    LeaseAreaId = area.Id,
                    ChargeTypeId = seed.TypeId,
                    EffectiveFrom = LeaseStart,
                    TenantCategoryId = seed.Tenant.TenantCategoryId,
                    Source = notCharged ? LeaseRateSource.NotCharged : LeaseRateSource.LeaseSpecific,
                    CalculationMethod = notCharged ? null : CalculationMethod.Fixed,
                    UnitValue = notCharged ? null : 100m,
                    KdvRate = notCharged ? null : 0m,
                    FrozenAt = LeaseStart
                });
            }

            await _context.SaveChangesAsync();
        }

        return lease;
    }

    private async Task AddLineItemAsync(Seed seed, Lease lease, decimal total, decimal paid)
    {
        var charge = new Charge
        {
            ChargeNo = $"K35-{Guid.NewGuid():N}"[..20],
            TenantId = seed.Tenant.Id,
            LeaseId = lease.Id,
            PeriodStart = LeaseStart,
            PeriodEnd = LeaseStart.AddDays(29),
            DueDate = LeaseStart.AddDays(35),
            ExpectedAmount = total,
            TotalAmount = total,
            PaidAmount = paid,
            Status = paid >= total ? ChargeStatus.Paid : ChargeStatus.PartiallyPaid
        };
        _context.Charges.Add(charge);
        await _context.SaveChangesAsync();
        _context.ChargeLineItems.Add(new ChargeLineItem
        {
            ChargeId = charge.Id,
            ChargeTypeId = seed.TypeId,
            Description = "K35 kalemi",
            Amount = total,
            TotalAmount = total,
            PaidAmount = paid
        });
        await _context.SaveChangesAsync();
    }

    private async Task<Lease> AddClosedLeaseWithBNotChargedFromFebAsync(Seed seed)
    {
        var lease = await AddLeaseAsync(
            seed, LeaseStatus.Terminated, seed.A, seed.B, terminationDate: LeaseStart.AddDays(40), notChargedSpaceIds: []);
        var areaB = await _context.LeaseAreas.SingleAsync(area => area.LeaseId == lease.Id && area.SpaceId == seed.B.Id);
        _context.SozlesmeTarifeler.Add(new LeaseRate
        {
            LeaseId = lease.Id,
            LeaseAreaId = areaB.Id,
            ChargeTypeId = seed.TypeId,
            EffectiveFrom = LeaseStart.AddMonths(1),
            TenantCategoryId = seed.Tenant.TenantCategoryId,
            Source = LeaseRateSource.NotCharged,
            FrozenAt = LeaseStart
        });
        await _context.SaveChangesAsync();
        return lease;
    }

    private async Task AddLineItemWithDetailsAsync(Seed seed, Lease lease, decimal total, decimal paid)
    {
        var charge = new Charge
        {
            ChargeNo = $"K35-{Guid.NewGuid():N}"[..20],
            TenantId = seed.Tenant.Id,
            LeaseId = lease.Id,
            PeriodStart = LeaseStart,
            PeriodEnd = LeaseStart.AddDays(29),
            DueDate = LeaseStart.AddDays(35),
            ExpectedAmount = total,
            TotalAmount = total,
            PaidAmount = paid,
            Status = paid >= total ? ChargeStatus.Paid : ChargeStatus.PartiallyPaid
        };
        _context.Charges.Add(charge);
        await _context.SaveChangesAsync();
        var item = new ChargeLineItem
        {
            ChargeId = charge.Id,
            ChargeTypeId = seed.TypeId,
            Description = "K35 kalemi",
            Amount = total,
            TotalAmount = total,
            PaidAmount = paid
        };
        _context.ChargeLineItems.Add(item);
        await _context.SaveChangesAsync();
        var areas = await _context.LeaseAreas.Where(area => area.LeaseId == lease.Id).ToListAsync();
        foreach (var area in areas)
            _context.Set<ChargeLineItemDetail>().Add(new ChargeLineItemDetail
            {
                ChargeLineItemId = item.Id,
                LeaseAreaId = area.Id,
                CalculationMethod = CalculationMethod.Fixed,
                UnitValue = total / areas.Count,
                Multiplier = 1m,
                KdvRate = 0m,
                Amount = total / areas.Count,
                KdvAmount = 0m
            });
        await _context.SaveChangesAsync();
    }

    private async Task AddRoutingAsync(int chargeTypeId, Space? space, int storeId)
    {
        _context.PaymentStoreRoutings.Add(new PaymentStoreRouting
        {
            ChargeTypeId = chargeTypeId,
            SpaceId = space?.Id,
            StoreId = storeId,
            IsActive = true
        });
        await _context.SaveChangesAsync();
    }

    private static Store CreateStore(string suffix)
    {
        var store = new Store { Name = Unique($"Mağaza {suffix}"), Code = Unique($"K35-{suffix}"), IsActive = true };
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

    private sealed record Seed(
        int TypeId,
        int StoreX,
        int StoreY,
        int StoreZ,
        Tenant Tenant,
        Space A,
        Space B,
        Space OtherRoot)
    {
        public string TenantName => Tenant.Name;
    }
}
