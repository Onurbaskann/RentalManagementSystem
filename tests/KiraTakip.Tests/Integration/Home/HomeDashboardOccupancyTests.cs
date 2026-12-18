using System.Reflection;
using KiraTakip.Data;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Home;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Identity;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Services.Home;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Banking;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Spaces;
using KiraTakip.Tests.Integration.PreAllocations;
using KiraTakip.Tests.Integration.Spaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.Home;

public class StubProxy : DispatchProxy
{
    public Func<MethodInfo, object?>? Handler { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        => Handler!(targetMethod!);

    public static T Create<T>(Func<MethodInfo, object?> handler) where T : class
    {
        var proxy = Create<T, StubProxy>();
        ((StubProxy)(object)proxy).Handler = handler;
        return proxy;
    }
}

[Collection("Database collection")]
public class HomeDashboardOccupancyTests : IDisposable
{
    private readonly DatabaseFixture _fixture;
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly PreAllocationTestContext _data;
    private readonly IBusinessClock _clock = TestBusinessClock.At(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero));

    public HomeDashboardOccupancyTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _data = new PreAllocationTestContext(_ctx);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private DateTime Today => _clock.Today;
    private DateTime Now => _clock.Now;

    private HomeDashboardService CreateService(params string[] scopePaths)
    {
        var scope = scopePaths.Length == 0 ? TestScopes.Global() : TestScopes.For(scopePaths);
        var spaces = new SpaceTestServices(_ctx, scope).Spaces;
        var leases = StubProxy.Create<ILeaseService>(_ => Task.FromResult(new List<LeaseListItemDto>()));

        return new HomeDashboardService(
            spaces,
            leases,
            StubProxy.Create<IChargeService>(_ => throw new NotSupportedException()),
            StubProxy.Create<IPaymentService>(_ => throw new NotSupportedException()),
            StubProxy.Create<IBankTransactionService>(_ => throw new NotSupportedException()),
            StubProxy.Create<IReservationService>(_ => throw new NotSupportedException()),
            StubProxy.Create<IOperationalPolicyProvider>(_ => throw new NotSupportedException()),
            _clock,
            StubProxy.Create<ILeaseTufeIncreaseService>(_ => Task.FromResult(0)));
    }

    private async Task<string> PathOfAsync(int id)
        => (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id)).Path;

    private async Task<int> NewChildAsync(int parentId, int typeId)
        => (await _data.Services.Spaces.CreateAsync(Child(parentId, typeId, _data.NextCode(), 10m))).Id;

    private async Task AddActiveLeaseAsync(int tenantId, params int[] spaceIds)
    {
        var areas = new List<LeaseArea>();
        foreach (var spaceId in spaceIds)
            areas.Add(new LeaseArea { SpaceId = spaceId, RentedArea = 5m, SnapshotPath = await PathOfAsync(spaceId) });

        _ctx.Leases.Add(new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenantId,
            StartDate = Today.AddDays(-30),
            EndDate = Today.AddDays(30),
            Status = LeaseStatus.Active,
            Areas = areas
        });
        await _ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task MultiAreaLease_ShouldCountBothAreasOccupied_AndParentPartiallyOccupied()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await _data.NewRootAsync(typeId);
        var a = await NewChildAsync(root, typeId);
        var b = await NewChildAsync(root, typeId);
        var c = await NewChildAsync(root, typeId);
        var tenant = await _data.NewTenantAsync();
        await AddActiveLeaseAsync(tenant.Id, a, b);

        var dashboard = await CreateService(await PathOfAsync(root)).GetDashboardAsync(new GetHomeDashboardInput(IncludePayment: false));

        var row = Assert.Single(dashboard.SpaceOccupancies);
        Assert.Equal(3, row.RentableSpaceCount);
        Assert.Equal(2, row.OccupiedSpaceCount);
        Assert.Equal(1, row.EmptySpaceCount);
        Assert.Equal(0, row.PartiallyOccupiedSpaceCount);
        Assert.Equal(0, row.PreAllocatedSpaceCount);
        Assert.Equal(66.7m, dashboard.OccupancyCountRate);
        var vacant = Assert.Single(dashboard.VacantSpaceSummaries);
        Assert.Equal(c, vacant.SpaceId);
        Assert.Equal(1, dashboard.TotalRootSpaces);
    }

    [Fact]
    public async Task PreAllocatedSpace_ShouldBeCountedSeparately_AndNotListedAsVacant()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await _data.NewRootAsync(typeId);
        var a = await NewChildAsync(root, typeId);
        var b = await NewChildAsync(root, typeId);
        var tenant = await _data.NewTenantAsync();
        await _data.AddAsync(a, tenant.Id, TestBusinessClock.Create().Now.AddDays(1));

        var dashboard = await CreateService(await PathOfAsync(root)).GetDashboardAsync(new GetHomeDashboardInput(IncludePayment: false));

        Assert.Equal(2, dashboard.RentableSpaces);
        Assert.Equal(1, dashboard.PreAllocatedSpaces);
        Assert.Equal(1, dashboard.VacantSpaces);
        Assert.Equal(0, dashboard.PartiallyOccupiedSpaces);
        Assert.Equal(0, dashboard.OccupiedSpaces);
        var vacant = Assert.Single(dashboard.VacantSpaceSummaries);
        Assert.Equal(b, vacant.SpaceId);
    }

    [Fact]
    public async Task UserScopedToBranch_ShouldNotCountSiblingBranch()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await _data.NewRootAsync(typeId);
        var a = await NewChildAsync(root, typeId);
        var b = await NewChildAsync(root, typeId);
        var tenant = await _data.NewTenantAsync();
        await AddActiveLeaseAsync(tenant.Id, a, b);

        var dashboard = await CreateService(await PathOfAsync(a)).GetDashboardAsync(new GetHomeDashboardInput(IncludePayment: false));

        Assert.Equal(1, dashboard.TotalRootSpaces);
        Assert.Equal(1, dashboard.RentableSpaces);
        Assert.Equal(1, dashboard.OccupiedSpaces);
        Assert.Equal(0, dashboard.VacantSpaces);
        Assert.Empty(dashboard.VacantSpaceSummaries);
    }

    [Fact]
    public async Task InactiveRentableSpace_ShouldNotBeCounted()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await _data.NewRootAsync(typeId);
        var a = await NewChildAsync(root, typeId);
        var b = await NewChildAsync(root, typeId);
        await _data.Services.Spaces.DeactivateAsync(new DeactivateSpaceInput(b));

        var dashboard = await CreateService(await PathOfAsync(root)).GetDashboardAsync(new GetHomeDashboardInput(IncludePayment: false));

        Assert.Equal(1, dashboard.RentableSpaces);
        Assert.Equal(1, dashboard.VacantSpaces);
        Assert.DoesNotContain(dashboard.VacantSpaceSummaries, v => v.SpaceId == b);
        Assert.Contains(dashboard.VacantSpaceSummaries, v => v.SpaceId == a);
    }

    [Fact]
    public async Task ParentSpaceWithChildOffice_ShouldNotBeCounted_AndRelativePathExcludesRoot()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await _data.NewRootAsync(typeId);
        var floor = await NewChildAsync(root, typeId);
        var office = await NewChildAsync(floor, typeId);

        var dashboard = await CreateService(await PathOfAsync(root)).GetDashboardAsync(new GetHomeDashboardInput(IncludePayment: false));

        Assert.Equal(1, dashboard.RentableSpaces);
        var vacant = Assert.Single(dashboard.VacantSpaceSummaries);
        Assert.Equal(office, vacant.SpaceId);
        var rootName = (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == root)).Name;
        var floorName = (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == floor)).Name;
        Assert.Equal($"{floorName} / {vacant.SpaceName}", vacant.RelativePath);
        Assert.DoesNotContain(rootName, vacant.RelativePath);
    }

    [Fact]
    public async Task EmptyRootSpace_ShouldHaveRelativePathEqualToItsName()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await _data.NewRootAsync(typeId);

        var dashboard = await CreateService(await PathOfAsync(root)).GetDashboardAsync(new GetHomeDashboardInput(IncludePayment: false));

        var vacant = Assert.Single(dashboard.VacantSpaceSummaries);
        Assert.Equal(root, vacant.SpaceId);
        Assert.Equal(vacant.SpaceName, vacant.RelativePath);
    }
}
