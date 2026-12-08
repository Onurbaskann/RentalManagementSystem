using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Spaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.PreAllocations;

[Collection("Database collection")]
public class PreAllocationServiceTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly PreAllocationTestContext _t;
    private readonly MutableTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly IBusinessClock _clock;

    public PreAllocationServiceTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _t = new PreAllocationTestContext(_ctx);
        _clock = TestBusinessClock.Create(_time);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private PreAllocationService CreateService(PermissionScopeContext? scope = null)
        => new(
            new PreAllocationRepository(_ctx, TestBusinessClock.Create()),
            new LeaseRepository(_ctx, TestBusinessClock.Create()),
            new SpaceRepository(_ctx, _clock),
            new TenantRepository(_ctx, TestBusinessClock.Create()),
            new SpaceLockRepository(_ctx),
            scope ?? TestScopes.Global(),
            new DummyCurrentUserContext(),
            _clock,
            new UnitOfWork(_ctx));

    private DateTime Day(int offset) => _clock.Now.Date.AddDays(offset);

    private async Task<int> NewRootAsync(bool preAllocatable = true)
    {
        var typeId = await _t.NewTypeAsync();
        return (await _t.Services.Spaces.CreateAsync(
            Root(typeId, _t.NextCode()) with { IsPreAllocatable = preAllocatable })).Id;
    }

    private async Task<int> NewChildAsync(int parentId)
    {
        var typeId = await _t.NewTypeAsync();
        return (await _t.Services.Spaces.CreateAsync(
            Child(parentId, typeId, _t.NextCode()) with { IsPreAllocatable = true })).Id;
    }

    private CreatePreAllocationInput Input(int spaceId, int tenantId, int startOffset = 10, int endOffset = 20, int holdDays = 5)
        => new(spaceId, tenantId, Day(startOffset), Day(endOffset), _clock.Now.AddDays(holdDays));

    private async Task AddLeaseAsync(
        int spaceId, int tenantId, LeaseStatus status, DateTime start, DateTime end, DateTime? termination = null)
    {
        var path = (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == spaceId)).Path;
        _ctx.Leases.Add(new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenantId,
            StartDate = start,
            EndDate = end,
            Status = status,
            TerminationDate = termination,
            Areas = [new LeaseArea { SpaceId = spaceId, RentedArea = 5m, SnapshotPath = path }]
        });
        await _ctx.SaveChangesAsync();
    }

    private Task<PreAllocation> SeedAsync(int spaceId, int tenantId, int holdMinutes = 60, PreAllocationStatus status = PreAllocationStatus.Active)
        => _t.AddAsync(spaceId, tenantId, _clock.Now.AddMinutes(holdMinutes), status, Day(10), Day(20));

    private Task<PreAllocation> LoadAsync(int id)
        => _ctx.PreAllocations.AsNoTracking().SingleAsync(p => p.Id == id);

    private Task<int> CountAsync(int spaceId)
        => _ctx.PreAllocations.AsNoTracking().CountAsync(p => p.SpaceId == spaceId);

    private async Task SetSpaceAsync(int spaceId, Action<Space> change)
    {
        var space = await _ctx.Spaces.SingleAsync(s => s.Id == spaceId);
        change(space);
        await _ctx.SaveChangesAsync();
    }

    private static string PathOf(int rootId) => $"/{rootId}/";

    [Fact]
    public async Task Create_Succeeds_StoresActiveRecord()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var input = Input(space, tenant.Id);

        var id = await CreateService().CreateAsync(input);

        var saved = await LoadAsync(id);
        Assert.Equal(PreAllocationStatus.Active, saved.Status);
        Assert.Equal(space, saved.SpaceId);
        Assert.Equal(tenant.Id, saved.TenantId);
        Assert.Equal(input.StartDate, saved.StartDate);
        Assert.Equal(input.EndDate, saved.EndDate);
        Assert.Equal(input.HoldUntil, saved.HoldUntil);
        Assert.Null(saved.LeaseId);
    }

    [Theory]
    [InlineData(true, "StartDate", "PreAllocation.StartDateRequired")]
    [InlineData(false, "EndDate", "PreAllocation.EndDateRequired")]
    public async Task Create_DefaultDate_IsRejectedWithoutWriting(bool useStart, string field, string code)
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var input = Input(space, tenant.Id);
        input = useStart ? input with { StartDate = default } : input with { EndDate = default };

        var failure = await Assert.ThrowsAsync<BusinessValidationException>(() => CreateService().CreateAsync(input));

        Assert.Equal(field, failure.Field);
        Assert.Equal(code, failure.Code);
        Assert.Equal(0, await CountAsync(space));
    }

    [Theory]
    [InlineData("inactive", "PreAllocation.SpaceInactive")]
    [InlineData("notRentable", "PreAllocation.NotRentable")]
    [InlineData("notPreAllocatable", "PreAllocation.NotPreAllocatable")]
    [InlineData("sharedNotPreAllocatable", "PreAllocation.NotPreAllocatable")]
    [InlineData("holdPast", "PreAllocation.HoldUntilNotInFuture")]
    [InlineData("holdNow", "PreAllocation.HoldUntilNotInFuture")]
    [InlineData("startAfterEnd", "PreAllocation.StartAfterEnd")]
    public async Task Create_PolicyViolation_IsRejectedAndNothingSaved(string scenario, string code)
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var input = Input(space, tenant.Id);
        switch (scenario)
        {
            case "inactive": await SetSpaceAsync(space, s => s.IsActive = false); break;
            case "notRentable": await SetSpaceAsync(space, s => { s.IsPreAllocatable = false; s.Usage = SpaceUsage.NotRentable; }); break;
            case "notPreAllocatable": await SetSpaceAsync(space, s => s.IsPreAllocatable = false); break;
            case "sharedNotPreAllocatable": await SetSpaceAsync(space, s => { s.IsPreAllocatable = false; s.IsShared = true; }); break;
            case "holdPast": input = input with { HoldUntil = _clock.Now.AddMinutes(-1) }; break;
            case "holdNow": input = input with { HoldUntil = _clock.Now }; break;
            case "startAfterEnd": input = input with { StartDate = Day(20), EndDate = Day(10) }; break;
        }

        await AssertBusinessErrorAsync(() => CreateService().CreateAsync(input), code);

        Assert.Equal(0, await CountAsync(space));
    }

    [Theory]
    [InlineData("self", true)]
    [InlineData("self", false)]
    [InlineData("ancestor", true)]
    [InlineData("ancestor", false)]
    [InlineData("descendant", true)]
    [InlineData("descendant", false)]
    public async Task Create_ActiveLeaseOnRelatedSpace_IsBlocked(string relation, bool sameTenant)
    {
        var root = await NewRootAsync();
        var child = await NewChildAsync(root);
        var tenant = await _t.NewTenantAsync();
        var leaseTenant = sameTenant ? tenant : await _t.NewTenantAsync();
        var (leaseSpace, target) = relation switch
        {
            "self" => (child, child),
            "ancestor" => (root, child),
            _ => (child, root)
        };
        await AddLeaseAsync(leaseSpace, leaseTenant.Id, LeaseStatus.Active, Day(-30), Day(60));

        await AssertBusinessErrorAsync(
            () => CreateService().CreateAsync(Input(target, tenant.Id)), "PreAllocation.BlockedByLease");

        Assert.Equal(0, await CountAsync(target));
    }

    [Theory]
    [InlineData("self", true)]
    [InlineData("self", false)]
    [InlineData("ancestor", true)]
    [InlineData("ancestor", false)]
    [InlineData("descendant", true)]
    [InlineData("descendant", false)]
    public async Task Create_ActivePreAllocationOnRelatedSpace_IsBlocked(string relation, bool sameTenant)
    {
        var root = await NewRootAsync();
        var child = await NewChildAsync(root);
        var tenant = await _t.NewTenantAsync();
        var holder = sameTenant ? tenant : await _t.NewTenantAsync();
        var (heldSpace, target) = relation switch
        {
            "self" => (child, child),
            "ancestor" => (root, child),
            _ => (child, root)
        };
        await SeedAsync(heldSpace, holder.Id);
        var before = await CountAsync(target);

        await AssertBusinessErrorAsync(
            () => CreateService().CreateAsync(Input(target, tenant.Id)), "PreAllocation.BlockedByPreAllocation");

        Assert.Equal(before, await CountAsync(target));
    }

    [Fact]
    public async Task Create_ExpiredOrInactivePreAllocation_DoesNotBlock()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        await SeedAsync(space, tenant.Id, holdMinutes: -1);
        await SeedAsync(space, tenant.Id, status: PreAllocationStatus.Cancelled);

        var id = await CreateService().CreateAsync(Input(space, tenant.Id));

        Assert.Equal(PreAllocationStatus.Active, (await LoadAsync(id)).Status);
    }

    [Fact]
    public async Task Create_NonOverlappingPreAllocation_DoesNotBlock()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        await _t.AddAsync(space, tenant.Id, _clock.Now.AddDays(3), start: Day(30), end: Day(40));

        var id = await CreateService().CreateAsync(Input(space, tenant.Id));

        Assert.True(id > 0);
    }

    [Fact]
    public async Task Create_EndedLease_BlocksOnlyInsideItsRange()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        await AddLeaseAsync(space, tenant.Id, LeaseStatus.Ended, Day(-60), Day(-10));

        Assert.True(await CreateService().CreateAsync(Input(space, tenant.Id)) > 0);

        await AddLeaseAsync(space, tenant.Id, LeaseStatus.Ended, Day(0), Day(15));

        await AssertBusinessErrorAsync(
            () => CreateService().CreateAsync(Input(space, tenant.Id, startOffset: 12, endOffset: 25)),
            "PreAllocation.BlockedByLease");
    }

    [Fact]
    public async Task Create_TerminatedLease_BlocksOnlyUntilTerminationDate()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        await AddLeaseAsync(space, tenant.Id, LeaseStatus.Terminated, Day(-30), Day(90), Day(5));

        Assert.True(await CreateService().CreateAsync(Input(space, tenant.Id)) > 0);

        var other = await NewRootAsync();
        await AddLeaseAsync(other, tenant.Id, LeaseStatus.Terminated, Day(-30), Day(90), Day(12));

        await AssertBusinessErrorAsync(
            () => CreateService().CreateAsync(Input(other, tenant.Id)), "PreAllocation.BlockedByLease");
    }

    [Fact]
    public async Task GetCreatableSpaces_ReturnsEligibleSpaceWithNamePath()
    {
        var root = await NewRootAsync();
        var child = await NewChildAsync(root);

        var options = await CreateService().GetCreatableSpacesAsync();

        var option = Assert.Single(options, o => o.Id == child);
        Assert.Contains(" / ", option.NamePath);
        Assert.Equal(PathOf(root) + child + "/", option.Path);
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("notRentable")]
    [InlineData("notPreAllocatable")]
    [InlineData("shared")]
    public async Task GetCreatableSpaces_IneligibleSpace_IsNotListed(string scenario)
    {
        var space = await NewRootAsync();
        switch (scenario)
        {
            case "inactive": await SetSpaceAsync(space, s => s.IsActive = false); break;
            case "notRentable": await SetSpaceAsync(space, s => { s.IsPreAllocatable = false; s.Usage = SpaceUsage.NotRentable; }); break;
            case "notPreAllocatable": await SetSpaceAsync(space, s => s.IsPreAllocatable = false); break;
            case "shared": await SetSpaceAsync(space, s => { s.IsPreAllocatable = false; s.IsShared = true; }); break;
        }

        var options = await CreateService().GetCreatableSpacesAsync();

        Assert.DoesNotContain(options, o => o.Id == space);
    }

    [Fact]
    public async Task GetCreatableSpaces_OutOfScopeSpace_IsNotListed()
    {
        var allowed = await NewRootAsync();
        var denied = await NewRootAsync();

        var options = await CreateService(TestScopes.For(PathOf(allowed))).GetCreatableSpacesAsync();

        Assert.Contains(options, o => o.Id == allowed);
        Assert.DoesNotContain(options, o => o.Id == denied);
    }

    [Fact]
    public async Task GetCreatableSpaces_UninitializedScope_Throws()
    {
        await Assert.ThrowsAnyAsync<Exception>(
            () => CreateService(TestScopes.Uninitialized()).GetCreatableSpacesAsync());
    }

    [Fact]
    public async Task Create_OutOfScopeSpace_IsForbiddenAndNothingSaved()
    {
        var allowed = await NewRootAsync();
        var denied = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var service = CreateService(TestScopes.For(PathOf(allowed)));

        var exception = await AssertBusinessErrorAsync(
            () => service.CreateAsync(Input(denied, tenant.Id)), "PreAllocation.Forbidden");

        Assert.Equal(ErrorType.Forbidden, exception.ErrorType);
        Assert.Equal(0, await CountAsync(denied));
    }

    [Fact]
    public async Task Create_TenantOutOfScope_IsForbiddenAndNothingSaved()
    {
        var allowed = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();

        var exception = await AssertBusinessErrorAsync(
            () => CreateService(TestScopes.For(PathOf(allowed))).CreateAsync(Input(allowed, tenant.Id)),
            "PreAllocation.TenantOutOfScope");

        Assert.Equal(ErrorType.Forbidden, exception.ErrorType);
        Assert.Equal(0, await CountAsync(allowed));
    }

    [Fact]
    public async Task Create_TenantInScopeThroughLease_Succeeds()
    {
        var allowed = await NewRootAsync();
        var child = await NewChildAsync(allowed);
        var tenant = await _t.NewTenantAsync();
        await AddLeaseAsync(child, tenant.Id, LeaseStatus.Ended, Day(-60), Day(-10));

        var id = await CreateService(TestScopes.For(PathOf(allowed))).CreateAsync(Input(allowed, tenant.Id));

        Assert.True(id > 0);
    }

    [Fact]
    public async Task Create_UninitializedScope_FailsClosed()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService(TestScopes.Uninitialized()).CreateAsync(Input(space, tenant.Id)));
        Assert.Equal(0, await CountAsync(space));
    }

    [Fact]
    public async Task Create_InactiveTenant_IsRejected()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        tenant.IsActive = false;
        await _ctx.SaveChangesAsync();

        await AssertBusinessErrorAsync(
            () => CreateService().CreateAsync(Input(space, tenant.Id)), "PreAllocation.TenantInactive");

        Assert.Equal(0, await CountAsync(space));
    }

    [Fact]
    public async Task Create_MissingTenant_IsRejected()
    {
        var space = await NewRootAsync();

        await AssertBusinessErrorAsync(
            () => CreateService().CreateAsync(Input(space, int.MaxValue)), "PreAllocation.TenantNotFound");
    }

    [Fact]
    public async Task Create_MissingSpace_IsRejected()
    {
        var tenant = await _t.NewTenantAsync();

        await AssertBusinessErrorAsync(
            () => CreateService().CreateAsync(Input(int.MaxValue, tenant.Id)), "PreAllocation.SpaceNotFound");
    }

    [Fact]
    public async Task Extend_ActiveRecord_UpdatesHoldUntil()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(space, tenant.Id);
        var newHold = _clock.Now.AddDays(3);

        await CreateService().ExtendAsync(item.Id, newHold);

        var saved = await LoadAsync(item.Id);
        Assert.Equal(newHold, saved.HoldUntil);
        Assert.Equal(PreAllocationStatus.Active, saved.Status);
    }

    [Fact]
    public async Task Extend_NewHoldNotInFuture_IsRejected()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(space, tenant.Id);
        var original = item.HoldUntil;

        await AssertBusinessErrorAsync(
            () => CreateService().ExtendAsync(item.Id, _clock.Now), "PreAllocation.HoldUntilNotInFuture");

        Assert.Equal(original, (await LoadAsync(item.Id)).HoldUntil);
    }

    [Fact]
    public async Task Extend_HoldElapsedButStatusActive_IsRejected()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(space, tenant.Id, holdMinutes: 10);
        _time.Advance(TimeSpan.FromMinutes(10));

        await AssertBusinessErrorAsync(
            () => CreateService().ExtendAsync(item.Id, _clock.Now.AddDays(1)), "PreAllocation.NotActive");
    }

    [Fact]
    public async Task Extend_NonActiveStatus_IsRejected()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(space, tenant.Id, status: PreAllocationStatus.Cancelled);

        await AssertBusinessErrorAsync(
            () => CreateService().ExtendAsync(item.Id, _clock.Now.AddDays(1)), "PreAllocation.NotActive");
    }

    [Fact]
    public async Task Extend_OutOfScope_IsForbiddenAndUnchanged()
    {
        var allowed = await NewRootAsync();
        var denied = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(denied, tenant.Id);
        var original = item.HoldUntil;

        var exception = await AssertBusinessErrorAsync(
            () => CreateService(TestScopes.For(PathOf(allowed))).ExtendAsync(item.Id, _clock.Now.AddDays(1)),
            "PreAllocation.Forbidden");

        Assert.Equal(ErrorType.Forbidden, exception.ErrorType);
        Assert.Equal(original, (await LoadAsync(item.Id)).HoldUntil);
    }

    [Fact]
    public async Task Extend_Missing_IsNotFound()
        => await AssertBusinessErrorAsync(
            () => CreateService().ExtendAsync(int.MaxValue, _clock.Now.AddDays(1)), "PreAllocation.NotFound");

    [Fact]
    public async Task Cancel_ActiveRecord_SetsCancelledWithReason()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(space, tenant.Id);

        await CreateService().CancelAsync(item.Id, "  Vazgecildi  ");

        var saved = await LoadAsync(item.Id);
        Assert.Equal(PreAllocationStatus.Cancelled, saved.Status);
        Assert.Equal("Vazgecildi", saved.StatusReason);
        Assert.Equal(_clock.Now, saved.StatusChangedAt);
        Assert.Equal("system", saved.StatusChangedBy);
    }

    [Fact]
    public async Task Cancel_ReasonTooLong_IsRejected()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(space, tenant.Id);

        await AssertBusinessErrorAsync(
            () => CreateService().CancelAsync(item.Id, new string('x', 501)), "PreAllocation.ReasonTooLong");

        Assert.Equal(PreAllocationStatus.Active, (await LoadAsync(item.Id)).Status);
    }

    [Fact]
    public async Task Cancel_HoldElapsedButStatusActive_IsRejected()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(space, tenant.Id, holdMinutes: 10);
        _time.Advance(TimeSpan.FromMinutes(10));

        await AssertBusinessErrorAsync(() => CreateService().CancelAsync(item.Id, null), "PreAllocation.NotActive");

        Assert.Equal(PreAllocationStatus.Active, (await LoadAsync(item.Id)).Status);
    }

    [Fact]
    public async Task Cancel_AlreadyCancelled_IsRejected()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(space, tenant.Id, status: PreAllocationStatus.Cancelled);

        await AssertBusinessErrorAsync(() => CreateService().CancelAsync(item.Id, null), "PreAllocation.NotActive");
    }

    [Fact]
    public async Task Cancel_OutOfScope_IsForbiddenAndUnchanged()
    {
        var allowed = await NewRootAsync();
        var denied = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(denied, tenant.Id);

        await AssertBusinessErrorAsync(
            () => CreateService(TestScopes.For(PathOf(allowed))).CancelAsync(item.Id, null), "PreAllocation.Forbidden");

        Assert.Equal(PreAllocationStatus.Active, (await LoadAsync(item.Id)).Status);
    }

    [Fact]
    public async Task GetPage_FiltersByScope_SiblingBranchAndNumericPrefixAreHidden()
    {
        var allowed = await NewRootAsync();
        var sibling = await NewRootAsync();
        var prefixed = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var mine = await SeedAsync(allowed, tenant.Id);
        await SeedAsync(sibling, tenant.Id);
        var prefixedItem = await SeedAsync(prefixed, tenant.Id);
        await SetSpaceAsync(prefixed, s => s.Path = $"/{allowed}0/");

        var page = await CreateService(TestScopes.For(PathOf(allowed)))
            .GetPageAsync(new TableQuery(), new PreAllocationFilter());

        Assert.Equal([mine.Id], page.Items.Select(i => i.Id).ToList());
        Assert.DoesNotContain(page.Items, i => i.Id == prefixedItem.Id);
    }

    [Fact]
    public async Task GetPage_ChildScope_SeesOnlyItsSubtree()
    {
        var root = await NewRootAsync();
        var childA = await NewChildAsync(root);
        var childB = await NewChildAsync(root);
        var tenant = await _t.NewTenantAsync();
        var inA = await SeedAsync(childA, tenant.Id);
        await SeedAsync(childB, tenant.Id);
        var childPath = (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == childA)).Path;

        var page = await CreateService(TestScopes.For(childPath))
            .GetPageAsync(new TableQuery(), new PreAllocationFilter());

        Assert.Equal([inA.Id], page.Items.Select(i => i.Id).ToList());
    }

    [Fact]
    public async Task GetPage_ShowsElapsedHoldAndFiltersByDisplayStatus()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var other = await _t.NewTenantAsync();
        var active = await SeedAsync(space, tenant.Id, holdMinutes: 60);
        var elapsed = await SeedAsync(space, tenant.Id, holdMinutes: 5);
        var cancelled = await SeedAsync(space, other.Id, status: PreAllocationStatus.Cancelled);
        _time.Advance(TimeSpan.FromMinutes(5));
        var service = CreateService(TestScopes.For(PathOf(space)));

        var all = await service.GetPageAsync(new TableQuery(), new PreAllocationFilter());
        var onlyElapsed = await service.GetPageAsync(
            new TableQuery(), new PreAllocationFilter(PreAllocationDisplayStatus.HoldElapsed));
        var onlyActive = await service.GetPageAsync(
            new TableQuery(), new PreAllocationFilter(PreAllocationDisplayStatus.Active));
        var byTenant = await service.GetPageAsync(
            new TableQuery(), new PreAllocationFilter(TenantId: other.Id));

        Assert.Equal(PreAllocationDisplayStatus.Active, all.Items.Single(i => i.Id == active.Id).DisplayStatus);
        Assert.Equal(PreAllocationDisplayStatus.HoldElapsed, all.Items.Single(i => i.Id == elapsed.Id).DisplayStatus);
        Assert.Equal(PreAllocationDisplayStatus.Cancelled, all.Items.Single(i => i.Id == cancelled.Id).DisplayStatus);
        Assert.Equal([elapsed.Id], onlyElapsed.Items.Select(i => i.Id).ToList());
        Assert.Equal([active.Id], onlyActive.Items.Select(i => i.Id).ToList());
        Assert.Equal([cancelled.Id], byTenant.Items.Select(i => i.Id).ToList());
    }

    [Fact]
    public async Task GetPage_Paginates()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        for (var i = 0; i < 3; i++)
            await SeedAsync(space, tenant.Id);

        var page = await CreateService(TestScopes.For(PathOf(space)))
            .GetPageAsync(new TableQuery { Page = 2, Size = 2 }, new PreAllocationFilter());

        Assert.Equal(3, page.Total);
        Assert.Single(page.Items);
        Assert.Equal(2, page.Page);
    }

    [Fact]
    public async Task GetById_InScope_ReturnsDetailWithDisplayStatus()
    {
        var space = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(space, tenant.Id);

        var dto = await CreateService(TestScopes.For(PathOf(space))).GetByIdAsync(item.Id);

        Assert.Equal(item.Id, dto.Id);
        Assert.Equal(tenant.Name, dto.TenantName);
        Assert.Equal(PreAllocationDisplayStatus.Active, dto.DisplayStatus);
    }

    [Fact]
    public async Task GetById_OutOfScope_IsNotFound()
    {
        var allowed = await NewRootAsync();
        var denied = await NewRootAsync();
        var tenant = await _t.NewTenantAsync();
        var item = await SeedAsync(denied, tenant.Id);

        await AssertBusinessErrorAsync(
            () => CreateService(TestScopes.For(PathOf(allowed))).GetByIdAsync(item.Id), "PreAllocation.NotFound");
    }
}
