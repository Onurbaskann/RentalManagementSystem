using KiraTakip.Data;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Report;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Payments;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Reporting;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

// F4 G3 (K33/K49/K56): gelir raporunun beş bloğu kapsamdaki alan payını gösterir; rapor fatura açma yetkisi aramaz.
[Collection("Database collection")]
public class RevenueShareReportTests : IDisposable
{
    private static readonly DateTime Today = new(2026, 3, 1);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public RevenueShareReportTests(DatabaseFixture fixture)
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
    public async Task ScopedUser_ShouldSeeOwnAreaShareInAllMonthlyBlocks()
    {
        var seed = await SeedAsync();
        await AddLeaseChargeAsync(seed, new DateTime(2026, 1, 1), [(seed.AreaA, 32000m, 0m), (seed.AreaB, 5000m, 0m)], paid: 20000m);
        await AddPaymentAsync(seed, seed.LastLine, 20000m, new DateTime(2026, 2, 10));

        var a = await RunAsync(seed.ScopeA, Input());
        var b = await RunAsync(seed.ScopeB, Input());

        var januaryA = Assert.Single(a.Rows, row => row.Month == 1);
        Assert.Equal(1, januaryA.ChargeCount);
        Assert.Equal(32000m, januaryA.ExpectedAmount);
        Assert.Equal(17297.30m, januaryA.CollectedAmount);
        Assert.Equal(1, januaryA.CollectedPaymentCount);
        Assert.Equal(1, januaryA.OverdueChargeCount);
        Assert.Equal(14702.70m, januaryA.OverdueAmount);

        var januaryB = Assert.Single(b.Rows, row => row.Month == 1);
        Assert.Equal(5000m, januaryB.ExpectedAmount);
        Assert.Equal(2702.70m, januaryB.CollectedAmount);
        Assert.Equal(2297.30m, januaryB.OverdueAmount);

        // Ödeme yılı kırılımı ve nakit bazlı blok da pay üzerinden.
        Assert.Equal(1, Assert.Single(a.OdenenByPaymentYear, item => item.Year == 2026).Count);
        var cashA = Assert.Single(a.CashBasisByChargeYear, item => item.Year == 2026);
        Assert.Equal(17297.30m, cashA.Amount);
        Assert.Equal(1, cashA.Count);
    }

    [Fact]
    public async Task GlobalTotals_ShouldIncreaseByWholeLineAndEqualSumOfShares()
    {
        var seed = await SeedAsync();
        var before = await RunAsync(TestScopes.Global(), Input());

        await AddLeaseChargeAsync(seed, new DateTime(2026, 1, 1), [(seed.AreaA, 32000m, 0m), (seed.AreaB, 5000m, 0m)], paid: 20000m);
        await AddPaymentAsync(seed, seed.LastLine, 20000m, new DateTime(2026, 2, 10));

        var after = await RunAsync(TestScopes.Global(), Input());
        var a = await RunAsync(seed.ScopeA, Input());
        var b = await RunAsync(seed.ScopeB, Input());

        Assert.Equal(37000m, after.Rows.Sum(row => row.ExpectedAmount) - before.Rows.Sum(row => row.ExpectedAmount));
        Assert.Equal(20000m, after.Rows.Sum(row => row.CollectedAmount) - before.Rows.Sum(row => row.CollectedAmount));
        Assert.Equal(17000m, after.Rows.Sum(row => row.OverdueAmount) - before.Rows.Sum(row => row.OverdueAmount));
        Assert.Equal(
            after.Rows.Sum(row => row.CollectedAmount) - before.Rows.Sum(row => row.CollectedAmount),
            a.Rows.Sum(row => row.CollectedAmount) + b.Rows.Sum(row => row.CollectedAmount));
    }

    [Fact]
    public async Task VatExample_ShouldSplitByVatInclusiveAmount()
    {
        var seed = await SeedAsync();
        // A: 100 + %20 KDV = 120, B: 100 + %0 = 100; toplam 220, 110 ödeme -> A 60, B 50.
        await AddLeaseChargeAsync(seed, new DateTime(2026, 1, 1), [(seed.AreaA, 100m, 20m), (seed.AreaB, 100m, 0m)], paid: 110m);
        await AddPaymentAsync(seed, seed.LastLine, 110m, new DateTime(2026, 1, 20));

        var a = await RunAsync(seed.ScopeA, Input());
        var b = await RunAsync(seed.ScopeB, Input());

        var januaryA = Assert.Single(a.Rows, row => row.Month == 1);
        Assert.Equal(120m, januaryA.ExpectedAmount);
        Assert.Equal(60m, januaryA.CollectedAmount);
        Assert.Equal(60m, januaryA.OverdueAmount);
        var januaryB = Assert.Single(b.Rows, row => row.Month == 1);
        Assert.Equal(100m, januaryB.ExpectedAmount);
        Assert.Equal(50m, januaryB.CollectedAmount);
    }

    [Fact]
    public async Task LeaselessCharge_ShouldBelongWhollyToItsSingleSpace()
    {
        var seed = await SeedAsync();
        await AddSpaceChargeAsync(seed, seed.AreaA, 250m, new DateTime(2026, 1, 1), paid: 100m);
        await AddPaymentAsync(seed, seed.LastLine, 100m, new DateTime(2026, 1, 20));

        var a = await RunAsync(seed.ScopeA, Input());
        var b = await RunAsync(seed.ScopeB, Input());

        var januaryA = Assert.Single(a.Rows, row => row.Month == 1);
        Assert.Equal(250m, januaryA.ExpectedAmount);
        Assert.Equal(100m, januaryA.CollectedAmount);
        Assert.Equal(150m, januaryA.OverdueAmount);
        Assert.Equal(1, a.ManualChargeCount);
        Assert.DoesNotContain(b.Rows, row => row.Month == 1 && row.ChargeCount > 0);
    }

    [Fact]
    public async Task SpaceFilter_ShouldRestrictToSelectedSubtreeWithinScope()
    {
        var seed = await SeedAsync();
        await AddLeaseChargeAsync(seed, new DateTime(2026, 1, 1), [(seed.AreaA, 32000m, 0m), (seed.AreaB, 5000m, 0m)], paid: 20000m);
        await AddPaymentAsync(seed, seed.LastLine, 20000m, new DateTime(2026, 2, 10));
        var both = TestScopes.For(seed.RootA.Path, seed.RootB.Path);

        var unfiltered = await RunAsync(both, Input());
        var filteredToA = await RunAsync(both, Input(spaceId: seed.AreaA.Id));
        var filteredToRootB = await RunAsync(both, Input(spaceId: seed.RootB.Id));
        var outsideScope = await RunAsync(seed.ScopeA, Input(spaceId: seed.AreaB.Id));

        Assert.Equal(37000m, Assert.Single(unfiltered.Rows, row => row.Month == 1).ExpectedAmount);
        var januaryA = Assert.Single(filteredToA.Rows, row => row.Month == 1);
        Assert.Equal(32000m, januaryA.ExpectedAmount);
        Assert.Equal(17297.30m, januaryA.CollectedAmount);
        Assert.Equal(5000m, Assert.Single(filteredToRootB.Rows, row => row.Month == 1).ExpectedAmount);
        Assert.DoesNotContain(outsideScope.Rows, row => row.ChargeCount > 0);
        Assert.Equal(seed.AreaA.Id, filteredToA.SelectedSpaceId);
        Assert.Contains(filteredToA.Spaces, space => space.Id == seed.AreaA.Id);
        Assert.DoesNotContain(outsideScope.Spaces, space => space.Id == seed.AreaB.Id);
    }

    [Fact]
    public async Task SpaceOptions_ShouldIncludeInScopePassiveSpaceFlaggedInactiveAndExcludeOutOfScope()
    {
        var seed = await SeedAsync();
        seed.AreaA.IsActive = false;
        seed.AreaB.IsActive = false;
        await _context.SaveChangesAsync();

        var report = await RunAsync(seed.ScopeA, Input(spaceId: seed.AreaA.Id));

        var passive = Assert.Single(report.Spaces, space => space.Id == seed.AreaA.Id);
        Assert.False(passive.IsActive);
        Assert.Equal(seed.AreaA.Id, report.SelectedSpaceId);
        Assert.DoesNotContain(report.Spaces, space => space.Id == seed.AreaB.Id);
    }

    [Fact]
    public async Task DecemberDebtPaidInJanuary_ShouldAppearInNextYearCashBasisWithShare()
    {
        var seed = await SeedAsync();
        await AddLeaseChargeAsync(seed, new DateTime(2025, 12, 1), [(seed.AreaA, 32000m, 0m), (seed.AreaB, 5000m, 0m)], paid: 20000m);
        await AddPaymentAsync(seed, seed.LastLine, 20000m, new DateTime(2026, 1, 10));

        var report2026 = await RunAsync(seed.ScopeA, Input(2026));
        var report2025 = await RunAsync(seed.ScopeA, Input(2025));

        var cash = Assert.Single(report2026.CashBasisByChargeYear);
        Assert.Equal(2025, cash.Year);
        Assert.Equal(17297.30m, cash.Amount);
        Assert.Equal(1, cash.Count);
        Assert.Equal(1, Assert.Single(report2025.OdenenByPaymentYear, item => item.Year == 2026).Count);
        Assert.Equal(17297.30m, Assert.Single(report2025.Rows, row => row.Month == 12).CollectedAmount);
    }

    [Fact]
    public async Task PriorYearsOverdue_ShouldBeScopeShareOfOpenBalance()
    {
        var seed = await SeedAsync();
        await AddLeaseChargeAsync(seed, new DateTime(2025, 3, 1), [(seed.AreaA, 32000m, 0m), (seed.AreaB, 5000m, 0m)], paid: 20000m);

        var a = await RunAsync(seed.ScopeA, Input(2026, new DateTime(2026, 4, 1)));
        var b = await RunAsync(seed.ScopeB, Input(2026, new DateTime(2026, 4, 1)));

        Assert.Equal(1, a.PriorYearsOverdueCount);
        Assert.Equal(14702.70m, a.PriorYearsOverdueAmount);
        Assert.Equal(2297.30m, b.PriorYearsOverdueAmount);
    }

    [Fact]
    public async Task StoreFilter_ShouldChangeCollectionButNotOverdue()
    {
        var seed = await SeedAsync();
        await AddLeaseChargeAsync(seed, new DateTime(2026, 1, 1), [(seed.AreaA, 32000m, 0m), (seed.AreaB, 5000m, 0m)], paid: 20000m);
        await AddPaymentAsync(seed, seed.LastLine, 20000m, new DateTime(2026, 2, 10));
        var otherStoreId = (await AddStoreAsync()).Id;

        var allStores = await RunAsync(seed.ScopeA, Input());
        var otherStore = await RunAsync(seed.ScopeA, Input(storeId: otherStoreId));
        var paymentStore = await RunAsync(seed.ScopeA, Input(storeId: seed.StoreId));

        var januaryAll = Assert.Single(allStores.Rows, row => row.Month == 1);
        var januaryOther = Assert.Single(otherStore.Rows, row => row.Month == 1);
        Assert.Equal(januaryAll.OverdueAmount, januaryOther.OverdueAmount);
        Assert.Equal(januaryAll.ExpectedAmount, januaryOther.ExpectedAmount);
        Assert.Equal(0m, januaryOther.CollectedAmount);
        Assert.Equal(17297.30m, Assert.Single(paymentStore.Rows, row => row.Month == 1).CollectedAmount);
        Assert.Empty(otherStore.CashBasisByChargeYear);
    }

    [Fact]
    public async Task MultiplePaymentsOnSameLine_ShouldBeSplitOnceAsBucketTotal()
    {
        var seed = await SeedAsync();
        // Üç eşit ağırlık: ödeme başına bölünseydi ilk alan 3 x 0,33 = 0,99 alırdı; kova toplamı 3,00 bir kez bölününce 1,00.
        await AddLeaseChargeAsync(seed, new DateTime(2026, 1, 1),
            [(seed.AreaA, 1m, 0m), (seed.AreaB, 1m, 0m), (seed.AreaC, 1m, 0m)], paid: 3m);
        await AddPaymentAsync(seed, seed.LastLine, 1m, new DateTime(2026, 1, 20));
        await AddPaymentAsync(seed, seed.LastLine, 1m, new DateTime(2026, 1, 21));
        await AddPaymentAsync(seed, seed.LastLine, 1m, new DateTime(2026, 1, 22));

        var a = await RunAsync(seed.ScopeA, Input());

        var january = Assert.Single(a.Rows, row => row.Month == 1);
        Assert.Equal(1m, january.CollectedAmount);
        Assert.Equal(3, january.CollectedPaymentCount);
        Assert.Equal(3, Assert.Single(a.OdenenByPaymentYear, item => item.Year == 2026).Count);
    }

    [Fact]
    public async Task SmallCentLine_AreaOverdueShouldBeNonNegativeAndSumToOpenBalance()
    {
        var seed = await SeedAsync();
        // Codex F4-04: ağırlıklar 0,02/0,02/0,02/0,01, tahsil 0,05. D alanı A ile aynı kapsamda (RootA altında).
        var areaD = await SpaceTestSeed.AddChildAsync(_context, seed.RootA, $"G3 Ek {Guid.NewGuid():N}"[..20], 10m);
        await AddLeaseChargeAsync(seed, new DateTime(2026, 1, 1),
            [(seed.AreaA, 0.02m, 0m), (seed.AreaB, 0.02m, 0m), (seed.AreaC, 0.02m, 0m), (areaD, 0.01m, 0m)], paid: 0.05m);
        await AddPaymentAsync(seed, seed.LastLine, 0.05m, new DateTime(2026, 1, 20));

        // Beklenen paylar 0,01/0,01/0,02/0,01 (A,B,C,D) -> gecikmeler 0,01/0,01/0,00/0,00 (eski kodda D = -0,01).
        var spaces = new[] { (seed.AreaA, 0.01m), (seed.AreaB, 0.01m), (seed.AreaC, 0m), (areaD, 0m) };
        var overdues = new List<decimal>();
        foreach (var (space, expected) in spaces)
        {
            var report = await RunAsync(TestScopes.For(space.Path), Input());
            var overdue = Assert.Single(report.Rows, row => row.Month == 1).OverdueAmount;
            Assert.Equal(expected, overdue);
            overdues.Add(overdue);
        }

        Assert.All(overdues, amount => Assert.True(amount >= 0m));
        Assert.Equal(0.02m, overdues.Sum());
    }

    private static GetMonthlyCollectionReportInput Input(
        int year = 2026,
        DateTime? today = null,
        int? storeId = null,
        int? spaceId = null)
        => new(year, today ?? Today, storeId, null, spaceId);

    private Task<MonthlyCollectionReportDto> RunAsync(PermissionScopeContext scope, GetMonthlyCollectionReportInput input)
        => new ReportService(
            new ChargeRepository(_context),
            new PaymentAllocationRepository(_context),
            new StoreRepository(_context),
            new ChargeTypeRepository(_context),
            scope).GetMonthlyCollectionReportAsync(input);

    private sealed class Seed
    {
        public required Space RootA { get; init; }
        public required Space RootB { get; init; }
        public required Space AreaA { get; init; }
        public required Space AreaB { get; init; }
        public required Space AreaC { get; init; }
        public required Tenant Tenant { get; init; }
        public required ChargeType ChargeType { get; init; }
        public required string UserId { get; init; }
        public required int StoreId { get; init; }
        public required int StoreAccountId { get; init; }
        public int LastLine { get; set; }
        public PermissionScopeContext ScopeA => TestScopes.For(RootA.Path);
        public PermissionScopeContext ScopeB => TestScopes.For(RootB.Path);
    }

    // Her alan ayrı kökün altında: ScopeA yalnız A'yı, ScopeB yalnız B'yi görür; C üçüncü (görünmeyen) paydır.
    private async Task<Seed> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"G3-{suffix}", Name = $"G3 Kiracı {suffix}" };
        var chargeType = new ChargeType
        {
            Name = $"G3 Borç Tipi {suffix}", Code = $"G3CT_{suffix}", IsActive = true, Behavior = ChargeTypeBehavior.MonthlyFixed
        };
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = $"g3-{suffix}@test.local",
            NormalizedUserName = $"G3-{suffix}@TEST.LOCAL",
            Email = $"g3-{suffix}@test.local",
            NormalizedEmail = $"G3-{suffix}@TEST.LOCAL",
            EmailConfirmed = true,
            IsActive = true
        };
        _context.AddRange(tenant, chargeType, user);
        await _context.SaveChangesAsync();

        var store = await AddStoreAsync();

        var rootA = await SpaceTestSeed.AddRootAsync(_context, $"G3 Blok A {suffix}");
        var rootB = await SpaceTestSeed.AddRootAsync(_context, $"G3 Blok B {suffix}");
        var rootC = await SpaceTestSeed.AddRootAsync(_context, $"G3 Blok C {suffix}");
        var areaA = await SpaceTestSeed.AddChildAsync(_context, rootA, $"G3 Ofis {suffix}", 10m);
        var areaB = await SpaceTestSeed.AddChildAsync(_context, rootB, $"G3 Depo {suffix}", 10m);
        var areaC = await SpaceTestSeed.AddChildAsync(_context, rootC, $"G3 Dükkan {suffix}", 10m);

        return new Seed
        {
            RootA = rootA, RootB = rootB, AreaA = areaA, AreaB = areaB, AreaC = areaC,
            Tenant = tenant, ChargeType = chargeType, UserId = user.Id,
            StoreId = store.Id, StoreAccountId = store.Accounts.Single().Id
        };
    }

    private async Task<Store> AddStoreAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var store = new Store { Name = $"G3 Mağaza {suffix}", Code = $"G3ST_{suffix}", IsActive = true };
        store.Accounts.Add(new StoreAccount
        {
            ProviderCode = PaymentProviderCodes.Paratika,
            Currency = CurrencyCodes.Try,
            MerchantId = $"G3-{suffix}",
            MerchantUser = "test-user",
            ProtectedMerchantPassword = "protected",
            ValidFrom = DateTime.UtcNow,
            IsActive = true
        });
        _context.Stores.Add(store);
        await _context.SaveChangesAsync();
        return store;
    }

    // Sözleşmeli tek kalem: her alan için bir LeaseArea + ChargeLineItemDetail (LeaseArea sırası = verilen sıra).
    private async Task AddLeaseChargeAsync(
        Seed seed,
        DateTime periodStart,
        (Space Space, decimal Amount, decimal KdvRate)[] areas,
        decimal paid)
    {
        var lease = new Lease
        {
            LeaseNo = $"G3-{Guid.NewGuid():N}"[..20],
            TenantId = seed.Tenant.Id,
            StartDate = new DateTime(2025, 1, 1),
            EndDate = new DateTime(2026, 12, 31)
        };
        _context.Leases.Add(lease);
        await _context.SaveChangesAsync();

        var leaseAreas = new List<LeaseArea>();
        foreach (var (space, _, _) in areas)
        {
            var leaseArea = new LeaseArea
            {
                LeaseId = lease.Id, SpaceId = space.Id, RentedArea = space.Area,
                SnapshotCode = space.Code, SnapshotName = space.Name, SnapshotPath = space.Path, SnapshotArea = space.Area
            };
            _context.LeaseAreas.Add(leaseArea);
            await _context.SaveChangesAsync();
            leaseAreas.Add(leaseArea);
        }

        var details = areas.Select((item, index) =>
        {
            var kdv = Math.Round(item.Amount * item.KdvRate / 100m, 2);
            return new ChargeLineItemDetail
            {
                LeaseAreaId = leaseAreas[index].Id, KdvRate = item.KdvRate, Amount = item.Amount, KdvAmount = kdv
            };
        }).ToList();
        var total = details.Sum(detail => detail.Amount + detail.KdvAmount);

        var charge = NewCharge(seed, periodStart, total, lease.Id, null, ChargeSourceType.Lease);
        _context.Charges.Add(charge);
        await _context.SaveChangesAsync();

        var line = new ChargeLineItem
        {
            ChargeId = charge.Id, ChargeTypeId = seed.ChargeType.Id, Description = "G3 kalemi",
            Amount = details.Sum(detail => detail.Amount), KdvAmount = details.Sum(detail => detail.KdvAmount),
            TotalAmount = total, PaidAmount = paid, Details = details
        };
        _context.ChargeLineItems.Add(line);
        await _context.SaveChangesAsync();
        seed.LastLine = line.Id;
    }

    // Sözleşmesiz elle borç: Charge.SpaceId tek alan.
    private async Task AddSpaceChargeAsync(Seed seed, Space space, decimal total, DateTime periodStart, decimal paid)
    {
        var charge = NewCharge(seed, periodStart, total, null, space.Id, ChargeSourceType.Manual);
        _context.Charges.Add(charge);
        await _context.SaveChangesAsync();

        var line = new ChargeLineItem
        {
            ChargeId = charge.Id, ChargeTypeId = seed.ChargeType.Id, Description = "G3 elle borç",
            Amount = total, TotalAmount = total, PaidAmount = paid
        };
        _context.ChargeLineItems.Add(line);
        await _context.SaveChangesAsync();
        seed.LastLine = line.Id;
    }

    private async Task AddPaymentAsync(Seed seed, int lineId, decimal amount, DateTime paymentDate)
    {
        var chargeId = _context.ChargeLineItems.Where(line => line.Id == lineId).Select(line => line.ChargeId).Single();
        _context.PaymentAllocations.Add(new PaymentAllocation
        {
            PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
            ChargeId = chargeId,
            ChargeLineItemId = lineId,
            StoreAccountId = seed.StoreAccountId,
            CreatedByUserId = seed.UserId,
            PaymentDate = paymentDate,
            Amount = amount,
            PaymentChannel = PaymentChannel.Eft,
            PaymentSourceType = PaymentSourceType.Manual,
            Status = PaymentStatus.Approved,
            EntryDate = paymentDate
        });
        await _context.SaveChangesAsync();
    }

    private static Charge NewCharge(
        Seed seed, DateTime periodStart, decimal total, int? leaseId, int? spaceId, ChargeSourceType sourceType)
        => new()
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = seed.Tenant.Id,
            LeaseId = leaseId,
            SpaceId = spaceId,
            SourceType = sourceType,
            PeriodStart = periodStart,
            PeriodEnd = periodStart.AddMonths(1).AddDays(-1),
            DueDate = periodStart.AddDays(14),
            ExpectedAmount = total,
            TotalAmount = total,
            PaidAmount = 0m,
            Status = ChargeStatus.Pending
        };
}
