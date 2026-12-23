using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Pricing;
using KiraTakip.Services.Reservations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.ManualCharge;
using KiraTakip.Models.Dtos.Reservation;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class ChargeArchitectureTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public ChargeArchitectureTests(DatabaseFixture fixture)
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

    // ── Yardımcılar ──────────────────────────────────────────────────────────

    private ManualChargeService CreateManuelBorcService(PermissionScopeContext? scopeContext = null)
    {
        return new ManualChargeService(new ChargeRepository(_ctx),
                                       new LeaseRepository(_ctx, TestBusinessClock.Create()),
                                       new ChargeTypeRepository(_ctx),
                                       new SpaceRepository(_ctx, TestBusinessClock.Create()),
                                       new TenantRepository(_ctx, TestBusinessClock.Create()),
                                       scopeContext ?? TestScopes.Global(),
                                       new SpaceLockRepository(_ctx),
                                       new UnitOfWork(_ctx));
    }

    private ChargeGenerationService CreateUretimService()
    {
        var leaseRepository = new LeaseRepository(_ctx, TestBusinessClock.Create());
        return new ChargeGenerationService(new ChargeRepository(_ctx),
                                           new ChargeTypeRepository(_ctx),
                                           new UnitOfWork(_ctx),
                                           new RateResolverService(
                                               new LeaseRateRepository(_ctx),
                                               new SpaceRateResolver(
                                                   new SpaceRepository(_ctx, TestBusinessClock.Create()),
                                                   new SpaceRateRepository(_ctx),
                                                   new RateScheduleRepository(_ctx)),
                                               leaseRepository,
                                               new TenantRepository(_ctx, TestBusinessClock.Create())),
                                           leaseRepository,
                                           new LeaseRateRepository(_ctx),
                                           new SpaceRepository(_ctx, TestBusinessClock.Create()),
                                           new TenantRepository(_ctx, TestBusinessClock.Create()),
                                           TestScopes.Global(), TestBusinessClock.Create(), new ChargeLineItemRepository(_ctx), new TestOperationalPolicyProvider());
    }

    private ReservationService CreateReservationService()
    {
        return new ReservationService(new ReservationRepository(_ctx),
                                      new ReservationRateOverrideRepository(_ctx),
                                      new ChargeRepository(_ctx),
                                      new ChargeTypeRepository(_ctx),
                                      new TenantRepository(_ctx, TestBusinessClock.Create()),
                                      ReservationBusinessRulesTestFactory.Create(),
                                      TestScopes.Global(),
                                      new TestUserContext(),
                                      new TestCurrentUserPermissions(),
                                      new UnitOfWork(_ctx),
                                      new KiraTakip.Infrastructure.Persistence.EfCoreConcurrencyViolationDetector(),
                                      new KiraTakip.Repositories.Spaces.SpaceLockRepository(_ctx));
    }

    private sealed class TestUserContext : ICurrentUserContext
    {
        public string? UserId => "test-user";
        public UserType? UserType => KiraTakip.Models.Enums.UserType.Internal;
        public int? TenantId => null;
        public bool IsKiraciUser => false;
        public bool IsSuperAdmin => false;
    }

    private async Task<Lease> AddLeaseAsync(Space space, Tenant tenant, DateTime start, DateTime end)
    {
        var lease = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            StartDate = start,
            EndDate = end
        };
        _ctx.Leases.Add(lease);
        await _ctx.SaveChangesAsync();

        _ctx.LeaseAreas.Add(new LeaseArea
        {
            LeaseId = lease.Id,
            SpaceId = space.Id,
            RentedArea = space.Area,
            SnapshotCode = space.Code,
            SnapshotName = space.Name,
            SnapshotPath = space.Path,
            SnapshotArea = space.Area
        });
        await _ctx.SaveChangesAsync();
        return lease;
    }

    private async Task<ChargeType> AddManualChargeTypeAsync(string uid)
    {
        var manualChargeType = new ChargeType
        {
            Name = $"Manuel_{uid}",
            Code = $"MN_{uid}",
            Behavior = ChargeTypeBehavior.UserManual
        };
        _ctx.ChargeTypes.Add(manualChargeType);
        await _ctx.SaveChangesAsync();
        return manualChargeType;
    }

    private async Task<(Space, Tenant, ChargeType)> SeedTemelAsync()
    {
        var uid = Guid.NewGuid().ToString("N")[..8];

        var borcTipi = new ChargeType { Name = $"Kira_{uid}", Code = $"KR_{uid}", Behavior = ChargeTypeBehavior.MonthlyFixed };
        _ctx.ChargeTypes.Add(borcTipi);

        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), Name = $"Kiraci_{uid}" };
        _ctx.Tenants.Add(tenant);

        await _ctx.SaveChangesAsync();

        var space = await SpaceTestSeed.AddRootAsync(_ctx, $"Ofis_{uid}", 50);

        return (space, tenant, borcTipi);
    }

    // ── Test 1: Sözleşme tahakkuku AlanId invariantı ─────────────────────────

    [Fact]
    public async Task SozlesmeTahakkuku_AlanTutulmaz_DetayAlaniSozlesmeAlaniDir()
    {
        var (space, tenant, borcTipi) = await SeedTemelAsync();
        var kategori = new Category { Type = CategoryType.Tenant, Name = "Kat", Code = $"KT_{Guid.NewGuid():N}"[..20] };
        _ctx.Kategoriler.Add(kategori);
        await _ctx.SaveChangesAsync();

        await SpaceTestSeed.AddRateAsync(_ctx, space, kategori.Id, borcTipi.Id, 3000);
        tenant.TenantCategoryId = kategori.Id;
        await _ctx.SaveChangesAsync();

        var lease = await AddLeaseAsync(space, tenant, new DateTime(2026, 1, 1), new DateTime(2026, 3, 31));
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);

        await CreateUretimService().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));

        var tahakkuklar = await _ctx.Charges
            .Include(t => t.LineItems).ThenInclude(k => k.Details)
            .Where(t => t.LeaseId == lease.Id)
            .ToListAsync();
        var sozlesmeAlanId = await _ctx.LeaseAreas
            .Where(a => a.LeaseId == lease.Id && a.SpaceId == space.Id)
            .Select(a => a.Id)
            .SingleAsync();

        Assert.NotEmpty(tahakkuklar);
        Assert.All(tahakkuklar, t =>
        {
            Assert.Null(t.SpaceId);
            Assert.All(t.LineItems.SelectMany(k => k.Details), d => Assert.Equal(sozlesmeAlanId, d.LeaseAreaId));
            Assert.Equal(tenant.Id, t.TenantId);
            Assert.Equal(ChargeSourceType.Lease, t.SourceType);
            Assert.Null(t.ReservationId);
        });
    }

    // ── Test 2: Manuel borç sözleşmesiz, AlanId zorunlu ─────────────────────

    [Fact]
    public async Task ManuelBorc_SozlesmeSiz_AlanIdIleOlusturulabilir()
    {
        var (space, tenant, _) = await SeedTemelAsync();
        var manuelBorcTipi = await AddManualChargeTypeAsync(Guid.NewGuid().ToString("N")[..8]);

        var input = new CreateManualChargeInput(
            tenant.Id, null, space.Id, manuelBorcTipi.Id, "Test manuel borç",
            1500m, false, 0m, new DateTime(2026, 2, 1), null);

        await CreateManuelBorcService().CreateAsync(input);

        var charge = await _ctx.Charges.FirstOrDefaultAsync(c => c.TenantId == tenant.Id && c.SpaceId == space.Id);
        Assert.NotNull(charge);
        Assert.Equal(space.Id, charge.SpaceId);
        Assert.Equal(tenant.Id, charge.TenantId);
        Assert.Equal(ChargeSourceType.Manual, charge.SourceType);
        Assert.Null(charge.LeaseId);
    }

    // ── Test 3: Manuel borç farklı kiracı → hata ─────────────────────────────

    [Fact]
    public async Task ManuelBorc_FarkliKiraci_HataVerir()
    {
        var (space, kiraci1, _) = await SeedTemelAsync();
        var uid = Guid.NewGuid().ToString("N")[..8];

        var kiraci2 = new Tenant { TenantCategory = TestTenantCategory.New(), Name = $"Kiraci2_{uid}", TenantNo = uid };
        _ctx.Tenants.Add(kiraci2);
        await _ctx.SaveChangesAsync();

        var manuelBorcTipi = await AddManualChargeTypeAsync(uid);
        var lease = await AddLeaseAsync(space, kiraci1, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));

        var input = new CreateManualChargeInput(
            kiraci2.Id, lease.Id, space.Id, manuelBorcTipi.Id, "Test manuel borç",
            500m, false, 0m, new DateTime(2026, 2, 1), null);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateManuelBorcService().CreateAsync(input));

        Assert.Equal("MANUAL_CHARGE_LEASE_TENANT_MISMATCH", exception.Code);
    }

    [Fact]
    public async Task ManuelBorc_SozlesmeAlaniylaEslesmeyenAlan_HataVerir()
    {
        var (leaseSpace, tenant, _) = await SeedTemelAsync();
        var uid = Guid.NewGuid().ToString("N")[..8];
        var otherSpace = await SpaceTestSeed.AddRootAsync(_ctx, $"DigerOfis_{uid}", 25);
        var manualChargeType = await AddManualChargeTypeAsync(uid);
        var lease = await AddLeaseAsync(leaseSpace, tenant, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));

        var input = new CreateManualChargeInput(
            tenant.Id, lease.Id, otherSpace.Id, manualChargeType.Id, "Test manuel borç",
            500m, false, 0m, new DateTime(2026, 2, 1), null);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateManuelBorcService().CreateAsync(input));

        Assert.Equal("MANUAL_CHARGE_LEASE_SPACE_MISMATCH", exception.Code);
    }

    [Fact]
    public async Task ManuelBorc_YetkisizAlandaOlusturulamaz()
    {
        var (space, tenant, _) = await SeedTemelAsync();
        var uid = Guid.NewGuid().ToString("N")[..8];
        var otherSpace = await SpaceTestSeed.AddRootAsync(_ctx, $"YetkiliOfis_{uid}", 25);
        var manualChargeType = await AddManualChargeTypeAsync(uid);

        var input = new CreateManualChargeInput(
            tenant.Id, null, space.Id, manualChargeType.Id, "Test manuel borç",
            500m, false, 0m, new DateTime(2026, 2, 1), null);

        var exception = await Assert.ThrowsAsync<BusinessException>(
            () => CreateManuelBorcService(TestScopes.For(otherSpace.Path)).CreateAsync(input));

        Assert.Equal("MANUAL_CHARGE_SPACE_FORBIDDEN", exception.Code);
    }

    [Fact]
    public async Task ManuelBorc_YetkisizKapsamdanIptalEdilemez()
    {
        var (space, tenant, _) = await SeedTemelAsync();
        var uid = Guid.NewGuid().ToString("N")[..8];
        var otherSpace = await SpaceTestSeed.AddRootAsync(_ctx, $"YetkiliOfis_{uid}", 25);
        var manualChargeType = await AddManualChargeTypeAsync(uid);

        await CreateManuelBorcService().CreateAsync(new CreateManualChargeInput(
            tenant.Id, null, space.Id, manualChargeType.Id, "Test manuel borç",
            500m, false, 0m, new DateTime(2026, 2, 1), null));

        var createdCharge = await _ctx.Charges.FirstAsync(c => c.TenantId == tenant.Id && c.SpaceId == space.Id);
        var chargeId = createdCharge.Id;

        var exception = await Assert.ThrowsAsync<BusinessException>(
            () => CreateManuelBorcService(TestScopes.For(otherSpace.Path)).CancelAsync(
                new CancelManualChargeInput(chargeId, "Test iptal nedeni")));

        Assert.Equal("MANUAL_CHARGE_NOT_FOUND", exception.Code);
    }

    // ── Test 4: Reservation tahakkuku AlanId + ReservationId invariantı ──────

    [Fact]
    public async Task RezervasyonTahakkuku_AlanId_VeRezervasyonId_SetEdilir()
    {
        var uid = Guid.NewGuid().ToString("N")[..8];

        var rezBorcTipi = new ChargeType
        {
            Name = $"Toplanti_{uid}",
            Code = $"TP_{uid}",
            Behavior = ChargeTypeBehavior.ReservationSpecific,
            IsSystem = true
        };
        _ctx.ChargeTypes.Add(rezBorcTipi);

        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), Name = $"KiraciRez_{uid}" };
        _ctx.Tenants.Add(tenant);
        await _ctx.SaveChangesAsync();

        var space = await SpaceTestSeed.AddRootAsync(_ctx, $"Salon101_{uid}", 80);
        space.Usage = SpaceUsage.Reservable;
        await _ctx.SaveChangesAsync();

        var baslangic = new DateTime(2026, 3, 1, 10, 0, 0);
        var bitis = new DateTime(2026, 3, 1, 12, 0, 0);
        var reservation = new Reservation
        {
            ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
            SpaceId = space.Id,
            ChargeTypeId = rezBorcTipi.Id,
            TenantId = tenant.Id,
            StartDate = baslangic,
            EndDate = bitis,
            TotalDurationMinutes = 120,
            FreeDurationMinutes = 0,
            PaidDurationMinutes = 120,
            UnitRate = 250m,
            RateAmount = 500m,
            TotalAmount = 500m,
            Status = ReservationStatus.Confirmed
        };
        _ctx.Reservations.Add(reservation);
        await _ctx.SaveChangesAsync();

        var chargeId = await CreateReservationService().TransferToChargeAsync(
            new TransferReservationToChargeInput(reservation.Id));

        var charge = await _ctx.Charges.FindAsync(chargeId);
        Assert.NotNull(charge);
        Assert.Equal(space.Id, charge.SpaceId);
        Assert.Equal(tenant.Id, charge.TenantId);
        Assert.Equal(reservation.Id, charge.ReservationId);
        Assert.Equal(ChargeSourceType.Reservation, charge.SourceType);
        Assert.Null(charge.LeaseId);
    }

    // ── Test 5: Kapsam filtresi — yetkili alan yolu ───────────────────────────

    [Fact]
    public async Task ScopeFiltresi_YetkiliAlanYolu_DogruFiltreler()
    {
        var uid = Guid.NewGuid().ToString("N")[..8];

        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), Name = $"ScopeKiraci_{uid}" };
        _ctx.Tenants.Add(tenant);
        await _ctx.SaveChangesAsync();

        var root = await SpaceTestSeed.AddRootAsync(_ctx, $"Scope_Plaza_{uid}", 100);
        var birim1 = await SpaceTestSeed.AddChildAsync(_ctx, root, $"Birim1_{uid}", 30);
        var birim2 = await SpaceTestSeed.AddChildAsync(_ctx, root, $"Birim2_{uid}", 40);

        var t1 = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            SpaceId = birim1.Id,
            PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 1, 31),
            DueDate = new DateTime(2026, 1, 31),
            ExpectedAmount = 1000,
            TotalAmount = 1000,
            SourceType = ChargeSourceType.Lease,
            Status = ChargeStatus.Pending
        };
        var t2 = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            SpaceId = birim2.Id,
            PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 1, 31),
            DueDate = new DateTime(2026, 1, 31),
            ExpectedAmount = 2000,
            TotalAmount = 2000,
            SourceType = ChargeSourceType.Lease,
            Status = ChargeStatus.Pending
        };
        _ctx.Charges.AddRange(t1, t2);
        await _ctx.SaveChangesAsync();

        var repo = new ChargeRepository(_ctx);
        var sonuclar = await repo.GetListAsync(null, new SpaceAccessScope(false, [birim1.Path]));

        Assert.NotEmpty(sonuclar);
        Assert.All(sonuclar.Where(s => s.Id == t1.Id || s.Id == t2.Id), s =>
            Assert.Equal(birim1.Id, s.SpaceId));
        Assert.DoesNotContain(sonuclar, s => s.Id == t2.Id);
        Assert.Contains(sonuclar, s => s.Id == t1.Id);
    }
}
