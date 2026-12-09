using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Tests.Integration.Spaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.SecurityLifecycle;

[Collection("Database collection")]
public class SpaceLifecycleRegressionTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly SpaceTestServices _svc;
    private readonly string _suffix = NewUid();

    public SpaceLifecycleRegressionTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _svc = new SpaceTestServices(_ctx);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private async Task<Lease> AddLeaseAsync(Space space, LeaseStatus status, int? terminationDaysFromToday = null)
    {
        var tenant = new Tenant
        {
            TenantCategory = TestTenantCategory.New(),
            TenantNo = $"LC-{Guid.NewGuid():N}"[..12],
            Name = $"Yaşam Döngüsü Kiracısı {_suffix}"
        };
        _ctx.Tenants.Add(tenant);
        await _ctx.SaveChangesAsync();
        var lease = new Lease
        {
            LeaseNo = $"LC-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            StartDate = DateTime.Today.AddMonths(-3),
            EndDate = DateTime.Today.AddMonths(9),
            Status = status,
            TerminationDate = terminationDaysFromToday is int days ? DateTime.Today.AddDays(days) : null,
            Areas = [new LeaseArea { SpaceId = space.Id, RentedArea = 50m, SnapshotPath = space.Path }]
        };
        _ctx.Leases.Add(lease);
        await _ctx.SaveChangesAsync();
        return lease;
    }

    private async Task<decimal> StoredAreaAsync(int spaceId)
        => (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == spaceId)).Area;

    [Theory]
    [InlineData(LeaseStatus.Draft, null)]
    [InlineData(LeaseStatus.RevisionRequested, null)]
    [InlineData(LeaseStatus.Active, null)]
    [InlineData(LeaseStatus.Terminated, 5)]
    public async Task Update_AreaChange_IsRejectedAndSpaceUnchanged_WhenSpaceHasOpenLease(
        LeaseStatus status, int? terminationDays)
    {
        var space = await SpaceTestSeed.AddRootAsync(_ctx, $"Açık Sözleşmeli Alan {_suffix}", 100m);
        await AddLeaseAsync(space, status, terminationDays);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => _svc.Spaces.UpdateAsync(Update(space) with { Area = 120m }));

        Assert.Equal("Space.AreaChangeWithOpenLease", exception.Code);
        Assert.Equal("Area", exception.Field);
        Assert.Equal(100m, await StoredAreaAsync(space.Id));
        Assert.False(await _ctx.SpaceHistories.AnyAsync(h => h.SpaceId == space.Id && h.Field == SpaceHistoryField.Area));
    }

    [Theory]
    [InlineData(LeaseStatus.Ended, null)]
    [InlineData(LeaseStatus.Terminated, -1)]
    [InlineData(LeaseStatus.Terminated, 0)]
    public async Task Update_AreaChange_IsAccepted_WhenLeaseIsClosed(LeaseStatus status, int? terminationDays)
    {
        var space = await SpaceTestSeed.AddRootAsync(_ctx, $"Kapanmış Sözleşmeli Alan {_suffix}", 100m);
        await AddLeaseAsync(space, status, terminationDays);

        await _svc.Spaces.UpdateAsync(Update(space) with { Area = 120m });

        Assert.Equal(120m, await StoredAreaAsync(space.Id));
    }

    [Fact]
    public async Task Update_AreaChange_IsAccepted_AfterOpenLeaseEnds()
    {
        var space = await SpaceTestSeed.AddRootAsync(_ctx, $"Sözleşmesi Biten Alan {_suffix}", 100m);
        var lease = await AddLeaseAsync(space, LeaseStatus.Active);
        await Assert.ThrowsAsync<BusinessValidationException>(
            () => _svc.Spaces.UpdateAsync(Update(space) with { Area = 120m }));

        lease.Status = LeaseStatus.Ended;
        await _ctx.SaveChangesAsync();
        await _svc.Spaces.UpdateAsync(Update(space) with { Area = 120m });

        Assert.Equal(120m, await StoredAreaAsync(space.Id));
    }

    [Fact]
    public async Task Update_AreaChangeOfAncestor_IsNotBlocked_WhenLeaseIsOnlyOnChild()
    {
        var root = await SpaceTestSeed.AddRootAsync(_ctx, $"Atası Alan {_suffix}", 100m);
        var child = await SpaceTestSeed.AddChildAsync(_ctx, root, $"Çocuk Alan {_suffix}", 40m);
        await AddLeaseAsync(child, LeaseStatus.Active);

        await _svc.Spaces.UpdateAsync(Update(root) with { Area = 150m });

        Assert.Equal(150m, await StoredAreaAsync(root.Id));
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => _svc.Spaces.UpdateAsync(Update(child) with { Area = 45m }));
        Assert.Equal("Space.AreaChangeWithOpenLease", exception.Code);
        Assert.Equal(40m, await StoredAreaAsync(child.Id));
    }

    [Fact]
    public async Task Delete_LeafSpace_SoftDeletesItsReservationRuleAndRoutingButNotGeneralRouting()
    {
        var space = await SpaceTestSeed.AddRootAsync(_ctx, $"Silinecek Yaprak Alan {_suffix}", 100m);
        var spaceChargeType = new ChargeType { Name = $"Alan Borç Tipi {_suffix}", Code = $"ZLA{_suffix}", SortOrder = 1 };
        var generalChargeType = new ChargeType { Name = $"Genel Borç Tipi {_suffix}", Code = $"ZLG{_suffix}", SortOrder = 1 };
        var store = new Store { Name = $"Yaşam Döngüsü Mağazası {_suffix}", Code = $"ZLS{_suffix}", IsActive = true };
        _ctx.AddRange(spaceChargeType, generalChargeType, store);
        await _ctx.SaveChangesAsync();
        var rule = new ReservationRateOverride
        {
            SpaceId = space.Id,
            ChargeTypeId = spaceChargeType.Id,
            FreeDurationMinutes = 0,
            BillingPeriodMinutes = 60,
            PeriodRate = 100m,
            KdvRate = 20,
            IsActive = true
        };
        var spaceRouting = new PaymentStoreRouting
        {
            ChargeTypeId = spaceChargeType.Id,
            SpaceId = space.Id,
            StoreId = store.Id,
            IsActive = true
        };
        var generalRouting = new PaymentStoreRouting
        {
            ChargeTypeId = generalChargeType.Id,
            SpaceId = null,
            StoreId = store.Id,
            IsActive = true
        };
        _ctx.RezervasyonTarifeler.Add(rule);
        _ctx.PaymentStoreRoutings.AddRange(spaceRouting, generalRouting);
        await _ctx.SaveChangesAsync();

        var preview = await _svc.Spaces.GetDeletePreviewAsync(new GetSpaceDeletePreviewInput(space.Id));
        Assert.True(preview.CanDelete);
        Assert.Equal([spaceChargeType.Name], preview.ReservationRuleDescriptions);
        Assert.Equal([$"{spaceChargeType.Name} / {store.Name}"], preview.PaymentRoutingDescriptions);
        var links = await new SpaceRepository(_ctx, TestBusinessClock.Create()).GetLinkedDefinitionsAsync(space.Id);
        Assert.Equal([rule.Id], links.ReservationRules.Select(r => r.Id));
        Assert.Equal([spaceRouting.Id], links.PaymentRoutings.Select(r => r.Id));

        await _svc.Spaces.DeleteAsync(new DeleteSpaceInput(space.Id));

        _ctx.ChangeTracker.Clear();
        var storedRule = await _ctx.RezervasyonTarifeler.IgnoreQueryFilters().SingleAsync(r => r.Id == rule.Id);
        Assert.True(storedRule.IsDeleted);
        Assert.False(storedRule.IsActive);
        var storedRouting = await _ctx.PaymentStoreRoutings.IgnoreQueryFilters().SingleAsync(r => r.Id == spaceRouting.Id);
        Assert.True(storedRouting.IsDeleted);
        Assert.False(storedRouting.IsActive);
        var storedGeneral = await _ctx.PaymentStoreRoutings.IgnoreQueryFilters().SingleAsync(r => r.Id == generalRouting.Id);
        Assert.False(storedGeneral.IsDeleted);
        Assert.True(storedGeneral.IsActive);
        Assert.True((await _ctx.Spaces.IgnoreQueryFilters().SingleAsync(s => s.Id == space.Id)).IsDeleted);
    }
}
