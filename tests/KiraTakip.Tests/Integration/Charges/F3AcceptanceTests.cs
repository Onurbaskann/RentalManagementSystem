using KiraTakip.Data;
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
public sealed class F3AcceptanceTests : IDisposable
{
    private const int RentTypeId = 1;
    private static readonly DateTime Jan = new(2026, 1, 1);
    private static readonly DateTime Feb = new(2026, 2, 1);
    private static readonly DateTime Apr = new(2026, 4, 1);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public F3AcceptanceTests(DatabaseFixture fixture)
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

    private sealed record Context(Category Category, Tenant Tenant, Space Parent);

    private async Task<Context> ContextAsync(decimal parentArea = 500m)
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var category = new Category { Type = CategoryType.Tenant, Name = "Kategori", Code = $"KAT_{uid}" };
        _ctx.Kategoriler.Add(category);
        await _ctx.SaveChangesAsync();
        var tenant = new Tenant { TenantNo = $"T{uid}", Name = $"Kiracı {uid}", TenantCategoryId = category.Id };
        _ctx.Tenants.Add(tenant);
        await _ctx.SaveChangesAsync();
        var parent = await SpaceTestSeed.AddRootAsync(_ctx, $"Bina {uid}", parentArea);
        return new Context(category, tenant, parent);
    }

    private async Task<Lease> LeaseAsync(
        Context context, DateTime start, DateTime end, params (Space Space, decimal Rented)[] spaces)
    {
        var lease = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = context.Tenant.Id,
            StartDate = start,
            EndDate = end,
            Status = LeaseStatus.Active
        };
        _ctx.Leases.Add(lease);
        await _ctx.SaveChangesAsync();
        foreach (var (space, rented) in spaces)
        {
            _ctx.LeaseAreas.Add(new LeaseArea
            {
                LeaseId = lease.Id,
                SpaceId = space.Id,
                RentedArea = rented,
                SnapshotArea = space.Area,
                SnapshotPath = space.Path
            });
        }

        await _ctx.SaveChangesAsync();
        return lease;
    }

    private async Task<Charge> GenerateAprilAsync(Lease lease)
    {
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        return await _ctx.Charges.AsNoTracking()
            .Include(charge => charge.LineItems).ThenInclude(item => item.Details)
            .Where(charge => charge.LeaseId == lease.Id && charge.PeriodStart == Apr)
            .SingleAsync();
    }

    [Fact]
    public async Task ParentRateChange_ShouldNotTouchFrozenLease_AndShouldFreezeNewPriceForSiblingLease()
    {
        var context = await ContextAsync();
        var kat = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Kat 1", 500);
        var ofis102 = await SpaceTestSeed.AddChildAsync(_ctx, kat, "Ofis 102", 80);
        var ofis103 = await SpaceTestSeed.AddChildAsync(_ctx, kat, "Ofis 103", 80);
        var rate = await SpaceTestSeed.AddRateAsync(
            _ctx, kat, context.Category.Id, RentTypeId, 400m, CalculationMethod.M2);
        var end = new DateTime(2026, 12, 31);
        var firstLease = await LeaseAsync(context, Jan, end, (ofis102, 80m));
        await LeaseRateFreezing.FreezeAsync(_ctx, firstLease.Id);

        rate.UnitValue = 500m;
        await _ctx.SaveChangesAsync();

        var firstApril = await GenerateAprilAsync(firstLease);
        var firstItem = Assert.Single(firstApril.LineItems);
        Assert.Equal(32000m, firstApril.ExpectedAmount);
        Assert.Equal(32000m, firstItem.Amount);
        Assert.Equal(400m, firstItem.UnitValue);

        var secondLease = await LeaseAsync(context, Jan, end, (ofis103, 80m));
        await LeaseRateFreezing.FreezeAsync(_ctx, secondLease.Id);

        var frozen = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .SingleAsync(row => row.LeaseId == secondLease.Id && row.ChargeTypeId == RentTypeId);
        Assert.Equal(500m, frozen.UnitValue);
        Assert.Equal(kat.Id, frozen.SourceSpaceId);

        var secondApril = await GenerateAprilAsync(secondLease);
        var secondItem = Assert.Single(secondApril.LineItems);
        Assert.Equal(40000m, secondApril.ExpectedAmount);
        Assert.Equal(40000m, secondItem.Amount);
        Assert.Equal(500m, secondItem.UnitValue);
    }

    [Fact]
    public async Task Regenerate_FailedCardMonthWithNewPrice_ShouldCreateNewChargeWithCorrectAmountAndDetailSums()
    {
        var harness = new LeaseServiceTestHarness(_ctx);
        var seed = await harness.SeedAsync(area: 50);
        var lease = await harness.LoadLeaseAsync(await harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [seed.SpaceId], seed.TenantId, Jan, new DateTime(2026, 3, 31), 9, "Test",
            harness.Rates(seed))));
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        _ctx.ChangeTracker.Clear();

        var oldFeb = await _ctx.Charges.AsNoTracking()
            .Include(charge => charge.LineItems)
            .SingleAsync(charge => charge.LeaseId == lease.Id && charge.PeriodStart == Feb && !charge.IsReplacedByRegeneration);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var store = new Store { Name = $"F3 Mağaza {suffix}", Code = $"F3STORE_{suffix}", IsActive = true };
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
        _ctx.OnlinePaymentTransactions.Add(new OnlinePaymentTransaction
        {
            ChargeLineItemId = oldFeb.LineItems.First().Id,
            StoreAccountId = store.Accounts.Single().Id,
            InitiatedByUserId = seed.ApplicantId,
            ProviderCode = PaymentProviderCodes.Paratika,
            MerchantPaymentId = Guid.NewGuid().ToString("N"),
            Amount = 200m,
            Currency = CurrencyCodes.Try,
            Status = OnlinePaymentTransactionStatus.Failed
        });
        await _ctx.SaveChangesAsync();

        var areaId = await _ctx.LeaseAreas.Where(area => area.LeaseId == lease.Id).Select(area => area.Id).SingleAsync();
        var decisions = await ExtensionDecisions.ForRegenerationAsync(
            _ctx, lease.Id, Feb, null,
            [new LeaseRateFreezeDecision(areaId, seed.RentChargeTypeId, false, CalculationMethod.Fixed, 1500m, 20m)]);
        var service = harness.CreateService(seed.ReviewerId, KiraTakip.Authorization.PermissionCatalog.Lease.OverrideRate);
        var preview = await service.GetRegenerationPreviewAsync(new GetRegenerationPreviewInput(lease.Id, Feb));

        await service.RegenerateAsync(new RegenerateLeaseInput(
            lease.Id, Feb, [], decisions, preview.ProtectedSignature));

        _ctx.ChangeTracker.Clear();
        var newFeb = await _ctx.Charges.AsNoTracking()
            .Include(charge => charge.LineItems).ThenInclude(item => item.Details)
            .SingleAsync(charge => charge.LeaseId == lease.Id && charge.PeriodStart == Feb && !charge.IsReplacedByRegeneration);
        Assert.NotEqual(oldFeb.Id, newFeb.Id);
        Assert.Equal(oldFeb.Id, newFeb.ReplacesChargeId);
        Assert.Equal(1500m, newFeb.ExpectedAmount);
        Assert.Equal(300m, newFeb.KdvAmount);
        Assert.NotEmpty(newFeb.LineItems);
        foreach (var item in newFeb.LineItems)
        {
            Assert.NotEmpty(item.Details);
            Assert.Equal(item.Amount, item.Details.Sum(detail => detail.Amount));
            Assert.Equal(item.KdvAmount, item.Details.Sum(detail => detail.KdvAmount));
        }

        var rent = Assert.Single(newFeb.LineItems, item => item.ChargeTypeId == seed.RentChargeTypeId);
        Assert.Equal(1500m, rent.Amount);
        Assert.Equal(300m, rent.KdvAmount);
    }
}
