using System.Data.Common;
using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Identity;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Spaces;
using KiraTakip.Tests.Integration.PreAllocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.Spaces;

internal sealed class DbCommandCounter : DbCommandInterceptor
{
    public int Count { get; private set; }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Count++;
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Count++;
        return ValueTask.FromResult(result);
    }
}

[Collection("Database collection")]
public class SpaceOccupancyServiceTests : IDisposable
{
    private readonly DatabaseFixture _fixture;
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly PreAllocationTestContext _data;
    private readonly IBusinessClock _clock = TestBusinessClock.At(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero));

    public SpaceOccupancyServiceTests(DatabaseFixture fixture)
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

    private SpaceService CreateService(ApplicationDbContext ctx, PermissionScopeContext scope)
        => new(
            new SpaceRepository(ctx, _clock),
            new SpaceTypeRepository(ctx),
            new SpaceLockRepository(ctx),
            new UserPermissionScopeRepository(ctx),
            new NoOpScopeCacheInvalidator(),
            scope,
            new UnitOfWork(ctx),
            new DummyCurrentUserContext(),
            _clock,
            CreateOccupancyService(ctx),
            new KiraTakip.Repositories.Reservations.ReservationRateOverrideRepository(ctx));

    private SpaceOccupancyService CreateOccupancyService(ApplicationDbContext ctx)
        => new(new SpaceRepository(ctx, _clock), new LeaseRepository(ctx, _clock),
            new PreAllocationRepository(ctx, _clock), _clock);

    private async Task<Dictionary<int, SpaceOccupancyNodeDto>> NodesAsync(PermissionScopeContext? scope = null)
    {
        var nodes = await CreateService(_ctx, scope ?? TestScopes.Global()).GetOccupancyNodesAsync();
        return nodes.ToDictionary(n => n.Id);
    }

    private async Task<string> PathOfAsync(int id)
        => (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id)).Path;

    private async Task<int> NewRootAsync(int typeId) => await _data.NewRootAsync(typeId);

    private async Task<int> NewChildAsync(int parentId, int typeId, SpaceUsage usage = SpaceUsage.Rentable)
        => (await _data.Services.Spaces.CreateAsync(Child(parentId, typeId, _data.NextCode(), 10m, usage))).Id;

    private async Task AddLeaseAsync(
        int tenantId,
        LeaseStatus status,
        DateTime start,
        DateTime end,
        DateTime? terminationDate,
        params int[] spaceIds)
    {
        var areas = new List<LeaseArea>();
        foreach (var spaceId in spaceIds)
            areas.Add(new LeaseArea { SpaceId = spaceId, RentedArea = 5m, SnapshotPath = await PathOfAsync(spaceId) });

        _ctx.Leases.Add(new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenantId,
            StartDate = start,
            EndDate = end,
            Status = status,
            TerminationDate = terminationDate,
            Areas = areas
        });
        await _ctx.SaveChangesAsync();
    }

    private Task AddActiveLeaseAsync(int tenantId, params int[] spaceIds)
        => AddLeaseAsync(tenantId, LeaseStatus.Active, Today.AddDays(-30), Today.AddDays(30), null, spaceIds);

    [Fact]
    public async Task MultiAreaLease_ShouldOccupyBothAreas()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var a = await NewChildAsync(root, typeId);
        var b = await NewChildAsync(root, typeId);
        var tenant = await _data.NewTenantAsync();
        await AddActiveLeaseAsync(tenant.Id, a, b);

        var nodes = await NodesAsync();

        Assert.Equal(SpaceOccupancyState.Occupied, nodes[a].State);
        Assert.Equal(SpaceOccupancyState.Occupied, nodes[b].State);
        Assert.Equal(SpaceOccupancyState.Occupied, nodes[root].State);
    }

    [Fact]
    public async Task ScopedToA_ShouldShowAOccupiedByHiddenLease_AndHideB()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var a = await NewChildAsync(root, typeId);
        var b = await NewChildAsync(root, typeId);
        var tenant = await _data.NewTenantAsync();
        await AddActiveLeaseAsync(tenant.Id, a, b);

        var nodes = await NodesAsync(TestScopes.For(await PathOfAsync(a)));

        Assert.Equal(SpaceOccupancyState.Occupied, nodes[a].State);
        Assert.Null(nodes[a].ParentId);
        Assert.Equal(a, nodes[a].VisibleRootId);
        Assert.False(nodes.ContainsKey(b));
        Assert.False(nodes.ContainsKey(root));
    }

    [Fact]
    public async Task ScopedUser_ShouldSeeAncestorLeaseOnVisibleNodes()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var floor = await NewChildAsync(root, typeId);
        var office = await NewChildAsync(floor, typeId);
        var tenant = await _data.NewTenantAsync();
        await AddActiveLeaseAsync(tenant.Id, root);

        var nodes = await NodesAsync(TestScopes.For(await PathOfAsync(floor)));

        Assert.Equal(SpaceOccupancyState.Occupied, nodes[floor].State);
        Assert.Equal(SpaceOccupancyState.Occupied, nodes[office].State);
        Assert.False(nodes.ContainsKey(root));
        Assert.Equal(nodes[floor].Name, nodes[floor].NamePath);
        Assert.Equal($"{nodes[floor].Name} / {nodes[office].Name}", nodes[office].NamePath);
    }

    [Fact]
    public async Task TwoRoots_ShouldReturnEmptyDescendantsWithCorrectVisibleRootId()
    {
        var typeId = await _data.NewTypeAsync();
        var root1 = await NewRootAsync(typeId);
        var root2 = await NewRootAsync(typeId);
        var child1 = await NewChildAsync(root1, typeId);
        var grandChild1 = await NewChildAsync(child1, typeId);
        var child2 = await NewChildAsync(root2, typeId);

        var nodes = await NodesAsync(TestScopes.For(await PathOfAsync(root1), await PathOfAsync(root2)));

        Assert.Equal(root1, nodes[grandChild1].VisibleRootId);
        Assert.Equal(root1, nodes[child1].VisibleRootId);
        Assert.Equal(root2, nodes[child2].VisibleRootId);
        Assert.Equal(root2, nodes[root2].VisibleRootId);
        Assert.Equal(child1, nodes[grandChild1].ParentId);
        Assert.Null(nodes[root1].ParentId);
        Assert.Equal(SpaceOccupancyState.Empty, nodes[grandChild1].State);
        Assert.Equal(SpaceOccupancyState.Empty, nodes[child2].State);
        Assert.Equal($"{nodes[root1].Name} / {nodes[child1].Name} / {nodes[grandChild1].Name}", nodes[grandChild1].NamePath);
    }

    [Fact]
    public async Task QueryCount_ShouldNotGrowWithRootCount()
    {
        var typeId = await _data.NewTypeAsync();
        var root1 = await NewRootAsync(typeId);
        var root2 = await NewRootAsync(typeId);
        await NewChildAsync(root1, typeId);
        await NewChildAsync(root2, typeId);
        var path1 = await PathOfAsync(root1);
        var path2 = await PathOfAsync(root2);

        var oneRoot = await CountCommandsAsync(TestScopes.For(path1));
        var twoRoots = await CountCommandsAsync(TestScopes.For(path1, path2));

        Assert.True(oneRoot > 0);
        Assert.Equal(oneRoot, twoRoots);
    }

    [Fact]
    public async Task GetStatesForRowsAsync_EmptyRows_DoesNotLoadRowsForRoot()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        await NewChildAsync(root, typeId);
        var paths = new[] { await PathOfAsync(root) };
        var occupancy = CreateOccupancyService(_ctx);

        Assert.NotEmpty(await occupancy.GetStatesAsync(new GetSpaceOccupancyStatesInput(paths)));
        Assert.Empty(await occupancy.GetStatesForRowsAsync(new GetSpaceOccupancyStatesForRowsInput(paths, [])));
    }

    private async Task<int> CountCommandsAsync(PermissionScopeContext scope)
    {
        var counter = new DbCommandCounter();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(_ctx.Database.GetDbConnection())
            .AddInterceptors(counter)
            .Options;
        await using var countingCtx = new ApplicationDbContext(
            options, new DummyHttpContextAccessor(), new DummyCurrentUserContext(), _clock);
        await countingCtx.Database.UseTransactionAsync(_tx.GetDbTransaction());

        await CreateService(countingCtx, scope).GetOccupancyNodesAsync();

        return counter.Count;
    }

    [Fact]
    public async Task InactiveRentableDescendant_ShouldNotMakeParentPartiallyOccupied()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var child = await NewChildAsync(root, typeId);
        await _data.Services.Spaces.DeactivateAsync(new DeactivateSpaceInput(child));

        var nodes = await NodesAsync();

        Assert.Equal(SpaceOccupancyState.Empty, nodes[root].State);
        Assert.False(nodes[child].IsActive);
    }

    [Fact]
    public async Task ReactivatedParent_ShouldIgnoreInactiveDescendantForOccupiedState()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var active = await NewChildAsync(root, typeId);
        var inactive = await NewChildAsync(root, typeId);
        await _data.Services.Spaces.DeactivateAsync(new DeactivateSpaceInput(root));
        await _data.Services.Spaces.ActivateAsync(new ActivateSpaceInput(root));
        await _data.Services.Spaces.ActivateAsync(new ActivateSpaceInput(active));
        var tenant = await _data.NewTenantAsync();
        await AddActiveLeaseAsync(tenant.Id, active);

        var nodes = await NodesAsync();

        Assert.False(nodes[inactive].IsActive);
        Assert.Equal(SpaceOccupancyState.Occupied, nodes[active].State);
        Assert.Equal(SpaceOccupancyState.Occupied, nodes[root].State);
    }

    [Fact]
    public async Task RentableParentWithRentableChild_ShouldFollowRules()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var child = await NewChildAsync(root, typeId);
        var other = await NewRootAsync(typeId);
        var otherChild = await NewChildAsync(other, typeId);
        var tenant = await _data.NewTenantAsync();
        await AddActiveLeaseAsync(tenant.Id, child);
        await AddActiveLeaseAsync(tenant.Id, other);

        var nodes = await NodesAsync();

        Assert.Equal(SpaceOccupancyState.Occupied, nodes[child].State);
        Assert.Equal(SpaceOccupancyState.Occupied, nodes[root].State);
        Assert.Equal(SpaceOccupancyState.Occupied, nodes[other].State);
        Assert.Equal(SpaceOccupancyState.Occupied, nodes[otherChild].State);
    }

    [Fact]
    public async Task NonRentableSibling_ShouldNotBlockOccupiedParent()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var rentable = await NewChildAsync(root, typeId);
        var reservable = await NewChildAsync(root, typeId, SpaceUsage.Reservable);
        var tenant = await _data.NewTenantAsync();
        await AddActiveLeaseAsync(tenant.Id, rentable);

        var nodes = await NodesAsync();

        Assert.Equal(SpaceOccupancyState.Occupied, nodes[root].State);
        Assert.Equal(SpaceOccupancyState.Empty, nodes[reservable].State);
    }

    [Fact]
    public async Task PreAllocation_ShouldHoldOnlyBeforeHoldUntil_RegardlessOfPeriod()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var held = await NewChildAsync(root, typeId);
        var elapsed = await NewChildAsync(root, typeId);
        var tenant = await _data.NewTenantAsync();
        await _data.AddAsync(held, tenant.Id, Now.AddMinutes(1), start: Today.AddDays(200), end: Today.AddDays(230));
        await _data.AddAsync(elapsed, tenant.Id, Now);

        var nodes = await NodesAsync();

        Assert.Equal(SpaceOccupancyState.PreAllocated, nodes[held].State);
        Assert.Equal(SpaceOccupancyState.Empty, nodes[elapsed].State);
        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, nodes[root].State);
    }

    [Fact]
    public async Task AllDescendantsPreAllocated_ShouldBePartiallyOccupied_AndAncestorPreAllocationCoversChildren()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var a = await NewChildAsync(root, typeId);
        var b = await NewChildAsync(root, typeId);
        var other = await NewRootAsync(typeId);
        var otherChild = await NewChildAsync(other, typeId);
        var tenant = await _data.NewTenantAsync();
        await _data.AddAsync(a, tenant.Id, Now.AddDays(1));
        await _data.AddAsync(b, tenant.Id, Now.AddDays(1));
        await _data.AddAsync(other, tenant.Id, Now.AddDays(1));

        var nodes = await NodesAsync();

        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, nodes[root].State);
        Assert.Equal(SpaceOccupancyState.PreAllocated, nodes[a].State);
        Assert.Equal(SpaceOccupancyState.PreAllocated, nodes[other].State);
        Assert.Equal(SpaceOccupancyState.PreAllocated, nodes[otherChild].State);
    }

    [Fact]
    public async Task ReservationAndNonActivePreAllocation_ShouldBeIgnored()
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var reserved = await NewChildAsync(root, typeId);
        var converted = await NewChildAsync(root, typeId);
        var tenant = await _data.NewTenantAsync();
        await _data.AddReservationAsync(reserved, tenant.Id, Now.AddHours(2));
        await _data.AddAsync(converted, tenant.Id, Now.AddDays(1), PreAllocationStatus.Removed);

        var nodes = await NodesAsync();

        Assert.Equal(SpaceOccupancyState.Empty, nodes[reserved].State);
        Assert.Equal(SpaceOccupancyState.Empty, nodes[converted].State);
        Assert.Equal(SpaceOccupancyState.Empty, nodes[root].State);
    }

    [Theory]
    [InlineData(LeaseStatus.Active, 0, 30, null, SpaceOccupancyState.Occupied)]
    [InlineData(LeaseStatus.Draft, -5, 5, null, SpaceOccupancyState.Occupied)]
    [InlineData(LeaseStatus.RevisionRequested, -5, 5, null, SpaceOccupancyState.Occupied)]
    [InlineData(LeaseStatus.Ended, -30, 0, null, SpaceOccupancyState.Occupied)]
    [InlineData(LeaseStatus.Ended, -30, -1, null, SpaceOccupancyState.Empty)]
    [InlineData(LeaseStatus.Active, 1, 30, null, SpaceOccupancyState.Empty)]
    [InlineData(LeaseStatus.Terminated, -30, 60, 0, SpaceOccupancyState.Occupied)]
    [InlineData(LeaseStatus.Terminated, -30, 60, -1, SpaceOccupancyState.Empty)]
    public async Task LeaseStatusAndDates_ShouldDetermineTodayState(
        LeaseStatus status, int startOffset, int endOffset, int? terminationOffset, SpaceOccupancyState expected)
    {
        var typeId = await _data.NewTypeAsync();
        var root = await NewRootAsync(typeId);
        var space = await NewChildAsync(root, typeId);
        var tenant = await _data.NewTenantAsync();
        await AddLeaseAsync(
            tenant.Id,
            status,
            Today.AddDays(startOffset),
            Today.AddDays(endOffset),
            terminationOffset is int days ? Today.AddDays(days) : null,
            space);

        var nodes = await NodesAsync();

        Assert.Equal(expected, nodes[space].State);
    }
}
