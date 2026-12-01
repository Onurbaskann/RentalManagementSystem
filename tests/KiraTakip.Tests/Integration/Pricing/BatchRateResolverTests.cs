using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

// PropertyService.GetDetailsAsync'teki N+1 düzeltmesi (bkz. StatisticsService.GetMonthlyAmountsAsync)
// için eklenen BatchRateResolver'ın, mevcut tekil RateResolverService ile BİREBİR aynı sonucu
// ürettiğini doğrular — 4 precedence kademesi (sözleşme/birim/taşınmaz/genel tarife) + kiracı
// kategorisi olmayan kenar durumu.
[Collection("Database collection")]
public class BatchRateResolverTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public BatchRateResolverTests(DatabaseFixture fixture)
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
    public async Task ResolveManyAsync_ShouldMatchSingleResolverAcrossAllPrecedenceLevels()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var category = new Category { Type = CategoryType.Tenant, Name = $"Batch Rate Kategori {suffix}", Code = $"BRC_{suffix}" };
        // Ayrı kategori: L4'ün taşınmaz/birim override'ı olan kategoriyle (L3'ün) paylaşılmaması için —
        // aksi halde L3 için eklenen PropertyRateOverride, aynı kategoriyi kullanan L4'ü de "gölgeler"
        // (PropertyRateOverride sözleşme değil kategori bazlı çalışır) ve genel tarife kademesine hiç inilmez.
        var scheduleOnlyCategory = new Category { Type = CategoryType.Tenant, Name = $"Batch Rate Genel Tarife Kategori {suffix}", Code = $"BRCS_{suffix}" };
        var chargeType = new ChargeType
        {
            Name = $"Batch Rate Borç Tipi {suffix}",
            Code = $"BRCT_{suffix}",
            IsActive = true,
            Behavior = ChargeTypeBehavior.MonthlyFixed
        };

        _context.AddRange(category, scheduleOnlyCategory, chargeType);
        await _context.SaveChangesAsync();

        var property = await SpaceTestSeed.AddRootAsync(_context, $"Batch Rate Taşınmaz {suffix}");
        var units = new List<Space>();
        for (var i = 1; i <= 5; i++)
            units.Add(await SpaceTestSeed.AddChildAsync(_context, property, $"Batch Rate Birim {i} {suffix}", 10m));

        var tenantsWithCategory = Enumerable.Range(1, 4)
            .Select(i => new Tenant
            {
                TenantNo = $"BR{i}-{suffix}",
                Name = $"Batch Rate Kiracı {i} {suffix}",
                TenantCategoryId = i == 4 ? scheduleOnlyCategory.Id : category.Id
            })
            .ToList();
        _context.Tenants.AddRange(tenantsWithCategory);
        await _context.SaveChangesAsync();

        var leases = new List<Lease>
        {
            CreateLease(tenantsWithCategory[0].Id, suffix), // L1 — sözleşme override
            CreateLease(tenantsWithCategory[1].Id, suffix), // L2 — alanın kendi tarifesi
            CreateLease(tenantsWithCategory[2].Id, suffix), // L3 — üst alan tarifesi
            CreateLease(tenantsWithCategory[3].Id, suffix)  // L4 — genel tarife (yıl fallback)
        };
        _context.Leases.AddRange(leases);
        await _context.SaveChangesAsync();

        var leaseSpaceIds = new Dictionary<int, int>();
        for (var i = 0; i < leases.Count; i++)
        {
            _context.LeaseAreas.Add(new LeaseArea
            {
                LeaseId = leases[i].Id,
                SpaceId = units[i].Id,
                RentedArea = units[i].Area,
                SnapshotPath = units[i].Path
            });
            leaseSpaceIds[leases[i].Id] = units[i].Id;
        }
        await _context.SaveChangesAsync();

        _context.SozlesmeTarifeler.Add(new LeaseRateOverride
        {
            LeaseId = leases[0].Id, ChargeTypeId = chargeType.Id,
            CalculationMethod = CalculationMethod.Fixed, UnitValue = 100m
        });
        await SpaceTestSeed.AddRateAsync(_context, units[1], category.Id, chargeType.Id, 200m);
        await SpaceTestSeed.AddRateAsync(_context, property, category.Id, chargeType.Id, 300m);
        _context.GenelTarifeler.Add(new RateSchedule
        {
            TenantCategoryId = scheduleOnlyCategory.Id, ChargeTypeId = chargeType.Id, Year = 2020,
            CalculationMethod = CalculationMethod.Fixed, UnitValue = 400m
        });
        await _context.SaveChangesAsync();

        var leaseRateRepo = new LeaseRateOverrideRepository(_context);
        var spaceRepo = new SpaceRepository(_context, TestBusinessClock.Create());
        var spaceRateRepo = new SpaceRateRepository(_context);
        var rateScheduleRepo = new RateScheduleRepository(_context);
        var leaseRepo = new LeaseRepository(_context, TestBusinessClock.Create());

        var singleResolver = new RateResolverService(
            leaseRateRepo,
            new SpaceRateResolver(spaceRepo, spaceRateRepo, rateScheduleRepo),
            leaseRepo, new TenantRepository(_context, TestBusinessClock.Create()));
        IBatchRateResolver batchResolver = new BatchRateResolver(
            leaseRateRepo, spaceRepo, spaceRateRepo, rateScheduleRepo, leaseRepo);

        var today = DateTime.Today;
        var requests = leases
            .Select(lease => new RateResolutionRequest(lease.Id, lease.TenantId, leaseSpaceIds[lease.Id], chargeType.Id, today))
            .ToList();

        var batchResults = await batchResolver.ResolveManyAsync(requests);

        foreach (var lease in leases)
        {
            var expected = await singleResolver.ResolveAsync(lease.Id, lease.TenantId, leaseSpaceIds[lease.Id], chargeType.Id, today);
            var actualFound = batchResults.TryGetValue((lease.Id, chargeType.Id), out var actual);

            Assert.True(actualFound, $"Lease {lease.Id} için batch sonucu yok.");
            if (expected == null)
            {
                Assert.Null(actual);
            }
            else
            {
                Assert.NotNull(actual);
                Assert.Equal(expected.CalculationMethod, actual!.CalculationMethod);
                Assert.Equal(expected.UnitValue, actual.UnitValue);
                Assert.Equal(expected.KdvRate, actual.KdvRate);
                Assert.Equal(expected.SourceType, actual.SourceType);
            }
        }

        // Beklenen kademeler açıkça de doğrulanır (yalnız "eşleşme" değil, "doğru kademe" de garanti edilir).
        Assert.Equal(100m, batchResults[(leases[0].Id, chargeType.Id)]!.UnitValue);
        Assert.Equal(LineItemSourceType.LeaseRateOverride, batchResults[(leases[0].Id, chargeType.Id)]!.SourceType);

        Assert.Equal(200m, batchResults[(leases[1].Id, chargeType.Id)]!.UnitValue);
        Assert.Equal(LineItemSourceType.SpaceRate, batchResults[(leases[1].Id, chargeType.Id)]!.SourceType);

        Assert.Equal(300m, batchResults[(leases[2].Id, chargeType.Id)]!.UnitValue);
        Assert.Equal(LineItemSourceType.SpaceRate, batchResults[(leases[2].Id, chargeType.Id)]!.SourceType);

        Assert.Equal(400m, batchResults[(leases[3].Id, chargeType.Id)]!.UnitValue);
        Assert.Equal(LineItemSourceType.RateSchedule, batchResults[(leases[3].Id, chargeType.Id)]!.SourceType);

    }

    private static Lease CreateLease(int tenantId, string suffix)
        => new()
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenantId,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = LeaseStatus.Ended,
            IsRentFree = false
        };
}
