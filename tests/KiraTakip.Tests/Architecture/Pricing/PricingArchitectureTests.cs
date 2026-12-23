using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using KiraTakip.Models.Dtos.Lease;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class PricingArchitectureTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public PricingArchitectureTests(DatabaseFixture fixture)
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

    private RateResolverService CreateResolver()
    {
        return new RateResolverService(new LeaseRateRepository(_ctx),
                                       new SpaceRateResolver(
                                           new SpaceRepository(_ctx, TestBusinessClock.Create()),
                                           new SpaceRateRepository(_ctx),
                                           new RateScheduleRepository(_ctx)),
                                       new LeaseRepository(_ctx, TestBusinessClock.Create()),
                                       new TenantRepository(_ctx, TestBusinessClock.Create()));
    }

    private ChargeGenerationService CreateProduction()
    {
        return new ChargeGenerationService(new ChargeRepository(_ctx),
                                           new ChargeTypeRepository(_ctx),
                                           new UnitOfWork(_ctx),
                                           CreateResolver(),
                                           new LeaseRepository(_ctx, TestBusinessClock.Create()),
                                           new LeaseRateRepository(_ctx),
                                           new SpaceRepository(_ctx, TestBusinessClock.Create()),
                                           new TenantRepository(_ctx, TestBusinessClock.Create()),
                                           TestScopes.Global(), TestBusinessClock.Create(), new ChargeLineItemRepository(_ctx), new TestOperationalPolicyProvider());
    }

    private record SeedData(
        Category KategoriA,
        Space Parent,
        Space Space,
        Tenant Tenant,
        ChargeType OrtakGider);

    private async Task<SeedData> SeedAsync()
    {
        // ChargeType Id=1(KIRA), 2(DEPOZITO), 3(DIGER) zaten HasData ile mevcut.
        var uid = Guid.NewGuid().ToString("N")[..8];
        var ortakGider = new ChargeType { Name = "Ortak Gider", Code = $"ORTAK_{uid}", Behavior = ChargeTypeBehavior.MonthlyFixed };
        _ctx.ChargeTypes.Add(ortakGider);

        var kategoriA = new Category { Type = CategoryType.Tenant, Name = "Kategori A", Code = $"KATA_{uid}" };
        _ctx.Kategoriler.Add(kategoriA);

        await _ctx.SaveChangesAsync();

        var parent = await SpaceTestSeed.AddRootAsync(_ctx, "Test Plaza", 1000);
        var space = await SpaceTestSeed.AddChildAsync(_ctx, parent, "Ofis 101", 100);

        var tenant = new Tenant { Name = "Test Kiracı A.Ş.", TenantCategoryId = kategoriA.Id };
        _ctx.Tenants.Add(tenant);

        await _ctx.SaveChangesAsync();

        return new SeedData(kategoriA, parent, space, tenant, ortakGider);
    }

    private async Task<Lease> AddLeaseAsync(SeedData seed, DateTime start, DateTime end)
    {
        var lease = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = seed.Tenant.Id,
            StartDate = start,
            EndDate = end
        };
        _ctx.Leases.Add(lease);
        await _ctx.SaveChangesAsync();

        _ctx.LeaseAreas.Add(new LeaseArea
        {
            LeaseId = lease.Id,
            SpaceId = seed.Space.Id,
            RentedArea = seed.Space.Area,
            SnapshotCode = seed.Space.Code,
            SnapshotName = seed.Space.Name,
            SnapshotPath = seed.Space.Path,
            SnapshotArea = seed.Space.Area
        });
        await _ctx.SaveChangesAsync();
        return lease;
    }

    [Fact]
    public async Task SmokeTest_Matrix_And_12MonthProduction()
    {
        var seed = await SeedAsync();

        await SpaceTestSeed.AddRateAsync(_ctx, seed.Parent, seed.KategoriA.Id, 1, 5000, CalculationMethod.Fixed, 20);
        await SpaceTestSeed.AddRateAsync(_ctx, seed.Parent, seed.KategoriA.Id, seed.OrtakGider.Id, 5, CalculationMethod.M2, 20);

        var s = await AddLeaseAsync(seed, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        await LeaseRateFreezing.FreezeAsync(_ctx, s.Id);

        await CreateProduction().GenerateForLeaseAsync(new GenerateLeaseChargesInput(s.Id));

        var tahakkuklar = await _ctx.Charges.Include(t => t.LineItems)
            .Where(t => t.LeaseId == s.Id).ToListAsync();
        Assert.Equal(12, tahakkuklar.Count);

        foreach (var t in tahakkuklar)
        {
            Assert.Contains(t.LineItems, k => k.ChargeTypeId == 1 && k.Amount == 5000);
            Assert.Contains(t.LineItems, k => k.ChargeTypeId == seed.OrtakGider.Id && k.Amount == 500);
            Assert.DoesNotContain(t.LineItems, k => k.ChargeTypeId == 3);
        }
    }

    [Fact]
    public async Task ZeroValueTest_ShouldRender_ZeroAmountKalem()
    {
        var seed = await SeedAsync();

        await SpaceTestSeed.AddRateAsync(_ctx, seed.Parent, seed.KategoriA.Id, 1, 0, CalculationMethod.Fixed, 20);

        var s = await AddLeaseAsync(seed, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));
        _ctx.SozlesmeTarifeler.Add(await SpaceTestSeed.CreateLeaseRateAsync(_ctx, s.Id, 1, 0, CalculationMethod.Fixed, 20));
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, s.Id);

        await CreateProduction().GenerateForLeaseAsync(new GenerateLeaseChargesInput(s.Id));

        var kalem = await _ctx.Charges
            .Where(t => t.LeaseId == s.Id)
            .SelectMany(t => t.LineItems)
            .FirstOrDefaultAsync(k => k.ChargeTypeId == 1);
        Assert.NotNull(kalem);
        Assert.Equal(0, kalem.Amount);
    }

    [Fact]
    public async Task OverrideTest_ShouldPrefer_SozlesmeRate()
    {
        var seed = await SeedAsync();

        await SpaceTestSeed.AddRateAsync(_ctx, seed.Parent, seed.KategoriA.Id, 1, 5000, CalculationMethod.Fixed, 20);

        var s = await AddLeaseAsync(seed, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        _ctx.SozlesmeTarifeler.Add(await SpaceTestSeed.CreateLeaseRateAsync(_ctx, s.Id, 1, 6000, CalculationMethod.Fixed, 20));
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, s.Id);

        await CreateProduction().GenerateForLeaseAsync(new GenerateLeaseChargesInput(s.Id));

        var kalem = await _ctx.Charges
            .Where(t => t.LeaseId == s.Id)
            .SelectMany(t => t.LineItems)
            .FirstOrDefaultAsync(k => k.ChargeTypeId == 1);
        Assert.Equal(6000, kalem!.Amount);
    }

    [Fact]
    public async Task Depozito_ShouldBeOnly_InFirstMonth()
    {
        var seed = await SeedAsync();

        var s = await AddLeaseAsync(seed, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28));

        _ctx.SozlesmeTarifeler.Add(await SpaceTestSeed.CreateLeaseRateAsync(_ctx, s.Id, 2, 10000, CalculationMethod.Fixed, 0));
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, s.Id);

        await CreateProduction().GenerateForLeaseAsync(new GenerateLeaseChargesInput(s.Id));

        var t1 = await _ctx.Charges.Include(x => x.LineItems)
            .FirstOrDefaultAsync(t => t.PeriodStart == new DateTime(2026, 1, 1) && t.LeaseId == s.Id);
        var t2 = await _ctx.Charges.Include(x => x.LineItems)
            .FirstOrDefaultAsync(t => t.PeriodStart == new DateTime(2026, 2, 1) && t.LeaseId == s.Id);

        Assert.Contains(t1!.LineItems, k => k.ChargeTypeId == 2);
        Assert.DoesNotContain(t2!.LineItems, k => k.ChargeTypeId == 2);
    }

    [Fact]
    public async Task ResolverPriorityTest_ShouldFollow_DefinedOrder()
    {
        var seed = await SeedAsync();
        var resolver = CreateResolver();

        _ctx.GenelTarifeler.Add(new RateSchedule
        {
            Year = 2026,
            TenantCategoryId = seed.KategoriA.Id,
            ChargeTypeId = 1,
            UnitValue = 1000
        });
        await _ctx.SaveChangesAsync();
        await SpaceTestSeed.AddRateAsync(_ctx, seed.Parent, seed.KategoriA.Id, 1, 2000);
        await SpaceTestSeed.AddRateAsync(_ctx, seed.Space, seed.KategoriA.Id, 1, 3000);

        var s = await AddLeaseAsync(seed, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));

        _ctx.SozlesmeTarifeler.Add(await SpaceTestSeed.CreateLeaseRateAsync(_ctx, s.Id, 1, 4000));

        await _ctx.SaveChangesAsync();

        var donem = new DateTime(2026, 1, 1);

        // 1. SozlesmeRate (4000)
        var res1 = await resolver.ResolveAsync(new ResolveRateInput(s.Id, seed.Tenant.Id, seed.Space.Id, 1, donem));
        Assert.Equal(4000, res1!.UnitValue);

        // 2. Alan tarifesi (3000)
        _ctx.SozlesmeTarifeler.RemoveRange(_ctx.SozlesmeTarifeler.Where(t => t.LeaseId == s.Id));
        await _ctx.SaveChangesAsync();
        var res2 = await resolver.ResolveAsync(new ResolveRateInput(s.Id, seed.Tenant.Id, seed.Space.Id, 1, donem));
        Assert.Equal(3000, res2!.UnitValue);

        // 3. Üst alan tarifesi (2000)
        _ctx.SpaceRates.RemoveRange(_ctx.SpaceRates.Where(t => t.SpaceId == seed.Space.Id));
        await _ctx.SaveChangesAsync();
        var res3 = await resolver.ResolveAsync(new ResolveRateInput(s.Id, seed.Tenant.Id, seed.Space.Id, 1, donem));
        Assert.Equal(2000, res3!.UnitValue);

        // 4. GenelTarife (1000)
        _ctx.SpaceRates.RemoveRange(_ctx.SpaceRates.Where(t => t.SpaceId == seed.Parent.Id));
        await _ctx.SaveChangesAsync();
        var res4 = await resolver.ResolveAsync(new ResolveRateInput(s.Id, seed.Tenant.Id, seed.Space.Id, 1, donem));
        Assert.Equal(1000, res4!.UnitValue);
    }

    [Fact]
    public async Task YenidenUret_ShouldNotDelete_ManualTahakkuklar()
    {
        var seed = await SeedAsync();

        var s = await AddLeaseAsync(seed, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));
        await LeaseRateFreezing.FreezeAsync(_ctx, s.Id);

        var production = CreateProduction();
        await production.GenerateForLeaseAsync(new GenerateLeaseChargesInput(s.Id));

        var manuelT = new Charge
        {
            LeaseId = s.Id,
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = seed.Tenant.Id,
            SpaceId = seed.Space.Id,
            PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 1, 31),
            SourceType = ChargeSourceType.Manual,
            Status = ChargeStatus.Pending,
            ExpectedAmount = 100
        };
        _ctx.Charges.Add(manuelT);
        await _ctx.SaveChangesAsync();

        await production.RegenerateAsync(new RegenerateLeaseChargesInput(s.Id, new DateTime(2026, 1, 1), string.Empty));

        var allTahakkuklar = await _ctx.Charges
            .Where(t => t.LeaseId == s.Id).ToListAsync();
        Assert.Contains(allTahakkuklar, t => t.SourceType == ChargeSourceType.Manual);
        Assert.Contains(allTahakkuklar, t => t.SourceType == ChargeSourceType.Lease);
    }
}

internal class DummyHttpContextAccessor : Microsoft.AspNetCore.Http.IHttpContextAccessor
{
    public Microsoft.AspNetCore.Http.HttpContext? HttpContext { get; set; }
}

internal class DummyCurrentUserContext : ICurrentUserContext
{
    public string? UserId => null;
    public UserType? UserType => null;
    public int? TenantId => null;
    public bool IsKiraciUser => false;
}
